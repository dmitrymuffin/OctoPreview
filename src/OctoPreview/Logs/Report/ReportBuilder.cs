using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using OctoPreview.Logs.Index;

namespace OctoPreview.Logs.Report;

/// <summary>
/// Reads the log folder once, for one request, and hands back a report.
///
/// This replaced an index that lived for the life of the process and grew in
/// place, with a cache on disk to make the next start fast. That design was
/// measured on a tester's machine with two and a half years of logs: 5.2
/// million records, 840 MB of heap after the build, 1.7 GB at the moment a
/// rebuild held two copies, and all of it resident for as long as the tool
/// ran, whether or not anybody looked at the Log tool that day.
///
/// A report is the other way round. Nothing is read until the player asks;
/// only the files whose names fall in the period are opened; only the lines
/// that pass the pilot and kind filters are kept; the whole thing is one pass,
/// one sort, one hand-over; and when the next report is built this one is
/// dropped. The price is that a report is re-read rather than remembered -
/// on the owner's disk a day is a third of a second, a month six seconds, a
/// quarter eleven, most of it waiting on the disk - and that is a price paid
/// once per press, by somebody who pressed.
/// </summary>
public sealed class ReportBuilder
{
    /// <summary>
    /// The date in a log file's name. Gamelogs start with it; chatlogs put the
    /// channel first and the same stamp after an underscore. Both the client
    /// languages name files this way, which is what makes this cheaper than
    /// opening the file to ask.
    /// </summary>
    private static readonly Regex FileDateRe = new(
        @"(?:^|_)(?<date>\d{8})_\d{6}", RegexOptions.Compiled);

    // [ 2026.08.30 15:35:24 ] (combat) body
    private static readonly Regex GameLineRe = new(
        @"^\[\s*(?<ts>\d{4}\.\d{2}\.\d{2}\s+\d{2}:\d{2}:\d{2})\s*\]\s*\((?<ch>[^)]*)\)\s*(?<body>.*)$",
        RegexOptions.Compiled);

    private static readonly Regex ListenerRe = new(
        @"^\s*(?:Listener|Слушатель):\s*(?<name>.+?)\s*$", RegexOptions.Compiled);

    private static readonly Regex MinedRe = new(
        @"^(?:Critical mining success! )?You mined (?:an additional )?(?<n>[\d,\. \u00A0\u202F]+)\s*units? of (?<ore>.+)$",
        RegexOptions.Compiled);

    private static readonly Regex ResidueRe = new(
        @"^Additional (?<n>[\d,\. \u00A0\u202F]+)\s*units? depleted from (?<src>.+?) as residue",
        RegexOptions.Compiled);

    private static readonly Regex BountyRe = new(
        @"^(?<n>[\d,\. \u00A0\u202F]+)\s*ISK added", RegexOptions.Compiled);

    private static readonly Regex SalvageRe = new(
        @"^You successfully salvage from (?<src>.+?)\.?$", RegexOptions.Compiled);

    // The notify channel carries a dozen things worth naming, buried in a great
    // deal that is not. These are the ones a player would ever filter for.
    private static readonly Regex FollowRe = new(
        @"^Following (?<who>.+) in warp$", RegexOptions.Compiled);

    private static readonly Regex BurstRe = new(
        @"^Your (?<mod>.+?) has applied bonuses to (?<n>\d+) fleet members?\.?$", RegexOptions.Compiled);

    private static readonly Regex CompressRe = new(
        @"^Successfully compressed (?<ore>.+?) into (?<n>[\d,\. ]+)", RegexOptions.Compiled);

    private static readonly Regex CompressForRe = new(
        @"^(?<who>.+?) compressed (?<n>[\d,\. ]+) (?<ore>.+?) using your compression services",
        RegexOptions.Compiled);

    private static readonly Regex TradeRe = new(
        @"^Trade with (?<who>.+?) completed\.?$", RegexOptions.Compiled);

