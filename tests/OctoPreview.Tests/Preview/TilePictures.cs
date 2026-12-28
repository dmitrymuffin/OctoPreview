using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OctoPreview.Alerts;
using OctoPreview.Config;
using OctoPreview.Controls;
using OctoPreview.Preview;
using Xunit;
namespace OctoPreview.Tests.Preview;
/// <summary>
/// Pictures of a tile under notifications, for an eye to check: nothing is asserted,
/// and nothing runs unless OCTOPREVIEW_SHOT_TILE names where to leave them.
/// </summary>
public sealed class TilePictures
{
    static readonly Color Red = Color.FromRgb(255, 70, 70);
    [Fact]
    public void ATileUnderOneThreeAndManyNotifications()
    {
        var path = Page.PictureWanted("OCTOPREVIEW_SHOT_TILE");
        if (path is null) return;
        Sta.Run(() =>
        {
            var owner = new Window { WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false, Width = 10, Height = 10, Left = -20000, Top = -20000 };
            owner.Show();
            var sets = new (string name, AlertWord[] words, bool sys, bool meter, IncomingRates rates)[]
            {
                ("0", System.Array.Empty<AlertWord>(), true, false, default),
                ("1", new[]{ new AlertWord("SCRAM", Red, Colors.White) }, true, false, default),
                ("3", new[]{ new AlertWord("SCRAM", Red, Colors.White), new AlertWord("JAM", Color.FromRgb(200,120,255), Colors.White), new AlertWord("NEUT", Color.FromRgb(255,220,90), Colors.White) }, true, true, new IncomingRates(820,0,410)),
                ("5", new[]{ new AlertWord("DROP", Red, Colors.White), new AlertWord("SCRAM", Red, Colors.White), new AlertWord("POINT", Red, Colors.White), new AlertWord("JAM", Color.FromRgb(200,120,255), Colors.White), new AlertWord("NEUT", Color.FromRgb(255,220,90), Colors.White), new AlertWord("DECLOAK", Color.FromRgb(120,200,255), Colors.White) }, true, true, new IncomingRates(820,310,410)),
                ("long", new[]{ new AlertWord("OH NO THIS HOLE IS TOO SMALL", Color.FromRgb(120,160,255), Colors.White) }, true, false, default),
                ("out", System.Array.Empty<AlertWord>(), true, false, new IncomingRates(0,0,0,510,0)),
                ("logi", System.Array.Empty<AlertWord>(), true, false, new IncomingRates(0,0,0,0,1240)),
                ("all", new[]{ new AlertWord("SCRAM", Red, Colors.White) }, true, true, new IncomingRates(820,310,410,510,300)),
            };
            foreach (var s in sets)
            {
                var o = new TileOverlay(owner);
                o.Follow(new Rect(0, 0, 178, 95));
                o.SetSystem(s.sys ? "J164738" : null);
                o.SetMeter(s.meter ? new MeterReading(MeterModel.Bars, 820, 410, -410, 1500, true) : null);
                o.StyleWord(100, AlertLook.WordPlace.Centre);
                o.Apply(s.words.Length > 0 ? Red : null, 0.4, s.words, s.rates);
                var content = (FrameworkElement)o.Content; o.Content = null;
                var back = new Grid { Background = new SolidColorBrush(Color.FromRgb(20, 30, 48)) };
                back.Children.Add(content);
                Page.Picture(back, path.Replace(".png", $"-{s.name}.png"), 198, 115);
            }
            var t = new ThumbnailWindow();
            t.Caption = "Fake Pilot 14";
            t.SetCaptionAlert("SCRAM", Red);
            var c = (FrameworkElement)t.Content; t.Content = null;
            var b2 = new Grid { Background = new SolidColorBrush(Color.FromRgb(20, 30, 48)) };
            b2.Children.Add(c);
            Page.Picture(b2, path.Replace(".png", "-strip.png"), 204, 139);
            var t2 = new ThumbnailWindow();
            t2.Caption = "Fake Pilot 17 · J164738";
            t2.SetCaptionAlert("JAM", Color.FromRgb(200,120,255));
            var c2 = (FrameworkElement)t2.Content; t2.Content = null;
            var b3 = new Grid { Background = new SolidColorBrush(Color.FromRgb(20, 30, 48)) };
            b3.Children.Add(c2);
            Page.Picture(b3, path.Replace(".png", "-strip2.png"), 204, 139);
            owner.Close();
        });
    }
}
