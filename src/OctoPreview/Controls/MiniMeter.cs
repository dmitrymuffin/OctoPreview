using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using OctoPreview.Config;

namespace OctoPreview.Controls;

/// <summary>One frame's readings for the meter, ready to draw: the model, the rates and the scale.</summary>
/// <param name="Pvp">Whether any of the damage is from capsuleers: it decides the colour of the damage.</param>
public readonly record struct MeterReading(MeterModel Model, int Dps, int Heal, int Net, int FullScale, bool Pvp = false);

/// <summary>
/// The damage/repair meter as a shape rather than a number: the balance scale or
/// the two bars. Small and self-contained, so the same drawing serves a line of
/// a compact list and the foot of a tile - set its <see cref="FrameworkElement.Width"/>
/// and <see cref="FrameworkElement.Height"/>, then <see cref="Set"/> the readings.
///
/// The scale is the honest one: everything is measured against the player's own
/// full-scale figure, so a bar that is half full is half of what they called a
/// full fight, not half of whatever the biggest number so far happened to be.
/// </summary>
public sealed class MiniMeter : Canvas
{
    private static readonly Brush Track = Ui.Frozen(Color.FromArgb(0x66, 0, 0, 0));
    private static readonly Brush Repair = Alerts.IncomingColours.HealInk;
    private static readonly Brush Centre = Ui.Frozen(Color.FromArgb(0xCC, 0xC8, 0xCE, 0xD8));

    /// <summary>Draws the model for this reading. Cheap enough to call each frame.</summary>
    public void Set(MeterReading reading)
    {
        Children.Clear();

        var w = Width;
        var h = Height;
        if (double.IsNaN(w) || double.IsNaN(h) || w < 4 || h < 4) return;

        var scale = Math.Max(1, reading.FullScale);
        var damage = reading.Pvp ? Alerts.IncomingColours.PvpInk : Alerts.IncomingColours.PveInk;

        if (reading.Model == MeterModel.Bars)
        {
            const double gap = 2;
            var barH = Math.Max(3, (h - gap) / 2);
            Bar(0, w, barH, damage, Share(reading.Dps, scale));
            Bar(h - barH, w, barH, Repair, Share(reading.Heal, scale));
            return;
        }

        // Balance: zero in the middle, damage tips left (red), repair right (green).
        var trackH = Math.Max(4, h - 6);
        var top = (h - trackH) / 2;
        Add(Rounded(w, trackH, Track), 0, top);

        var middle = w / 2;
        var tilt = Math.Clamp(reading.Net / (double)scale, -1, 1);
        if (tilt < 0)
        {
            var length = -tilt * middle;
            Add(Rounded(length, trackH, damage), middle - length, top);
        }
        else if (tilt > 0)
        {
            Add(Rounded(tilt * middle, trackH, Repair), middle, top);
        }

        // The zero itself, a hairline the fills read against.
        Add(new Rectangle { Width = 1, Height = h, Fill = Centre }, middle - 0.5, 0);
    }

    private static double Share(int value, int scale) => Math.Clamp(value / (double)scale, 0, 1);

    private void Bar(double y, double w, double h, Brush fill, double share)
    {
        Add(Rounded(w, h, Track), 0, y);
        if (share > 0) Add(Rounded(Math.Max(2, share * w), h, fill), 0, y);
    }

    private static Rectangle Rounded(double w, double h, Brush fill) => new()
    {
        Width = Math.Max(0, w),
        Height = h,
        RadiusX = h / 2,
        RadiusY = h / 2,
        Fill = fill,
    };

    private void Add(UIElement element, double left, double top)
    {
        SetLeft(element, left);
        SetTop(element, top);
        Children.Add(element);
    }
}
