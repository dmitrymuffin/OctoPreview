using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Shapes;
using OctoPreview.Config;
using OctoPreview.Localization;

namespace OctoPreview.Controls;

/// <summary>
/// A pilot's crops, in developer mode only: one folded line in the pilot's
/// inspector, opened to add a crop of their client and to set each one.
/// </summary>
public sealed partial class PreviewsPanel
{
    /// <summary>Whether the crops' line is open. For the session only.</summary>
    private bool _cropsOpen;

    private UIElement CropsBlock(string slot)
    {
        var mine = _previews.Regions.Where(r => Same(r.Character, slot)).ToList();
        var body = new StackPanel();

        var chevron = Ui.Glyph("\uE76C", 10, Ui.Sub);
        chevron.RenderTransformOrigin = new Point(0.5, 0.5);
        chevron.RenderTransform = new System.Windows.Media.RotateTransform(_cropsOpen ? 90 : 0);
        chevron.Margin = new Thickness(0, 0, Ui.Gap2 + 2, 0);
        var count = new TextBlock { Text = L.T("CropCount", mine.Count), Foreground = Ui.Faint, FontSize = Ui.CaptionSize, VerticalAlignment = VerticalAlignment.Center };
        var line = new DockPanel { LastChildFill = true, MinHeight = 28, Background = System.Windows.Media.Brushes.Transparent };
        DockPanel.SetDock(chevron, Dock.Left);
        line.Children.Add(chevron);
        DockPanel.SetDock(count, Dock.Right);
        line.Children.Add(count);
        line.Children.Add(new TextBlock { Text = L.T("CropsDeveloper"), Foreground = Ui.Sub, VerticalAlignment = VerticalAlignment.Center });
        var fold = Ui.Bare(line, "pilot.crops", L.T("CropsDeveloper"));
        fold.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        fold.Click += (_, _) => { _cropsOpen = !_cropsOpen; ShowInspector(fromTop: false); };
        body.Children.Add(fold);

        if (_cropsOpen)
        {
            var crop = SmallButton(L.T("CropRegion"), "pilot.crop");
            crop.Margin = new Thickness(0, Ui.Gap2, 0, Ui.Gap2);
            crop.IsEnabled = _pilotClient is not null;
            crop.Click += (_, _) => { if (_pilotClient is { } client) CropRequested?.Invoke(client); };
            body.Children.Add(crop);
            if (mine.Count == 0) body.Children.Add(Explain(L.T("CropsHint"), 0));
            foreach (var region in mine) body.Children.Add(RegionRow(region));
        }

        var block = new Border
        {
            Child = body,
            Background = Ui.BlockWash,
            BorderBrush = Ui.Hairline,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(Ui.Gap4, 8, Ui.Gap4, 8),
        };
        AutomationProperties.SetAutomationId(block, "block.crops");
        return block;
    }

