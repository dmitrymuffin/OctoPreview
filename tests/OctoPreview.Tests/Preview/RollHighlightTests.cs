using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using OctoPreview.Clients;
using OctoPreview.Config;
using OctoPreview.Controls;
using OctoPreview.Interop;
using OctoPreview.Localization;
using OctoPreview.Preview;
using Xunit;
using static OctoPreview.Tests.Page;

namespace OctoPreview.Tests.Preview;

/// <summary>
/// 16.12, a tester's build 160: ten clients turned every 0.2 s, every window
/// landed, and the compact list marked one step in five - it learnt who is in
/// front once a second, with the names and the numbers. The highlight belongs
/// to the step, on a line as on a preview, whatever the settings are.
/// </summary>
public sealed class RollHighlightTests
{
    private const BindingFlags Inside = BindingFlags.NonPublic | BindingFlags.Instance;

    private sealed class Desk : IDisposable
    {
        private readonly List<Window> _windows = new();
        public readonly Dictionary<string, IntPtr> Pilots = new();
        public readonly AppConfig Config = new();
        public IntPtr Front;
        public DateTime Now = new(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);
        public PreviewManager Previews = null!;

        public Desk(int pilots)
        {
            for (var i = 1; i <= pilots; i++)
            {
                var window = new Window { Left = -20000, Top = -20000, Width = 200, Height = 100, ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None };
                window.Show();
                _windows.Add(window);
                Pilots["Fake Pilot " + i] = new WindowInteropHelper(window).Handle;
            }
            Config.Preview.HideWhenEveInactive = false;
        }

        public HotkeyGroup Group(string name, bool compact, bool shared, params int[] pilots)
        {
            var group = new HotkeyGroup { Name = name, Compact = compact, CompactShared = shared };
            group.Members.AddRange(pilots.Select(p => "Fake Pilot " + p));
            Config.CharacterGroups.Add(group);
            Config.Active.Groups.Add(group.Id);
            return group;
        }

        public void Open()
        {
            var tracker = new ClientTracker(Config)
            {
                Source = () => Pilots.Select((p, i) => new WindowInfo
                {
                    Handle = p.Value, ProcessId = (uint)(i + 1), Title = "EVE - " + p.Key, Character = p.Key, StartedAt = DateTime.Now,
                }).ToList(),
                HealthSource = _ => ClientHealth.Ok,
                ConnectionSource = () => new HashSet<uint>(),
            };
            tracker.Refresh();
            Previews = new PreviewManager(Config, tracker) { ForegroundSource = () => Front };

            // The stand-ins for clients are windows of this process, and the tool
            // takes its own windows for itself: here nothing is its own.
            typeof(PreviewManager).GetField("_active", Inside)!.SetValue(Previews,
                new ActiveClient(() => Front, h => Pilots.ContainsValue(h), _ => false, () => Now));
            Previews.Sync();
            Tick();
        }

        public void Tick() => typeof(PreviewManager).GetMethod("Tick", Inside)!.Invoke(Previews, null);
        public void Look() => typeof(PreviewManager).GetMethod("LookNow", Inside)!.Invoke(Previews, null);

        public List<CompactList> Lists =>
            ((IDictionary)typeof(PreviewManager).GetField("_lists", Inside)!.GetValue(Previews)!).Values.Cast<CompactList>().ToList();

        /// <summary>Every pilot marked as in front on a visible preview or a line, each once.</summary>
        public List<string> Marked()
        {
            var found = new List<string>();
            foreach (var list in Lists)
                foreach (var line in (IEnumerable)((IDictionary)typeof(CompactList).GetField("_lines", Inside)!.GetValue(list)!).Values)
                {
                    var type = line.GetType();
                    var root = (Border)type.GetProperty("Root")!.GetValue(line)!;
                    var row = (CompactRow)type.GetProperty("Row")!.GetValue(line)!;
                    var outlined = ((SolidColorBrush)root.BorderBrush).Color.A > 0;
                    Assert.Equal(row.Active, outlined);
                    if (outlined) found.Add(row.Key);
                }

            foreach (var tile in ((IDictionary)typeof(PreviewManager).GetField("_tiles", Inside)!.GetValue(Previews)!).Values)
            {
                var thumb = (ThumbnailWindow)tile.GetType().GetProperty("Thumb")!.GetValue(tile)!;
                if (thumb.Visibility == Visibility.Visible && (bool)typeof(ThumbnailWindow).GetField("_activeOn", Inside)!.GetValue(thumb)!)
                    found.Add((string)tile.GetType().GetProperty("Key")!.GetValue(tile)!);
            }
            return found.Distinct().ToList();
        }

