using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace OctoPreview.Logs.Report;

/// <summary>
/// The game's own logs of a period, for the chosen pilots, in one zip: to
/// hand a fight to a fleet mate, or to whoever is asked to look at it.
///
/// The files go as the game wrote them - same names, same encoding, the
/// header kept - but cut to the period: a session file holds a whole evening,
/// and somebody asked for 21:20 to 01:05 does not want the rest of it, nor
/// anybody's evening the export was not about. A file with no line in the
/// period is left out; so is a pilot not chosen.
///
/// Chat logs go only when the report's "chat" is on: they are where the
/// private conversations are, and that is the player's call, the same as for
/// the report.
///
/// Reads nothing but the files the names put in the period, the same ones a
/// report would open. Writes a ".part" and moves it into place, so a stopped
/// or failed export leaves no half a zip under the chosen name.
/// </summary>
public static class LogExport
{
    /// <summary>What went into the zip.</summary>
    public sealed record Result(int Files, int Lines, IReadOnlyList<string> Pilots, bool Cancelled);

    // [ 2026.11.28 21:20:00 ] - the same stamp in both kinds of log; a chat
    // line may carry a byte-order mark of its own before it.
    private static readonly Regex StampRe = new(
        @"^[\s﻿]*\[\s*(?<ts>\d{4}\.\d{2}\.\d{2}\s+\d{2}:\d{2}:\d{2})\s*\]", RegexOptions.Compiled);

    private static readonly Regex ListenerRe = new(
        @"^[\s﻿]*(?:Listener|Слушатель)\s*:\s*(?<name>.+?)\s*$", RegexOptions.Compiled);

    /// <summary>A file name for the zip: the period in EVE time, which is what the files inside are stamped in.</summary>
    public static string SuggestedName(ReportRequest request) =>
        $"EVE-logs-{request.From:yyyy-MM-dd-HHmm}-{request.To:yyyy-MM-dd-HHmm}.zip";

    public static Result Export(LogFolders folders, ReportRequest request, string zipPath,
                                Action<int, int>? progress = null, CancellationToken ct = default)
    {
        var files = Pick(folders.Gamelogs, "Gamelogs", request);
        if (request.IncludeChat) files.AddRange(Pick(folders.Chatlogs, "Chatlogs", request));

        var part = zipPath + ".part";
        var pilots = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var written = 0;
        var lines = 0;

        try
        {
            using (var zip = ZipFile.Open(part, ZipArchiveMode.Create))
            {
                for (var i = 0; i < files.Count; i++)
                {
                    if (ct.IsCancellationRequested) break;
                    progress?.Invoke(i, files.Count);

                    var (path, folder) = files[i];
                    if (Cut(path, request) is not { } cut) continue;

                    var entry = zip.CreateEntry(folder + "/" + Path.GetFileName(path), CompressionLevel.Optimal);
                    entry.LastWriteTime = File.GetLastWriteTime(path);
                    using (var stream = entry.Open())
                    using (var writer = new StreamWriter(stream, cut.Encoding))
                        writer.Write(cut.Text);

                    written++;
                    lines += cut.Lines;
                    if (cut.Listener.Length > 0) pilots.Add(cut.Listener);
                }

                if (!ct.IsCancellationRequested)
                    Describe(zip, request, written, lines, pilots);
            }

            // Stopped, or nothing of the period in any file: no zip at all,
            // and whatever stood under the name before is left as it was.
            if (ct.IsCancellationRequested || written == 0)
            {
                File.Delete(part);
                return new Result(written, lines, pilots.ToList(), ct.IsCancellationRequested);
            }

            File.Move(part, zipPath, overwrite: true);
            progress?.Invoke(files.Count, files.Count);
            return new Result(written, lines, pilots.ToList(), Cancelled: false);
        }
        catch
        {
            try { File.Delete(part); }
            catch (IOException caught) { Diagnostics.ExceptionWatch.Caught(caught); }
            catch (UnauthorizedAccessException caught) { Diagnostics.ExceptionWatch.Caught(caught); }
            throw;
        }
    }

