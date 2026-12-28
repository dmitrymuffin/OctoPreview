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
/// Crops: the overlays that mirror one rectangle out of a client's window.
///
/// The crash these exist to keep dead was "Collection was modified" on adding
/// the third crop. Every change used to close every overlay and open them all
/// again, and opening a window pumps messages, which let the next change start
/// while the first was still walking its list. So changes are a diff now, and
/// a sync that starts while one is running is a no-op.
/// </summary>
public sealed class PinnedRegionTests
{
    /// <summary>A window for DWM to mirror. Any real top-level window will do.</summary>
    private static Window FakeClient(string title) =>
        new() { Title = title, Width = 300, Height = 200, Left = -5000, Top = -5000, ShowInTaskbar = false };

    private static WindowInfo Info(IntPtr handle, uint pid, string character) =>
        new() { Handle = handle, ProcessId = pid, Title = "EVE - " + character, Character = character, StartedAt = DateTime.Now };

    [Fact]
    public void CropsAreOpenedAndClosedOneAtATimeNeverAllAtOnce()
    {
        Sta.Run(() =>
        {
            var alpha = FakeClient("EVE - Alpha");
            alpha.Show();
            var handle = new WindowInteropHelper(alpha).Handle;

            var config = new AppConfig { DeveloperMode = true };   // crops live in developer mode

            // Quiet on the desktop: these are real windows, and EVE is never in
            // front of a test runner, so the players' own switch keeps the
            // previews off the screen. Crops have their own and are unaffected -
            // which is exactly what this class is about.
            config.Preview.HideWhenEveInactive = true;
            var tracker = new ClientTracker(config)
            {
                Source = () => new List<WindowInfo> { Info(handle, 1, "Alpha") },
            };
            tracker.Refresh();

            for (var i = 0; i < 3; i++)
                config.PinnedRegions.Add(new PinnedRegion
                {
                    // Off screen, like the fake clients: these are real windows
                    // and nothing here measures where they are.
                    Character = "Alpha", SourceWidth = 50, SourceHeight = 40, Left = -6900 + i * 60, Top = -6900,
                });

            using var previews = new PreviewManager(config, tracker);
            var pinnedField = typeof(PreviewManager).GetField("_pinned", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var sync = typeof(PreviewManager).GetMethod("SyncPinnedRegions", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var guard = typeof(PreviewManager).GetField("_syncingPinned", BindingFlags.NonPublic | BindingFlags.Instance)!;

            IList Pinned() => (IList)pinnedField.GetValue(previews)!;
            object[] Windows() => Pinned().Cast<object>()
                .Select(t => t.GetType().GetField("Item2")!.GetValue(t)!).ToArray();

            previews.Start();
            Assert.Equal(3, Pinned().Count);
            var before = Windows();

            sync.Invoke(previews, null);
            Assert.Equal(3, Pinned().Count);
            Assert.Equal(before, Windows());           // the same window objects, not new ones

            previews.SetRegionEnabled(config.PinnedRegions[1], false);
            Assert.Equal(2, Pinned().Count);
            Assert.All(Windows(), w => Assert.Contains(w, before));

            previews.SetRegionEnabled(config.PinnedRegions[1], true);
            Assert.Equal(3, Pinned().Count);
            Assert.Equal(2, Windows().Count(w => before.Contains(w)));

            previews.RemoveRegion(config.PinnedRegions[0]);
            Assert.Equal(2, Pinned().Count);
            Assert.Equal(2, config.PinnedRegions.Count);

            config.PinnedRegions.Add(new PinnedRegion { Character = "Alpha", SourceWidth = 50, SourceHeight = 40, Left = -6900, Top = -6800 });
            sync.Invoke(previews, null);
            Assert.Equal(3, Pinned().Count);

            // The re-entrancy guard: this is the state the message pump used to
            // leave the manager in when opening a window let the next change run.
            guard.SetValue(previews, true);
            config.PinnedRegions.Add(new PinnedRegion { Character = "Alpha", SourceWidth = 50, SourceHeight = 40, Left = -6900, Top = -6800 });
            sync.Invoke(previews, null);
            Assert.Equal(3, Pinned().Count);

            guard.SetValue(previews, false);
            sync.Invoke(previews, null);
            Assert.Equal(4, Pinned().Count);

            alpha.Close();
        });
    }

    [Fact]
    public void ACropOfAPilotOnTheCharacterScreenIsNotRebuiltEverySecond()
    {
        Sta.Run(() =>
        {
            var alpha = FakeClient("EVE - Alpha");
            alpha.Show();
            var handle = new WindowInteropHelper(alpha).Handle;

            var config = new AppConfig { DeveloperMode = true };   // crops live in developer mode

            // Quiet on the desktop: these are real windows, and EVE is never in
            // front of a test runner, so the players' own switch keeps the
            // previews off the screen. Crops have their own and are unaffected -
            // which is exactly what this class is about.
            config.Preview.HideWhenEveInactive = true;
            var windows = new List<WindowInfo> { Info(handle, 1, "Alpha") };
            var tracker = new ClientTracker(config)
            {
                Source = () => windows,
                HealthSource = _ => ClientHealth.Ok,
                ConnectionSource = () => new HashSet<uint>(),
            };
            tracker.Refresh();

            config.PinnedRegions.Add(new PinnedRegion { Character = "Alpha", SourceWidth = 50, SourceHeight = 40, Left = -6900, Top = -6800 });

            using var previews = new PreviewManager(config, tracker);
            var pinnedField = typeof(PreviewManager).GetField("_pinned", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var sync = typeof(PreviewManager).GetMethod("SyncPinnedRegions", BindingFlags.NonPublic | BindingFlags.Instance)!;
            IList Pinned() => (IList)pinnedField.GetValue(previews)!;
            object Window() => Pinned()[0]!.GetType().GetField("Item2")!.GetValue(Pinned()[0])!;

            previews.Start();
            Assert.Single(Pinned());
            var before = Window();

            // The pilot drops to the character screen. The window is the same
            // window, so the crop belongs to it still - and rebuilding it on
            // every tick is what made the picture blink.
            windows[0] = new WindowInfo
            {
                Handle = handle, ProcessId = 1, Title = "EVE", Character = "",
                StartedAt = DateTime.Now,
            };
            tracker.Refresh();

            for (var i = 0; i < 5; i++) sync.Invoke(previews, null);

            Assert.Single(Pinned());
            Assert.Same(before, Window());

            alpha.Close();
        });
    }

    [Fact]
    public void ACropWaitsForItsPilotToLogIn()
    {
        Sta.Run(() =>
        {
            var alpha = FakeClient("EVE - Alpha");
            alpha.Show();
            var alphaHandle = new WindowInteropHelper(alpha).Handle;

            var config = new AppConfig { DeveloperMode = true };   // crops live in developer mode

            // Quiet on the desktop: these are real windows, and EVE is never in
            // front of a test runner, so the players' own switch keeps the
            // previews off the screen. Crops have their own and are unaffected -
            // which is exactly what this class is about.
            config.Preview.HideWhenEveInactive = true;
            var tracker = new ClientTracker(config)
            {
                Source = () => new List<WindowInfo> { Info(alphaHandle, 1, "Alpha") },
            };
            tracker.Refresh();

            config.PinnedRegions.Add(new PinnedRegion { Character = "Alpha", SourceWidth = 50, SourceHeight = 40, Left = -6900, Top = -6800 });
            config.PinnedRegions.Add(new PinnedRegion { Character = "Beta", SourceWidth = 50, SourceHeight = 40 });

            using var previews = new PreviewManager(config, tracker);
            var pinnedField = typeof(PreviewManager).GetField("_pinned", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var sync = typeof(PreviewManager).GetMethod("SyncPinnedRegions", BindingFlags.NonPublic | BindingFlags.Instance)!;
            IList Pinned() => (IList)pinnedField.GetValue(previews)!;

            previews.Start();
            Assert.Single(Pinned());                   // nothing to mirror for a pilot who is not running

            var beta = FakeClient("EVE - Beta");
            beta.Show();
            var betaHandle = new WindowInteropHelper(beta).Handle;
            tracker.Source = () => new List<WindowInfo> { Info(alphaHandle, 1, "Alpha"), Info(betaHandle, 2, "Beta") };
            tracker.Refresh();

            sync.Invoke(previews, null);
            Assert.Equal(2, Pinned().Count);

            alpha.Close();
            beta.Close();
        });
    }
}