        public void Dispose()
        {
            Previews.Dispose();
            foreach (var window in _windows) window.Close();
        }
    }

    public static IEnumerable<object[]> Layouts() =>
        from layout in new[] { "tiles", "lists", "shared", "mixed", "twice", "same name" }
        from hideActive in new[] { false, true }
        from lands in new[] { true, false }
        select new object[] { layout, hideActive, lands };

    /// <summary>Two rounds, no tick in between: at every step exactly the pilot stepped to is marked.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public void EveryStepOfARollIsMarkedAtOnce(string layout, bool hideActive, bool lands)
    {
        Sta.Run(() =>
        {
            using var desk = new Desk(6);
            desk.Config.Preview.HideActiveClientThumbnail = hideActive;
            switch (layout)
            {
                case "tiles":     desk.Group("A", false, false, 1, 2, 3); break;
                case "lists":     desk.Group("A", true, false, 1, 2, 3); desk.Group("B", true, false, 4, 5, 6); break;
                case "shared":    desk.Group("A", true, true, 1, 2, 3); desk.Group("B", true, true, 4, 5, 6); break;
                case "mixed":     desk.Group("A", true, true, 1, 2, 3); desk.Group("All", false, false, 1, 2, 3, 4, 5, 6); break;
                case "twice":     desk.Group("A", true, true, 1, 2, 3, 4); desk.Group("B", true, true, 3, 4, 5, 6); break;
                case "same name": desk.Group("A", true, true, 1, 2, 3); desk.Group("A", true, true, 4, 5, 6); break;
            }
            desk.Open();

            var inLists = desk.Config.CharacterGroups.Where(g => g.Compact).SelectMany(g => g.Members).ToHashSet();

            for (var round = 0; round < 2; round++)
                foreach (var (pilot, handle) in desk.Pilots)
                {
                    desk.Now += TimeSpan.FromMilliseconds(50);
                    desk.Previews.NoteSwitchIntent(handle);
                    if (!hideActive || inLists.Contains(pilot)) Assert.Equal(new[] { pilot }, desk.Marked());

                    // The window comes forward, or the next press is ahead of it.
                    if (!lands) continue;
                    desk.Front = handle;
                    desk.Look();
                    Assert.Equal(hideActive && !inLists.Contains(pilot) ? Array.Empty<string>() : new[] { pilot }, desk.Marked());
                }
        });
    }

    [Fact]
    public void AMouseClickInTheGameMovesTheOutlineWithoutWaitingForTheTick()
    {
        Sta.Run(() =>
        {
            using var desk = new Desk(3);
            desk.Group("A", true, false, 1, 2, 3);
            desk.Open();

            desk.Front = desk.Pilots["Fake Pilot 2"];
            desk.Look();
            Assert.Equal(new[] { "Fake Pilot 2" }, desk.Marked());

            // Out of the game altogether: nobody.
            desk.Front = new IntPtr(1);
            desk.Look();
            Assert.Empty(desk.Marked());
        });
    }

    /// <summary>The press marked 2 ahead of the window, and the window went back to 1: so does the mark, at the next look.</summary>
    [Fact]
    public void AMarkThatWentAheadOfARefusedSwitchComesBack()
    {
        Sta.Run(() =>
        {
            using var desk = new Desk(3);
            desk.Group("A", true, false, 1, 2);
            desk.Front = desk.Pilots["Fake Pilot 1"];
            desk.Open();

            desk.Previews.NoteSwitchIntent(desk.Pilots["Fake Pilot 2"]);
            Assert.Equal(new[] { "Fake Pilot 2" }, desk.Marked());
            desk.Now += TimeSpan.FromSeconds(3);
            desk.Look();
            Assert.Equal(new[] { "Fake Pilot 1" }, desk.Marked());

            desk.Previews.NoteSwitchIntent(desk.Pilots["Fake Pilot 3"]);   // a preview this time
            desk.Now += TimeSpan.FromSeconds(3);
            desk.Look();
            Assert.Equal(new[] { "Fake Pilot 1" }, desk.Marked());
        });
    }

