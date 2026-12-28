using System;
using System.Collections.Generic;
using System.Windows;
using OctoPreview.Preview;
using Xunit;

namespace OctoPreview.Tests.Preview;

/// <summary>
/// The magnet, in numbers. Pure geometry, so it can be checked without a
/// screen - which is the whole reason it lives apart from the drag handler.
///
/// The one thing that is not obvious: a preview draws its border inside its own
/// rectangle, so two previews that merely touch leave two borders between the
/// mirrors. On a desk of twenty that is a column of pixels spent on nothing, so
/// butting up overlaps by one border - the two then land on each other. Not by
/// both: that would put one window's border over the other's picture, and the
/// highlight of the client in front would read as a line ruled across the
/// bottom of its neighbour.
/// </summary>
public sealed class SnapEngineTests
{
    private const double Border = 2;   // one frame, shared by both windows

    private static readonly Rect Anchor = new(100, 100, 160, 90);

    private static Point Snap(Rect moving, double bleed = 0) =>
        SnapEngine.Snap(moving, new[] { Anchor }, workArea: null, bleed: bleed);

    [Fact]
    public void ButtingUpLeavesNoGapBetweenThePictures()
    {
        // Dropped just to the right of the anchor, three pixels short of touching.
        var landing = Snap(new Rect(263, 100, 160, 90), Border);

        // Without the bleed it would land at 260, its frame beside the anchor's,
        // two borders of dead pixels between the pictures. With it the two
        // borders land on each other and neither covers any picture.
        Assert.Equal(Anchor.Right - Border, landing.X);
        Assert.Equal(100, landing.Y);
    }

    [Fact]
    public void TheSameHoldsUnderneath()
    {
        var landing = Snap(new Rect(100, 193, 160, 90), Border);

        Assert.Equal(Anchor.Bottom - Border, landing.Y);
        Assert.Equal(100, landing.X);
    }

    [Fact]
    public void LiningUpIsAboutEdgesOnOneLineAndIsNotMoved()
    {
        // Far enough below that nothing butts, near enough that the left edges
        // line up. That candidate has nothing to do with borders.
        var landing = Snap(new Rect(104, 400, 160, 90), Border);

        Assert.Equal(Anchor.Left, landing.X);
        Assert.Equal(400, landing.Y);
    }

    [Fact]
    public void TheScreensOwnEdgeIsNotOverlapped()
    {
        // A frame hanging off the side of the monitor is not a saved pixel.
        var work = new Rect(0, 0, 1920, 1080);
        var landing = SnapEngine.Snap(
            new Rect(6, 500, 160, 90), Array.Empty<Rect>(), work, bleed: Border);

        Assert.Equal(work.Left, landing.X);
    }

    [Fact]
    public void ARowBuiltOneWindowAtATimeStaysEven()
    {
        // The complaint the bleed could have caused: place five previews by
        // dragging each against the last, missing by a few pixels each time,
        // and see whether the row drifts. Every gap between pictures must be
        // one border, and the row must end where five windows overlapping by
        // one border each end - not a pixel further.
        const double w = 160, h = 90;

        var placed = new List<Rect> { new(100, 100, w, h) };

        for (var i = 1; i < 5; i++)
        {
            var last = placed[^1];

            // Dropped near the join, off by a different amount each time.
            var sloppy = new Rect(last.Right - Border + (i % 2 == 0 ? 3 : -4), 100 + (i % 3) - 1, w, h);
            var landing = SnapEngine.Snap(sloppy, placed, workArea: null, bleed: Border);

            placed.Add(new Rect(landing.X, landing.Y, w, h));
        }

        for (var i = 1; i < placed.Count; i++)
        {
            Assert.Equal(placed[i - 1].Right - Border, placed[i].Left);
            Assert.Equal(placed[0].Top, placed[i].Top);
        }

        Assert.Equal(100 + 5 * w - 4 * Border, placed[^1].Right);
    }

    [Fact]
    public void PullingAwayFromAMagnetDoesNotDragTheNeighbourWithIt()
    {
        // Far enough out that nothing holds it: the proposed position passes
        // through untouched, so a window let go beyond the threshold is where
        // the hand left it rather than where the magnet last had it.
        var anchor = new Rect(100, 100, 160, 90);
        var away = new Rect(anchor.Right + 40, 100, 160, 90);

        var landing = SnapEngine.Snap(away, new[] { anchor }, workArea: null, bleed: Border);

        Assert.Equal(away.X, landing.X);
    }

    [Fact]
    public void NothingNearMeansNothingMoves()
    {
        var loose = new Rect(800, 800, 160, 90);
        var landing = Snap(loose, Border);

        Assert.Equal(loose.X, landing.X);
        Assert.Equal(loose.Y, landing.Y);
    }

    [Fact]
    public void TheAxesAreSolvedApart()
    {
        // Butting on one axis while free on the other: the free one is untouched.
        var landing = Snap(new Rect(262, 437, 160, 90), Border);

        Assert.Equal(Anchor.Right - Border, landing.X);
        Assert.Equal(437, landing.Y);
    }
}
