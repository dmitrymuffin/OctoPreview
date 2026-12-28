using System;
using System.Collections.Generic;
using OctoPreview.Config;

namespace OctoPreview.Clients;

/// <summary>
/// How much of the rotations a key press could actually reach.
///
/// "Six pilots in the group" is not the same promise as "six pilots a press
/// can land on", and the gap between them is made of skips, pilots who are not
/// logged in, and windows that cannot be brought forward. That gap is exactly
/// what a player wants to know before a fight and cannot see anywhere.
/// </summary>
/// <param name="Turning">Pilots a press can land on.</param>
/// <param name="Total">Pilots in reachable rotations at all.</param>
/// <param name="Skipped">Stepped over, by hand or by the hot group.</param>
/// <param name="Away">Not logged in. A live window always counts as turning, whatever its health.</param>
public readonly record struct RotationTally(int Turning, int Total, int Skipped, int Away)
{
    /// <summary>
    /// Counted over pilots, not over memberships: somebody in two groups is one
    /// pilot, and being live in either is enough to be reachable.
    ///
    /// Only rotations that could answer a key are counted. A group switched off,
    /// or one no profile claims, has no keys at all, so it promises nothing and
    /// its members must not be held against the total.
    /// </summary>
    public static RotationTally Of(AppConfig config, ClientTracker tracker)
    {
        var turning = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var skipped = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var away = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var group in config.CharacterGroups)
        {
            if (!group.Enabled || !config.Active.Uses(group)) continue;

            foreach (var key in group.Members)
            {
                if (group.IsSkipped(key)) { skipped.Add(key); continue; }

                if (tracker.ByCharacter(key) is { Reachable: true }) turning.Add(key);
                else away.Add(key);
            }
        }

        // Reachable somewhere beats stepped over somewhere else.
        skipped.ExceptWith(turning);
        away.ExceptWith(turning);
        away.ExceptWith(skipped);

        return new RotationTally(turning.Count, turning.Count + skipped.Count + away.Count,
                                 skipped.Count, away.Count);
    }
}
