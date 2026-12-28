using System;
using System.Collections.Generic;
using System.Windows;

namespace OctoPreview.Preview;

/// <summary>
/// Magnetic alignment for dragged previews.
///
/// Pure geometry on purpose: no windows, no DWM, no DPI. That keeps it verifiable
/// on its own, and keeps the drag handler free of arithmetic.
///
/// Each axis is solved independently, so a preview can snap flush against a
/// neighbour horizontally while still moving freely up and down. Both kinds of
/// magnet are offered at once:
///
///   * butting up   - my picture meets your picture, so previews tile
///   * lining up    - my left edge meets your left edge, so a column stays straight
///
/// The nearest candidate under the threshold wins; if nothing is near, the
/// position passes through untouched.
/// </summary>
public static class SnapEngine
{
    /// <summary>Pull distance. Small enough to stay out of the way of a deliberate drag.</summary>
    public const double DefaultThreshold = 12;

    /// <summary>
    /// Returns where <paramref name="moving"/> should actually land.
    /// </summary>
    /// <param name="moving">Proposed rectangle, before snapping.</param>
    /// <param name="neighbours">Other previews to snap against.</param>
    /// <param name="workArea">Screen edges to snap against, or null to ignore them.</param>
    /// <param name="threshold">Pull distance.</param>
    /// <param name="bleed">
    /// How far two previews overlap when they butt up, so it is the pictures
    /// that meet and not the windows around them. A preview draws a border
    /// inside its own rectangle, so previews that merely touch leave two
    /// borders' worth of dead pixels between the mirrors - on a desk of twenty
    /// previews that is a column of them wasted.
    ///
    /// One border, not two: overlapping by both puts a window's border over its
    /// neighbour's picture, and the highlight of the client in front then looks
    /// like a line ruled across the bottom of the window above it. One border
    /// lands on the other and covers nothing.
    ///
    /// Only the butting candidates use it. Lining up is about edges being on
    /// one line, which is true of the windows and the pictures alike, and the
    /// screen's own edges are not a neighbour to overlap - a frame hanging off
    /// the side of the monitor is not a saved pixel.
    /// </param>
    public static Point Snap(
        Rect moving,
        IReadOnlyList<Rect> neighbours,
        Rect? workArea = null,
        double threshold = DefaultThreshold,
        double bleed = 0)
    {
        double? bestDx = null, bestDy = null;

        foreach (var other in neighbours)
        {
            // Butt up against it, then line up with it.
            Consider(ref bestDx, other.Right - bleed - moving.Left,  threshold);
            Consider(ref bestDx, other.Left  + bleed - moving.Right, threshold);
            Consider(ref bestDx, other.Left  - moving.Left,  threshold);
            Consider(ref bestDx, other.Right - moving.Right, threshold);

            Consider(ref bestDy, other.Bottom - bleed - moving.Top,    threshold);
            Consider(ref bestDy, other.Top    + bleed - moving.Bottom, threshold);
            Consider(ref bestDy, other.Top    - moving.Top,    threshold);
            Consider(ref bestDy, other.Bottom - moving.Bottom, threshold);
        }

        if (workArea is { } area)
        {
            Consider(ref bestDx, area.Left  - moving.Left,  threshold);
            Consider(ref bestDx, area.Right - moving.Right, threshold);
            Consider(ref bestDy, area.Top    - moving.Top,    threshold);
            Consider(ref bestDy, area.Bottom - moving.Bottom, threshold);
        }

        return new Point(
            moving.X + (bestDx ?? 0),
            moving.Y + (bestDy ?? 0));
    }

    private static void Consider(ref double? best, double delta, double threshold)
    {
        if (Math.Abs(delta) > threshold) return;
        if (best is { } current && Math.Abs(current) <= Math.Abs(delta)) return;
        best = delta;
    }
}
