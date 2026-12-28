using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using OctoPreview.Config;
using OctoPreview.Input;
using OctoPreview.Localization;

namespace OctoPreview.Controls;

/// <summary>
/// The clients nobody has logged into yet: their keys, the same in every
/// profile, and where they - and every preview with no place of its own - go,
/// which is the profile's: the direction of the stack and its corner.
/// </summary>
public sealed partial class PreviewsPanel
{
    /// <summary>Repaints the direction and the corner from the settings, after a drag changed them.</summary>
    private Action? _paintPlacement;

    private UIElement LoginBlock()
    {
        var settings = _config.Preview;

        // --- the keys: back and forward through them, as a group's ---
        var keys = new StackPanel();
        var next = new GestureBox { Gesture = Gesture.Parse(settings.BlankNext) };
        AutomationProperties.SetAutomationId(next, "login.next");
        AutomationProperties.SetName(next, L.T("Forward"));
        next.GestureChanged += g => { settings.BlankNext = g.IsEmpty ? null : g.ToString(); _save(); GesturesChanged?.Invoke(); };
        keys.Children.Add(Ui.LabelRow(L.T("ForwardLower"), next));

        var previous = new GestureBox { Gesture = Gesture.Parse(settings.BlankPrevious) };
        AutomationProperties.SetAutomationId(previous, "login.previous");
        AutomationProperties.SetName(previous, L.T("Back"));
        previous.GestureChanged += g => { settings.BlankPrevious = g.IsEmpty ? null : g.ToString(); _save(); GesturesChanged?.Invoke(); };
        keys.Children.Add(Ui.LabelRow(L.T("BackLower"), previous));

        // --- where they go ---
        var place = new StackPanel();
        var (flows, flowChoices) = Ui.Segments("new-preview-flow",
            (L.T("FlowRow"), settings.NewPreviewFlow == PreviewFlow.Row),
            (L.T("FlowColumn"), settings.NewPreviewFlow == PreviewFlow.Column));
        var flowOf = new[] { PreviewFlow.Row, PreviewFlow.Column };
        for (var i = 0; i < flowChoices.Count; i++)
        {
            var picked = flowOf[i];
            flowChoices[i].Checked += (_, _) =>
            {
                if (_syncing) return;
                settings.NewPreviewFlow = picked;
                _save();
                GesturesChanged?.Invoke();
            };
        }
        place.Children.Add(Ui.LabelRow(L.T("FlowLower"), flows));

        // The corner: a little screen of nine cells, one lit; the middle one is
        // "wherever you put them".
        var grid = new UniformGrid { Rows = 3, Columns = 3 };
        var cells = new List<(Border Cell, PreviewAnchor Anchor)>();
        var where = new TextBlock { Foreground = Ui.Ink, FontSize = Ui.BodySize };
        var back = SmallButton(L.T("BackToStackButton"), "login.back-to-stack");
        back.Margin = new Thickness(0, Ui.Gap2, 0, 0);
        back.Click += (_, _) =>
        {
            ReturnToStackRequested?.Invoke();
            _paintPlacement?.Invoke();
        };

        void Paint()
        {
            foreach (var (cell, anchor) in cells)
            {
                var on = settings.NewPreviewAnchor == anchor;
                cell.Background = on ? Ui.AccentTint(30) : Ui.BlockWash;
                cell.BorderBrush = on ? Ui.Accent : Ui.Hairline;
                if (cell.Child is Border mark) mark.Background = on ? Ui.Accent : Ui.Sleeping;
            }
            var custom = settings.NewPreviewAnchor == PreviewAnchor.Custom;
            where.Text = L.T("Anchor" + settings.NewPreviewAnchor);
            back.Visibility = custom ? Visibility.Visible : Visibility.Collapsed;

            _syncing = true;
            try { for (var i = 0; i < flowChoices.Count; i++) flowChoices[i].IsChecked = settings.NewPreviewFlow == flowOf[i]; }
            finally { _syncing = false; }
        }

        foreach (var anchor in Enum.GetValues<PreviewAnchor>())
        {
            var name = anchor.ToString();
            var mark = new Border
            {
                Width = anchor == PreviewAnchor.Custom ? 12 : 10,
                Height = anchor == PreviewAnchor.Custom ? 8 : 6,
                CornerRadius = new CornerRadius(1.5),
                HorizontalAlignment = name.EndsWith("Left") ? HorizontalAlignment.Left : name.EndsWith("Right") ? HorizontalAlignment.Right : HorizontalAlignment.Center,
                VerticalAlignment = name.StartsWith("Top") ? VerticalAlignment.Top : name.StartsWith("Bottom") ? VerticalAlignment.Bottom : VerticalAlignment.Center,
                Margin = new Thickness(3),
            };
            var cell = new Border
            {
                Width = 34,
                Height = 24,
                Margin = new Thickness(2),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Cursor = Cursors.Hand,
                Child = mark,
            };
            AutomationProperties.SetName(cell, L.T("Anchor" + anchor));
            AutomationProperties.SetAutomationId(cell, "anchor." + anchor);
            var picked = anchor;
            cell.MouseLeftButtonUp += (_, _) =>
            {
                settings.NewPreviewAnchor = picked;
                _save();
                Paint();
                GesturesChanged?.Invoke();
            };
            cells.Add((cell, anchor));
            grid.Children.Add(cell);
        }

        var screen = new Border
        {
            Child = grid,
            Background = Ui.FieldFill,
            BorderBrush = Ui.FieldEdge,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(4),
            VerticalAlignment = VerticalAlignment.Top,
        };
        var said = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0), MaxWidth = 200 };
        said.Children.Add(where);
        said.Children.Add(back);
        var corner = new WrapPanel { Orientation = Orientation.Horizontal };
        corner.Children.Add(screen);
        corner.Children.Add(said);
        place.Children.Add(Ui.LabelRow(L.T("AnchorLower"), corner, top: true));

        Paint();
        _paintPlacement = Paint;

        var body = new StackPanel();
        body.Children.Add(Ui.Part(L.T("GroupKeysTitle"), keys, first: true));
        body.Children.Add(Ui.Part(L.T("PlacementPart"), place));
        return Ui.PaneBlock(L.T("BlankGroup"), body, id: "block.login");
    }
}
