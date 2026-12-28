using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using OctoPreview.Diagnostics;

namespace OctoPreview.Killmails;

/// <summary>
/// The player's pilots that were in the game lately, by character id: the
/// ones zKillboard is asked about. Read off the names of the game's own
/// logs - "20261208_183000_90000012.txt" is the day and the pilot - so a
/// pilot who has not logged in for a month is not asked about at all, and
/// nobody has to type a list.
/// </summary>
public static class OwnPilots
{
    private static readonly Regex LogName = new(@"^(\d{8})_\d{6}_(\d{7,})\.txt$", RegexOptions.CultureInvariant);

    /// <summary>Every pilot with a game log named for a day from <paramref name="since"/> on, with the name the logs give him.</summary>
    public static Dictionary<long, string> Active(string gamelogs, string chatlogs, DateTime since)
    {
        var active = Ids(gamelogs, since);
        var pilots = new Dictionary<long, string>();
        if (active.Count == 0) return pilots;
        foreach (var (id, name) in ClientSettings.CharacterNames.FromLogs(gamelogs, chatlogs))
            if (active.Contains(id)) pilots[id] = name;
        return pilots;
    }

    /// <summary>
    /// The same pilots by number alone: one listing of the folder and not one
    /// file opened - what the live wall looks up every few minutes in a fight.
    /// </summary>
    public static HashSet<long> Ids(string gamelogs, DateTime since)
    {
        var active = new HashSet<long>();
        try
        {
            if (Directory.Exists(gamelogs))
                foreach (var path in Directory.EnumerateFiles(gamelogs, "*.txt"))
                {
                    var match = LogName.Match(Path.GetFileName(path));
                    if (!match.Success || !long.TryParse(match.Groups[2].Value, out var id)) continue;
                    if (!DateTime.TryParseExact(match.Groups[1].Value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) continue;
                    if (day >= since.Date) active.Add(id);
                }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ExceptionWatch.Caught(ex); }
        return active;
    }
}
