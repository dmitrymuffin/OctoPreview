using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace OctoPreview.Controls;

/// <summary>
/// One row of the navigator's tree: a group's head, a member, a pilot, a login
/// screen. Lighter under the pointer, and while it is the one picked, a shade
/// lighter still with the accent's bar down its left edge.
///
/// A press that was not on a control of the row's own - a key box, a switch,
/// a chip, a cross - picks it; Enter and Space do the same from the keyboard.
/// A group's head is edged in the accent while a dragged pilot would go to the
/// end of it - an edge drawn over the row, so nothing in it moves.
/// </summary>
public sealed class NavRow
{
    private readonly Border _bar;
    private readonly Border _edge;
    private bool _picked;
    private bool _dragging;

    public Border Root { get; }

    /// <summary>The grid the row's content sits in, for the caller to fill.</summary>
    public Grid Line { get; }

    /// <summary>Pressed, or Enter on it.</summary>
    public event Action? Picked;

    /// <summary>Pressed twice.</summary>
    public event Action? Doubled;

    public NavRow(double height, Thickness padding, string name)
    {
        Line = new Grid { Margin = padding };

        _bar = new Border
        {
            Width = 3,
            CornerRadius = new CornerRadius(2),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 6, 0, 6),
            Background = Brushes.Transparent,
            IsHitTestVisible = false,
        };
        _edge = new Border
        {
            CornerRadius = new CornerRadius(6),
            BorderBrush = Ui.Accent,
            BorderThickness = new Thickness(1.5),
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
        };

        var layers = new Grid();
        layers.Children.Add(Line);
        layers.Children.Add(_bar);
        layers.Children.Add(_edge);

        Root = new Border
        {
            Child = layers,
            Height = height,
            CornerRadius = new CornerRadius(6),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            Focusable = true,
            FocusVisualStyle = null,
            Margin = new Thickness(Ui.Gap2, 0, 2, 0),
        };
        AutomationProperties.SetName(Root, name);

        Root.MouseEnter += (_, _) => Paint();
        Root.MouseLeave += (_, _) => Paint();
        Root.MouseLeftButtonUp += (_, e) =>
        {
            if (OwnControl(e.OriginalSource)) return;
            Picked?.Invoke();
        };
        Root.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2 && !OwnControl(e.OriginalSource)) Doubled?.Invoke();
        };
        Root.KeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Space) || !ReferenceEquals(e.OriginalSource, Root)) return;
            e.Handled = true;
            Picked?.Invoke();
        };
    }

    /// <summary>A press on a control of the row's own is that control's, not a pick of the row.</summary>
    public static bool OwnControl(object? source) =>
        TreeWalk.Within<ButtonBase>(source) || TreeWalk.Within<GestureBox>(source);

    /// <summary>Lit while it is the row picked.</summary>
    public bool IsPicked
    {
        get => _picked;
        set { _picked = value; Paint(); }
    }

    internal bool IsDragging
    {
        get => _dragging;
        set
        {
            if (_dragging == value) return;
            _dragging = value;
            Paint();
        }
    }

    /// <summary>The whole row edged in the accent: what is dropped here goes to the end of it.</summary>
    public void ShowTarget(bool on) => _edge.Visibility = on ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Edged as the place a drag goes to.</summary>
    public bool IsTarget => _edge.Visibility == Visibility.Visible;

    private void Paint()
    {
        Root.Background = _dragging ? Ui.AccentWash
            : _picked ? Ui.RowPickedWash
            : Root.IsMouseOver ? Ui.RowHoverWash : Brushes.Transparent;
        _bar.Background = _picked || _dragging ? Ui.Accent : Brushes.Transparent;
    }
}
