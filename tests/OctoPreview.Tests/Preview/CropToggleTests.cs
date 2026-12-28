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
/// One key that puts the crops away and brings them back.
///
/// There was no way to do it at all: the preview switch never touched the
/// crops, so putting them away meant unticking each one and ticking them all
/// back afterwards. The per-region Hotkey field in the config looked like the
/// feature and was dead - nothing read it or wrote it, ever.
///
/// They are hidden rather than closed. Closing loses the DWM registration, and
/// reopening a dozen of them pumps messages, which is the path that used to
/// take the tool down on the third crop.
/// </summary>
public sealed class CropToggleTests
{
    private static Window FakeClient(string title) =>
        new() { Title = title, Width = 300, Height = 200, Left = -7000, Top = -7000, ShowInTaskbar = false };

    private static WindowInfo Info(IntPtr handle, uint pid, string character) => new()
    {
        Handle = handle, ProcessId = pid, Title = "EVE - " + character,
        Character = character, StartedAt = DateTime.Now,
    };

    /// <summary>Runs a body with three crops open on one running client.</summary>
    private static void WithThreeCrops(Action<AppConfig, PreviewManager, Func<IList>, Func<Window[]>> body)
    {
        Sta.Run(() =>
        {
            var alpha = FakeClient("EVE - Alpha");
            alpha.Show();
            var handle = new WindowInteropHelper(alpha).Handle;

            var config = new AppConfig { DeveloperMode = true };   // crops live in developer mode

            // Crops stand down with the previews (Alt+F11), and a fresh config
            // has the previews off. The key under test is the other switch.
            config.Preview.FloatingPreviews = true;

            // Quiet on the desktop. These are real windows - that is the point
            // of the test - but EVE is never in front of a test runner, so the
            // switch the players use for exactly this keeps them off the screen
            // while it runs. Crops have their own switch and are unaffected,
            // which is what this class is about.
            config.Preview.HideWhenEveInactive = true;


            var windows = new List<WindowInfo> { Info(handle, 1, "Alpha") };
            var tracker = new ClientTracker(config)
            {
                Source = () => windows,
                HealthSource = _ => ClientHealth.Ok,
                ConnectionSource = () => new HashSet<uint>(),
            };
            tracker.Refresh();

            for (var i = 0; i < 3; i++)
                config.PinnedRegions.Add(new PinnedRegion
                {
                    Character = "Alpha", SourceWidth = 50, SourceHeight = 40, Left = -6900 + i * 60, Top = -6900,
                });

            using var previews = new PreviewManager(config, tracker);
            var pinnedField = typeof(PreviewManager).GetField("_pinned", BindingFlags.NonPublic | BindingFlags.Instance)!;

            IList Pinned() => (IList)pinnedField.GetValue(previews)!;
            Window[] Overlays() => Pinned().Cast<object>()
                .Select(t => (Window)t.GetType().GetField("Item2")!.GetValue(t)!).ToArray();

            previews.Start();
            body(config, previews, Pinned, Overlays);

            alpha.Close();
        });
    }

    [Fact]
    public void TheKeyPutsEveryCropAwayAndBringsThemAllBack()
    {
        WithThreeCrops((config, previews, pinned, overlays) =>
        {
            Assert.Equal(3, pinned().Count);
            Assert.All(overlays(), w => Assert.Equal(Visibility.Visible, w.Visibility));

            previews.ToggleCrops();

            Assert.False(previews.CropsVisible);
            Assert.All(overlays(), w => Assert.Equal(Visibility.Hidden, w.Visibility));

            // Hidden, not closed: the same windows, still registered with DWM.
            Assert.Equal(3, pinned().Count);

            previews.ToggleCrops();

            Assert.True(previews.CropsVisible);
            Assert.All(overlays(), w => Assert.Equal(Visibility.Visible, w.Visibility));
        });
    }

    [Fact]
    public void TheChoiceIsRemembered()
    {
        WithThreeCrops((config, previews, _, _) =>
        {
            Assert.True(config.Preview.CropsVisible);

            previews.ToggleCrops();
            Assert.False(config.Preview.CropsVisible);

            previews.ToggleCrops();
            Assert.True(config.Preview.CropsVisible);
        });
    }

    [Fact]
    public void ACropAppearingWhileTheyAreHiddenStaysHidden()
    {
        WithThreeCrops((config, previews, pinned, overlays) =>
        {
            previews.ToggleCrops();
            Assert.All(overlays(), w => Assert.Equal(Visibility.Hidden, w.Visibility));

            // A fourth crop, added while they are put away. Nothing should pop
            // back onto the screen on its own.
            config.PinnedRegions.Add(new PinnedRegion
            {
                Character = "Alpha", SourceWidth = 40, SourceHeight = 30,
            });
            typeof(PreviewManager).GetMethod("SyncPinnedRegions", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(previews, null);

            Assert.Equal(4, pinned().Count);
            Assert.All(overlays(), w => Assert.Equal(Visibility.Hidden, w.Visibility));
        });
    }

    [Fact]
    public void HidingTheCropsLeavesThePreviewsAlone()
    {
        WithThreeCrops((config, previews, _, _) =>
        {
            var before = config.Preview.FloatingPreviews;

            previews.ToggleCrops();

            Assert.Equal(before, config.Preview.FloatingPreviews);
            Assert.Equal(before, previews.OverlaysVisible);
        });
    }

    [Fact]
    public void TheKeyIsInTheDefaultsSoItWorksOutOfTheBox()
    {
        var config = new AppConfig { DeveloperMode = true };   // crops live in developer mode

        var binding = config.Hotkeys.FirstOrDefault(b => b.Action == "ToggleCrops");
        Assert.NotNull(binding);
        Assert.False(string.IsNullOrWhiteSpace(binding!.Gesture));

        // And it must not collide with the keys already claimed.
        Assert.Single(config.Hotkeys, b => b.Gesture == binding.Gesture);
    }
}
