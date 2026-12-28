using System;
using System.Collections.Generic;
using System.Linq;
using OctoPreview.Config;
using OctoPreview.Preview;
using Xunit;

namespace OctoPreview.Tests.Preview;

/// <summary>
/// Rule 2 of the four: a preview stands in its own saved place, and failing
/// that in the stack.
///
/// No windows here, and that is the point. The arithmetic used to live inside
/// the routine that also measured windows and moved them, so the only way to
/// ask "why is this preview here" was to run the tool and look at the screen.
/// </summary>
public sealed class PlacementPolicyTests
{
    private static PlacementSubject Pilot(int handle, bool placed = false, bool dragging = false) =>
        new(new IntPtr(handle), placed, dragging, null);

    private static PlacementSubject Blank(int handle, int number, bool placed = false, bool dragging = false) =>
        new(new IntPtr(handle), placed, dragging, number);

    private static Dictionary<string, PreviewPlacement> Saved(params (int Number, double X, double Y)[] places) =>
        places.ToDictionary(p => p.Number.ToString(),
                            p => new PreviewPlacement { Left = p.X, Top = p.Y });

    private static readonly Dictionary<string, PreviewPlacement> Nothing = new();

    [Fact]
    public void APreviewBeingDraggedIsLeftAlone()
    {
        var decisions = PlacementPolicy.Decide(new[] { Pilot(1, dragging: true) }, false, Nothing);

        Assert.Equal(PlacementSource.Dragging, decisions[0].Source);
    }

    [Fact]
    public void APreviewWithAPlaceOfItsOwnKeepsIt()
    {
        var decisions = PlacementPolicy.Decide(new[] { Pilot(1, placed: true) }, false, Nothing);

        Assert.Equal(PlacementSource.OwnPlace, decisions[0].Source);
    }

    [Fact]
    public void TheAnchoredStackIsOneBlockCountedOverTheLooseOnesOnly()
    {
        var decisions = PlacementPolicy.Decide(
            new[] { Pilot(1), Pilot(2, placed: true), Pilot(3), Pilot(4, dragging: true), Pilot(5) },
            customStack: false, Nothing);

        var stacked = decisions.Where(d => d.Source == PlacementSource.AnchorSlot).ToList();

        // Three loose previews make a block of three, numbered from zero, and
        // the two that were arranged or held do not take up a slot in it.
        Assert.Equal(3, stacked.Count);
        Assert.Equal(new[] { 0, 1, 2 }, stacked.Select(d => d.Index));
        Assert.All(stacked, d => Assert.Equal(3, d.Count));
    }

    [Fact]
    public void ANamelessWindowTakesTheSlotItsNumberSays()
    {
        var decisions = PlacementPolicy.Decide(
            new[] { Blank(1, 1), Blank(2, 2), Blank(3, 3) }, customStack: true, Nothing);

        Assert.All(decisions, d => Assert.Equal(PlacementSource.CustomSlot, d.Source));
        Assert.Equal(new[] { 0, 1, 2 }, decisions.Select(d => d.Index));
    }

    [Fact]
    public void OneDraggedAsideLeavesAGapInsteadOfPullingTheRestAlong()
    {
        // Window 2 has been put somewhere of its own. One and three must stay
        // in slots one and three - the whole reason the number decides the
        // slot rather than the position in the list.
        var decisions = PlacementPolicy.Decide(
            new[] { Blank(1, 1), Blank(2, 2, placed: true), Blank(3, 3) },
            customStack: true, Nothing);

        Assert.Equal(PlacementSource.CustomSlot, decisions[0].Source);
        Assert.Equal(0, decisions[0].Index);

        Assert.Equal(PlacementSource.OwnPlace, decisions[1].Source);

        Assert.Equal(PlacementSource.CustomSlot, decisions[2].Source);
        Assert.Equal(2, decisions[2].Index);
    }

    [Fact]
    public void ANumberWithAPlaceSavedForItGoesStraightThere()
    {
        var decisions = PlacementPolicy.Decide(
            new[] { Blank(1, 1), Blank(2, 2), Blank(3, 3) },
            customStack: true, Saved((2, 640, 480)));

        Assert.Equal(PlacementSource.CustomSlot, decisions[0].Source);

        Assert.Equal(PlacementSource.SavedNumber, decisions[1].Source);
        Assert.Equal(640, decisions[1].At.X);
        Assert.Equal(480, decisions[1].At.Y);

        Assert.Equal(PlacementSource.CustomSlot, decisions[2].Source);
        Assert.Equal(2, decisions[2].Index);
    }

    [Fact]
    public void APilotNobodyArrangedQueuesUpAfterTheLastNumber()
    {
        var decisions = PlacementPolicy.Decide(
            new[] { Blank(1, 1), Blank(2, 2), Pilot(3), Pilot(4) },
            customStack: true, Nothing);

        Assert.Equal(new[] { 0, 1, 2, 3 }, decisions.Select(d => d.Index));
        Assert.All(decisions, d => Assert.Equal(PlacementSource.CustomSlot, d.Source));
    }

    [Fact]
    public void TheNumbersAreReservedEvenWhenTheirWindowsHaveBeenArranged()
    {
        // Both login screens were dragged somewhere. The pilot still queues up
        // after them rather than stealing slot one: the numbers belong to the
        // login screens whether or not any of them has been moved.
        var decisions = PlacementPolicy.Decide(
            new[] { Blank(1, 1, placed: true), Blank(2, 2, placed: true), Pilot(3) },
            customStack: true, Nothing);

        Assert.Equal(PlacementSource.OwnPlace, decisions[0].Source);
        Assert.Equal(PlacementSource.OwnPlace, decisions[1].Source);

        Assert.Equal(PlacementSource.CustomSlot, decisions[2].Source);
        Assert.Equal(2, decisions[2].Index);
    }

    [Fact]
    public void ADraggingWindowStillHoldsItsNumber()
    {
        var decisions = PlacementPolicy.Decide(
            new[] { Blank(1, 1, dragging: true), Pilot(2) }, customStack: true, Nothing);

        Assert.Equal(PlacementSource.Dragging, decisions[0].Source);
        Assert.Equal(1, decisions[1].Index);
    }

    [Fact]
    public void NothingLooseMeansNoDecisionsThatMoveAnything()
    {
        var decisions = PlacementPolicy.Decide(
            new[] { Pilot(1, placed: true), Blank(2, 1, dragging: true) }, customStack: true, Nothing);

        Assert.DoesNotContain(decisions, d => d.Source is
            PlacementSource.AnchorSlot or PlacementSource.CustomSlot or PlacementSource.SavedNumber);
    }

    [Fact]
    public void OneDecisionComesBackForEverySubjectInOrder()
    {
        var subjects = new[] { Pilot(1), Blank(2, 1), Pilot(3, placed: true), Blank(4, 2, dragging: true) };

        var decisions = PlacementPolicy.Decide(subjects, customStack: true, Nothing);

        Assert.Equal(subjects.Length, decisions.Count);
        Assert.Equal(PlacementSource.OwnPlace, decisions[2].Source);
        Assert.Equal(PlacementSource.Dragging, decisions[3].Source);
    }
}
