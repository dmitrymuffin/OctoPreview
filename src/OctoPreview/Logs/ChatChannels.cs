using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Enumeration;
using System.Linq;
using System.Text.RegularExpressions;

namespace OctoPreview.Logs;

/// <summary>
/// The chat channels the game has written logs for lately, by the name their
/// files carry - what the intel rule's page offers to pick from. Names only:
/// no file is opened.
///
/// Local is left out - it is every system's own channel and no intel channel -
/// and so are private conversations, which are not channels at all.
/// </summary>
public static class ChatChannels
{
    private static readonly Regex FileNameRe = new(
        @"^(?<name>.+)_(?<date>\d{8})_\d{6}_\d+\.txt$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex PrivateRe = new(
        @"^(Private Chat|Приватный чат|Личный разговор)( \(\d+\))?$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly string[] Local = { "Local", "Локальный" };

    /// <summary>The channel a chat log's file name says it is, and its day, or null for a name that is not one.</summary>
    internal static (string Name, DateTime Day)? Read(string fileName)
    {
        var m = FileNameRe.Match(fileName);
        if (!m.Success) return null;
        if (!DateTime.TryParseExact(m.Groups["date"].Value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            return null;

        var name = m.Groups["name"].Value;
        if (Array.IndexOf(Local, name) >= 0 || PrivateRe.IsMatch(name)) return null;
        return (name, day);
    }

    /// <summary>The channels with a log in the last <paramref name="days"/> days, the most lately written first.</summary>
    public static IReadOnlyList<string> Recent(string directory, int days = 30, DateTime? today = null)
    {
        try
        {
            if (!Directory.Exists(directory)) return Array.Empty<string>();

            var options = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = false };
            var names = new FileSystemEnumerable<string>(directory, (ref FileSystemEntry entry) => entry.FileName.ToString(), options)
            {
                ShouldIncludePredicate = (ref FileSystemEntry entry) => !entry.IsDirectory,
            };
            return Recent(names, days, today ?? DateTime.UtcNow);
        }
        catch (IOException caught) { Diagnostics.ExceptionWatch.Caught(caught); return Array.Empty<string>(); }
        catch (UnauthorizedAccessException caught) { Diagnostics.ExceptionWatch.Caught(caught); return Array.Empty<string>(); }
    }

    /// <summary>The same off a list of file names: pure, for a test.</summary>
    internal static IReadOnlyList<string> Recent(IEnumerable<string> fileNames, int days, DateTime today)
    {
        var since = today.Date.AddDays(-days);
        var latest = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        foreach (var fileName in fileNames)
        {
            if (Read(fileName) is not { } log || log.Day < since) continue;
            if (!latest.TryGetValue(log.Name, out var day) || log.Day > day) latest[log.Name] = log.Day;
        }

        return latest.OrderByDescending(c => c.Value).ThenBy(c => c.Key, StringComparer.OrdinalIgnoreCase)
                     .Select(c => c.Key).ToList();
    }
}
