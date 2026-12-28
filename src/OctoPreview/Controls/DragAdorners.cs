using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using OctoPreview.Localization;

namespace OctoPreview.Controls;

/// <summary>A preview of the dragged pilots that follows the pointer.</summary>
internal sealed class GhostAdorner : Adorner
{
    private readonly VisualCollection _children;
    private readonly Border _ghost;
    private Point _at;

    public GhostAdorner(UIElement adorned, IReadOnlyList<FrameworkElement> sources) : base(adorned)
    {
        var rows = new StackPanel();
        if (sources.Count > 1)
        {
            rows.Children.Add(new TextBlock
            {
                Text = L.T("PilotsCount", sources.Count),
                Foreground = Ui.Ink,
                Margin = new Thickness(Ui.Gap2),
                FontWeight = FontWeights.SemiBold,
            });
        }
        foreach (var source in sources.Take(3))
        {
            rows.Children.Add(new Rectangle
            {
                Width = source.ActualWidth,
                Height = source.ActualHeight,
                Fill = new VisualBrush(source),
            });
        }
        _ghost = new Border
        {
            Child = rows,
            Background = Ui.PageFill,
            BorderBrush = Ui.Accent,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Opacity = 0.92,
            Effect = new DropShadowEffect
            {
                BlurRadius = 12,
                ShadowDepth = 3,
                Opacity = 0.55,
                Color = Colors.Black,
            },
        };

        // The child collection must exist before any inherited dependency
        // property is set. Assigning IsHitTestVisible makes WPF walk this
        // adorner's visual children, which calls VisualChildrenCount - and if
        // that runs first, the field it reads is still null and the whole drag
        // dies with a NullReferenceException.
        _children = new VisualCollection(this) { _ghost };

        IsHitTestVisible = false;
    }

    public void MoveTo(Point at)
    {
        _at = at;
        InvalidateArrange();
    }

    protected override int VisualChildrenCount => _children.Count;
    protected override Visual GetVisualChild(int index) => _children[index];

    protected override Size MeasureOverride(Size constraint)
    {
        _ghost.Measure(constraint);
        return _ghost.DesiredSize;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var size = _ghost.DesiredSize;
        var top = Math.Max(0, Math.Min(_at.Y - 12, AdornedElement.RenderSize.Height - size.Height));
        _ghost.Arrange(new Rect(new Point(_at.X + 10, top), size));
        return finalSize;
    }
}
