using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace OctoPreview.Logs;

/// <summary>
/// Tails the newest gamelog of every logged-in character and raises parsed events.
///
/// Three things about EVE gamelogs drive this design:
///  * The game holds the file open, so we must share read AND write AND delete.
///  * A character gets a brand new file on every session change, so the watcher
///    has to keep re-electing the newest file per character rather than latching on.
///  * The client buffers, so a line lands 0.2-1s after the event. That is fine for
///    "my other account is being shot" and useless as a twitch reflex on the
///    window you are already looking at. Do not sell it as the latter.
/// </summary>
public sealed class GameLogWatcher : IDisposable
{
    // 20250803_120246_90000017.txt -> date, time, characterId.
    // Files with no character id are pre-login launcher sessions; they never
    // contain events and must be ignored or they pollute the character list.
    private static readonly Regex FileNameRe = new(
        @"^(?<date>\d{8})_(?<time>\d{6})_(?<charId>\d+)\.txt$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // Header carries the character name. Both client languages seen in the wild.
    private static readonly Regex ListenerRe = new(
        @"^\s*(?:Listener|Слушатель):\s*(?<name>.+?)\s*$",
        RegexOptions.Compiled);

    private sealed class Tail
    {
        public required string Path { get; init; }
        public required string CharacterId { get; init; }
        public string Character { get; set; } = "";

        /// <summary>When the game opened this file, from its name. UTC, because EVE names files in EVE time.</summary>
        public DateTime Stamp { get; set; }
        public long Offset { get; set; }
        public StringBuilder Pending { get; } = new();

        /// <summary>
        /// Stateful on purpose. A read that ends halfway through a two-byte
        /// character - every Cyrillic letter is one - keeps the first byte until
        /// the second arrives, rather than turning both halves into U+FFFD and
        /// losing the pilot's name, or the word "jammed", from that line.
        /// </summary>
        public Decoder Decoder { get; } = Encoding.UTF8.GetDecoder();
    }

    private readonly string _directory;
    private readonly TimeSpan _pollInterval;
    private readonly ConcurrentDictionary<string, Tail> _tails = new();   // charId -> tail
    private CancellationTokenSource _cts = new();
    private Task? _loop;

    /// <summary>Raised on the polling thread for every parsed event.</summary>
    public event Action<LogEvent>? Event;

    /// <summary>Raised when a character's log is picked up for the first time.</summary>
    public event Action<string>? CharacterSeen;

    public GameLogWatcher(string? directory = null, TimeSpan? pollInterval = null)
    {
        _directory    = directory ?? DefaultDirectory();
        _pollInterval = pollInterval ?? TimeSpan.FromMilliseconds(250);
    }

    /// <summary>
    /// Resolves the gamelog folder. Uses the shell's Documents path rather than
    /// building %USERPROFILE%\Documents by hand, because Documents is very often
    /// redirected into OneDrive - and then the hand-built path simply does not exist.
    /// </summary>
    public static string DefaultDirectory() => LogFolders.Resolve(null).Gamelogs;

    public void Start()
    {
        if (_loop is not null) return;
        _loop = Task.Run(() => LoopAsync(_cts.Token));
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        var lastScan = DateTime.MinValue;

        while (!ct.IsCancellationRequested)
        {
            if (Idle)
            {
                lastScan = DateTime.MinValue;
                try { await Task.Delay(IdleWake, ct); }
                catch (OperationCanceledException caught) { Diagnostics.ExceptionWatch.Caught(caught); return; }
                continue;
            }

            try
            {
                // Re-elect newest file per character every couple of seconds. A plain
                // FileSystemWatcher is not enough here: OneDrive-backed folders drop
                // notifications, and a session change silently orphans the old file.
                if (DateTime.UtcNow - lastScan > TimeSpan.FromSeconds(2))
                {
                    Rescan();
                    lastScan = DateTime.UtcNow;
                }

                foreach (var tail in _tails.Values)
                    PumpTail(tail);
            }
            catch (Exception caught)
            {
                Diagnostics.ExceptionWatch.Caught(caught);
                // A transient IO error must never kill the watcher; the next tick retries.
            }

            try { await Task.Delay(_pollInterval, ct); }
            catch (OperationCanceledException caught) { Diagnostics.ExceptionWatch.Caught(caught); return; }
        }
    }

    private void Rescan()
    {
        if (!System.IO.Directory.Exists(_directory)) return;

        var newest = new Dictionary<string, (string Path, DateTime Stamp)>();

        // Only today's and yesterday's files can be live, and the name starts
        // with the date - EVE time, which is UTC - so the file system is asked
        // for just those. Listing a 17 000-file archive every two seconds was a
        // steady tax on exactly the machines this tool has to be gentle with.
        // Both days in one walk of the folder - see LogFiles.
        foreach (var path in LogFiles.StartingWith(_directory, LogFiles.LiveDays().Select(d => d + "_").ToArray()))
        {
            var m = FileNameRe.Match(Path.GetFileName(path));
            if (!m.Success) continue;

            if (!DateTime.TryParseExact(
                    m.Groups["date"].Value + m.Groups["time"].Value,
                    "yyyyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var stamp))
                continue;

            var id = m.Groups["charId"].Value;
            if (!newest.TryGetValue(id, out var cur) || stamp > cur.Stamp)
                newest[id] = (path, stamp);
        }

        foreach (var (id, info) in newest)
        {
            if (_tails.TryGetValue(id, out var existing) && existing.Path == info.Path)
            {
                // Met before the game had written its header: the file went by
                // the id in its name, and every event in it was for a pilot no
                // preview is called. Asked again until the name is there.
                if (existing.Character == id && ReadListener(info.Path) is { } named)
                {
                    existing.Character = named;
                    Diagnostics.DevLog.Note("log", $"gamelog {id} is {named}: its header came after the file");
                    CharacterSeen?.Invoke(named);
                }
                continue;
            }

            var tail = new Tail { Path = info.Path, CharacterId = id, Stamp = info.Stamp };
            tail.Character = ReadListener(info.Path) ?? id;

            // Start at the end: we alert on what happens from now on, never replay
            // a fight that finished an hour ago.
            try { tail.Offset = new FileInfo(info.Path).Length; }
            catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); tail.Offset = 0; }

            _tails[id] = tail;
            Diagnostics.DevLog.Note("log", $"gamelog for {tail.Character} ({id}): {Path.GetFileName(info.Path)}, from byte {tail.Offset}" +
                                           (existing is null ? "" : $" (was {Path.GetFileName(existing.Path)})"));
            CharacterSeen?.Invoke(tail.Character);
        }
    }

    /// <summary>
    /// When this pilot's newest log was opened, or null when they have none in
    /// the two days the scan covers.
    ///
    /// Exists so the window can answer a question the tool could not answer
    /// before: a client is running, a pilot is in it, and nothing at all is
    /// arriving. Silence from a pilot reads exactly like peace and quiet, and
    /// the usual cause is that the logging checkboxes in the client are off -
    /// at which point the game writes nothing and every alert this tool has is
    /// switched off with them, without a word.
    /// </summary>
    public DateTime? OpenedFor(string character)
    {
        if (character.Length == 0) return null;

        DateTime? newest = null;
        foreach (var tail in _tails.Values)
        {
            if (!tail.Character.Equals(character, StringComparison.OrdinalIgnoreCase)) continue;
            if (newest is null || tail.Stamp > newest) newest = tail.Stamp;
        }

        return newest;
    }

    /// <summary>
    /// How far back <see cref="Rescan"/> looks. A client that has been logged in
    /// for longer than this has a log older than the scan, and the tool must not
    /// mistake "older than I can see" for "never written".
    /// </summary>
    public static readonly TimeSpan ScanWindow = TimeSpan.FromDays(2);

    private static string? ReadListener(string path)
    {
        try
        {
            using var fs = OpenShared(path);
            using var sr = new StreamReader(fs, new UTF8Encoding(false));

            for (int i = 0; i < 12; i++)
            {
                var line = sr.ReadLine();
                if (line is null) break;
                var m = ListenerRe.Match(line);
                if (m.Success) return m.Groups["name"].Value;
            }
        }
        catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); /* header unreadable - fall back to the character id */ }
        return null;
    }

    /// <summary>
    /// The game keeps the handle open for writing, and rotates files out from under
    /// us. Without Delete in the share mask, a session change throws instead of
    /// simply ending the tail.
    /// </summary>
    private static FileStream OpenShared(string path) =>
        new(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete, 8192, FileOptions.SequentialScan);

    private void PumpTail(Tail tail)
    {
        long length;
        try { length = new FileInfo(tail.Path).Length; }
        catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); return; }

        if (length < tail.Offset)
        {
            // Truncated or replaced underneath us. Skip to the end rather than
            // read from the top: whatever is in there now already happened, and
            // replaying it would fire alerts for a fight that is over.
            tail.Offset = length;
            tail.Pending.Clear();
            tail.Decoder.Reset();
        }
        if (length == tail.Offset) return;

        byte[] buffer;
        int read;

        try
        {
            using var fs = OpenShared(tail.Path);
            fs.Seek(tail.Offset, SeekOrigin.Begin);

            var toRead = (int)Math.Min(length - tail.Offset, 1 << 20);
            buffer = new byte[toRead];
            read = fs.Read(buffer, 0, toRead);
        }
        catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); return; }

        if (read <= 0) return;
        tail.Offset += read;

        // Gamelogs are UTF-8 without BOM. Decode the chunk, then split lines; a
        // partial trailing line - and a partial trailing character - is carried
        // over to the next tick.
        var chars = new char[tail.Decoder.GetCharCount(buffer, 0, read)];
        var decoded = tail.Decoder.GetChars(buffer, 0, read, chars, 0);
        tail.Pending.Append(chars, 0, decoded);
        var blob = tail.Pending.ToString();

        var lastBreak = blob.LastIndexOf('\n');
        if (lastBreak < 0) return;

        var complete = blob[..lastBreak];
        tail.Pending.Clear();
        tail.Pending.Append(blob[(lastBreak + 1)..]);

        foreach (var line in complete.Split('\n'))
        {
            var trimmed = line.TrimEnd('\r');
            if (trimmed.Length == 0) continue;

            var ev = CombatParser.Parse(trimmed, tail.Character);
            if (ev is not null) Event?.Invoke(ev);
        }
    }

    /// <summary>True while the folder is being tailed.</summary>
    public bool IsRunning => _loop is not null;

    /// <summary>
    /// No client is running: nothing is written to the logs, so the folder is
    /// not listed and no file is read - the loop only wakes once a second to
    /// see whether it still has nothing to do. Listing the chat log folder
    /// (23 000 files on the owner's machine) every two seconds was most of
    /// what the program cost with EVE closed (28.11). Set back the moment a
    /// client appears, and the first pass after that lists at once.
    /// </summary>
    public bool Idle { get; set; }

    private static readonly TimeSpan IdleWake = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Stops tailing and forgets every file. Starting again later begins at the
    /// end of each file, as a first start does: whatever happened while the
    /// switch was off is over, and nobody wants it replayed.
    /// </summary>
    public void Stop()
    {
        if (_loop is null) return;

        _cts.Cancel();
        try { _loop.Wait(TimeSpan.FromSeconds(2)); } catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); }
        _cts.Dispose();

        _loop = null;
        _cts = new CancellationTokenSource();
        _tails.Clear();
    }

    public void Dispose() => Stop();
}