    private static readonly Regex TargetLostRe = new(
        @"^(?<mod>.+?) deactivates as the item it was targeted at is no longer present\.?$",
        RegexOptions.Compiled);

    private static readonly Regex LoadingRe = new(
        @"^Loading the (?<charge>.+?) into the (?<mod>.+?); this will take", RegexOptions.Compiled);

    private static readonly Regex OutOfChargesRe = new(
        @"^(?<mod>.+?) has run out of charges$", RegexOptions.Compiled);

    private readonly string _gamelogs;
    private readonly string _chatlogs;

    // ---- one report's buffers, fresh per build ---------------------------------

    private LogRecord[] _records = Array.Empty<LogRecord>();
    private int _count;

    private byte[] _text = Array.Empty<byte>();
    private int _textLength;

    private NameTable _names = new();

    /// <summary>Where each character was last seen, so a fight can be stamped with its system.</summary>
    private readonly Dictionary<int, int> _system = new();

    private readonly HashSet<int> _characters = new();
    private readonly HashSet<int> _channels = new();
    private readonly HashSet<int> _systems = new();

    private long _first = long.MaxValue;
    private long _last = long.MinValue;

    private ReportRequest _request = null!;
    private bool _truncated;

    /// <summary>One read buffer for every file, so a pass over thousands allocates none.</summary>
    private byte[] _chunk = new byte[64 * 1024];

    /// <summary>The days already read, on disk; null and every file is opened.</summary>
    private readonly LogCache? _cache;

    /// <summary>
    /// While a file is read for the cache: its lines, all of them, whatever the
    /// period - the cache keeps a file whole, and the period is applied after.
    /// </summary>
    private List<LogRecord>? _capture;

    /// <summary>The last file would not open. Its nothing is not what it holds, and is not kept.</summary>
    private bool _unread;

    /// <param name="cache">Serves the requests it can (<see cref="LogCache.Serves"/>) and is filled by them.</param>
    public ReportBuilder(LogFolders folders, LogCache? cache = null)
    {
        _gamelogs = folders.Gamelogs;
        _chatlogs = folders.Chatlogs;
        _cache = cache;
    }

    /// <summary>
    /// Reads what the request asks for and returns it. Runs on the caller's
    /// thread. Stops at a file boundary when the token says so and returns what
    /// it has, marked as cut short.
    /// </summary>
    public Report Build(ReportRequest request, Action<int, int>? progress = null, CancellationToken ct = default)
    {
        var clock = Stopwatch.StartNew();
        _request = request;

        var files = Select(request);
        Reset(files.Where(f => !f.Chat || request.IncludeChat).Sum(f => f.Info.Length));

        var read = 0;
        var cached = 0;

        if (_cache is not null && LogCache.Serves(request))
        {
            lock (_cache.Gate) ReadThroughCache(_cache, files, progress, ct, ref read, ref cached);
        }
        else
        {
            foreach (var (info, chat) in files)
            {
                if (ct.IsCancellationRequested || _truncated) break;

                if (chat) ReadChatFile(info.FullName, info.Length);
                else      ReadGameFile(info.FullName, info.Length);

                read++;
                progress?.Invoke(read, files.Count);
            }
        }

        SortAll();
        StampSystems();

        var index = Publish();
        var report = new Report
        {
            Request = request,
            Index = index,
            FilesRead = read,
            FilesFromCache = cached,
            Elapsed = clock.Elapsed,
            BuiltAt = DateTime.Now,
            Truncated = _truncated,
            Cancelled = ct.IsCancellationRequested,
        };

        // The buffers now belong to the report. Forgetting them here is what
        // lets the next build start from nothing and the old report go when
        // its reader lets go of it.
        Forget();
        return report;
    }

    // ---- which files ---------------------------------------------------------

