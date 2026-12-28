using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using OctoPreview.Diagnostics;
using OctoPreview.Logs.Index;

namespace OctoPreview.Logs.Report;

/// <summary>
/// What the log files of the past came to, kept on disk, so the reports
/// section reads a file once and not at every start (owner, 28.12).
///
/// One cache file to a day of logs. In it, for every log file named for that
/// day: the file's name, its length when it was read, and the lines it gave -
/// as records, with a table of the names they use. A log file whose length is
/// what the cache remembers is not opened again; a new one, or one that has
/// grown, is read whole and its lines replace what was kept. The folder is
/// listed afresh every time, so nothing is taken on trust: a file the cache
/// has never seen is read, and a file that is gone leaves the cache.
///
/// What is NOT here. No text of any line: the records carry numbers and names
/// (pilots, ships, modules, systems), and the only thing kept of the chat is
/// where a pilot was by Local's banner. Nothing leaves the machine. And it is
/// not the index that once lived in memory for the life of the process: a day
/// is opened, poured into the report being built, and let go.
///
/// A cache made by another build is not read: the build's number is stamped in
/// every file, so a fix in how a line is understood reaches the old days too.
/// </summary>
public sealed class LogCache
{
    /// <summary>The shape of the file. A change of the layout below moves it.</summary>
    public const int Format = 1;

    /// <summary>The lines the cache keeps: what the section's lists are made of.</summary>
    public const ReportKinds Kinds = ReportKinds.Combat | ReportKinds.Mining;

    private const int Magic = 0x434C504F;   // "OPLC"

    private readonly string _folder;
    private readonly string _stamp;

    /// <param name="folder">Where the day files are kept. Made when first written to.</param>
    /// <param name="build">The build that writes them; a file of another is read again from the logs.</param>
    public LogCache(string folder, string build)
    {
        _folder = folder;
        _stamp = build ?? "";
    }

    public string Folder => _folder;

    /// <summary>One report at a time goes through the cache: two would write the same day at once.</summary>
    internal object Gate { get; } = new();

    /// <summary>
    /// Whether a request can be served from here: every pilot, the cache's own
    /// kinds, places from Local and no chat, no text. Anything else - the
    /// report builder's own requests, a kill's few minutes with their text -
    /// reads the logs as before.
    /// </summary>
    public static bool Serves(ReportRequest request) =>
        request.Pilots is null && !request.IncludeChat && request.Places && request.Kinds == Kinds && !request.KeepText;

    private string PathOf(DateTime day) => Path.Combine(_folder, day.ToString("yyyyMMdd") + ".bin");

    /// <summary>What is kept of a day; an empty day when nothing is, or what is there cannot be read.</summary>
    internal Day Open(DateTime day)
    {
        var kept = new Day(day.Date);
        var path = PathOf(day);
        if (!File.Exists(path)) return kept;

        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.SequentialScan);
            using var unpacked = new GZipStream(file, CompressionMode.Decompress);
            using var reader = new BinaryReader(new BufferedStream(unpacked, 64 * 1024), Encoding.UTF8);

            if (reader.ReadInt32() != Magic || reader.ReadInt32() != Format) return kept;
            if (reader.ReadString() != _stamp) return kept;                  // another build's: read the logs again
            if (reader.ReadInt64() != day.Date.Ticks) return kept;

            var names = reader.ReadInt32();
            if (names < 1 || names > 4_000_000) throw new InvalidDataException("names " + names);
            for (var i = 0; i < names; i++)
            {
                var name = reader.ReadString();
                if (i > 0) kept.Intern(name);
            }

            var files = reader.ReadInt32();
            if (files < 0 || files > 1_000_000) throw new InvalidDataException("files " + files);
            var total = 0L;
            var list = new (string Name, long Length, int Count)[files];
            for (var i = 0; i < files; i++)
            {
                list[i] = (reader.ReadString(), reader.ReadInt64(), reader.ReadInt32());
                if (list[i].Count < 0) throw new InvalidDataException("count " + list[i].Count);
                total += list[i].Count;
            }
            if (total > int.MaxValue / 2) throw new InvalidDataException("records " + total);

            var records = new LogRecord[(int)total];
            var bytes = MemoryMarshal.AsBytes(records.AsSpan());
            var got = 0;
            while (got < bytes.Length)
            {
                var n = reader.Read(bytes[got..]);
                if (n <= 0) throw new EndOfStreamException("records cut short");
                got += n;
            }

            // A record that points past the day's names is a damaged file, not a line.
            var most = kept.Names.Count;
            foreach (ref readonly var r in records.AsSpan())
                if ((uint)r.CharacterId >= most || (uint)r.ActorId >= most || (uint)r.SubjectId >= most ||
                    (uint)r.ChannelId >= most || (uint)r.QualityId >= most)
                    throw new InvalidDataException("a record names what the day does not hold");

