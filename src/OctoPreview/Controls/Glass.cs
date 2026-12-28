using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace OctoPreview.Controls;

/// <summary>
/// The panes of the window - the menu, the pilot list, the blocks and the
/// settings groups - as glass over the tentacles (<see cref="Kraken"/>).
///
/// Only the parts of glass worth taking: what is behind is blurred, darkened
/// and drained of colour, so it reads as depth and not as a picture and the
/// text on top has nothing to fight; a hairline rim, a little brighter along
/// the top edge; corners rounder than a plain block's. No gloss, no bubbles.
///
/// There is no real blur behind a WPF element, and none is needed: the swarm
/// is our own picture, a few hundred dots across. The backdrop keeps a second,
/// frosted copy of it (blurred, dimmed, tinted - fractions of a millisecond),
/// and every pane shows the piece of that copy that lies under it. Each pane
/// has a brush of its own looking at its own rectangle, moved whenever the
/// layout moves it or a frame is drawn.
/// </summary>
public static class Glass
{
    public const double Radius = Ui.RadiusPanel;

    /// <summary>The rim: a hairline, lighter along the top as if lit from above.</summary>
    public static readonly Brush Rim = MakeRim();

    // Per thread, as WPF itself is: the window's panes and its backdrop all live
    // on its one thread; tests build theirs on threads of their own, side by side.
    [ThreadStatic] private static List<(Border Pane, ImageBrush Brush)>? _panes;
    [ThreadStatic] private static Kraken? _backdrop;
    private static List<(Border Pane, ImageBrush Brush)> Panes => _panes ??= new();

    /// <summary>Makes a border a pane of glass. Returns it, for building in one expression.</summary>
    public static Border Make(Border pane, double radius = Radius)
    {
        var brush = new ImageBrush { ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill, ImageSource = Mine(pane)?.Frost };
        pane.Background = brush;
        pane.BorderBrush = Rim;
        pane.BorderThickness = new Thickness(1);
        pane.CornerRadius = new CornerRadius(radius);

        pane.Loaded += (_, _) => { if (!Panes.Exists(p => ReferenceEquals(p.Pane, pane))) Panes.Add((pane, brush)); Place(pane, brush); };
        pane.Unloaded += (_, _) => Panes.RemoveAll(p => ReferenceEquals(p.Pane, pane));
        pane.SizeChanged += (_, _) => Place(pane, brush);
        return pane;
    }

    /// <summary>The backdrop the panes look through; set once by the window.</summary>
    internal static void Under(Kraken backdrop)
    {
        _backdrop = backdrop;
        backdrop.LayoutUpdated += (_, _) => PlaceAll();
    }

    /// <summary>The frosted copy was made anew (a new size); every pane takes it up.</summary>
    internal static void Refrosted()
    {
        foreach (var (pane, brush) in Panes) if (Mine(pane) is { } backdrop) brush.ImageSource = backdrop.Frost;
        PlaceAll();
    }

    internal static void PlaceAll()
    {
        foreach (var (pane, brush) in Panes) Place(pane, brush);
    }

    /// <summary>Points a pane's brush at the piece of the frosted swarm under it.</summary>
    private static void Place(Border pane, ImageBrush brush)
    {
        if (Mine(pane) is not { } backdrop || !pane.IsVisible || pane.ActualWidth < 1 || !ReferenceEquals(pane.Background, brush)) return;
        // The swarm is beside the page in the window, not above it: measured
        // through what both stand in. A pane in a popup has no swarm under it.
        if (backdrop.FindCommonVisualAncestor(pane) is null) return;

        // A pane built before the swarm had its first size - a page not yet
        // opened - takes up the frosted copy the first time it is placed.
        if (!ReferenceEquals(brush.ImageSource, backdrop.Frost)) brush.ImageSource = backdrop.Frost;

        var at = pane.TransformToVisual(backdrop).Transform(new Point(0, 0));
        var box = backdrop.ToDots(new Rect(at, new Size(pane.ActualWidth, pane.ActualHeight)));
        if (brush.Viewbox != box) brush.Viewbox = box;
    }

    /// <summary>The backdrop, if it lives on the same thread as the pane - a window's panes always do; a test's may not.</summary>
    private static Kraken? Mine(Border pane) => _backdrop is { } backdrop && backdrop.Dispatcher == pane.Dispatcher ? backdrop : null;

    private static Brush MakeRim()
    {
        var rim = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        rim.GradientStops.Add(new GradientStop(Color.FromArgb(40, 255, 255, 255), 0));
        rim.GradientStops.Add(new GradientStop(Color.FromArgb(19, 255, 255, 255), 0.12));
        rim.GradientStops.Add(new GradientStop(Color.FromArgb(17, 255, 255, 255), 1));
        rim.Freeze();
        return rim;
    }
}
