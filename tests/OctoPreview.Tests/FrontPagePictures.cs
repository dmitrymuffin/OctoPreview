using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OctoPreview.Clients;
using OctoPreview.Config;
using OctoPreview.Controls;
using OctoPreview.Localization;
using OctoPreview.Preview;
using OctoPreview.Tests.Controls;
using Xunit;
using static OctoPreview.Tests.Page;

namespace OctoPreview.Tests;

/// <summary>
/// The pictures the repository's front page is made of, drawn by the program's
/// own controls at twice their size: the groups page while pilots are dragged
/// into groups, and a preview in several looks. Nothing is asserted, and
/// nothing runs unless OCTOPREVIEW_SHOT_FRONT names a folder. The films are
/// put together from these by the scripts beside the banner's (the
/// draft/front-page branch).
/// </summary>
public sealed class FrontPagePictures
{
    private const int W = 1100, H = 700;

    [Fact]
    public void Pictures()
    {
        if (PictureWanted("OCTOPREVIEW_SHOT_FRONT") is not { } folder) return;
        Directory.CreateDirectory(folder);
        var language = L.Current;
        try
        {
            foreach (var (code, tongue) in new[] { ("ru", Language.Russian), ("en", Language.English) })
            {
                L.Current = tongue;
                Groups(Path.Combine(folder, "groups-" + code));
            }
            Tiles(Path.Combine(folder, "tiles"));
        }
        finally { L.Current = language; }
    }

    // ---- pilots dragged into groups ---------------------------------------------------

    private static void Groups(string folder)
    {
        Directory.CreateDirectory(folder);
        Sta.Run(() =>
        {
            var motion = Shell.Motion;
            Shell.Motion = false;
            try
            {
                var config = AppConfig.Load(Path.Combine(Path.GetTempPath(), "octo-none-" + Guid.NewGuid().ToString("N"), "config.json"));
                config.KnownCharacters.AddRange(Enumerable.Range(1, 6).Select(i => $"Fake Pilot {i:00}"));
                var logi = config.AddCharacterGroup("Logi");
                logi.Members.Add("Fake Pilot 01");
                logi.Members.Add("Fake Pilot 02");
                logi.Next = "F1";
                var dps = config.AddCharacterGroup("DPS");
                dps.Members.Add("Fake Pilot 03");
                dps.Next = "F2";

                var tracker = new ClientTracker(config);
                using var previews = new PreviewManager(config, tracker);
                var panel = new PreviewsPanel(config, previews, new GroupService(tracker, config), () => { });

                var step = 0;
                void Lay()
                {
                    panel.Measure(new Size(W, H));
                    panel.Arrange(new Rect(0, 0, W, H));
                    panel.UpdateLayout();
                }
                void Shot(string name)
                {
                    // Where things lie is read off the very layout the picture was drawn from.
                    Picture2(panel, Path.Combine(folder, name + ".png"), W, H, Ui.PageFill, laid: () =>
                    {
                        var texts = All<TextBlock>(panel).Where(t => Shown(t) && t.Text.StartsWith("Fake Pilot", StringComparison.Ordinal) && t.ActualWidth > 0)
                            .Select(t => Place(t, panel, t.Text)).ToList();
                        var rows = All<Border>(panel).Where(b => AutomationProperties.GetAutomationId(b) is "tree.member" or "tree.group" or "tree.landing" && b.ActualHeight > 0 && Shown(b))
                            .Select(b => Place(b, panel, AutomationProperties.GetAutomationId(b) + ":" + AutomationProperties.GetName(b))).ToList();
                        File.WriteAllText(Path.Combine(folder, name + ".json"), JsonSerializer.Serialize(new { texts, rows }));
                    });
                    Lay();
                }
                void DragIn(string pilot, HotkeyGroup group)
                {
                    step++;
                    Lay();
                    var last = All<Border>(panel).Last(b => AutomationProperties.GetAutomationId(b) == "tree.member" && group.Members.Contains(AutomationProperties.GetName(b)!)
                                                            && AutomationProperties.GetName(b) == group.Members[^1]);
                    var stack = (StackPanel)ById<ScrollViewer>(panel, "previews.tree").Content;
                    // The lower part of the group's last row: the place after it. Tried down the row until the tree opens a gap there.
                    foreach (var part in new[] { 0.8, 0.9, 0.7, 0.99, 0.6 })
                    {
                        panel.DragOverTree(last.TranslatePoint(new Point(0, last.ActualHeight * part), stack).Y, new[] { pilot }, null, library: true);
                        if (panel.Landing is { } land && land.Group == group && land.At == group.Members.Count) break;
                    }
                    Assert.True(panel.Landing is { } at && at.Group == group, $"no landing for {pilot} in {group.Name}: {panel.Landing}");
                    Shot($"{step}-over");
                    panel.DragLeftTree();
                    group.Members.Add(pilot);
                    panel.Rebuild();
                    Shot($"{step}-done");
                }

                Shot("0-start");
                DragIn("Fake Pilot 04", dps);
                DragIn("Fake Pilot 05", dps);
                DragIn("Fake Pilot 06", logi);
            }
            finally { Shell.Motion = motion; }
        });
    }

    private static object Place(FrameworkElement e, FrameworkElement panel, string what)
    {
        var at = e.TranslatePoint(new Point(0, 0), panel);
        return new { what, x = at.X + 10, y = at.Y + 10, w = e.ActualWidth, h = e.ActualHeight };   // 10: the page's padding in the picture
    }