    /// <summary>
    /// The files whose names put them in the period, oldest first, gamelogs
    /// then chatlogs. Nothing else is opened - on a folder of years this is
    /// the difference between a report and a rebuild.
    /// </summary>
    private List<(FileInfo Info, bool Chat)> Select(ReportRequest request)
    {
        var picked = new List<(FileInfo, bool)>();

        Collect(_gamelogs, chat: false);
        if (request.IncludeChat || request.Places) Collect(_chatlogs, chat: true);

        // Newest day first, when asked: the cap then cuts the far end of the period.
        if (request.NewestFirst)
            picked = picked.OrderByDescending(f => FileDay(f.Item1.Name) ?? DateTime.MinValue).ToList();

        return picked;

        void Collect(string folder, bool chat)
        {
            if (!Directory.Exists(folder)) return;

            FileInfo[] files;
            try { files = new DirectoryInfo(folder).EnumerateFiles("*.txt").ToArray(); }
            catch (IOException caught) { Diagnostics.ExceptionWatch.Caught(caught); return; }
            catch (UnauthorizedAccessException caught) { Diagnostics.ExceptionWatch.Caught(caught); return; }

            Array.Sort(files, (a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));

            foreach (var file in files)
                if (FileDay(file.Name) is { } day && request.CoversDay(day))
                    picked.Add((file, chat));
        }
    }

