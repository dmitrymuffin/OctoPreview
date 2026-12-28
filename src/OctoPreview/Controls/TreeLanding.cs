using System.Collections.Generic;

namespace OctoPreview.Controls;

/// <summary>What a row of the group tree is to a drag: a group's head, a member, or the dashed place of an empty group.</summary>
internal enum TreeSlotKind { Head, Member, Empty }

/// <summary>
/// One row of the tree as a drag sees it: whose it is, which member, and where
/// it lies - its top and height in the tree's own coordinates, as the tree is
/// without the gap opened for the landing.
/// </summary>
internal readonly record struct TreeSlot(int Group, TreeSlotKind Kind, int Index, double Top, double Height, int Members);

/// <summary>Where a drag would land: the group, the place among its members, and what the pointer is on.</summary>
internal readonly record struct TreeDrop(int Group, int At, TreeSlotKind On);

/// <summary>
/// Where in the group tree a dragged pilot lands, from the pointer's height
/// alone - one answer for every point of the tree, so there is no dead strip
/// between two rows and nothing to flicker when the pointer crosses one.
///
/// A row owns the stretch from its top to the next row's top. On a member:
/// its upper half is the place before it, the rest the place after. On a
/// group's head, or its dashed empty place: the end of that group. The gap
/// under a group's last member is that member's, so it is still the end of
/// that group and not the next one.
///
/// The tree opens a gap where the pilot will go, and the gap moves the rows
/// under it. <see cref="WithoutGap"/> takes that back out, and says "stay"
/// while the pointer is on the gap itself - otherwise the landing would chase
/// the rows it has just pushed away.
/// </summary>
internal static class TreeLanding
{
    /// <summary>How far under the last row still counts as that row.</summary>
    public const double Below = 12;

    public static TreeDrop? At(IReadOnlyList<TreeSlot> slots, double y)
    {
        if (slots.Count == 0) return null;
        var last = slots[^1];
        if (y > last.Top + last.Height + Below) return null;

        var slot = slots[0];
        for (var i = 1; i < slots.Count && slots[i].Top <= y; i++) slot = slots[i];

        return slot.Kind switch
        {
            TreeSlotKind.Head => new TreeDrop(slot.Group, slot.Members, TreeSlotKind.Head),
            TreeSlotKind.Empty => new TreeDrop(slot.Group, 0, TreeSlotKind.Empty),
            _ => new TreeDrop(slot.Group, y < slot.Top + slot.Height / 2 ? slot.Index : slot.Index + 1, TreeSlotKind.Member),
        };
    }

    /// <summary>
    /// The pointer's height in the tree as it lies without the gap; null while
    /// the pointer is on the gap, where the landing stays as it is.
    /// </summary>
    public static double? WithoutGap(double y, double gapTop, double gapHeight)
    {
        if (gapHeight <= 0 || y < gapTop) return y;
        return y < gapTop + gapHeight ? null : y - gapHeight;
    }

    /// <summary>A row's top without the gap: the rows under the gap go back up by its height.</summary>
    public static double TopWithoutGap(double top, double gapTop, double gapHeight) =>
        gapHeight > 0 && top > gapTop ? top - gapHeight : top;
}
