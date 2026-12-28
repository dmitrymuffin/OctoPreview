using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace OctoPreview.Controls;

/// <summary>
/// Blocks in as many columns as the width holds - one on a narrow window, two
/// on a usual one, three on a wide screen - each block going under the column
/// that is shortest so far, in the order given. A page of settings in one long
/// column left most of a wide window empty; two fixed columns broke on a
/// narrow one.
/// </summary>
public sealed class BlockColumns : Panel
{
    /// <summary>How narrow a column may get before there is one fewer.</summary>
    public double ColumnWidth { get; set; } = 440;

    /// <summary>The space between columns and between blocks.</summary>
    public double Gap { get; set; } = Ui.Gap3;

    /// <summary>At most this many columns, however wide.</summary>
    public int MaxColumns { get; set; } = 3;

    /// <summary>
    /// A block that takes the whole width - a row of totals, a chart, a wide
    /// table - under every column so far; the columns start again under it.
    /// </summary>
    public static readonly DependencyProperty SpanProperty = DependencyProperty.RegisterAttached(
        "Span", typeof(bool), typeof(BlockColumns), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    public static void SetSpan(UIElement element, bool value) => element.SetValue(SpanProperty, value);
    public static bool GetSpan(UIElement element) => (bool)element.GetValue(SpanProperty);

    private int Columns(double width) =>
        double.IsInfinity(width) ? 1 : Math.Clamp((int)((width + Gap) / (ColumnWidth + Gap)), 1, MaxColumns);

    private double Cell(double width, int columns) => (width - Gap * (columns - 1)) / columns;

    protected override Size MeasureOverride(Size available)
    {
        var columns = Columns(available.Width);
        var cell = double.IsInfinity(available.Width) ? ColumnWidth : Cell(available.Width, columns);
        var heights = new double[columns];
        foreach (UIElement child in InternalChildren)
        {
            var span = GetSpan(child);
            child.Measure(new Size(span && !double.IsInfinity(available.Width) ? available.Width : cell, double.PositiveInfinity));
            if (child.Visibility == Visibility.Collapsed) continue;
            if (span)
            {
                var below = heights.Max() + child.DesiredSize.Height + Gap;
                Array.Fill(heights, below);
                continue;
            }
            var shortest = Array.IndexOf(heights, heights.Min());
            heights[shortest] += child.DesiredSize.Height + Gap;
        }
        var width = double.IsInfinity(available.Width) ? cell : available.Width;
        return new Size(width, Math.Max(0, heights.Max() - Gap));
    }

    protected override Size ArrangeOverride(Size final)
    {
        var columns = Columns(final.Width);
        var cell = Cell(final.Width, columns);
        var heights = new double[columns];
        foreach (UIElement child in InternalChildren)
        {
            if (child.Visibility == Visibility.Collapsed) { child.Arrange(new Rect()); continue; }
            if (GetSpan(child))
            {
                var top = heights.Max();
                child.Arrange(new Rect(0, top, final.Width, child.DesiredSize.Height));
                Array.Fill(heights, top + child.DesiredSize.Height + Gap);
                continue;
            }
            var shortest = Array.IndexOf(heights, heights.Min());
            child.Arrange(new Rect(shortest * (cell + Gap), heights[shortest], cell, child.DesiredSize.Height));
            heights[shortest] += child.DesiredSize.Height + Gap;
        }
        return final;
    }
}
