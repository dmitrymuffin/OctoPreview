using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Windows;
using System.Windows.Interop;
using OctoPreview.Clients;
using OctoPreview.Config;
using OctoPreview.Preview;
using Xunit;

namespace OctoPreview.Tests.Preview;

/// <summary>
/// A group shown as a compact list is the same group, so every rule that
/// applies to previews has to apply to it: the switches that put the overlays
/// away, the lock, and the keys.
///
/// Checked rather than assumed. Two of these were untrue when the question was
/// asked: the lock did not reach a list at all, and nothing had ever confirmed
/// that a pilot who is a line rather than a tile is still in the rotation.
/// </summary>
public sealed class CompactRulesTests
{
    private static Window FakeClient(string title) =>
        new() { Title = title, Width = 300, Height = 200, Left = -7000, Top = -7000, ShowInTaskbar = false };

    private static WindowInfo Info(IntPtr handle, string character) => new()
    {
        Handle = handle, ProcessId = 1, Title = "EVE - " + character,
        Character = character, StartedAt = DateTime.Now,
    };

    /// <summary>One client, one group holding them, shown as a list.</summary>
    private static void WithList(Action<AppConfig, PreviewManager, CompactList, ClientTracker, Action> body)
    {
        Sta.Run(() =>
        {
            var window = FakeClient("EVE - Alpha");
            window.Show();
            var handle = new WindowInteropHelper(window).Handle;

            var config = new AppConfig();
            config.Preview.FloatingPreviews = true;

            // The list starts visible for these cases; the hide-while-not-in-EVE
            // rule is now on by default, and a test runner is never EVE in front,
            // so a case that is not about that rule turns it off to get a baseline.
            config.Preview.HideWhenEveInactive = false;

            var group = new HotkeyGroup { Name = "Pack", Compact = true };
            group.Members.Add("Alpha");
            config.CharacterGroups.Add(group);

            // A profile claims the groups whose keys it answers to. Load() does
            // this for a config off disk; one built here has to say so itself,
            // or the group has no keys and the rotation below would be empty
            // for a reason that has nothing to do with the list.
            config.Active.Groups.Add(group.Id);

            var tracker = new ClientTracker(config)
            {
                Source = () => new List<WindowInfo> { Info(handle, "Alpha") },
                HealthSource = _ => ClientHealth.Ok,
                ConnectionSource = () => new HashSet<uint>(),
            };
            tracker.Refresh();

            using var previews = new PreviewManager(config, tracker);

            var tick = typeof(PreviewManager).GetMethod("Tick", BindingFlags.NonPublic | BindingFlags.Instance)!;
            void Tick() => tick.Invoke(previews, null);

            previews.Sync();
            Tick();

            var lists = (IDictionary)typeof(PreviewManager)
                .GetField("_lists", BindingFlags.NonPublic | BindingFlags.Instance)!
                .GetValue(previews)!;

            var list = (CompactList)lists[group.Id]!;

            try { body(config, previews, list, tracker, Tick); }
            finally { window.Close(); }
        });
    }

    [Fact]
    public void TheGroupIsALineInsteadOfATileAndStillTurnsWithTheKeys()
    {
        WithList((config, previews, list, tracker, tick) =>
        {
            var tiles = (IDictionary)typeof(PreviewManager)
                .GetField("_tiles", BindingFlags.NonPublic | BindingFlags.Instance)!
                .GetValue(previews)!;

            Assert.Empty(tiles);
            Assert.NotNull(list);

            // And the keys do not care which of the two it is: a rotation is
            // built from the clients and the group, never from the previews, so
            // a pilot who is a line is still a pilot the keys step to.
            var tally = RotationTally.Of(config, tracker);
            Assert.Equal(1, tally.Turning);
            Assert.Equal(0, tally.Skipped);
        });
    }

    [Fact]
    public void GroupsThatAskToShareGetOneWindowAndTheRestKeepTheirOwn()
    {
        Sta.Run(() =>
        {
            var window = FakeClient("EVE - Alpha");
            window.Show();
            var handle = new WindowInteropHelper(window).Handle;

            var config = new AppConfig();
            config.Preview.FloatingPreviews = true;

            HotkeyGroup Make(string name, bool shared)
            {
                var g = new HotkeyGroup { Name = name, Compact = true, CompactShared = shared };
                g.Members.Add("Alpha");
                config.CharacterGroups.Add(g);
                config.Active.Groups.Add(g.Id);
                return g;
            }

            Make("Belts", shared: true);
            Make("Roam", shared: true);
            var alone = Make("Scouts", shared: false);

            var tracker = new ClientTracker(config)
            {
                Source = () => new List<WindowInfo> { Info(handle, "Alpha") },
                HealthSource = _ => ClientHealth.Ok,
                ConnectionSource = () => new HashSet<uint>(),
            };
            tracker.Refresh();

            using var previews = new PreviewManager(config, tracker);
            previews.Sync();

            var lists = (IDictionary)typeof(PreviewManager)
                .GetField("_lists", BindingFlags.NonPublic | BindingFlags.Instance)!
                .GetValue(previews)!;

            // Two windows for three groups: the two that asked to share are in
            // one, and the one that did not keeps its own.
            Assert.Equal(2, lists.Count);
            Assert.True(lists.Contains("shared"));
            Assert.True(lists.Contains(alone.Id));

            window.Close();
        });
    }

    [Fact]
    public void HidingTheOverlaysWhileEveIsNotInFrontHidesTheListToo()
    {
        WithList((config, previews, list, tracker, tick) =>
        {
            Assert.Equal(Visibility.Visible, list.Visibility);

            // EVE is never in front of a test runner, so this is the switch
            // doing the hiding rather than the test faking it.
            config.Preview.HideWhenEveInactive = true;
            tick();
            Assert.Equal(Visibility.Hidden, list.Visibility);

            config.Preview.HideWhenEveInactive = false;
            tick();
            Assert.Equal(Visibility.Visible, list.Visibility);
        });
    }

    [Fact]
    public void TheKeyThatPutsTheOverlaysAwayPutsTheListAway()
    {
        WithList((config, previews, list, tracker, tick) =>
        {
            previews.ToggleOverlays();
            Assert.Equal(Visibility.Hidden, list.Visibility);

            previews.ToggleOverlays();
            Assert.Equal(Visibility.Visible, list.Visibility);
        });
    }

    [Fact]
    public void TheLockReachesTheList()
    {
        WithList((config, previews, list, tracker, tick) =>
        {
            Assert.False(list.ClickThrough);

            previews.ToggleLock();
            Assert.False(previews.Unlocked);
            Assert.True(list.ClickThrough);

            previews.ToggleLock();
            Assert.False(list.ClickThrough);
        });
    }
}
