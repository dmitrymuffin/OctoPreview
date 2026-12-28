using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace OctoPreview.ClientSettings;

/// <summary>
/// Who a character id is, read off the game's own logs.
///
/// A settings file is named by number - core_char_90000024.dat - and nobody
/// knows their pilots by number. The game writes the same number into the name
/// of every log it keeps for that pilot, and the pilot's name into the first
/// lines of the file ("Listener: ..."), so the two can be put together without
/// asking anyone anything: no login, no network, no lookup service.
/// </summary>
public static class CharacterNames
{
    /// <summary>
    /// The id at the end of a log's name. Seven digits or more: the part before
    /// it is the time of day, six digits, and a log written at the login screen
    /// ends there with no pilot at all.
    /// </summary>
    private static readonly Regex Tail = new(@"_(\d{7,})\.txt$", RegexOptions.CultureInvariant);
    private static readonly Regex Listener = new(@"Listener:\s*(.+?)\s*$", RegexOptions.CultureInvariant);

    /// <summary>How far into a log the name is looked for. It is in the first handful of lines or nowhere.</summary>
    private const int HeaderLines = 12;

    /// <summary>Names for every id the two log folders mention. Missing folders and unreadable files are simply skipped.</summary>
    public static Dictionary<long, string> FromLogs(string gamelogs, string chatlogs) =>
        Read(gamelogs, chatlogs).ToDictionary(p => p.Key, p => p.Value.Name);

    /// <summary>
    /// One id for every name. When two characters go by the same name - the
    /// same pilot made again on the test server, a name freed and taken - the
    /// one with the most logs, the one actually played; the newest log only
    /// settles a tie. (15.11: a test-server copy of the owner's pilot with 4 logs from July
    /// took the portrait of the real one with 94; "the newest log" would have
    /// let it back the next time the owner looked in on the test server.)
    /// </summary>
    public static Dictionary<string, long> IdsByName(string gamelogs, string chatlogs)
    {
        var ids = new Dictionary<string, (long Id, Seen Seen)>(StringComparer.OrdinalIgnoreCase);
        var shared = new List<(string Name, long Id, Seen Seen)>();
        foreach (var (id, seen) in Read(gamelogs, chatlogs))
        {
            if (ids.ContainsKey(seen.Name)) shared.Add((seen.Name, id, seen));
            if (!ids.TryGetValue(seen.Name, out var have) || seen.Logs > have.Seen.Logs ||
                seen.Logs == have.Seen.Logs && seen.When > have.Seen.When)
            {
                if (ids.ContainsKey(seen.Name)) shared.Add((seen.Name, have.Id, have.Seen));
                ids[seen.Name] = (id, seen);
            }
        }

        // A name on more than one character: which was taken, and over which - the
        // line that would have explained a wrong portrait at once.
        foreach (var name in shared.Select(s => s.Name).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var (id, seen) = ids[name];
            var others = shared.Where(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && s.Id != id)
                .GroupBy(s => s.Id).Select(g => g.First())
                .Select(s => $"{s.Id} ({s.Seen.Logs} logs, last {s.Seen.When:yyyy-MM-dd})");
            Diagnostics.DevLog.Note("ids", $"'{name}' is on several characters: took {id} ({seen.Logs} logs, last {seen.When:yyyy-MM-dd}) over {string.Join(", ", others)}");
        }
        return ids.ToDictionary(p => p.Key, p => p.Value.Id, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>What the logs say of one id: the name, the time of the newest log, and how many there are.</summary>
    private readonly record struct Seen(string Name, DateTime When, int Logs);

    /// <summary>
    /// A file OneDrive keeps in the cloud only: opening it would download it, or
    /// hang without a network. Counted, not read.
    /// </summary>
    private const FileAttributes InCloud = FileAttributes.Offline | (FileAttributes)0x40000 | (FileAttributes)0x400000;

    private static Dictionary<long, Seen> Read(string gamelogs, string chatlogs)
    {
        var names = new Dictionary<long, Seen>();

        // Game logs first: one small UTF-8 file per session. Chat logs are
        // UTF-16 and many per session, so they are only asked about the pilots
        // the game logs did not name.
        Collect(gamelogs, Encoding.UTF8, names);
        Collect(chatlogs, Encoding.Unicode, names);

        return names;
    }

    private static void Collect(string folder, Encoding encoding, Dictionary<long, Seen> names)
    {
        if (!Directory.Exists(folder)) return;

        // Of each pilot: the newest log on this disk, read for the name - a name
        // changed by a transfer of the character is the current one, not the one
        // from three years ago - and how many logs there are, wherever they are.
        var found = new Dictionary<long, (FileInfo? Readable, DateTime When, int Logs)>();
        try
        {
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*.txt"))
            {
                var match = Tail.Match(file.Name);
                if (!match.Success || !long.TryParse(match.Groups[1].Value, out var id)) continue;
                if (names.ContainsKey(id)) continue;

                found.TryGetValue(id, out var have);
                var when = file.LastWriteTimeUtc;
                var readable = (file.Attributes & InCloud) == 0 && (have.Readable is null || when > have.Readable.LastWriteTimeUtc)
                    ? file : have.Readable;
                found[id] = (readable, when > have.When ? when : have.When, have.Logs + 1);
            }
        }
        catch (IOException caught) { Diagnostics.ExceptionWatch.Caught(caught); }
        catch (UnauthorizedAccessException caught) { Diagnostics.ExceptionWatch.Caught(caught); }

        foreach (var (id, (readable, when, logs)) in found)
        {
            if (readable is null) continue;
            var name = ReadListener(readable.FullName, encoding);
            if (name is not null) names[id] = new Seen(name, when, logs);
        }
    }

    /// <summary>The name on the "Listener:" line of one log's header, or null.</summary>
    internal static string? ReadListener(string path, Encoding encoding)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, encoding, detectEncodingFromByteOrderMarks: true);

            for (var i = 0; i < HeaderLines; i++)
            {
                var line = reader.ReadLine();
                if (line is null) break;

                var match = Listener.Match(line.Replace("﻿", ""));
                if (match.Success && match.Groups[1].Value.Length > 0) return match.Groups[1].Value;
            }
        }
        catch (IOException caught) { Diagnostics.ExceptionWatch.Caught(caught); }
        catch (UnauthorizedAccessException caught) { Diagnostics.ExceptionWatch.Caught(caught); }

        return null;
    }

    /// <summary>What to call a character: the name when it is known, the number when it is not.</summary>
    public static string Label(long id, IReadOnlyDictionary<long, string> names) =>
        names.TryGetValue(id, out var name) ? name : "ID " + id;

    /// <summary>The ids that go by this name, for ticking a rotation's members.</summary>
    public static IEnumerable<long> IdsOf(string name, IReadOnlyDictionary<long, string> names) =>
        names.Where(p => p.Value.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(p => p.Key);
}
