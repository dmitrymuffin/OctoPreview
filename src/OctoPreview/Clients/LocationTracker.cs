using System;
using System.Collections.Generic;
using OctoPreview.Logs;

namespace OctoPreview.Clients;

/// <summary>
/// The solar system each character is in, learned from the logs.
///
/// Two sources, because no single one covers every kind of travel:
///  * the game log names the system on a gate jump ("Jumping from A to B") and an
///    undock ("Undocking ... to S solar system") - but says nothing at all when a
///    character passes through a wormhole, which is most of a J-space pilot's day;
///  * the Local chat log writes "Channel changed to Local : S" on every system
///    change, wormholes included, so it is the source that actually works for the
///    people who asked for this.
///
/// Both feed the same map and the latest wins. Read-only: names come off log lines
/// the tool already parses, nothing is read from the client or sent to it. The time
/// of the last change is kept too, for the fade and the "show it for a while after
/// a jump" mode.
/// </summary>
public sealed class LocationTracker
{
    private readonly record struct Where(string System, DateTime At);

    private readonly Dictionary<string, Where> _byCharacter = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Each pilot's last systems, oldest first, each with the time it began -
    /// the current one last. Enough to say whether two pilots shared a system
    /// lately; a stay older than <see cref="HistoryKept"/> is dropped.
    /// </summary>
    private readonly Dictionary<string, List<Where>> _stays = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>How far back the stays are kept.</summary>
    public static readonly TimeSpan HistoryKept = TimeSpan.FromMinutes(30);

    public void Note(LogEvent ev, DateTime now)
    {
        if (ev.Kind is not (EventKind.Jump or EventKind.Undock)) return;

        Note(ev.Character, ev.Actor, now);
    }

    /// <summary>
    /// A system named directly - from the Local banner, which the game log cannot
    /// give for a wormhole pass. Same map as the game-log path; whichever lands
    /// last is where the character is.
    /// </summary>
    public void Note(string character, string? system, DateTime now)
    {
        if (string.IsNullOrWhiteSpace(character) || string.IsNullOrWhiteSpace(system)) return;

        var here = system.Trim();
        _byCharacter[character] = new Where(here, now);

        if (!_stays.TryGetValue(character, out var stays)) _stays[character] = stays = new List<Where>();
        if (stays.Count > 0 && string.Equals(stays[^1].System, here, StringComparison.OrdinalIgnoreCase)) return;

        stays.Add(new Where(here, now));

        // Drop what ended long ago; the stay that began before the cut but lasted past it stays.
        while (stays.Count > 1 && now - stays[1].At > HistoryKept) stays.RemoveAt(0);
    }

    /// <summary>
    /// The last moment these two were in the same system, as far as the logs
    /// tell: <paramref name="now"/> while they are, null when they have not
    /// been since the tool started watching them.
    /// </summary>
    public DateTime? LastTogether(string a, string b, DateTime now)
    {
        if (!_stays.TryGetValue(a, out var mine) || !_stays.TryGetValue(b, out var theirs)) return null;

        DateTime? last = null;
        for (var i = 0; i < mine.Count; i++)
        {
            var myEnd = i + 1 < mine.Count ? mine[i + 1].At : now;
            for (var j = 0; j < theirs.Count; j++)
            {
                if (!string.Equals(mine[i].System, theirs[j].System, StringComparison.OrdinalIgnoreCase)) continue;

                var theirEnd = j + 1 < theirs.Count ? theirs[j + 1].At : now;
                var from = mine[i].At > theirs[j].At ? mine[i].At : theirs[j].At;
                var to = myEnd < theirEnd ? myEnd : theirEnd;
                if (to < from) continue;                 // the same system, at different times
                if (last is null || to > last) last = to;
            }
        }
        return last;
    }

    /// <summary>The system this character is in, or null before the first move of the session.</summary>
    public string? SystemOf(string character) =>
        _byCharacter.TryGetValue(character, out var w) ? w.System : null;

    /// <summary>When they last changed system, for the fade and the after-a-jump window.</summary>
    public DateTime? ChangedAt(string character) =>
        _byCharacter.TryGetValue(character, out var w) ? w.At : null;
}
