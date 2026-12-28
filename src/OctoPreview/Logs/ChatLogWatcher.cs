using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using OctoPreview.Logs.Index;

namespace OctoPreview.Logs;

/// <summary>
/// Tails the newest Local chat log of every logged-in character and reports the
/// system it names, live.
///
/// This exists because the game log - the only thing <see cref="GameLogWatcher"/>
/// reads - never names the system a character reaches through a wormhole, and a
/// wormhole is how a J-space pilot spends the day. The Local channel, though,
/// writes "EVE System &gt; Channel changed to Local : S" on every system change,
/// wormholes and all, and it is the same line whether the client is English or
/// Russian once the channel id (always "local") rather than its localised name is
/// keyed off.
///
/// Chat logs are not game logs: UTF-16 LE, a U+FEFF in front of every line, and a
/// header that has to be read to find the listener and confirm the channel. The
/// header is read whole, once; after that only the bytes written since the last
/// look are read, up to the last complete line - a Local in a trade hub writes
/// thousands of lines an hour, and decoding the whole file every second was a
/// tax that grew with the evening. On first sight of a file it reports the last
/// banner straight away, so a client already sitting in a system shows it at once
/// instead of only after the next jump.
///
/// And it follows the channels the player chose for intel (see
/// Alerts/IntelWatch), on the same walk of the folder: every line somebody
/// writes there is handed on as it is written. What a file already held when
/// it was first seen is old news and is not handed on.
/// </summary>
public sealed class ChatLogWatcher : IDisposable
{
    // Local_20250803_120246_90000017.txt -> name, date, time, characterId.
    private static readonly Regex FileNameRe = new(
        @"^(?<name>.+)_(?<date>\d{8})_(?<time>\d{6})_(?<charId>\d+)\.txt$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // The Local channel's file is named for the channel, which is localised. The
    // channel id inside is not, and is checked on election; this only narrows the
    // files worth opening so the corp and alliance logs are not read every tick.
    private static readonly string[] LocalNames = { "Local", "Локальный" };

    private sealed class Tail
    {
        public required string Path { get; init; }
        public required string CharacterId { get; init; }
        public string Character { get; set; } = "";
        public DateTime Stamp { get; set; }

        /// <summary>The stamp of the last banner reported, so a re-read reports only what is new.</summary>
        public DateTime LastBanner { get; set; } = DateTime.MinValue;

        /// <summary>False until the header has been read and the channel confirmed as local.</summary>
        public bool Confirmed { get; set; }
        public bool NotLocal { get; set; }

        /// <summary>How far into the file the last complete line read reached, so only what is new is read.</summary>
        public long Length { get; set; } = -1;
    }

    /// <summary>One channel's log of one client, followed for what is said in it.</summary>
    private sealed class ChannelTail
    {
        public required string Path { get; init; }
        public required string Channel { get; init; }
        public required string CharacterId { get; init; }

        /// <summary>The file was there before it was watched: only what is written from now on counts.</summary>
        public required bool FromEnd { get; init; }

        public string Listener { get; set; } = "";

        /// <summary>How far the last look reached; -1 until the header has named the listener.</summary>
        public long Length { get; set; } = -1;
    }

    /// <summary>One line somebody wrote in a followed channel, as one listener's log has it.</summary>
    public readonly record struct ChannelSaid(string Channel, string Listener, DateTime When, string Sender, string Text);

    /// <summary>One character seen in a solar system, off the Local banner.</summary>
    public readonly record struct SystemSeen(string Character, string System, DateTime When);

    private readonly string _directory;
    private readonly TimeSpan _pollInterval;
    private readonly ConcurrentDictionary<string, Tail> _tails = new();   // charId -> tail
    private CancellationTokenSource _cts = new();
    private Task? _loop;

    private readonly ConcurrentDictionary<(string Channel, string CharacterId), ChannelTail> _channelTails = new();
    private volatile string[] _channels = Array.Empty<string>();
    private volatile bool _channelsChanged;

    /// <summary>Raised on the polling thread when a character's Local banner names a new system.</summary>
    public event Action<SystemSeen>? SystemChanged;

    /// <summary>Raised on the polling thread for every line written in a followed channel - once per client that has it open.</summary>
    public event Action<ChannelSaid>? Said;

    /// <summary>
    /// The channels to follow besides Local, by the name their log files
    /// carry. Set from any thread; the next pass picks it up.
    /// </summary>
    public IReadOnlyList<string> Channels
    {
        get => _channels;
        set
        {
            if (value.SequenceEqual(_channels, StringComparer.Ordinal)) return;
            _channels = value.ToArray();
            _channelsChanged = true;
        }
    }

    public ChatLogWatcher(string? directory = null, TimeSpan? pollInterval = null)
    {
        _directory    = directory ?? LogFolders.Resolve(null).Chatlogs;
        _pollInterval = pollInterval ?? TimeSpan.FromSeconds(1);
    }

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
    /// When the pilot's newest Local log was opened, UTC from its name, or null
    /// when there is none - for the log check, the same question
    /// <see cref="GameLogWatcher.OpenedFor"/> answers for the game log. A file is
    /// counted once its header has named the pilot and confirmed it is Local.
    /// </summary>
    public DateTime? OpenedFor(string character)
    {
        if (character.Length == 0) return null;

        DateTime? newest = null;
        foreach (var tail in _tails.Values)
        {
            if (tail.NotLocal || !tail.Confirmed) continue;
            if (!tail.Character.Equals(character, StringComparison.OrdinalIgnoreCase)) continue;
            if (newest is null || tail.Stamp > newest) newest = tail.Stamp;
        }

        return newest;
    }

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
                if (_channelsChanged || DateTime.UtcNow - lastScan > TimeSpan.FromSeconds(2))
                {
                    _channelsChanged = false;
                    Rescan();
                    lastScan = DateTime.UtcNow;
                }

                foreach (var tail in _tails.Values)
                    PumpTail(tail);
                foreach (var tail in _channelTails.Values)
                    PumpChannel(tail);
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
        if (!Directory.Exists(_directory)) return;

        var newest = new Dictionary<string, (string Path, DateTime Stamp)>();
        var channels = _channels;
        var said = new Dictionary<(string Channel, string CharacterId), (string Path, DateTime Stamp)>();

        // One walk of the folder for both days and every name of the channel:
        // the folder is the same 23 000 entries whatever is asked of it. The
        // intel channels ride the same walk.
        var prefixes = new List<string>();
        foreach (var day in LogFiles.LiveDays())
        {
            foreach (var name in LocalNames) prefixes.Add($"{name}_{day}_");
            foreach (var name in channels) prefixes.Add($"{name}_{day}_");
        }

        foreach (var path in SafeEnumerate(prefixes))
        {
            var m = FileNameRe.Match(Path.GetFileName(path));
            if (!m.Success) continue;

            if (!DateTime.TryParseExact(
                    m.Groups["date"].Value + m.Groups["time"].Value,
                    "yyyyMMddHHmmss", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var stamp))
                continue;

            var id = m.Groups["charId"].Value;
            var name = m.Groups["name"].Value;
            if (Array.IndexOf(channels, name) >= 0)
            {
                if (!said.TryGetValue((name, id), out var held) || stamp > held.Stamp)
                    said[(name, id)] = (path, stamp);
                continue;
            }

            if (!newest.TryGetValue(id, out var cur) || stamp > cur.Stamp)
                newest[id] = (path, stamp);
        }

        FollowChannels(channels, said);

        foreach (var (id, info) in newest)
        {
            if (_tails.TryGetValue(id, out var existing) && existing.Path == info.Path)
                continue;

            _tails[id] = new Tail { Path = info.Path, CharacterId = id, Stamp = info.Stamp };
            Diagnostics.DevLog.Note("log", $"Local for {id}: {Path.GetFileName(info.Path)}" +
                                           (existing is null ? "" : $" (was {Path.GetFileName(existing.Path)})"));
        }
    }

