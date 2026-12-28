using System;
using System.Linq;
using System.Windows;
using OctoPreview.Config;
using OctoPreview.Preview;
using Xunit;

namespace OctoPreview.Tests.Preview;

/// <summary>
/// Where a preview with no place of its own stands.
///
/// The promise to the player is the one they asked for in those words: the
/// block hugs the corner they picked on the 3x3 schematic, and inside the block
/// the order is always reading order - left to right, top to bottom - whichever
/// edge it hugs and whichever way it flows. The numbers here are derived from
/// the work area rather than written down, so the tests mean the same thing on
/// a laptop and on a 3440-wide monitor.
/// </summary>
public sealed class StackGeometryTests
{
    private const double Gap = StackLayout.Gap, Edge = StackLayout.Edge;
    private const double W = 300, H = 180;

    /// <summary>The points the stack would put <paramref name="count"/> previews at, on this machine's work area.</summary>
    private static Point[] Places(PreviewFlow flow, PreviewAnchor anchor, int count, Point? origin = null)
    {
        var work = Work();
        return Enumerable.Range(0, count)
            .Select(i => StackLayout.Slot(i, count, W, H, origin, flow, anchor, work))
            .ToArray();
    }

    private static Rect Work()
    {
        Rect work = default;
        Sta.Run(() => work = SystemParameters.WorkArea);
        return work;
    }

    [Theory]
    [InlineData(PreviewAnchor.TopLeft)]
    [InlineData(PreviewAnchor.TopCentre)]
    [InlineData(PreviewAnchor.TopRight)]
    [InlineData(PreviewAnchor.MiddleLeft)]
    [InlineData(PreviewAnchor.MiddleRight)]
    [InlineData(PreviewAnchor.BottomLeft)]
    [InlineData(PreviewAnchor.BottomCentre)]
    [InlineData(PreviewAnchor.BottomRight)]
    public void AShortRowRunsLeftToRightOnOneLine(PreviewAnchor anchor)
    {
        var places = Places(PreviewFlow.Row, anchor, 3);

        Assert.Equal(3, places.Length);
        Assert.All(places, p => Assert.Equal(places[0].Y, p.Y));
        Assert.Equal(places[0].X + W + Gap, places[1].X);
        Assert.Equal(places[1].X + W + Gap, places[2].X);
    }

    [Theory]
    [InlineData(PreviewAnchor.TopLeft)]
    [InlineData(PreviewAnchor.MiddleRight)]
    [InlineData(PreviewAnchor.BottomCentre)]
    public void AShortColumnRunsTopToBottomOnOneLine(PreviewAnchor anchor)
    {
        var places = Places(PreviewFlow.Column, anchor, 3);

        Assert.All(places, p => Assert.Equal(places[0].X, p.X));
        Assert.Equal(places[0].Y + H + Gap, places[1].Y);
        Assert.Equal(places[1].Y + H + Gap, places[2].Y);
    }

    [Fact]
    public void EachAnchorPutsTheBlockAgainstItsOwnEdge()
    {
        var work = Work();
        var block = 3 * (W + Gap) - Gap;

        Assert.Equal(work.Left + Edge, Places(PreviewFlow.Row, PreviewAnchor.TopLeft, 3)[0].X, 3);
        Assert.Equal(work.Top + Edge, Places(PreviewFlow.Row, PreviewAnchor.TopLeft, 3)[0].Y, 3);

        Assert.Equal(work.Left + (work.Width - block) / 2, Places(PreviewFlow.Row, PreviewAnchor.TopCentre, 3)[0].X, 3);

        var right = Places(PreviewFlow.Row, PreviewAnchor.TopRight, 3);
        Assert.Equal(work.Right - Edge, right[^1].X + W, 3);

        var bottom = Places(PreviewFlow.Row, PreviewAnchor.BottomCentre, 3);
        Assert.Equal(work.Bottom - Edge, bottom[0].Y + H, 3);

        var middle = Places(PreviewFlow.Column, PreviewAnchor.MiddleLeft, 3);
        var tall = 3 * (H + Gap) - Gap;
        Assert.Equal(work.Top + (work.Height - tall) / 2, middle[0].Y, 3);
    }

    [Fact]
    public void ALongRowWrapsAndTheLastLineStillHugsTheChosenEdge()
    {
        var work = Work();
        var perLine = Math.Max(1, (int)((work.Width - 2 * Edge + Gap) / (W + Gap)));
        var count = perLine + 3;

        var places = Places(PreviewFlow.Row, PreviewAnchor.BottomRight, count);

        // Reading order across the wrap: the first line fills up, then the next
        // one starts back at the left of the block.
        Assert.Equal(places[0].Y, places[perLine - 1].Y);
        Assert.True(places[perLine].Y > places[0].Y);
        Assert.Equal(places[0].X, places[perLine].X, 3);

        // Two lines, and it is the lower one that sits on the bottom margin.
        Assert.Equal(work.Bottom - Edge, places[^1].Y + H, 3);
    }

    [Fact]
    public void ACustomOriginPutsTheFirstPreviewExactlyWhereItWasDropped()
    {
        var origin = new Point(500, 300);
        var places = Places(PreviewFlow.Row, PreviewAnchor.Custom, 3, origin);

        Assert.Equal(origin, places[0]);
        Assert.Equal(origin.X + W + Gap, places[1].X);
        Assert.Equal(origin.Y, places[1].Y);
    }

    [Fact]
    public void ACustomOriginNearTheRightEdgeWrapsAgainstIt()
    {
        var work = Work();

        // Room for exactly two before the edge, so the third has to go under the first.
        var origin = new Point(work.Right - Edge - (2 * (W + Gap) - Gap), 300);
        var places = Places(PreviewFlow.Row, PreviewAnchor.Custom, 4, origin);

        Assert.Equal(origin, places[0]);
        Assert.Equal(origin.Y, places[1].Y);
        Assert.Equal(origin.X, places[2].X, 3);
        Assert.Equal(origin.Y + H + Gap, places[2].Y, 3);
        Assert.Equal(places[2].Y, places[3].Y);
    }

    [Fact]
    public void ARememberedPlaceComesBackOntoTheDesktopOnlyWhenNothingOfItCanBeGrabbed()
    {
        var desktop = new Rect(0, 0, 2560, 1440);

        // On the desk, near an edge, or hanging a little off one: left alone.
        Assert.Equal(new Point(100, 100), StackLayout.OnScreen(new Point(100, 100), W, H, desktop));
        Assert.Equal(new Point(-200, 100), StackLayout.OnScreen(new Point(-200, 100), W, H, desktop));

        // On a monitor that is not there any more: brought to the nearest edge.
        Assert.Equal(new Point(0, 100), StackLayout.OnScreen(new Point(-1800, 100), W, H, desktop));
        Assert.Equal(new Point(2560 - W, 1440 - H), StackLayout.OnScreen(new Point(4000, 3000), W, H, desktop));

        // A window with no size yet is judged as a small preview, not as nothing.
        Assert.Equal(new Point(0, 100), StackLayout.OnScreen(new Point(-1800, 100), double.NaN, double.NaN, desktop));
    }
}
