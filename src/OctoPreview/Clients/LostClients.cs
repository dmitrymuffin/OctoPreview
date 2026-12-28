using System;
using System.Collections.Generic;
using System.Linq;

namespace OctoPreview.Clients;

/// <summary>
/// Clients whose window has gone, for the status line.
///
/// Six windows are running and one of them is quietly not there any more;
/// without this the preview simply disappears and nobody notices which pilot
/// went with it. Kept for a while and then dropped: the point is to notice,
/// and a line about a client that closed an hour ago is the kind of permanent
/// notice people stop reading.
/// </summary>
public sealed class LostClients
{
    /// <summary>A client that is no longer there, and when it went.</summary>
    public readonly record struct Entry(string Who, DateTime When);

    /// <summary>How long a client that went stays on the status line.</summary>
    public static readonly TimeSpan ShownFor = TimeSpan.FromMinutes(15);

    /// <summary>Newest last.</summary>
    private readonly List<Entry> _lost = new();

    /// <summary>Writes down that this one went. Somebody who goes twice is listed once, at the later time.</summary>
    public void Note(string who, DateTime now)
    {
        _lost.RemoveAll(l => l.Who.Equals(who, StringComparison.OrdinalIgnoreCase));
        _lost.Add(new Entry(who, now));
    }

    /// <summary>
    /// Who went recently, newest last, minus the ones that have since come back:
    /// relaunched and logged in again, nothing was lost after all.
    /// </summary>
    /// <param name="present">The pilots in a running client right now.</param>
    public IReadOnlyList<Entry> Recent(DateTime now, IEnumerable<string> present)
    {
        var here = new HashSet<string>(present, StringComparer.OrdinalIgnoreCase);

        _lost.RemoveAll(l => now - l.When > ShownFor);
        _lost.RemoveAll(l => here.Contains(l.Who));

        return _lost.ToList();
    }
}
