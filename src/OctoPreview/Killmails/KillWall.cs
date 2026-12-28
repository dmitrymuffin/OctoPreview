using System;
using System.Collections.Generic;
using System.Linq;

namespace OctoPreview.Killmails;

/// <summary>Which killmails the wall lists.</summary>
public enum WallShow
{
    All,
    Kills,
    Losses,
}

/// <summary>One line of the wall.</summary>
/// <param name="Loss">The victim is one of the player's pilots.</param>
/// <param name="Ours">The player's pilots among the attackers, by character id, most damage first.</param>
public sealed record WallRow(Killmail Kill, bool Loss, IReadOnlyList<long> Ours);

/// <summary>
/// The wall: the kept killmails of a period, each told apart as a kill or a
/// loss of the player's pilots, and what the period came to. Pure - the
/// killmails and the pilots in, the lines out.
/// </summary>
public sealed record Wall(IReadOnlyList<WallRow> Rows, int Kills, double Killed, int Losses, double Lost)
{
    /// <param name="own">The player's pilots, by character id.</param>
    /// <param name="from">First moment included.</param>
    /// <param name="show">Which lines to list; the totals are of the whole period either way.</param>
    public static Wall Build(IEnumerable<Killmail> kills, IReadOnlyCollection<long> own, DateTime from, DateTime to, WallShow show = WallShow.All)
    {
        var mine = own as IReadOnlySet<long> ?? new HashSet<long>(own);
        var rows = new List<WallRow>();
        int killed = 0, lost = 0;
        double killedValue = 0, lostValue = 0;

        foreach (var kill in kills.OrderByDescending(k => k.Time).ThenByDescending(k => k.Id))
        {
            if (kill.Time < from || kill.Time >= to) continue;

            var loss = kill.Victim.Character > 0 && mine.Contains(kill.Victim.Character);
            var ours = kill.Attackers
                .Where(a => a.Character > 0 && mine.Contains(a.Character))
                .OrderByDescending(a => a.Damage)
                .Select(a => a.Character)
                .Distinct()
                .ToList();
            // A killmail of a pilot who is no longer the player's: not on this wall.
            if (!loss && ours.Count == 0) continue;

            if (loss) { lost++; lostValue += kill.Value; }
            else { killed++; killedValue += kill.Value; }

            if (show == WallShow.Kills && loss || show == WallShow.Losses && !loss) continue;
            rows.Add(new WallRow(kill, loss, ours));
        }

        return new Wall(rows, killed, killedValue, lost, lostValue);
    }
}
