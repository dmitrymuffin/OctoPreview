using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace OctoPreview.Controls;

/// <summary>
/// What went on beside the numbers of a <see cref="ReportChart"/>, on the
/// same clock: a lane for each thing - held by a scram, drained, jammed,
/// repaired - lit over the steps in which it happened. Stands right under
/// the chart and shares its left edge and its steps, so a lit stretch is
/// under the moment of the lines above it.
///
/// A lane says when, not how much: the steps with anything in them are lit,
/// the stronger ones a little brighter. Nothing blinks and nothing moves.
/// </summary>
public sealed class ReportLanes : FrameworkElement
{
    /// <summary>One lane: its name, what happened in each step of the chart, and its ink.</summary>
    public sealed record Lane(string Caption, IReadOnlyList<double> Values, Brush Ink)
    {
        /// <summary>Whether there is anything in it to show.</summary>
        public bool Any => Values.Any(v => v > 0);
    }

    private const double Left = 44;         // the chart's own left edge
    private const double CaptionHeight = 13;
    private const double Track = 5;
    private const double Gap = 5;

    private static readonly Brush Rail = Ui.Frozen(Color.FromArgb(14, 255, 255, 255));
    private static readonly Typeface Face = new("Segoe UI");

    private readonly IReadOnlyList<Lane> _lanes;

    /// <param name="lanes">The lanes, top to bottom; the empty ones are left out.</param>
    public ReportLanes(IEnumerable<Lane> lanes)
    {
        _lanes = lanes.Where(l => l.Any).ToList();
        Height = _lanes.Count * (CaptionHeight + Track + Gap);
        Margin = new Thickness(0, Ui.Gap2, 0, 0);
        SnapsToDevicePixels = true;
        System.Windows.Automation.AutomationProperties.SetName(this, string.Join(", ", _lanes.Select(l => l.Caption)));
    }

    /// <summary>The lanes that are drawn.</summary>
    public IReadOnlyList<Lane> Shown => _lanes;

    protected override void OnRender(DrawingContext dc)
    {
        var width = ActualWidth;
        if (width < Left + 20) return;
        var plotW = width - Left;
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        var y = 0.0;
        foreach (var lane in _lanes)
        {
            var caption = new FormattedText(lane.Caption, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, Ui.CaptionSize - 2, Ui.Sub, dpi)
            {
                MaxTextWidth = Math.Max(20, plotW),
                MaxLineCount = 1,
                Trimming = TextTrimming.CharacterEllipsis,
            };
            dc.DrawText(caption, new Point(Left, y));

            var top = y + CaptionHeight;
            dc.DrawRoundedRectangle(Rail, null, new Rect(Left, top, plotW, Track), 2.5, 2.5);

            var count = lane.Values.Count;
            var most = lane.Values.DefaultIfEmpty(0).Max();
            if (count > 0 && most > 0)
            {
                // A step is a point of the chart: its stretch is half a step to either side.
                var step = count > 1 ? plotW / (count - 1) : plotW;
                var from = -1;
                var strong = 0.0;
                for (var i = 0; i <= count; i++)
                {
                    var lit = i < count && lane.Values[i] > 0;
                    if (lit)
                    {
                        if (from < 0) { from = i; strong = 0; }
                        strong = Math.Max(strong, lane.Values[i] / most);
                        continue;
                    }
                    if (from < 0) continue;

                    var x0 = Math.Max(Left, Left + step * (from - 0.5));
                    var x1 = Math.Min(width, Left + step * (i - 0.5));
                    if (x1 - x0 < 3) { var mid = (x0 + x1) / 2; x0 = Math.Max(Left, mid - 1.5); x1 = Math.Min(width, x0 + 3); }
                    dc.PushOpacity(0.55 + 0.45 * strong);
                    dc.DrawRoundedRectangle(lane.Ink, null, new Rect(x0, top, x1 - x0, Track), 2.5, 2.5);
                    dc.Pop();
                    from = -1;
                }
            }

            y += CaptionHeight + Track + Gap;
        }
    }
}