    /// <summary>
    /// Brings the followed channels' tails in line with what the folder holds:
    /// a channel no longer asked for is let go, and each client's newest file
    /// of a channel is followed.
    ///
    /// A file met for the first time is followed from its end - the tool was
    /// started with the game already running, or the channel was just picked,
    /// and what was said before that is not news. A file that takes over from
    /// an older one of the same client is new itself - the client was started
    /// again - and is read from its top.
    /// </summary>
    private void FollowChannels(string[] channels, Dictionary<(string Channel, string CharacterId), (string Path, DateTime Stamp)> said)
    {
        foreach (var key in _channelTails.Keys)
            if (Array.IndexOf(channels, key.Channel) < 0) _channelTails.TryRemove(key, out _);

        foreach (var (key, info) in said)
        {
            var known = _channelTails.TryGetValue(key, out var existing);
            if (known && existing!.Path == info.Path) continue;

            _channelTails[key] = new ChannelTail
            {
                Path = info.Path, Channel = key.Channel, CharacterId = key.CharacterId, FromEnd = !known,
            };
            Diagnostics.DevLog.Note("log", $"channel '{key.Channel}' for {key.CharacterId}: {Path.GetFileName(info.Path)}" +
                                           (known ? $" (was {Path.GetFileName(existing!.Path)}), from its top" : ", from its end"));
        }
    }

