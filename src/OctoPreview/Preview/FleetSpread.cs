using System;
using System.Collections.Generic;
using System.Linq;

namespace OctoPreview.Preview;

/// <summary>
/// Who has fallen away from their fleet. A fleet is the pilots who travel
/// together: linked by having shared a system lately, directly or through one
/// another (see <see cref="Together"/>). It used to be the groups of the
/// profile, and the groups are rotations, not fleets: on 20.11 three pilots
/// rolling a hole together showed two yellow lines and one white, because the
/// DPS group split two and two and the logi was in no such group.
///
/// A pilot is astray when most of their fleet is in another system - and
/// when the fleet is split evenly, every pilot of it is, because "the windows are in different systems" is the news either
/// way and there is no majority to call the right one.
///
/// But only a pilot who was with them a moment ago: the fleet ran on and
/// one window stayed behind, or jumped one too many. A window that lives in
/// another corner of space - a hauler in Jita, a scout parked for the night
/// - is not falling behind anybody and keeps its system line as it is.
///
/// Owner 18-20.11: the system line turns yellow on such a window. Only the
/// colour changes; the line stays where and what it is.
/// </summary>
public static class FleetSpread
{
    /// <summary>How lately a pilot must have shared a system with the others to count as one of the running fleet.</summary>
    public static readonly TimeSpan TogetherLately = TimeSpan.FromMinutes(10);

    /// <summary>
    /// The pilots split into who travels together: two pilots who shared a
    /// system lately are in one, and so is anybody linked to them that way.
    /// A pilot with nobody is a fleet of one, which nothing can be astray from.
    /// </summary>
    public static List<IReadOnlyCollection<string>> Together(IEnumerable<string> pilots, Func<string, string, bool> togetherLately)
    {
        var all = pilots.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var fleets = new List<IReadOnlyCollection<string>>();
        var placed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var first in all)
        {
            if (!placed.Add(first)) continue;
            var fleet = new List<string> { first };
            for (var i = 0; i < fleet.Count; i++)
                foreach (var other in all)
                    if (!placed.Contains(other) && togetherLately(fleet[i], other))
                    {
                        placed.Add(other);
                        fleet.Add(other);
                    }
            fleets.Add(fleet);
        }
        return fleets;
    }

    /// <param name="togetherLately">
    /// Whether two pilots were in one system within <see cref="TogetherLately"/>.
    /// Null judges by the systems alone.
    /// </param>
    public static HashSet<string> Astray(IEnumerable<IReadOnlyCollection<string>> fleets, Func<string, string?> systemOf,
                                         Func<string, string, bool>? togetherLately = null)
    {
        var astray = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var fleet in fleets)
        {
            var known = fleet
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(pilot => (Pilot: pilot, System: systemOf(pilot)))
                .Where(x => !string.IsNullOrEmpty(x.System))
                .ToList();
            if (known.Count < 2) continue;

            var counts = known
                .GroupBy(x => x.System!, StringComparer.OrdinalIgnoreCase)
                .Select(g => (System: g.Key, Count: g.Count()))
                .OrderByDescending(x => x.Count)
                .ToList();
            if (counts.Count == 1) continue;

            var even = counts[1].Count == counts[0].Count;
            foreach (var (pilot, system) in known)
            {
                if (!even && string.Equals(system, counts[0].System, StringComparison.OrdinalIgnoreCase)) continue;

                // Away from whom: the main body, or, split evenly, anybody elsewhere.
                var away = known.Where(o => !string.Equals(o.System, system, StringComparison.OrdinalIgnoreCase) &&
                                            (even || string.Equals(o.System, counts[0].System, StringComparison.OrdinalIgnoreCase)));
                if (togetherLately is null || away.Any(o => togetherLately(pilot, o.Pilot)))
                    astray.Add(pilot);
            }
        }

        return astray;
    }
}
