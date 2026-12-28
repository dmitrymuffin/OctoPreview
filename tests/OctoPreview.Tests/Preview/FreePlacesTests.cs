using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Interop;
using OctoPreview.Clients;
using OctoPreview.Config;
using OctoPreview.Preview;
using Xunit;

namespace OctoPreview.Tests.Preview;

/// <summary>
/// 17.12, the owner's desk: clients started while others were already logged
/// in had their previews put on top of the pilots'. The cells of the login
/// windows and of the pilots are the same row, 176 apart and 178 wide.
/// </summary>
public sealed class FreePlacesTests
{
    /// <summary>The owner's row of seven, two pixels into each other as his is, made small enough for any screen the tests run on.</summary>
    private static readonly double[] Row = Enumerable.Range(0, 7).Select(i => i * (PreviewSettings.WidthForScale(1) - 2)).ToArray();
    private static Rect At(double x, double y = 0) => new(x, y, 178, 100);

    [Fact]
    public void WhoeverCanHaveItsOwnPlaceGetsItBeforeAnybodyIsMoved()
    {
        // The first wants a taken place, and the second's is the first free cell.
        var places = FreePlaces.Settle(new[] { At(802) }, new[] { At(802), At(978) }, new[] { new Point(978, 0), new Point(1154, 0) });
        Assert.Equal(new[] { new Point(1154, 0), new Point(978, 0) }, places);
    }

    [Fact]
    public void ARowMadeByHandIsNotAnOverlapAndAFullGridIsNotAnError()
    {
        Assert.False(FreePlaces.Overlap(At(802), At(978)));        // two pixels of each other
        Assert.True(FreePlaces.Overlap(At(802), At(970)));
        Assert.Equal(new Point(802, 0), FreePlaces.Settle(new[] { At(802) }, new[] { At(802) }, Array.Empty<Point>())[0]);
    }

    [Fact]
    public void AnAnchoredBlockGrowsOnlyWhenSomebodyIsInTheWay()
    {
        Point Slot(int i, int count) => StackLayout.Slot(i, count, 178, 100, null, PreviewFlow.Row, PreviewAnchor.TopCentre, new Rect(0, 0, 2560, 1400));
        var size = new Size(178, 100);

        Assert.Equal(new[] { Slot(0, 2), Slot(1, 2) }, FreePlaces.InBlock(2, size, Array.Empty<Rect>(), Slot));

        var pilots = Enumerable.Range(0, 3).Select(i => new Rect(Slot(i, 3), size)).ToList();
        var found = FreePlaces.InBlock(2, size, pilots, Slot)!;
        Assert.All(found, p => Assert.True(FreePlaces.Free(new Rect(p, size), pilots)));
    }

    // ---- on previews of the tool's own, none of them shown ----------------------------

    private sealed class Desk : IDisposable
    {
        private readonly List<Window> _windows = new();
        private readonly List<WindowInfo> _fleet = new();
        private readonly HashSet<int> _open = new();
        private readonly ClientTracker _tracker;
        public readonly AppConfig Config = new();
        public readonly PreviewManager Previews;

        public Desk(Action<AppConfig> set)
        {
            // EVE is never in front of a test runner, so nothing here comes on screen.
            Config.Preview.HideWhenEveInactive = true;
            set(Config);
            var started = DateTime.Now;
            for (var i = 0; i < 8; i++)
            {
                var window = new Window { Left = -20000, Top = -20000, Width = 200, Height = 100, ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None };
                window.Show();
                _windows.Add(window);
                _fleet.Add(new WindowInfo { Handle = new WindowInteropHelper(window).Handle, ProcessId = (uint)(100000 + i), Title = "EVE", StartedAt = started.AddSeconds(i) });
            }
            _tracker = new ClientTracker(Config) { Source = () => _fleet.Where((_, i) => _open.Contains(i)).ToList() };
            Previews = new PreviewManager(Config, _tracker);
        }

        public void Start(params int[] clients) { foreach (var i in clients) _open.Add(i); Sync(); }
        public void Quit(int client) { _open.Remove(client); Sync(); }

        public void LogIn(int client, string pilot)
        {
            _fleet[client].Character = pilot;
            _fleet[client].Title = "EVE - " + pilot;
            Sync();
        }

        private void Sync() { _tracker.Refresh(); Previews.Sync(); }

        private IEnumerable<(IntPtr Handle, ThumbnailWindow Thumb)> Tiles() =>
            ((IDictionary)typeof(PreviewManager).GetField("_tiles", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(Previews)!)
            .Values.Cast<object>().Select(t => ((IntPtr)t.GetType().GetProperty("Handle")!.GetValue(t)!, (ThumbnailWindow)t.GetType().GetProperty("Thumb")!.GetValue(t)!));

        public ThumbnailWindow Of(int client) => Tiles().Single(t => t.Handle == _fleet[client].Handle).Thumb;
        public double X(int client) => Of(client).Left;

        public void AssertNobodyIsOnAnybody()
        {
            var all = Tiles().Select(t => new Rect(t.Thumb.Left, t.Thumb.Top, t.Thumb.Width, t.Thumb.Height)).ToList();
            for (var i = 0; i < all.Count; i++)
                for (var j = i + 1; j < all.Count; j++)
                    Assert.False(FreePlaces.Overlap(all[i], all[j]), $"{all[i]} and {all[j]}");
        }

        // Closed, not left to the end of the thread: a window that outlives its
        // thread can take the whole test run down with it.
        public void Dispose()
        {
            Previews.Dispose();
            foreach (var window in _windows) window.Close();
        }
    }