    /// <summary>The files whose names put them in the period, oldest first.</summary>
    private static List<(string Path, string Folder)> Pick(string directory, string folder, ReportRequest request)
    {
        var picked = new List<(string, string)>();
        if (!Directory.Exists(directory)) return picked;

        var names = Directory.EnumerateFiles(directory, "*.txt")
            .Where(p => ReportBuilder.FileDay(Path.GetFileName(p)) is { } day && request.CoversDay(day))
            .OrderBy(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase);

        foreach (var path in names) picked.Add((path, folder));
        return picked;
    }

    /// <summary>One file cut to the period.</summary>
    private sealed record Piece(string Text, Encoding Encoding, string Listener, int Lines);

    /// <summary>
    /// The header and the lines of the period, or null when the file is not
    /// one of the chosen pilots' or has nothing in the period. A line with no
    /// stamp of its own goes with the line above it.
    /// </summary>
    /// <summary>Whether the file begins with the UTF-8 mark (EF BB BF). Read after the text, so the stream is rewound.</summary>
    private static bool StartsWithMark(Stream stream)
    {
        stream.Position = 0;
        return stream.ReadByte() == 0xEF && stream.ReadByte() == 0xBB && stream.ReadByte() == 0xBF;
    }

    private static Piece? Cut(string path, ReportRequest request)
    {
        string text;
        Encoding encoding;
        try
        {
            // The game keeps the file open for writing and may rotate it away.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            text = reader.ReadToEnd();
            // As the game wrote it: its UTF-8 has no mark at the start, and
            // Encoding.UTF8 would put one on the copy.
            encoding = reader.CurrentEncoding is UTF8Encoding && !StartsWithMark(stream) ? new UTF8Encoding(false) : reader.CurrentEncoding;
        }
        catch (IOException caught) { Diagnostics.ExceptionWatch.Caught(caught); return null; }
        catch (UnauthorizedAccessException caught) { Diagnostics.ExceptionWatch.Caught(caught); return null; }

        var output = new StringBuilder();
        var listener = "";
        var stamped = false;
        var keep = true;
        var kept = 0;

        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var stamp = StampRe.Match(line);

            if (!stamped && !stamp.Success)
            {
                // The header: who listened, which channel, since when.
                if (ListenerRe.Match(line) is { Success: true } who)
                {
                    listener = who.Groups["name"].Value;
                    if (!request.Wants(listener)) return null;
                }
                output.Append(line).Append("\r\n");
                continue;
            }

            if (stamp.Success)
            {
                stamped = true;
                keep = DateTime.TryParseExact(stamp.Groups["ts"].Value, "yyyy.MM.dd HH:mm:ss",
                           CultureInfo.InvariantCulture, DateTimeStyles.None, out var when)
                       && request.Covers(when.Ticks);
                if (keep) kept++;
            }

            if (keep && line.Length > 0) output.Append(line).Append("\r\n");
        }

        // Nobody named in it: only an export of everyone takes it.
        if (listener.Length == 0 && request.Pilots is not null) return null;
        if (kept == 0) return null;

        return new Piece(output.ToString(), encoding, listener, kept);
    }

    /// <summary>A few lines on top of the zip: what period and whose logs, for whoever opens it.</summary>
    private static void Describe(ZipArchive zip, ReportRequest request, int files, int lines, IEnumerable<string> pilots)
    {
        var about = new StringBuilder()
            .Append("OctoPreview ").Append(Branding.Build).Append("\r\n")
            .Append("period (EVE time): ").Append(request.From.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture))
            .Append(" - ").Append(request.To.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)).Append("\r\n")
            .Append("pilots: ").Append(string.Join(", ", pilots)).Append("\r\n")
            .Append("chat logs: ").Append(request.IncludeChat ? "yes" : "no").Append("\r\n")
            .Append("files: ").Append(files).Append(", lines: ").Append(lines).Append("\r\n");

        var entry = zip.CreateEntry("about.txt", CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(about.ToString());
    }
}