    // ---- a preview in several looks ---------------------------------------------------

    private static void Tiles(string folder)
    {
        Directory.CreateDirectory(folder);
        Sta.Run(() =>
        {
            var owner = new Window { WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false, Width = 10, Height = 10, Left = -20000, Top = -20000 };
            owner.Show();
            try
            {
                // Two previews side by side, in four looks: size, corners, how see-through they
                // are, the active frame, one pilot skipped - and each preview on its own backdrop,
                // the way pilots and groups are told apart. The colours keep to the front page's own.
                Color dark = Color.FromRgb(16, 18, 22), crab = Color.FromRgb(200, 98, 43), sky = Color.FromRgb(64, 120, 220), sand = Color.FromRgb(214, 184, 130), sea = Color.FromRgb(40, 150, 150);
                Color orange = Color.FromRgb(240, 140, 70), blue = Color.FromRgb(130, 180, 255), cream = Color.FromRgb(245, 226, 190);
                var looks = new (int Width, bool Round, Color[] Ground, int Opacity, int Active, Color Frame, ActiveFrameStyle Style, int Thick, int Skipped)[]
                {
                    (190, true, new[] { crab, sky }, 100, 0, Colors.White, ActiveFrameStyle.Static, 3, -1),
                    (190, false, new[] { dark, sand }, 100, 1, blue, ActiveFrameStyle.MarchingAnts, 3, -1),
                    (215, true, new[] { sky, crab }, 100, 0, orange, ActiveFrameStyle.Pulse, 3, 1),
                    (160, true, new[] { sea, sand }, 65, 1, cream, ActiveFrameStyle.Glow, 3, -1),
                };
                var skip = new PreviewSettings();
                var states = new List<object>();
                for (var n = 0; n < looks.Length; n++)
                {
                    var look = looks[n];
                    var tiles = new List<object>();
                    for (var t = 0; t < 2; t++)
                    {
                        var name = $"look-{n}-{t}";
                        var skipped = look.Skipped == t;
                        var tile = new ThumbnailWindow { Caption = $"Fake Pilot 0{t + 1}", RoundCorners = look.Round };
                        tile.SetIdleFrame(look.Ground[t]);
                        if (skipped) tile.StruckLetters = tile.Caption.Length;
                        var height = (int)Math.Round(tile.HeightForWidth(look.Width, 16.0 / 9));
                        var content = (FrameworkElement)tile.Content;
                        tile.Content = null;
                        Picture2(content, Path.Combine(folder, name + "-tile.png"), look.Width, height, null, pad: 0);

                        var active = look.Active == t;
                        if (active)
                        {
                            var frame = new ActiveFrameOverlay(owner);
                            frame.SetCorner(look.Round ? ThumbnailWindow.CornerRadiusRound : 0);
                            frame.Set(look.Frame, look.Style, 50, look.Thick);
                            var ring = (FrameworkElement)frame.Content;
                            frame.Content = null;
                            Picture2(ring, Path.Combine(folder, name + "-frame.png"), look.Width, height, null, pad: 0);
                            frame.Close();
                        }

                        // The mark of a pilot out of the rotation lies over the picture alone: the tile less its frame and name strip.
                        int markW = look.Width - 4, markH = height - 4 - 18;
                        if (skipped)
                        {
                            var overlay = new TileOverlay(owner);
                            var wash = (FrameworkElement)overlay.Content;
                            overlay.Content = null;
                            wash.Measure(new Size(markW, markH));
                            wash.Arrange(new Rect(0, 0, markW, markH));
                            wash.UpdateLayout();
                            overlay.SetSittingOut(true);
                            Picture2(wash, Path.Combine(folder, name + "-mark.png"), markW, markH, null, pad: 0);
                            overlay.Close();
                        }

                        var share = skipped && skip.SkipFade ? look.Opacity * skip.SkipOpacity / 100 : look.Opacity;
                        tiles.Add(new
                        {
                            name, w = look.Width, h = height, round = look.Round, active, skipped, opacity = share,
                            ground = new int[] { look.Ground[t].R, look.Ground[t].G, look.Ground[t].B },
                            style = look.Style.ToString(), thick = look.Thick,
                        });
                        tile.Close();
                    }
                    states.Add(new { tiles });
                }
                File.WriteAllText(Path.Combine(folder, "looks.json"), JsonSerializer.Serialize(states));
            }
            finally { owner.Close(); }
        });
    }

    /// <summary>The element drawn off screen at twice its size; no fill leaves the ground clear.</summary>
    private static void Picture2(FrameworkElement element, string path, int width, int height, Brush? fill, int pad = 10, Action? laid = null)
    {
        var page = new Border { Background = fill, Padding = new Thickness(pad), Child = element, Width = width, Height = height };
        page.Resources.Add(typeof(Button), Ui.ButtonStyle());
        page.Resources.Add(typeof(ScrollBar), Ui.ScrollBarStyle());
        page.Resources.Add(typeof(ComboBox), Ui.ComboBoxStyle());
        page.Resources.Add(typeof(ComboBoxItem), Ui.ComboBoxItemStyle());
        page.Measure(new Size(width, height));
        page.Arrange(new Rect(0, 0, width, height));
        page.UpdateLayout();

        var bitmap = new RenderTargetBitmap(width * 2, height * 2, 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(page);
        laid?.Invoke();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var file = File.Create(path)) encoder.Save(file);
        page.Child = null;
    }
}