    private static PreviewPlacement Place(double x) => new() { Left = x, Top = 0, Positioned = true };

    /// <summary>The owner's: login windows 1 and 4 share a cell, and the pilots' cells are the same row.</summary>
    private static void Owners(AppConfig config)
    {
        config.Preview.Scale = 1;
        config.Preview.NewPreviewAnchor = PreviewAnchor.Custom;
        config.Preview.NewPreviewFlow = PreviewFlow.Row;
        var logins = new[] { 3, 1, 2, 3, 4, 5, 6 };
        for (var i = 0; i < logins.Length; i++) config.BlankPlacements[(i + 1).ToString()] = Place(Row[logins[i]]);
        for (var i = 0; i < Row.Length; i++) config.Placements["Fake Pilot " + i] = Place(Row[i]);
    }

    [Fact]
    public void ClientsStartedAfterALoginTakeTheFreeCellsOfTheRow()
    {
        Sta.Run(() =>
        {
            using var desk = new Desk(Owners);
            for (var i = 1; i <= 5; i++) { desk.Start(i - 1); desk.LogIn(i - 1, "Fake Pilot " + i); }      // cells 1 to 5
            desk.AssertNobodyIsOnAnybody();

            desk.Start(5, 6);
            desk.AssertNobodyIsOnAnybody();
            Assert.Equal(new[] { Row[0], Row[6] }, new[] { desk.X(5), desk.X(6) }.OrderBy(x => x));
            for (var i = 1; i <= 5; i++) Assert.Equal(Row[i], desk.X(i - 1));                              // no pilot was moved

            // The pilot of a cell a login window stands in: the pilot gets it, the window steps aside.
            var other = desk.X(5) == Row[0] ? 6 : 5;
            desk.LogIn(other, "Fake Pilot 0");
            Assert.Equal(Row[0], desk.X(other));
            desk.AssertNobodyIsOnAnybody();

            // More clients than cells: on, not over.
            desk.Start(7);
            desk.AssertNobodyIsOnAnybody();
        });
    }

    [Fact]
    public void EveryLoginOfAWholeFleetOneByOneLeavesNobodyOnAnybody()
    {
        Sta.Run(() =>
        {
            using var desk = new Desk(Owners);
            desk.Start(0, 1, 2, 3, 4, 5, 6);
            desk.AssertNobodyIsOnAnybody();
            foreach (var (client, pilot) in new[] { (3, 0), (0, 3), (6, 1), (1, 6), (5, 2), (2, 5), (4, 4) })
            {
                desk.LogIn(client, "Fake Pilot " + pilot);
                desk.AssertNobodyIsOnAnybody();
                Assert.Equal(Row[pilot], desk.X(client));
            }
        });
    }

    [Fact]
    public void AFreePlaceIsStillTheOneTheNumberSays()
    {
        Sta.Run(() =>
        {
            using var desk = new Desk(Owners);
            desk.Start(0, 1, 2);
            Assert.Equal(new[] { Row[3], Row[1], Row[2] }, new[] { desk.X(0), desk.X(1), desk.X(2) });
        });
    }

    [Fact]
    public void AgainstAnEdgeTheLoginWindowsStandBesideThePilotsToo()
    {
        Sta.Run(() =>
        {
            using var desk = new Desk(config =>
            {
                config.Preview.Scale = 1;
                config.Preview.NewPreviewAnchor = PreviewAnchor.TopLeft;
                config.Preview.NewPreviewFlow = PreviewFlow.Row;
                config.Placements["Fake Pilot 1"] = new PreviewPlacement { Left = StackLayout.Edge, Top = StackLayout.Edge, Positioned = true };
            });
            desk.Start(0);
            desk.LogIn(0, "Fake Pilot 1");
            desk.Start(1, 2);
            desk.AssertNobodyIsOnAnybody();
            Assert.Equal(StackLayout.Edge, desk.X(0));
        });
    }

    [Fact]
    public void ALoginWindowPutOnAPilotByHandStaysUntilTheNextClientComes()
    {
        Sta.Run(() =>
        {
            using var desk = new Desk(Owners);
            desk.Start(0);
            desk.LogIn(0, "Fake Pilot 4");
            desk.Start(1);

            var login = desk.Of(1);
            (login.Left, login.Top) = (Row[4], 0);
            ((Action)typeof(ThumbnailWindow).GetField("Moved", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(login)!)();
            Assert.Equal(Row[4], login.Left);

            desk.Start(2);
            desk.AssertNobodyIsOnAnybody();
            Assert.Equal(Row[4], desk.X(0));
        });
    }
}
