using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Enumeration;

namespace OctoPreview.Logs;

/// <summary>
/// The files of a log folder whose names start a given way, in one walk.
///
/// The folders are big - 9 000 game logs and 23 000 chat logs on the owner's
/// machine - and a pattern does not make Windows skip any of them: every
/// listing walks every entry, and .NET's own pattern match folds each name's
/// case on the way. Listing once and comparing the start of each name as it
/// stands is the same answer at a fraction of the cost, and a name that does
/// not match never becomes a string (28.11).
/// </summary>
internal static class LogFiles
{
    public static IEnumerable<string> StartingWith(string directory, IReadOnlyList<string> prefixes)
    {
        var options = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = false };
        return new FileSystemEnumerable<string>(directory, (ref FileSystemEntry entry) => entry.ToFullPath(), options)
        {
            ShouldIncludePredicate = (ref FileSystemEntry entry) =>
            {
                if (entry.IsDirectory) return false;
                var name = entry.FileName;
                if (!name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) return false;
                foreach (var prefix in prefixes)
                    if (name.StartsWith(prefix, StringComparison.Ordinal)) return true;
                return false;
            },
        };
    }

    /// <summary>Today's and yesterday's date the way the file names start - EVE time, which is UTC.</summary>
    public static string[] LiveDays()
    {
        var today = DateTime.UtcNow;
        return new[]
        {
            today.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture),
            today.AddDays(-1).ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture),
        };
    }
}
