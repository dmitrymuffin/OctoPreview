using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using OctoPreview.Alerts;
using OctoPreview.Config;
using OctoPreview.Controls;
using OctoPreview.Preview;
using Xunit;

namespace OctoPreview.Tests.Preview;

/// <summary>
/// Pictures of a compact list in a fight, for an eye to check: nothing is
/// asserted, and nothing runs unless OCTOPREVIEW_SHOT_COMPACT names where to
/// leave them.
/// </summary>
public sealed class CompactPictures
{
    private static readonly Color Red = Color.FromRgb(255, 70, 70), Violet = Color.FromRgb(200, 120, 255),
                                  Yellow = Color.FromRgb(255, 220, 90), Blue = Color.FromRgb(55, 138, 221), Teal = Color.FromRgb(93, 202, 165);

    private static CompactRow Row(string name, RowLamp lamp, Color role, bool active = false, Color? alert = null,
                                  string word = "", Color[]? stack = null, IncomingRates rates = default, MeterReading? meter = null,
                                  RowTrouble trouble = RowTrouble.None, string note = "") =>
        new(name, name, new IntPtr(name.GetHashCode()), true, active, lamp, role, alert, word, rates,
            System: name.StartsWith("Fake Pilot 21") ? "Jita" : "J164738", Meter: meter, Stack: stack,
            Frame: Colors.White, Trouble: trouble, Note: note);

    [Fact]
    public void AListInAFightAtTwoWidths()
    {
        var path = Page.PictureWanted("OCTOPREVIEW_SHOT_COMPACT");
        if (path is null) return;

        Sta.Run(() =>
        {
            var rows = new List<CompactRow>
            {
                Row("Fake Pilot 14", RowLamp.Turning, Blue, active: true),
                Row("Fake Pilot 16", RowLamp.Notice, Blue, rates: new IncomingRates(0, 310, 0),
                    meter: new MeterReading(MeterModel.Bars, 310, 0, -310, 1500)),
                Row("Fake Pilot 17", RowLamp.Alarm, Teal, alert: Color.FromArgb(255, 230, 20, 38), word: "SCRAM",
                    stack: new[] { Red, Red, Violet, Yellow }, rates: new IncomingRates(820, 0, 410),
                    meter: new MeterReading(MeterModel.Bars, 820, 410, -410, 1500, true)),
                Row("Fake Pilot 21", RowLamp.Notice, Teal, alert: Color.FromArgb(160, 200, 120, 255), word: "JAM", stack: new[] { Violet }),
                Row("Fake Pilot 24", RowLamp.Turning, Blue, rates: new IncomingRates(0, 0, 0, 510, 0)),
                Row("Fake Pilot 13", RowLamp.Turning, Teal, rates: new IncomingRates(0, 0, 0, 0, 1240)),
                Row("Fake Pilot 19", RowLamp.Turning, Teal, trouble: RowTrouble.Dropped, note: "нет связи"),
            };

            foreach (var width in new[] { 260, 340, 520 })
            {
                var list = new CompactList { Left = -7000, Top = -7000, Width = width, MeterWanted = true, SystemWanted = true };
                list.Show();
                list.Show(new[]
                {
                    new CompactSection("Группа 1", rows, "g1"),
                    new CompactSection("Скауты", new List<CompactRow> { Row("Fake Pilot 20", RowLamp.Turning, Yellow) }, "g2", Folded: true),
                    new CompactSection("Майнеры", new List<CompactRow>
                    {
                        Row("Fake Pilot 15", RowLamp.Turning, Yellow),
                        Row("Fake Pilot 22", RowLamp.Alarm, Yellow, alert: Color.FromArgb(255, 230, 20, 38), word: "DECLOAK", stack: new[] { Red }),
                    }, "g3", Folded: true),
                });
                list.UpdateLayout();

                // Let the systems' fade run out: it is a quarter of a second.
                var frame = new System.Windows.Threading.DispatcherFrame();
                var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
                timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
                timer.Start();
                System.Windows.Threading.Dispatcher.PushFrame(frame);

                var content = (FrameworkElement)list.Content;
                list.Content = null;
                Page.Picture(content, path.Replace(".png", $"-{width}.png"), width + 20, (int)list.ActualHeight + 20);
                list.Close();
            }
        });
    }
}
