using System.Collections.Generic;
using OctoPreview.Controls;
using Xunit;

namespace OctoPreview.Tests.Controls;

/// <summary>
/// Where a dragged pilot lands in the group tree, from the pointer's height:
/// one answer for every point, and an answer that holds still once the gap
/// for it has opened.
/// </summary>
public sealed class TreeLandingTests
{
    // Two members under the first head; the second group is empty and shows its dashed place.
    private static readonly TreeSlot[] Tree =
    {
        new(0, TreeSlotKind.Head, 0, 6, 36, 2),
        new(0, TreeSlotKind.Member, 0, 42, 30, 2),
        new(0, TreeSlotKind.Member, 1, 72, 30, 2),
        new(1, TreeSlotKind.Head, 0, 108, 36, 0),
        new(1, TreeSlotKind.Empty, 0, 148, 44, 0),
    };

    [Theory]
    [InlineData(0, 0, 2, "Head")]       // above the first head is still the first head
    [InlineData(20, 0, 2, "Head")]      // a head: the end of its group
    [InlineData(45, 0, 0, "Member")]    // a member's upper half: before it
    [InlineData(60, 0, 1, "Member")]    // its lower half: after it
    [InlineData(80, 0, 1, "Member")]
    [InlineData(95, 0, 2, "Member")]
    [InlineData(105, 0, 2, "Member")]   // the strip under the last member is still the end of that group
    [InlineData(120, 1, 0, "Head")]
    [InlineData(160, 1, 0, "Empty")]
    [InlineData(200, 1, 0, "Empty")]    // a little under the last row is that row
    public void EveryHeightOfTheTreeHasOneLanding(double y, int group, int at, string on) =>
        Assert.Equal(new TreeDrop(group, at, System.Enum.Parse<TreeSlotKind>(on)), TreeLanding.At(Tree, y));

    [Fact]
    public void FarUnderTheTreeIsNowhereAndSoIsAnEmptyTree()
    {
        Assert.Null(TreeLanding.At(Tree, 148 + 44 + TreeLanding.Below + 1));
        Assert.Null(TreeLanding.At(new List<TreeSlot>(), 10));
    }

    [Fact]
    public void TheGapIsTakenBackOutAndOnItTheLandingStays()
    {
        Assert.Equal(50, TreeLanding.WithoutGap(50, 72, 30));     // above the gap: as it is
        Assert.Null(TreeLanding.WithoutGap(72, 72, 30));          // on the gap: stay
        Assert.Null(TreeLanding.WithoutGap(101, 72, 30));
        Assert.Equal(72, TreeLanding.WithoutGap(102, 72, 30));    // under it: up by its height
        Assert.Equal(50, TreeLanding.WithoutGap(50, 0, 0));       // no gap
        Assert.Equal(72, TreeLanding.TopWithoutGap(102, 72, 30));
        Assert.Equal(42, TreeLanding.TopWithoutGap(42, 72, 30));
    }

    /// <summary>
    /// The flicker this was written against: the gap opens, the rows under it
    /// move down, the pointer is now on another row, the landing moves, the gap
    /// closes - and round again. With the gap taken back out, a pointer held
    /// still keeps its landing at every height of the first group.
    /// </summary>
    [Fact]
    public void AStillPointerKeepsItsLandingOnceTheGapHasOpened()
    {
        const double gap = 30;
        for (double y = 42; y < 108; y += 0.5)
        {
            var first = TreeLanding.At(Tree, y);
            Assert.NotNull(first);
            Assert.Equal(TreeSlotKind.Member, first!.Value.On);

            // The gap opens at the top of the member it goes before, or under the last one.
            var gapTop = first.Value.At < 2 ? Tree[1 + first.Value.At].Top : Tree[2].Top + Tree[2].Height;
            var plain = TreeLanding.WithoutGap(y, gapTop, gap);
            var second = plain is { } height ? TreeLanding.At(Tree, height) : first;
            Assert.Equal(first, second);
        }
    }
}