    [Fact]
    public void AFoldedGroupWearsTheOutlineOnItsHeader()
    {
        Sta.Run(() =>
        {
            using var desk = new Desk(3);
            var group = desk.Group("A", true, false, 1, 2);
            desk.Open();
            desk.Config.SetGroupCompactFolded(group, true);
            desk.Tick();

            var header = ((IDictionary)typeof(CompactList).GetField("_headers", Inside)!.GetValue(desk.Lists.Single())!).Values.Cast<object>().Single();
            var root = (Border)header.GetType().GetProperty("Root")!.GetValue(header)!;
            bool Outlined() => ((SolidColorBrush)root.BorderBrush).Color.A > 0;

            desk.Previews.NoteSwitchIntent(desk.Pilots["Fake Pilot 2"]);
            Assert.True(Outlined());
            desk.Tick();
            Assert.True(Outlined());
            desk.Previews.NoteSwitchIntent(desk.Pilots["Fake Pilot 3"]);
            Assert.False(Outlined());
        });
    }

    [Fact]
    public void GroupsOfOneNameKeepTheirOwnLinesInTheSharedList()
    {
        Sta.Run(() =>
        {
            using var desk = new Desk(2);
            desk.Group("A", true, true, 1, 2);
            desk.Group("A", true, true, 2, 1);
            desk.Open();
            var list = desk.Lists.Single();
            Assert.Equal(4, ((IDictionary)typeof(CompactList).GetField("_lines", Inside)!.GetValue(list)!).Count);
            Assert.Equal(2, ((IDictionary)typeof(CompactList).GetField("_headers", Inside)!.GetValue(list)!).Count);
        });
    }

    // ---- how a skipped pilot looks -------------------------------------------------------

    [Theory]
    [InlineData(true,  true,  false)]   // as it was before there was a choice
    [InlineData(false, false, true)]
    [InlineData(true,  true,  true)]
    [InlineData(false, false, false)]
    public void ASkippedPilotLooksTheWayThePlayerChose(bool fade, bool cross, bool strike)
    {
        Sta.Run(() =>
        {
            using var desk = new Desk(4);
            var lined = desk.Group("A", true, false, 1, 2);
            var tiled = desk.Group("B", false, false, 3, 4);
            desk.Config.Preview.Opacity = 200;
            desk.Open();

            lined.SetSkipped("Fake Pilot 1", true);
            tiled.SetSkipped("Fake Pilot 3", true);
            (desk.Config.Preview.SkipFade, desk.Config.Preview.SkipOpacity) = (fade, 30);
            (desk.Config.Preview.SkipCross, desk.Config.Preview.SkipStrike) = (cross, strike);
            desk.Previews.ApplySkipLook();                          // at once, no tick

            var tiles = ((IDictionary)typeof(PreviewManager).GetField("_tiles", Inside)!.GetValue(desk.Previews)!).Values.Cast<object>()
                .ToDictionary(t => (string)t.GetType().GetProperty("Key")!.GetValue(t)!, t => (ThumbnailWindow)t.GetType().GetProperty("Thumb")!.GetValue(t)!);
            Assert.Equal(fade ? 60 : 200, tiles["Fake Pilot 3"].ThumbnailOpacity);
            Assert.Equal(cross, (bool)typeof(ThumbnailWindow).GetField("_sittingOut", Inside)!.GetValue(tiles["Fake Pilot 3"])!);
            Assert.Equal(strike ? "Fake Pilot 3".Length : 0, tiles["Fake Pilot 3"].StruckLetters);
            Assert.Equal((200, 0), (tiles["Fake Pilot 4"].ThumbnailOpacity, tiles["Fake Pilot 4"].StruckLetters));

            foreach (var line in (IEnumerable)((IDictionary)typeof(CompactList).GetField("_lines", Inside)!.GetValue(desk.Lists.Single())!).Values)
            {
                object Part(string name) => line.GetType().GetProperty(name)!.GetValue(line)!;
                var skipped = ((CompactRow)Part("Row")).Key == "Fake Pilot 1";
                Assert.Equal(skipped && fade ? 0.3 : 1, ((FrameworkElement)Part("Content")).Opacity, 3);
                Assert.Equal(skipped && cross, ((FrameworkElement)Part("Cross")).Visibility == Visibility.Visible);
                Assert.Equal(skipped && strike, ((TextBlock)Part("Name")).TextDecorations is { Count: > 0 });
            }
        });
    }