            var start = 0;
            foreach (var (name, length, count) in list)
            {
                kept.Files[name] = new Entry(length, start, count);
                start += count;
            }
            kept.Records = records;
            kept.Count = records.Length;
            return kept;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or EndOfStreamException or ArgumentException or FormatException)
        {
            // Read again from the logs, and written anew on the way out.
            Problems.LogCacheRead.Report(path, ex);
            return new Day(day.Date) { Dirty = true };
        }
    }

    /// <summary>Writes the day beside the old file and puts it in its place, so a crash halfway leaves the old one whole.</summary>
    internal void Save(Day day)
    {
        var path = PathOf(day.Date);
        var temp = path + ".tmp";
        try
        {
            Directory.CreateDirectory(_folder);
            if (day.Files.Count == 0)
            {
                if (File.Exists(path)) File.Delete(path);
                day.Dirty = false;
                return;
            }

            using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 64 * 1024))
            using (var packed = new GZipStream(file, CompressionLevel.Fastest))
            using (var writer = new BinaryWriter(new BufferedStream(packed, 64 * 1024), Encoding.UTF8))
            {
                writer.Write(Magic);
                writer.Write(Format);
                writer.Write(_stamp);
                writer.Write(day.Date.Ticks);

                writer.Write(day.Names.Count);
                foreach (var name in day.Names) writer.Write(name);

                writer.Write(day.Files.Count);
                foreach (var (name, entry) in day.Files)
                {
                    writer.Write(name);
                    writer.Write(entry.Length);
                    writer.Write(entry.Count);
                }
                foreach (var (_, entry) in day.Files)
                    writer.Write(MemoryMarshal.AsBytes(day.Records.AsSpan(entry.Start, entry.Count)));
            }
            File.Move(temp, path, overwrite: true);
            day.Dirty = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The report is whole without it; the next one reads these files again.
            Problems.LogCacheWrite.Report(path, ex);
            try { if (File.Exists(temp)) File.Delete(temp); }
            catch (IOException caught) { ExceptionWatch.Caught(caught); }
            catch (UnauthorizedAccessException caught) { ExceptionWatch.Caught(caught); }
        }
    }

    /// <summary>
    /// Removes the days of a period that have no log file left: with the logs
    /// of a day deleted, what they once gave is not kept either.
    /// </summary>
    internal void DropDaysWithoutLogs(DateTime from, DateTime to, HashSet<DateTime> withLogs)
    {
        try
        {
            if (!Directory.Exists(_folder)) return;
            foreach (var file in new DirectoryInfo(_folder).EnumerateFiles("*.bin"))
            {
                if (!DateTime.TryParseExact(Path.GetFileNameWithoutExtension(file.Name), "yyyyMMdd",
                        System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var day)) continue;
                if (day < from || day >= to || withLogs.Contains(day)) continue;
                file.Delete();
            }
        }
        catch (IOException caught) { ExceptionWatch.Caught(caught); }
        catch (UnauthorizedAccessException caught) { ExceptionWatch.Caught(caught); }
    }

    /// <summary>How much the cache holds on disk: files and bytes. For the diagnostics line.</summary>
    public (int Files, long Bytes) Size()
    {
        try
        {
            if (!Directory.Exists(_folder)) return (0, 0);
            var files = 0;
            var bytes = 0L;
            foreach (var file in new DirectoryInfo(_folder).EnumerateFiles("*.bin"))
            {
                files++;
                bytes += file.Length;
            }
            return (files, bytes);
        }
        catch (IOException caught) { ExceptionWatch.Caught(caught); return (0, 0); }
        catch (UnauthorizedAccessException caught) { ExceptionWatch.Caught(caught); return (0, 0); }
    }

    /// <summary>One log file as the cache remembers it: how long it was, and where its lines lie in the day.</summary>
    internal readonly record struct Entry(long Length, int Start, int Count);

    /// <summary>A day of the cache, open: the files it knows, their lines, and the names those lines use.</summary>
    internal sealed class Day
    {
        public Day(DateTime date) => Date = date;

        public DateTime Date { get; }
        public List<string> Names { get; } = new() { "" };
        private readonly Dictionary<string, int> _ids = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, Entry> Files { get; } = new(StringComparer.OrdinalIgnoreCase);
        public LogRecord[] Records { get; set; } = Array.Empty<LogRecord>();
        public int Count { get; set; }

        /// <summary>Differs from what is on disk, and is to be written.</summary>
        public bool Dirty { get; set; }

        public int Intern(string name)
        {
            if (name.Length == 0) return 0;
            if (_ids.TryGetValue(name, out var id)) return id;
            id = Names.Count;
            Names.Add(name);
            _ids[name] = id;
            return id;
        }

        /// <summary>The cache's lines of a log file, if the file is still as long as it was when read.</summary>
        public bool TryGet(string file, long length, out Entry entry) =>
            Files.TryGetValue(file, out entry) && entry.Length == length;

        /// <summary>
        /// Keeps what a log file gave, in place of whatever was kept of it. The
        /// records come with the report's own name ids; here they get the day's.
        /// </summary>
        public void Put(string file, long length, List<LogRecord> lines, NameTable names, Dictionary<int, int> local)
        {
            if (Count + lines.Count > Records.Length)
            {
                var grown = new LogRecord[Math.Max(Count + lines.Count, Records.Length + Records.Length / 2)];
                Array.Copy(Records, grown, Count);
                Records = grown;
            }

            var start = Count;
            foreach (var line in lines)
            {
                var r = line;
                r.CharacterId = Local(r.CharacterId);
                r.ActorId = Local(r.ActorId);
                r.SubjectId = Local(r.SubjectId);
                r.ChannelId = Local(r.ChannelId);
                r.QualityId = Local(r.QualityId);
                r.SystemId = 0;
                r.TextOffset = 0;
                r.TextLength = 0;
                Records[Count++] = r;
            }
            Files[file] = new Entry(length, start, lines.Count);
            Dirty = true;

            int Local(int id)
            {
                if (id == 0) return 0;
                if (local.TryGetValue(id, out var mine)) return mine;
                mine = Intern(names[id]);
                local[id] = mine;
                return mine;
            }
        }

        /// <summary>Forgets the log files that are no longer in the folder.</summary>
        public void KeepOnly(HashSet<string> present)
        {
            List<string>? gone = null;
            foreach (var name in Files.Keys)
                if (!present.Contains(name)) (gone ??= new()).Add(name);
            if (gone is null) return;
            foreach (var name in gone) Files.Remove(name);
            Dirty = true;
        }
    }
}