    internal static DateTime? FileDay(string fileName)
    {
        var m = FileDateRe.Match(fileName);
        if (!m.Success) return null;

        return DateTime.TryParseExact(m.Groups["date"].Value, "yyyyMMdd",
                   CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? day
            : null;
    }

    // ---- through the cache ---------------------------------------------------

    /// <summary>
    /// Day by day: what the cache holds of a day's files is poured in, and only
    /// a file it has not seen, or one that has grown, is opened - and then kept.
    /// The folder's own listing decides what there is, so nothing is skipped
    /// because the cache did not know of it.
    /// </summary>
    private void ReadThroughCache(LogCache cache, List<(FileInfo Info, bool Chat)> files,
                                  Action<int, int>? progress, CancellationToken ct, ref int read, ref int cached)
    {
        // The files are already in the order of the request; the days keep it.
        var days = new List<DateTime>();
        var byDay = new Dictionary<DateTime, List<(FileInfo Info, bool Chat)>>();
        foreach (var file in files)
        {
            var day = FileDay(file.Info.Name) ?? DateTime.MinValue;
            if (!byDay.TryGetValue(day, out var list))
            {
                byDay[day] = list = new();
                days.Add(day);
            }
            list.Add(file);
        }
        if (_request.NewestFirst) days.Sort((a, b) => b.CompareTo(a));
        else days.Sort();

        var capture = new List<LogRecord>();
        var local = new Dictionary<int, int>();

        foreach (var date in days)
        {
            if (ct.IsCancellationRequested || _truncated) break;

            var list = byDay[date];
            var day = cache.Open(date);
            day.KeepOnly(new HashSet<string>(list.Select(f => f.Info.Name), StringComparer.OrdinalIgnoreCase));
            int[]? mine = null;      // the day's name ids as this report's, filled as they come
            local.Clear();           // and this report's as the day's

            foreach (var (info, chat) in list)
            {
                if (ct.IsCancellationRequested || _truncated) break;

                if (day.TryGet(info.Name, info.Length, out var entry))
                {
                    mine ??= new int[day.Names.Count];
                    Pour(day, entry, mine);
                    cached++;
                }
                else
                {
                    capture.Clear();
                    _capture = capture;
                    _unread = false;
                    try
                    {
                        if (chat) ReadChatFile(info.FullName, info.Length);
                        else      ReadGameFile(info.FullName, info.Length);
                    }
                    finally { _capture = null; }

                    if (!_unread)
                    {
                        day.Put(info.Name, info.Length, capture, _names, local);
                        mine = null;         // the day has new names: the map is made again
                    }
                    foreach (var rec in capture)
                        if (_request.Covers(rec.Ticks) && !Add(rec, "")) break;
                }

                read++;
                progress?.Invoke(read, files.Count);
            }

            if (day.Dirty) cache.Save(day);
        }

        // The days the period covers by its files' names, as CoversDay counts them.
        if (!ct.IsCancellationRequested && !_truncated && _request.From > DateTime.MinValue.AddDays(2))
            cache.DropDaysWithoutLogs(_request.From.Date.AddDays(-1), _request.To, new HashSet<DateTime>(days));
    }

    /// <summary>A cached file's lines into the report, under the report's own name ids.</summary>
    private void Pour(LogCache.Day day, LogCache.Entry entry, int[] mine)
    {
        var lines = day.Records.AsSpan(entry.Start, entry.Count);
        foreach (ref readonly var kept in lines)
        {
            if (!_request.Covers(kept.Ticks)) continue;
            var rec = kept;
            rec.CharacterId = Mine(rec.CharacterId);
            rec.ActorId = Mine(rec.ActorId);
            rec.SubjectId = Mine(rec.SubjectId);
            rec.ChannelId = Mine(rec.ChannelId);
            rec.QualityId = Mine(rec.QualityId);
            if (!Add(rec, "")) return;
        }

        int Mine(int id)
        {
            if (id == 0) return 0;
            var known = mine[id];
            if (known != 0) return known;
            return mine[id] = _names.Intern(day.Names[id]);
        }
    }

    // ---- buffers -------------------------------------------------------------

    /// <summary>
    /// Fresh buffers, sized from the bytes about to be read so they are not
    /// grown by halves on the way. A record is about a hundred bytes of log,
    /// and the kept text runs a little shorter than the line it came from,
    /// because the markup is stripped. Both are bounded by the cap.
    /// </summary>
    private void Reset(long bytesAhead)
    {
        var records = (int)Math.Max(1024, Math.Min(bytesAhead / 100, _request.MaxRecords + 1L));
        var text = _request.KeepText ? (int)Math.Max(256 * 1024, Math.Min(bytesAhead * 3 / 4, 512L * 1024 * 1024)) : 0;

        _records = new LogRecord[records];
        _count = 0;
        _text = new byte[text];
        _textLength = 0;
        _names = new NameTable();
        _system.Clear();
        _characters.Clear();
        _channels.Clear();
        _systems.Clear();
        _first = long.MaxValue;
        _last = long.MinValue;
        _truncated = false;
    }

    private void Forget()
    {
        _records = Array.Empty<LogRecord>();
        _text = Array.Empty<byte>();
        _names = new NameTable();
        _count = 0;
        _textLength = 0;
        _system.Clear();
        _characters.Clear();
        _channels.Clear();
        _systems.Clear();
    }

    /// <summary>The whole file, in <see cref="_chunk"/>. Zero when it will not open.</summary>
    private int ReadWhole(string path, long length)
    {
        var want = (int)Math.Min(length, int.MaxValue / 2);
        if (want <= 0) return 0;

        if (_chunk.Length < want) _chunk = new byte[Math.Max(want, _chunk.Length * 2)];

        try
        {
            // The game keeps the handle open for writing and rotates files out from
            // under us. Without Delete in the share mask a session change throws.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);

            return stream.ReadAtLeast(_chunk.AsSpan(0, want), want, throwOnEndOfStream: false);
        }
        catch (IOException caught) { Diagnostics.ExceptionWatch.Caught(caught); _unread = true; return 0; }
        catch (UnauthorizedAccessException caught) { Diagnostics.ExceptionWatch.Caught(caught); _unread = true; return 0; }
    }

    // ---- gamelogs ----------------------------------------------------------

    private void ReadGameFile(string path, long length)
    {
        var read = ReadWhole(path, length);
        if (read == 0) return;

        // Only whole lines. A line the client is halfway through writing is not
        // a line yet, and the next report will see it finished.
        var end = Array.LastIndexOf(_chunk, (byte)'\n', read - 1);
        if (end < 0) return;

        var start = 0;
        if (read >= 3 && _chunk[0] == 0xEF && _chunk[1] == 0xBB && _chunk[2] == 0xBF)
            start = 3;

        var text = Encoding.UTF8.GetString(_chunk, start, end + 1 - start);
        var character = "";
        var wanted = _request.Pilots is null;

        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0) continue;

            if (line[0] != '[')
            {
                var lm = ListenerRe.Match(line);
                if (lm.Success)
                {
                    character = lm.Groups["name"].Value;
                    wanted = _request.Wants(character);

                    // Not this pilot's report: the rest of the file is theirs.
                    if (!wanted) return;
                }
                continue;
            }

            if (!wanted) continue;

            var m = GameLineRe.Match(line);
            if (!m.Success) continue;
            if (!DateTime.TryParseExact(m.Groups["ts"].Value, "yyyy.MM.dd HH:mm:ss",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var when))
                continue;
            if (_capture is null && !_request.Covers(when.Ticks)) continue;

            var channel = m.Groups["ch"].Value;
            var body = CombatParser.StripMarkup(m.Groups["body"].Value);

            var rec = new LogRecord
            {
                Ticks = when.Ticks,
                Source = LogSource.Gamelog,
                CharacterId = _names.Intern(character),
                ChannelId = _names.Intern(channel.Length == 0 ? "none" : channel),
                Kind = RecordKind.Other,
            };

            var ev = CombatParser.Parse(line, character);
            if (ev is not null)
            {
                rec.Kind = Map(ev.Kind);
                rec.Amount = ev.Amount;
                rec.ActorId = _names.Intern(ev.Actor);
                rec.SubjectId = _names.Intern(ev.Module);
                rec.QualityId = _names.Intern(NormaliseQuality(ev.Quality));
            }
            else
            {
                Classify(channel, body, ref rec);
            }

            if (!_request.Wants(rec.Kind)) continue;
            if (!Take(rec, body)) return;
        }
    }

    /// <summary>
    /// Drops the "(1003 deflected)" tail so quality stays a six-word vocabulary and
    /// fits the one byte the record gives it.
    /// </summary>
    private static string? NormaliseQuality(string? quality)
    {
        if (string.IsNullOrEmpty(quality)) return null;
        var paren = quality.IndexOf(" (", StringComparison.Ordinal);
        return paren < 0 ? quality : quality[..paren];
    }

    private void Classify(string channel, string text, ref LogRecord rec)
    {
        switch (channel)
        {
            case "mining":
            {
                rec.Kind = RecordKind.Mining;
                var mm = MinedRe.Match(text);
                if (mm.Success)
                {
                    rec.Amount = ParseCount(mm.Groups["n"].Value);
                    rec.SubjectId = _names.Intern(mm.Groups["ore"].Value.Trim());
                    return;
                }
                // Residue is ore lost, not ore mined: a mining line to find, with
                // no amount. Counted, it went into the session's units and stood
                // in the table as an ore called "Harvestable Cloud".
                var rm = ResidueRe.Match(text);
                if (rm.Success) rec.SubjectId = _names.Intern(rm.Groups["src"].Value.Trim());
                return;
            }

            case "bounty":
            {
                rec.Kind = RecordKind.Bounty;
                var bm = BountyRe.Match(text);
                if (bm.Success) rec.Amount = ParseCount(bm.Groups["n"].Value);
                return;
            }

            case "notify":
                ClassifyNotify(text, ref rec);
                return;
        }
    }

    private void ClassifyNotify(string text, ref LogRecord rec)
    {
        var salvage = SalvageRe.Match(text);
        if (salvage.Success)
        {
            rec.Kind = RecordKind.Salvage;
            rec.ActorId = _names.Intern(salvage.Groups["src"].Value.Trim());
            return;
        }

        var follow = FollowRe.Match(text);
        if (follow.Success)
        {
            rec.Kind = RecordKind.FleetWarp;
            rec.ActorId = _names.Intern(follow.Groups["who"].Value.Trim());
            return;
        }

        var burst = BurstRe.Match(text);
        if (burst.Success)
        {
            rec.Kind = RecordKind.CommandBurst;
            rec.SubjectId = _names.Intern(burst.Groups["mod"].Value.Trim());
            rec.Amount = ParseCount(burst.Groups["n"].Value);
            return;
        }

        var compressed = CompressRe.Match(text);
        if (compressed.Success)
        {
            rec.Kind = RecordKind.Compression;
            rec.SubjectId = _names.Intern(compressed.Groups["ore"].Value.Trim());
            rec.Amount = ParseCount(compressed.Groups["n"].Value);
            return;
        }

        var compressedFor = CompressForRe.Match(text);
        if (compressedFor.Success)
        {
            rec.Kind = RecordKind.Compression;
            rec.ActorId = _names.Intern(compressedFor.Groups["who"].Value.Trim());
            rec.SubjectId = _names.Intern(compressedFor.Groups["ore"].Value.Trim());
            rec.Amount = ParseCount(compressedFor.Groups["n"].Value);
            return;
        }

        var trade = TradeRe.Match(text);
        if (trade.Success)
        {
            rec.Kind = RecordKind.Trade;
            rec.ActorId = _names.Intern(trade.Groups["who"].Value.Trim());
            return;
        }

        var lost = TargetLostRe.Match(text);
        if (lost.Success)
        {
            rec.Kind = RecordKind.TargetLost;
            rec.SubjectId = _names.Intern(lost.Groups["mod"].Value.Trim());
            return;
        }

        var loading = LoadingRe.Match(text);
        if (loading.Success)
        {
            rec.Kind = RecordKind.Reload;
            rec.SubjectId = _names.Intern(loading.Groups["charge"].Value.Trim());
            return;
        }

        var empty = OutOfChargesRe.Match(text);
        if (empty.Success)
        {
            rec.Kind = RecordKind.Reload;
            rec.SubjectId = _names.Intern(empty.Groups["mod"].Value.Trim());
            return;
        }

        if (text.StartsWith("Starting clone jumping", StringComparison.Ordinal))
        {
            rec.Kind = RecordKind.CloneJump;
            return;
        }

        if (text.StartsWith("Autopilot ", StringComparison.Ordinal))
        {
            rec.Kind = RecordKind.Autopilot;
            return;
        }

        if (text.Contains("wormhole", StringComparison.OrdinalIgnoreCase)
            && text.Contains("collapses behind you", StringComparison.OrdinalIgnoreCase))
        {
            rec.Kind = RecordKind.WormholeCollapse;
        }
    }

    private static int ParseCount(string raw)
    {
        // The game groups digits with a no-break space ("1\u00A0234\u00A0567 ISK"),
        // a narrow one in some languages; with only the plain space known here,
        // every bounty of a thousand and more read as nothing.
        var cleaned = raw.Replace(",", "").Replace(".", "").Replace(" ", "").Replace("\u00A0", "").Replace("\u202F", "");
        return int.TryParse(cleaned, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;
    }

    private static RecordKind Map(EventKind kind) => kind switch
    {
        EventKind.TackleOnUs           => RecordKind.TackleOnUs,
        EventKind.TackleByUs           => RecordKind.TackleByUs,
        EventKind.TackleOther          => RecordKind.TackleOther,
        EventKind.DamageIn             => RecordKind.DamageIn,
        EventKind.DamageOut            => RecordKind.DamageOut,
        EventKind.MissIn               => RecordKind.MissIn,
        EventKind.MissOut              => RecordKind.MissOut,
        EventKind.CapDrainedFromUs     => RecordKind.CapDrainedFromUs,
        EventKind.CapDrainedByUs       => RecordKind.CapDrainedByUs,
        EventKind.RemoteRepairReceived => RecordKind.RemoteRepairReceived,
        EventKind.RemoteRepairGiven    => RecordKind.RemoteRepairGiven,
        EventKind.CapTransferReceived  => RecordKind.CapTransferReceived,
        EventKind.CapTransferGiven     => RecordKind.CapTransferGiven,
        EventKind.Jammed               => RecordKind.Jammed,
        EventKind.TargetLocksBroken    => RecordKind.TargetLocksBroken,
        EventKind.JamByUs              => RecordKind.JamByUs,
        EventKind.Decloak              => RecordKind.Decloak,
        EventKind.Undock               => RecordKind.Undock,
        EventKind.Jump                 => RecordKind.Jump,
        EventKind.Disconnect           => RecordKind.Disconnect,
        EventKind.WormholeCollapsed    => RecordKind.WormholeCollapse,
        EventKind.HoldFull             => RecordKind.HoldFull,
        EventKind.Depleted             => RecordKind.Depleted,
        _                              => RecordKind.Other,
    };

    // ---- chatlogs ----------------------------------------------------------

    private void ReadChatFile(string path, long length)
    {
        var read = ReadWhole(path, length);
        if (read < 2) return;

        // UTF-16 LE: a line break is 0A 00 on an even boundary. The file starts
        // with a two-byte BOM, so even offsets stay even.
        var end = -1;
        for (var i = (read & ~1) - 2; i >= 0; i -= 2)
        {
            if (_chunk[i] == 0x0A && _chunk[i + 1] == 0) { end = i + 2; break; }
        }
        if (end < 0) return;

        var lines = Encoding.Unicode.GetString(_chunk, 0, end).Split('\n');

        // The header sits above the first message. No listener means the file
        // is not a chatlog, or the client has not finished writing its top.
        var header = new ChatLogReader.Header();
        foreach (var raw in lines)
        {
            var line = ChatLogReader.Clean(raw);
            if (line.Length == 0 || line[0] == '-') continue;
            if (line[0] == '[') break;
            ChatLogReader.TryParseHeader(line, header);
        }

        if (header.Listener.Length == 0) return;
        if (!_request.Wants(header.Listener)) return;

        var characterId = _names.Intern(header.Listener);
        var channelId = _names.Intern(header.ChannelKey);
        var isLocal = header.ChannelKey == "local";
        var placesOnly = !_request.IncludeChat;
        if (placesOnly && !isLocal) return;
        var first = true;

        foreach (var raw in lines)
        {
            var line = ChatLogReader.Clean(raw);
            if (line.Length == 0 || line[0] != '[') continue;
            if (!ChatLogReader.TryParseLine(line, first, out var parsed)) continue;
            first = false;

            if (_capture is null && !_request.Covers(parsed.When.Ticks)) continue;

            var rec = new LogRecord
            {
                Ticks = parsed.When.Ticks,
                Source = LogSource.Chat,
                CharacterId = characterId,
                ChannelId = channelId,
                ActorId = _names.Intern(parsed.Sender),
                Kind = parsed.FromSystem ? RecordKind.ChatSystem : RecordKind.Chat,
            };

            if (isLocal && parsed.FromSystem && parsed.Text.Contains(':'))
            {
                var system = ChatLogReader.SystemFromBanner(parsed.Text);
                if (system is not null)
                {
                    rec.Kind = RecordKind.SystemChange;
                    rec.SubjectId = _names.Intern(system);
                }
            }

            if (placesOnly && rec.Kind != RecordKind.SystemChange) continue;
            if (!Take(rec, parsed.Text)) return;
        }
    }

    // ---- assembly ----------------------------------------------------------

    /// <summary>A parsed line: into the report, or - while a file is read for the cache - aside, whole file first.</summary>
    private bool Take(LogRecord rec, string text)
    {
        if (_capture is null) return Add(rec, text);
        _capture.Add(rec);
        return true;
    }

    /// <summary>Keeps a record. False once the cap is hit: the caller stops reading.</summary>
    private bool Add(LogRecord rec, string text)
    {
        if (_count >= _request.MaxRecords)
        {
            _truncated = true;
            return false;
        }

        if (!_request.KeepText) text = "";
        var bytes = Encoding.UTF8.GetByteCount(text);

        if (_textLength + bytes > _text.Length)
            Array.Resize(ref _text, Math.Max(_textLength + bytes, _text.Length + _text.Length / 2));

        rec.TextOffset = _textLength;
        rec.TextLength = Encoding.UTF8.GetBytes(text, 0, text.Length, _text, _textLength);
        _textLength += rec.TextLength;

        if (_count == _records.Length)
            Array.Resize(ref _records, Math.Max(4 * 1024, _records.Length + _records.Length / 2));

        _records[_count++] = rec;
        Note(in rec);
        return true;
    }

    private void Note(in LogRecord rec)
    {
        if (rec.CharacterId != 0) _characters.Add(rec.CharacterId);
        if (rec.ChannelId != 0) _channels.Add(rec.ChannelId);
        if (rec.SystemId != 0) _systems.Add(rec.SystemId);
        if (rec.Ticks < _first) _first = rec.Ticks;
        if (rec.Ticks > _last) _last = rec.Ticks;
    }

    /// <summary>
    /// Time order, and the same order every build. The corpus is full of ties
    /// - six clients all stamp the same second - and an unstable sort would
    /// shuffle those ties differently every time, so the key carries the
    /// arrival position as a tiebreak. EVE stamps whole seconds, which leaves
    /// the low bits free for it.
    /// </summary>
    private void SortAll()
    {
        var n = _count;
        if (n < 2) return;

        const int PositionBits = 26;
        if (n >= 1 << PositionBits)
        {
            Array.Sort(_records, 0, n, TickOrder.Instance);
            return;
        }

        var keys = new long[n];
        for (var i = 0; i < n; i++)
            keys[i] = ((_records[i].Ticks / TimeSpan.TicksPerSecond) << PositionBits) | (uint)i;

        Array.Sort(keys, _records, 0, n);
    }

    private sealed class TickOrder : IComparer<LogRecord>
    {
        public static readonly TickOrder Instance = new();
        public int Compare(LogRecord a, LogRecord b) => a.Ticks.CompareTo(b.Ticks);
    }

    /// <summary>
    /// Carries "where is this character right now" forward through time.
    ///
    /// The gamelog never names the system a fight happened in - only Local's own
    /// banner does. With the records in time order, one pass with a per-character
    /// cursor stamps every combat line with the system it belongs to, which is
    /// what makes sys:Jita work on anything but chat.
    /// </summary>
    private void StampSystems()
    {
        for (var i = 0; i < _count; i++)
        {
            ref var r = ref _records[i];

            if (r.Kind == RecordKind.SystemChange && r.SubjectId != 0)
            {
                _system[r.CharacterId] = r.SubjectId;
                r.SystemId = r.SubjectId;
                _systems.Add(r.SystemId);
                continue;
            }

            if (_system.TryGetValue(r.CharacterId, out var system))
            {
                r.SystemId = system;
                _systems.Add(system);
            }
        }
    }

    private LogIndex Publish()
    {
        // The buffers were sized for everything in the period; a report that
        // kept one kind in five is sitting in four fifths of empty array.
        // Measured: "mining only" over a quarter held 80 MB for 11 630 lines.
        // Trim what is handed out, so a filtered report costs what it holds.
        if (_records.Length > _count + _count / 4 + 1024)
            Array.Resize(ref _records, _count);
        if (_text.Length > _textLength + _textLength / 4 + 64 * 1024)
            Array.Resize(ref _text, _textLength);

        var characters = _characters.ToArray();
        var channels = _channels.ToArray();
        var systems = _systems.ToArray();
        Array.Sort(characters);
        Array.Sort(channels);
        Array.Sort(systems);

        return new LogIndex
        {
            Records = _records,
            Count = _count,
            Names = _names,
            Text = _text,
            TextLength = _textLength,
            CharacterIds = characters,
            ChannelIds = channels,
            SystemIds = systems,
            First = _count > 0 ? new DateTime(_first) : default,
            Last = _count > 0 ? new DateTime(_last) : default,
            Visible = _count,
        };
    }
}
