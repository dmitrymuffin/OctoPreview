using System;
using System.Collections.Generic;
using System.Linq;

namespace OctoPreview.Preview;

/// <summary>
/// A group's rotation order after its lines were dragged into a new one.
///
/// A list shows only the pilots who are in the game, and the group holds them
/// all. The dragged order is laid into the places the shown pilots held, and
/// everyone else keeps their own: a pilot who is not logged in tonight does not
/// lose their turn because the others were shuffled around them.
/// </summary>
public static class CompactOrder
{
    public static List<string> Apply(IReadOnlyList<string> members, IReadOnlyList<string> shown)
    {
        // A shown pilot the group does not hold - it changed under the drag - is
        // left out rather than added: the group's own list decides who is in it.
        // And in the group's own spelling: a line may carry another case.
        var held = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var member in members) held.TryAdd(member, member);
        var order = shown.Where(held.ContainsKey).Select(s => held[s]).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var moved = new HashSet<string>(order, StringComparer.OrdinalIgnoreCase);

        var next = 0;
        var result = new List<string>(members.Count);
        foreach (var member in members)
            result.Add(moved.Contains(member) && next < order.Count ? order[next++] : member);

        return result;
    }
}
