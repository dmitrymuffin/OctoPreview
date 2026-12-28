using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace OctoPreview.Controls;

/// <summary>
/// Chips on one line while they fit; when they do not, an even grid of
/// equal cells - two by two for four - and one under another when even two
/// will not go. A wrap panel broke them wherever the width ran out: three on
/// the first line and one alone on the second.
/// </summary>
public sealed class ChipRow : Panel
{
    private int _columns;
    private bool _natural;

    protected override Size MeasureOverride(Size available)
    {
        var count = InternalChildren.Count;
        if (count == 0) return default;

        foreach (UIElement child in InternalChildren) child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var widest = InternalChildren.Cast<UIElement>().Max(c => c.DesiredSize.Width);
        var tallest = InternalChildren.Cast<UIElement>().Max(c => c.DesiredSize.Height);
        var whole = InternalChildren.Cast<UIElement>().Sum(c => c.DesiredSize.Width);

        if (double.IsInfinity(available.Width) || whole <= available.Width)
        {
            _natural = true;
            _columns = count;
            return new Size(whole, tallest);
        }

        // The most columns that hold the widest chip and leave no row ragged
        // where it can be helped: of the counts that fit, one that divides the
        // chips evenly comes first.
        _natural = false;
        var fit = Math.Max(1, Math.Min(count, (int)(available.Width / widest)));
        _columns = Enumerable.Range(1, fit).Reverse().FirstOrDefault(c => count % c == 0, fit);
        var rows = (int)Math.Ceiling(count / (double)_columns);
        return new Size(available.Width, rows * tallest);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var count = InternalChildren.Count;
        if (count == 0) return final;
        var tallest = InternalChildren.Cast<UIElement>().Max(c => c.DesiredSize.Height);

        if (_natural)
        {
            var x = 0.0;
            foreach (UIElement child in InternalChildren)
            {
                child.Arrange(new Rect(x, 0, child.DesiredSize.Width, tallest));
                x += child.DesiredSize.Width;
            }
            return final;
        }

        var cell = final.Width / _columns;
        for (var i = 0; i < count; i++)
            InternalChildren[i].Arrange(new Rect(i % _columns * cell, i / _columns * tallest, cell, tallest));
        return final;
    }
}