    /// <summary>A line of a crop: a lamp's width of indent, a stretching middle, then what fits.</summary>
    private static Grid RegionLine(int autos)
    {
        var line = new Grid();
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var i = 0; i < autos; i++) line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        return line;
    }

    /// <summary>
    /// One crop: its name, size and buttons on a line; then how solid it is, a
    /// slider the block's width; then its three switches, each a line of its own
    /// like every other switch in the inspector - words on the left, the switch
    /// on the right.
    ///
    /// Until 16.11 the slider and the three switches shared one line; in the
    /// inspector's column the switches took it all, the slider was squeezed to
    /// nothing and the last switch's words ran off the edge.
    /// </summary>
    private UIElement RegionRow(PinnedRegion region)
    {
        var crop = new StackPanel { Margin = new Thickness(0, 4, 0, 12) };

        // The name, the size, on or off, delete.
        var row = RegionLine(2);
        var dot = new Ellipse
        {
            Width = 7,
            Height = 7,
            Fill = region.Enabled ? Ui.Live : Ui.Sleeping,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        SetColumn(dot, 0);
        row.Children.Add(dot);

        var caption = new TextBox
        {
            Text = region.Label,
            Background = Ui.FieldFill,
            Foreground = Ui.Ink,
            BorderBrush = Ui.FieldEdge,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(4, 2, 4, 2),
            FontSize = Ui.BodySize,
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetAutomationId(caption, "crop.name");

        void CommitCaption()
        {
            var text = caption.Text.Trim();
            if (region.Label == text) return;

            Did("crop", $"'{region.Label}' renamed to '{text}'");
            region.Label = text;
            _previews.UpdateRegion(region);
            Changed?.Invoke();
        }

        caption.KeyDown += (_, e) => { if (e.Key == Key.Enter) CommitCaption(); };
        caption.LostFocus += (_, _) => CommitCaption();
        SetColumn(caption, 1);
        row.Children.Add(caption);

        var size = new TextBlock
        {
            Text = $"{region.SourceWidth}×{region.SourceHeight}",
            Foreground = Ui.Faint,
            FontSize = Ui.CaptionSize,
            Margin = new Thickness(Ui.Gap3, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        SetColumn(size, 2);
        row.Children.Add(size);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(Ui.Gap3, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var toggle = Ui.SmallButton(region.Enabled ? L.T("RegionOff") : L.T("RegionOn"));
        toggle.Margin = new Thickness(0, 0, Ui.Gap2, 0);
        AutomationProperties.SetAutomationId(toggle, "crop.toggle");
        toggle.Click += (_, _) =>
        {
            Did("crop", $"'{region.Label}' {(region.Enabled ? "off" : "on")}");
            _previews.SetRegionEnabled(region, !region.Enabled);
            Changed?.Invoke();
        };
        buttons.Children.Add(toggle);

        var remove = Ui.SmallButton(L.T("RemoveRegion"));
        AutomationProperties.SetAutomationId(remove, "crop.remove");
        remove.Click += (_, _) =>
        {
            Did("crop", $"'{region.Label}' deleted");
            _previews.RemoveRegion(region);
            Changed?.Invoke();
        };
        buttons.Children.Add(remove);
        SetColumn(buttons, 3);
        row.Children.Add(buttons);
        crop.Children.Add(row);

        // How solid: the caption, then the slider across what is left of the line.
        var solid = new Grid { Margin = new Thickness(16, Ui.Gap2, 0, Ui.Gap1) };
        solid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        solid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        solid.Children.Add(new TextBlock
        {
            Text = L.T("RegionOpacity"),
            Foreground = Ui.Ink,
            FontSize = Ui.BodySize,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, Ui.Gap3, 0),
        });
        var opacity = new ScaleSlider(0, 100) { VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAutomationId(opacity, "crop.opacity");
        opacity.SetSilently(Math.Clamp((int)Math.Round(region.Opacity * 100.0 / 255), 0, 100));
        opacity.ValueChanged += percent =>
        {
            if (_syncing) return;

            // Rounded both ways, or the number the player set comes back a point
            // or two off: 10 percent went in as 25/255 and read back out as 9.
            region.Opacity = (byte)Math.Clamp((int)Math.Round(percent * 255.0 / 100), 0, 255);
            _previews.UpdateRegion(region);
        };
        SetColumn(opacity, 1);
        solid.Children.Add(opacity);
        crop.Children.Add(solid);

        // The three switches. Clicks through and click to switch cannot both be
        // on - a crop that lets clicks through never gets the click - so each is
        // off-limits while the other is on.
        CheckBox Box(bool on, string id)
        {
            var box = new CheckBox { IsChecked = on };
            AutomationProperties.SetAutomationId(box, id);
            return box;
        }
        var alerts = Box(region.ShowAlerts, "crop.alerts");
        var switches = Box(region.ClickToSwitch, "crop.switch");
        var through = Box(region.ClickThrough, "crop.through");

        void Refuse()
        {
            through.IsEnabled = !region.ClickToSwitch;
            switches.IsEnabled = !region.ClickThrough;
        }
        Refuse();

        void Wire(CheckBox box, string what, Action<bool> set)
        {
            void Flip(bool on)
            {
                Did("crop", $"'{region.Label}' {what} {(on ? "on" : "off")}");
                set(on);
                Refuse();
                _previews.UpdateRegion(region);
                _save();
            }
            box.Checked += (_, _) => Flip(true);
            box.Unchecked += (_, _) => Flip(false);
        }
        Wire(alerts, "notifications", on => region.ShowAlerts = on);
        Wire(switches, "click to switch", on => region.ClickToSwitch = on);
        Wire(through, "click-through", on => region.ClickThrough = on);

        var lines = new StackPanel { Margin = new Thickness(16, 0, 0, 0) };
        lines.Children.Add(Ui.SwitchRow(L.T("RegionShowAlerts"), alerts));
        lines.Children.Add(Ui.SwitchRow(L.T("RegionClickToSwitch"), switches));
        lines.Children.Add(Ui.SwitchRow(L.T("RegionClickThrough"), through));
        crop.Children.Add(lines);

        return crop;
    }
}
