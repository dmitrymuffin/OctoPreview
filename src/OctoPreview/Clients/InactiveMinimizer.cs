using System;
using System.Collections.Generic;

namespace OctoPreview.Clients;

/// <summary>
/// Decides which clients to minimise so a weak machine only renders the one
/// being flown, and keeps the choice a pure function of the desk's state so it
/// can be tested without a single real window.
///
/// The rule is small: minimise every client that is not the active one, is not
/// already down, and is not on the keep list. The keep list is the pilots the
/// player wants a live mirror of while flying someone else - a scout, the logi -
/// and it is why this is not just "minimise all but the active". The active one
/// is always up, because it is what the player is looking at; a kept one is
/// always up, because they asked; everyone else goes down until switched to.
/// </summary>
public static class InactiveMinimizer
{
    public readonly record struct Window(IntPtr Handle, string Character, bool Minimised);

    public static IReadOnlyList<IntPtr> ToMinimize(
        IntPtr active, IEnumerable<Window> windows, ISet<string> keep)
    {
        var list = new List<IntPtr>();
        foreach (var w in windows)
        {
            if (w.Handle == active) continue;   // the one being flown stays up
            if (w.Minimised) continue;          // already down, leave it
            if (w.Character.Length > 0 && keep.Contains(w.Character)) continue;   // asked to keep its mirror
            list.Add(w.Handle);
        }
        return list;
    }
}
