using System;
using System.Windows;
using OctoPreview.Config;

namespace OctoPreview.Preview;

/// <summary>
/// The geometry of previews nobody has arranged: where the n-th one of a stack
/// stands, and where a remembered place goes when the desktop it was saved on
/// is not the desktop any more.
///
/// Arithmetic only - the screen is handed in, so the same numbers come out on a
/// laptop, on a 3440-wide monitor and in a test.
/// </summary>
public static class StackLayout
{
    /// <summary>The space between two previews in the stack.</summary>
    public const double Gap = 10;

    /// <summary>The space between the stack and the edge of the screen it sits against.</summary>
    public const double Edge = 12;

    /// <summary>
    /// Where the n-th of <paramref name="count"/> loose previews goes. The flow
    /// says whether they line up in a row or a column and wrap when the edge is
    /// reached. The block they make is set against the anchor's edge or corner
    /// of the work area - or starts at <paramref name="origin"/> when one is
    /// given - and inside the block the order is always reading order, left to
    /// right and top to bottom, whichever edge it hugs.
    /// </summary>
    /// <param name="width">The width of the widest preview in the stack; every slot is that wide.</param>
    /// <param name="height">The height of the tallest.</param>
    /// <param name="work">The work area of the monitor the stack lives on.</param>
    public static Point Slot(int index, int count, double width, double height, Point? origin,
                             PreviewFlow flow, PreviewAnchor anchor, Rect work)
    {
        var stepX = width + Gap;
        var stepY = height + Gap;

        // Room along the flow before it wraps: the work area less its margins,
        // or what is left between a custom origin and the far edge.
        var room = flow == PreviewFlow.Row
            ? (origin is { } ox ? work.Right - Edge - ox.X : work.Width - 2 * Edge)
            : (origin is { } oy ? work.Bottom - Edge - oy.Y : work.Height - 2 * Edge);

        var perLine = Math.Max(1, (int)((room + Gap) / (flow == PreviewFlow.Row ? stepX : stepY)));

        var along = index % perLine;
        var across = index / perLine;
        var lineLength = Math.Min(count, perLine);
        var lines = (count + perLine - 1) / perLine;

        var (col, row) = flow == PreviewFlow.Row ? (along, across) : (across, along);
        var (cols, rows) = flow == PreviewFlow.Row ? (lineLength, lines) : (lines, lineLength);

        var blockWidth = cols * stepX - Gap;
        var blockHeight = rows * stepY - Gap;

        double left, top;
        if (origin is { } o)
        {
            left = o.X;
            top = o.Y;
        }
        else
        {
            var right = anchor is PreviewAnchor.TopRight or PreviewAnchor.MiddleRight or PreviewAnchor.BottomRight;
            var bottom = anchor is PreviewAnchor.BottomLeft or PreviewAnchor.BottomCentre or PreviewAnchor.BottomRight;
            var centreX = anchor is PreviewAnchor.TopCentre or PreviewAnchor.BottomCentre;
            var centreY = anchor is PreviewAnchor.MiddleLeft or PreviewAnchor.MiddleRight;

            left = centreX ? work.Left + (work.Width - blockWidth) / 2
                 : right   ? work.Right - Edge - blockWidth
                 :           work.Left + Edge;

            top = centreY ? work.Top + (work.Height - blockHeight) / 2
                : bottom  ? work.Bottom - Edge - blockHeight
                :           work.Top + Edge;
        }

        return new Point(left + col * stepX, top + row * stepY);
    }

    /// <summary>
    /// A remembered place, brought back onto the desktop if the desktop has
    /// changed under it.
    ///
    /// A layout saved with a second monitor attached is saved in coordinates
    /// that monitor owned; unplug it and those previews are at -1800, where
    /// nothing can reach them - not the mouse, not a drag, not the settings
    /// screen. Nothing else moves: a preview that is merely near an edge, or
    /// on a screen at a negative coordinate, is exactly where its owner put it.
    ///
    /// Judged against the whole virtual desktop rather than one monitor's work
    /// area, and in the same units the window uses, so a desk with a portrait
    /// screen to the left of the main one is left alone.
    /// </summary>
    /// <param name="width">The window's width; a window that has none yet is taken as a small preview.</param>
    /// <param name="desktop">The rectangle every monitor fits in.</param>
    public static Point OnScreen(Point saved, double width, double height, Rect desktop)
    {
        if (width  is not > 0) width  = 160;
        if (height is not > 0) height = 90;

        // Enough of it to grab with a mouse. A preview hanging off an edge on
        // purpose is not the case this is for.
        const double Grip = 40;

        var visible = saved.X + width  > desktop.Left + Grip && saved.X < desktop.Right  - Grip
                   && saved.Y + height > desktop.Top  + Grip && saved.Y < desktop.Bottom - Grip;

        if (visible) return saved;

        return new Point(
            Math.Clamp(saved.X, desktop.Left, Math.Max(desktop.Left, desktop.Right  - width)),
            Math.Clamp(saved.Y, desktop.Top,  Math.Max(desktop.Top,  desktop.Bottom - height)));
    }
}
