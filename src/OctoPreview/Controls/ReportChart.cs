using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace OctoPreview.Controls;

/// <summary>
/// A report's numbers over time: a line per series, the first one filled
/// under, the hours along the foot. Drawn by hand - a handful of lines does
/// not need a charting library, and this one looks like the rest of the window.
/// </summary>
public sealed class ReportChart : FrameworkElement
{
    /// <summary>One line: its values at even steps, its ink, and whether the area under it is washed.</summary>
    public sealed record Series(IReadOnlyList<double> Values, Brush Ink, bool Filled = false);

    /// <summary>A moment worth pointing at - a kill, a loss: a small arrow at the top and a faint line down from it.</summary>
    public sealed record Mark(DateTime At, Brush Ink);

    private readonly IReadOnlyList<Series> _series;
    private readonly DateTime _from;
    private readonly TimeSpan _step;
    private readonly IReadOnlyList<Mark> _marks;

    private const double Foot = 18;
    private const double Left = 44;

    private static readonly Brush Grid = Ui.Frozen(Color.FromArgb(16, 255, 255, 255));
    private static readonly Typeface Face = new("Segoe UI");

    public ReportChart(IReadOnlyList<Series> series, DateTime from, TimeSpan step, double height = 150, IReadOnlyList<Mark>? marks = null)
    {
        _series = series;
        _from = from;
        _step = step;
        _marks = marks ?? Array.Empty<Mark>();
        Height = height;
        SnapsToDevicePixels = true;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (width < Left + 20 || height < Foot + 20) return;

        var plotW = width - Left;
        var plotH = height - Foot;
        var count = _series.Count == 0 ? 0 : _series.Max(s => s.Values.Count);
        var top = _series.SelectMany(s => s.Values).DefaultIfEmpty(0).Max();
        top = Nice(top);
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        // The grid: three lines, the scale on the left.
        var pen = new Pen(Grid, 1);
        pen.Freeze();
        for (var k = 0; k <= 2; k++)
        {
            var y = Math.Round(plotH - plotH * k / 2.0) + 0.5;
            dc.DrawLine(pen, new Point(Left, y), new Point(width, y));
            if (top <= 0) continue;
            var label = Text(Ui.Short(top * k / 2.0), dpi);
            dc.DrawText(label, new Point(Left - 6 - label.Width, y - label.Height / 2));
        }

        if (count < 2 || top <= 0) return;

        foreach (var series in _series)
        {
            var values = series.Values;
            var line = new StreamGeometry();
            using (var g = line.Open())
            {
                for (var i = 0; i < values.Count; i++)
                {
                    var p = new Point(Left + plotW * i / (count - 1), plotH - plotH * Math.Min(1, values[i] / top));
                    if (i == 0) g.BeginFigure(p, isFilled: false, isClosed: false);
                    else g.LineTo(p, isStroked: true, isSmoothJoin: true);
                }
            }
            line.Freeze();

            if (series.Filled && series.Ink is SolidColorBrush ink)
            {
                var area = new StreamGeometry();
                using (var g = area.Open())
                {
                    g.BeginFigure(new Point(Left, plotH), isFilled: true, isClosed: true);
                    for (var i = 0; i < values.Count; i++)
                        g.LineTo(new Point(Left + plotW * i / (count - 1), plotH - plotH * Math.Min(1, values[i] / top)), false, false);
                    g.LineTo(new Point(Left + plotW * (values.Count - 1) / (count - 1), plotH), false, false);
                }
                area.Freeze();
                var c = ink.Color;
                var wash = new LinearGradientBrush(Color.FromArgb(70, c.R, c.G, c.B), Color.FromArgb(4, c.R, c.G, c.B), 90);
                wash.Freeze();
                dc.DrawGeometry(wash, null, area);
            }

            var stroke = new Pen(series.Ink, 1.6) { LineJoin = PenLineJoin.Round };
            stroke.Freeze();
            dc.DrawGeometry(null, stroke, line);
        }

        var span = TimeSpan.FromTicks(_step.Ticks * (count - 1));

        // The marks: over the lines, so a kill at the peak is not hidden by it.
        foreach (var mark in _marks)
        {
            if (span.Ticks <= 0) break;
            var share = (mark.At - _from).Ticks / (double)span.Ticks;
            if (share < 0 || share > 1) continue;
            var x = Math.Round(Left + plotW * share) + 0.5;
            var down = new Pen(mark.Ink, 1) { DashStyle = new DashStyle(new double[] { 2, 3 }, 0) };
            down.Freeze();
            dc.PushOpacity(0.55);
            dc.DrawLine(down, new Point(x, 7), new Point(x, plotH));
            dc.Pop();

            var arrow = new StreamGeometry();
            using (var g = arrow.Open())
            {
                g.BeginFigure(new Point(x - 4, 0), isFilled: true, isClosed: true);
                g.LineTo(new Point(x + 4, 0), false, false);
                g.LineTo(new Point(x, 7), false, false);
            }
            arrow.Freeze();
            dc.DrawGeometry(mark.Ink, null, arrow);
        }

        // The hours along the foot: the start, the middle, the end.
        for (var k = 0; k <= 2; k++)
        {
            var at = _from + TimeSpan.FromTicks(span.Ticks * k / 2);
            var label = Text(at.ToString(span.TotalMinutes < 10 ? "HH:mm:ss" : "HH:mm", CultureInfo.InvariantCulture), dpi);
            var x = Left + plotW * k / 2.0 - (k == 0 ? 0 : k == 2 ? label.Width : label.Width / 2);
            dc.DrawText(label, new Point(x, plotH + 3));
        }
    }

    private static FormattedText Text(string text, double dpi) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, Ui.CaptionSize - 2, Ui.Faint, dpi);

    /// <summary>The top of the scale: the largest value rounded up to 1, 2 or 5 of its tens.</summary>
    internal static double Nice(double value)
    {
        if (value <= 0) return 0;
        var power = Math.Pow(10, Math.Floor(Math.Log10(value)));
        foreach (var step in new[] { 1.0, 2, 5, 10 })
            if (value <= step * power) return step * power;
        return 10 * power;
    }
}
