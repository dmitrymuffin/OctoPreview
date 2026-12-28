using System;
using System.Collections.Generic;
using System.Reflection;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using OctoPreview.Clients;
using OctoPreview.Config;
using OctoPreview.Diagnostics;
using OctoPreview.Interop;
using OctoPreview.Preview;
using Xunit;

namespace OctoPreview.Tests.Preview;

/// <summary>
/// At a start, now and then, four previews showed only their system names
/// floating over the game: the previews had lost their place above
/// everything and sat under the client, while the labels - windows of their
/// own - stayed on top. Only the preview in front was ever put back. Every
/// preview is now kept on its footing once a second.
/// </summary>
public sealed class PreviewStandingTests
{
    private static ThumbnailWindow Shown()
    {
        var tile = new ThumbnailWindow { Left = -6000, Top = -6000, Width = 178, Height = 112, ShowActivated = false };
        tile.Show();
        tile.SetSystem("J900404");
        tile.UpdateLayout();
        return tile;
    }

    private static bool Topmost(IntPtr hwnd) =>
        (NativeMethods.GetWindowLongW(hwnd, NativeMethods.GWL_EXSTYLE) & NativeMethods.WS_EX_TOPMOST) != 0;

    [Fact]
    public void APreviewThatLostItsPlaceAboveEverythingIsPutBack()
    {
        Sta.Run(() =>
        {
            var tile = Shown();
            Assert.True(Topmost(tile.Self));
            Assert.Null(tile.KeepStanding());

            // What the game, or the shell, did to it.
            NativeMethods.SetWindowPos(tile.Self, new IntPtr(-2), 0, 0, 0, 0,       // HWND_NOTOPMOST
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
            Assert.False(Topmost(tile.Self));

            Assert.Contains("lost its place", tile.KeepStanding());
            Assert.True(Topmost(tile.Self));
            Assert.Null(tile.KeepStanding());

            tile.Close();
        });
    }

    [Fact]
    public void AHiddenPreviewDoesNotLeaveItsLabelsUp()
    {
        Sta.Run(() =>
        {
            var tile = Shown();
            var overlay = (Window)typeof(ThumbnailWindow).GetField("_overlay", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(tile)!;
            var label = new WindowInteropHelper(overlay).Handle;
            Assert.True(NativeMethods.IsWindowVisible(label));

            tile.Visibility = Visibility.Hidden;
            Assert.False(NativeMethods.IsWindowVisible(label));

            // Brought back up behind the tool's back.
            overlay.Show();
            Assert.True(NativeMethods.IsWindowVisible(label));

            Assert.Contains("labels were up", tile.KeepStanding());
            Assert.False(NativeMethods.IsWindowVisible(label));

            tile.Close();
        });
    }

    /// <summary>
    /// Fake clients started with the tool's own window not yet in front and
    /// "hide while EVE is not in front" on: the previews were made put away,
    /// and a few seconds later the error log said each of them "was not on
    /// screen though shown". WPF had hidden them a moment after Show() had
    /// marked them shown again, so the tick that brought them back found
    /// nothing to change. A preview made put away is not shown at all now,
    /// and comes back like any other.
    /// </summary>
    [Fact]
    public void APreviewMadeWhilePutAwayComesBackWithoutAFault()
    {
        Sta.Run(() =>
        {
            var config = new AppConfig();
            config.Preview.FloatingPreviews = true;

            // EVE is never in front of a test runner, so the previews are made
            // put away by the rule itself.
            config.Preview.HideWhenEveInactive = true;

            var fleet = FakeClients.Build(3);
            var tracker = new ClientTracker(config) { Source = () => fleet };
            tracker.Refresh();

            using var previews = new PreviewManager(config, tracker);
            var tick = typeof(PreviewManager).GetMethod("Tick", BindingFlags.NonPublic | BindingFlags.Instance)!;
            void Tick() => tick.Invoke(previews, null);
            int Faults() => (int)typeof(PreviewManager).GetField("_standingFixes", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(previews)!;

            previews.Sync();
            Settle();

            var tiles = new List<ThumbnailWindow>();
            for (var i = 1; i <= 3; i++) tiles.Add(previews.TileOf($"Fake Pilot {i:00}")!);

            // Off the screen, and saying so.
            foreach (var tile in tiles)
            {
                Assert.False(NativeMethods.IsWindowVisible(tile.Self));
                Assert.False(tile.IsVisible);
            }

            // The player is back: one tick shows them, the next one checks.
            config.Preview.HideWhenEveInactive = false;
            Tick();
            Settle();
            Tick();

            Assert.Equal(0, Faults());
            foreach (var tile in tiles)
            {
                Assert.Equal(Visibility.Visible, tile.Visibility);
                Assert.True(NativeMethods.IsWindowVisible(tile.Self));
                Assert.Null(tile.KeepStanding());
            }
        });
    }

    /// <summary>Lets the dispatcher do what it was asked to do later - showing and hiding windows among it.</summary>
    private static void Settle()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }
}