    [Fact]
    public void OnlyTheNameIsStruckThroughNotWhatFollowsIt()
    {
        Sta.Run(() =>
        {
            var thumb = new ThumbnailWindow { Caption = "Fake Pilot 1 · J164738", StruckLetters = 12 };
            var text = (TextBlock)typeof(ThumbnailWindow).GetField("_captionText", Inside)!.GetValue(thumb)!;
            var runs = text.Inlines.OfType<System.Windows.Documents.Run>().ToList();
            Assert.Equal(new[] { "Fake Pilot 1", " · J164738" }, runs.Select(r => r.Text));
            Assert.Single(runs[0].TextDecorations);
            Assert.Empty(runs[1].TextDecorations);
            Assert.Equal("Fake Pilot 1 · J164738", thumb.Caption);

            thumb.Caption = "Fake Pilot 1 · Jita";
            Assert.Equal(2, text.Inlines.Count);
            thumb.StruckLetters = 0;
            Assert.Equal("Fake Pilot 1 · Jita", text.Text);
            Assert.Empty(text.Inlines.OfType<System.Windows.Documents.Run>().SelectMany(r => r.TextDecorations));
            thumb.Close();
        });
    }

    /// <summary>OCTOPREVIEW_SHOT_SKIP gets a list with two skipped pilots, each way of marking them.</summary>
    [Fact]
    public void Pictures()
    {
        if (PictureWanted("OCTOPREVIEW_SHOT_SKIP") is not { } shot) return;
        Sta.Run(() =>
        {
            var ways = new (string, SkipLook)[] { ("fade", new(0.5, false, false)), ("cross", new(1, true, false)), ("strike", new(1, false, true)), ("all", new(0.5, true, true)) };
            foreach (var (name, look) in ways)
            {
                CompactRow Row(int n, bool active = false, bool skipped = false) => new("Fake Pilot " + n, "Fake Pilot " + n, new IntPtr(n), true, active,
                    skipped ? RowLamp.Out : RowLamp.Turning, Color.FromRgb(0x4D, 0xA3, 0xFF), null, "", default, System: "J164738", SittingOut: skipped);
                var list = new CompactList { Left = -7000, Top = -7000, Width = 300, SystemWanted = true, Skipped = look };
                list.Show();
                list.Show(new[] { new CompactSection("DPS", new[] { Row(1), Row(2, active: true), Row(3, skipped: true), Row(4), Row(5, skipped: true) }, "g") });
                list.UpdateLayout();
                var frame = new DispatcherFrame();
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
                timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
                timer.Start();
                Dispatcher.PushFrame(frame);
                var content = (FrameworkElement)list.Content;
                list.Content = null;
                Picture(content, shot.Replace(".png", $"-{name}.png"), 310, 160);
                list.Close();

                // The preview's own strip. The cross is a window over the picture, see SittingOutCrossTests.
                var thumb = new ThumbnailWindow { Caption = "Fake Pilot 3 · J164738", StruckLetters = look.Strike ? 12 : 0 };
                var strip = (FrameworkElement)thumb.Content;
                thumb.Content = null;
                Picture(strip, shot.Replace(".png", $"-tile-{name}.png"), 204, 139);
                thumb.Close();
            }
        });
    }

    /// <summary>A step is cheap: it is asked for at every step of a held roll, on the thread the next press waits for.</summary>
    [Fact]
    public void AStepCostsNextToNothing()
    {
        Sta.Run(() =>
        {
            using var desk = new Desk(20);
            desk.Group("A", true, true, Enumerable.Range(1, 20).ToArray());
            desk.Open();
            var handles = desk.Pilots.Values.ToList();
            desk.Previews.NoteSwitchIntent(handles[0]);

            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 0; i < 1000; i++) desk.Previews.NoteSwitchIntent(handles[i % 20]);
            Assert.True(watch.Elapsed.TotalMilliseconds / 1000 < 2, $"{watch.Elapsed.TotalMilliseconds / 1000:0.000} ms a step");
        });
    }
}