    /// <summary>What was written to a followed channel since the last look, each line handed on.</summary>
    private void PumpChannel(ChannelTail tail)
    {
        long length;
        try { length = new FileInfo(tail.Path).Length; }
        catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); return; }
        if (length == tail.Length) return;

        // Shorter than where the last look ended: not the file it was, and all of it is new.
        var from = tail.Length;
        if (from > length) from = 0;

        string[] lines;
        long consumed;
        try { (lines, consumed) = ReadNew(tail.Path, Math.Max(0, from)); }
        catch (IOException caught) { Diagnostics.ExceptionWatch.Caught(caught); return; }
        catch (UnauthorizedAccessException caught) { Diagnostics.ExceptionWatch.Caught(caught); return; }

        if (from < 0)
        {
            // The header first: it names the pilot whose client wrote the file.
            var listener = ListenerOf(lines);
            if (listener.Length == 0) return;                 // header not written yet
            tail.Listener = listener;

            if (tail.FromEnd)
            {
                tail.Length = consumed;
                return;
            }
        }

        tail.Length = consumed;
        foreach (var line in Spoken(lines, fromStart: from <= 0))
            Said?.Invoke(new ChannelSaid(tail.Channel, tail.Listener, line.When, line.Sender, line.Text));
    }

    /// <summary>The pilot a chat log belongs to, off its header; empty while the header is not there yet.</summary>
    internal static string ListenerOf(IEnumerable<string> lines)
    {
        var header = new ChatLogReader.Header();
        foreach (var raw in lines)
        {
            var line = ChatLogReader.Clean(raw);
            if (line.Length == 0 || line[0] == '-') continue;
            if (line[0] == '[') break;
            ChatLogReader.TryParseHeader(line, header);
        }
        return header.Listener;
    }

    /// <summary>
    /// The lines people wrote, in order. What the client itself says - the
    /// message of the day a channel opens with, "connection lost" - is not
    /// somebody's report and is left out. Static and pure, for a test.
    /// </summary>
    /// <param name="fromStart">The lines begin at the top of the file, where the first message is the client's own whoever it says sent it.</param>
    internal static IEnumerable<ChatLine> Spoken(IEnumerable<string> lines, bool fromStart)
    {
        var first = fromStart;
        foreach (var raw in lines)
        {
            var line = ChatLogReader.Clean(raw);
            if (line.Length == 0 || line[0] != '[') continue;

            var parsed = ChatLogReader.TryParseLine(line, first, out var chat);
            first = false;
            if (!parsed || chat.FromSystem || chat.Text.Length == 0) continue;

            yield return chat;
        }
    }

    /// <summary>
    /// The complete lines written from <paramref name="from"/> on, and where
    /// the last of them ends - the byte to read from next time. A line still
    /// being written is left for the next look. Shares write and delete: the
    /// game keeps the handle open and rotates the file on a session change,
    /// and a plain read would throw.
    /// </summary>
    internal static (string[] Lines, long Consumed) ReadNew(string path, long from)
    {
        byte[] bytes;
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                   FileShare.ReadWrite | FileShare.Delete, 8192, FileOptions.SequentialScan))
        {
            if (from > 0) stream.Seek(from, SeekOrigin.Begin);
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            bytes = memory.ToArray();
        }

        // UTF-16: two bytes a character, so a line's end in characters is its
        // end in bytes doubled. An odd tail is half a character on its way.
        var text = Encoding.Unicode.GetString(bytes, 0, bytes.Length & ~1);
        var lastBreak = text.LastIndexOf('\n');
        if (lastBreak < 0) return (Array.Empty<string>(), from);

        var whole = text[..lastBreak];
        return (whole.Split('\n'), from + (lastBreak + 1) * 2L);
    }

    private List<string> SafeEnumerate(IReadOnlyList<string> prefixes)
    {
        try { return new List<string>(LogFiles.StartingWith(_directory, prefixes)); }
        catch (IOException caught) { Diagnostics.ExceptionWatch.Caught(caught); return new List<string>(); }
        catch (UnauthorizedAccessException caught) { Diagnostics.ExceptionWatch.Caught(caught); return new List<string>(); }
    }

    private void PumpTail(Tail tail)
    {
        if (tail.NotLocal) return;

        // Only when the file has grown. An idle Local - which in a wormhole is
        // every Local - would otherwise be looked at every single tick.
        long length;
        try { length = new FileInfo(tail.Path).Length; }
        catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); return; }
        if (length == tail.Length) return;

        // Shorter than where the last look ended: not the file it was. Start over.
        if (length < tail.Length) tail.Length = -1;

        // The header comes first and is read whole; until it has confirmed the
        // channel nothing is consumed, so a file caught before its header is
        // finished is read again from the start next tick.
        var from = tail.Confirmed && tail.Length > 0 ? tail.Length : 0;

        string[] lines;
        long consumed;
        try { (lines, consumed) = ReadNew(tail.Path, from); }
        catch (IOException caught) { Diagnostics.ExceptionWatch.Caught(caught); return; }
        catch (UnauthorizedAccessException caught) { Diagnostics.ExceptionWatch.Caught(caught); return; }

        if (!tail.Confirmed && !Confirm(tail, lines)) return;
        tail.Length = consumed;

        // The first message of a file is its banner whatever the sender says,
        // but only the first of the FILE: a look that starts part way down
        // starts on somebody's chat line, and in a trade hub's Local that line
        // was taken for a banner - "WTS: Avalanche" became the system.
        var latest = LatestBanner(lines, tail.LastBanner, fromStart: from == 0);
        if (latest is null) return;

        tail.LastBanner = latest.Value.When;
        Diagnostics.DevLog.Note("log", $"Local banner for {tail.Character}: {latest.Value.System} at {latest.Value.When:HH:mm:ss}");
        SystemChanged?.Invoke(new SystemSeen(tail.Character, latest.Value.System, latest.Value.When));
    }

    /// <summary>
    /// The most recent "Channel changed to Local : S" banner later than
    /// <paramref name="after"/>, or null when the file carries none newer. Static
    /// and pure so it can be tested without a watcher or a disk.
    /// </summary>
    /// <param name="fromStart">
    /// The lines begin at the top of the file, so the first message is the file's
    /// own banner and counts whoever the client says sent it.
    /// </param>
    public static (string System, DateTime When)? LatestBanner(IEnumerable<string> lines, DateTime after, bool fromStart = true)
    {
        (string System, DateTime When)? latest = null;

        var first = fromStart;
        foreach (var raw in lines)
        {
            var line = ChatLogReader.Clean(raw);
            if (line.Length == 0 || line[0] != '[') continue;
            if (!ChatLogReader.TryParseLine(line, first, out var parsed)) { first = false; continue; }
            first = false;

            if (!parsed.FromSystem || !parsed.Text.Contains(':')) continue;

            var system = ChatLogReader.SystemFromBanner(parsed.Text);
            if (system is null) continue;

            if (parsed.When <= after) continue;
            if (latest is null || parsed.When >= latest.Value.When)
                latest = (system, parsed.When);
        }

        return latest;
    }

    /// <summary>
    /// Reads the header once: the listener, and that the channel really is Local.
    /// A corp or alliance file that shares the "Local" prefix in some language is
    /// dropped here rather than mistaken for a system change.
    /// </summary>
    private static bool Confirm(Tail tail, string[] lines)
    {
        var header = new ChatLogReader.Header();
        foreach (var raw in lines)
        {
            var line = ChatLogReader.Clean(raw);
            if (line.Length == 0 || line[0] == '-') continue;
            if (line[0] == '[') break;
            ChatLogReader.TryParseHeader(line, header);
        }

        if (header.Listener.Length == 0) return false;         // header not written yet
        if (header.ChannelKey != "local")
        {
            Diagnostics.DevLog.Note("log", $"{Path.GetFileName(tail.Path)} is channel '{header.ChannelKey}', not Local - left alone");
            tail.NotLocal = true;
            return false;
        }

        tail.Character = header.Listener;
        tail.Confirmed = true;
        return true;
    }

    /// <summary>
    /// Stops and forgets every file, the followed channels too. Starting again
    /// takes each from its end, as a first start does: a channel remembered
    /// across the pause was read on from where it stood, and an hour of old
    /// intel rang as if it had just been written.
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
        _channelTails.Clear();
    }

    public void Dispose() => Stop();
}
