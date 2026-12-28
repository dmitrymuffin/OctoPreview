using System;
using System.Collections.Generic;

namespace OctoPreview.Logs.Index;

/// <summary>
/// Every distinct name in the corpus, once, addressed by a small integer.
///
/// A year of logs mentions maybe fifteen thousand distinct ships, modules, pilots
/// and systems across three quarters of a million lines. Interning them turns
/// "does this record involve Hexa 2500mm Repeating Cannon II" from a string compare
/// into an integer compare, which is what makes filtering feel instant.
///
/// Id 0 is always the empty name, so a record with nothing to say in a slot just
/// leaves it at zero.
///
/// Shared between the builder, which keeps adding to it, and every index snapshot
/// handed to the UI, which resolves query words against it on another thread.
/// The lock is what makes that sharing safe; ids already handed out never change.
/// </summary>
public sealed class NameTable
{
    private readonly List<string> _names = new() { "" };
    private readonly Dictionary<string, int> _ids = new(StringComparer.OrdinalIgnoreCase);

    public string this[int id]
    {
        get { lock (_names) return (uint)id < (uint)_names.Count ? _names[id] : ""; }
    }

    public int Intern(string? name)
    {
        if (string.IsNullOrEmpty(name)) return 0;

        lock (_names)
        {
            if (_ids.TryGetValue(name, out var id)) return id;

            id = _names.Count;
            _names.Add(name);
            _ids[name] = id;
            return id;
        }
    }

    /// <summary>Id of an existing name, or 0. Never grows the table.</summary>
    public int Find(string? name)
    {
        if (string.IsNullOrEmpty(name)) return 0;
        lock (_names) return _ids.TryGetValue(name, out var id) ? id : 0;
    }

    /// <summary>
    /// Every id whose name contains the fragment. This is how "who:aveng" ends up
    /// matching Upgraded Avenger without scanning a single record's text: resolve
    /// the fragment against the table first, then compare integers.
    /// </summary>
    public HashSet<int> FindAll(string fragment)
    {
        var hits = new HashSet<int>();
        lock (_names)
        {
            for (int i = 1; i < _names.Count; i++)
                if (_names[i].Contains(fragment, StringComparison.OrdinalIgnoreCase))
                    hits.Add(i);
        }
        return hits;
    }
}
