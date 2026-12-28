using System;
using System.Collections.Generic;
using System.Linq;
using OctoPreview.Clients;
using OctoPreview.Config;
using Xunit;

namespace OctoPreview.Tests.Clients;

/// <summary>
/// Who is in which window, over a session.
///
/// The window is the thing that persists; the pilot comes and goes. Everything
/// the player set up is filed under the pilot, so the tracker's job is to keep
/// saying who a window counts as even while nobody is flying it - and to stop
/// saying it the moment that pilot turns up somewhere else.
/// </summary>
public sealed class ClientTrackerTests
{
    private static WindowInfo Window(int handle, string character, DateTime? started = null) => new()
    {
        Handle = new IntPtr(handle),
        ProcessId = (uint)handle,
        StartedAt = started ?? new DateTime(2026, 9, 12, 16, 0, handle % 60, DateTimeKind.Local),
        Title = character.Length > 0 ? "EVE - " + character : "EVE",
        Character = character,
    };

    /// <summary>A tracker whose window list and health are both handed in.</summary>
    private static ClientTracker Fake(AppConfig config, List<WindowInfo> windows) => new(config)
    {
        Source = () => windows,
        HealthSource = _ => ClientHealth.Ok,
    };

    private static EveClient One(ClientTracker tracker, int handle) =>
        tracker.Clients.Single(c => c.Handle == new IntPtr(handle));

    [Fact]
    public void ALoginScreenNobodyHasUsedIsBlank()
    {
        using var dir = new TempFolder("octo-tracker");
        var config = AppConfig.Load(dir.File("config.json"));
        var windows = new List<WindowInfo> { Window(1, "") };

        var tracker = Fake(config, windows);
        tracker.Refresh();

        var client = One(tracker, 1);
        Assert.Equal(ClientPresence.Blank, client.Presence);
        Assert.Equal("", client.EffectiveCharacter);
        Assert.True(client.LoggedOut);
    }

    [Fact]
    public void LoggingInMakesItPilotedAndLoggingOutLeavesItRemembered()
    {
        using var dir = new TempFolder("octo-tracker");
        var config = AppConfig.Load(dir.File("config.json"));
        var windows = new List<WindowInfo> { Window(1, "") };

        var tracker = Fake(config, windows);
        tracker.Refresh();

        windows[0] = Window(1, "Fake Pilot 14");
        tracker.Refresh();
        Assert.Equal(ClientPresence.Piloted, One(tracker, 1).Presence);
        Assert.Equal("Fake Pilot 14", One(tracker, 1).EffectiveCharacter);

        // The window is the same window and the same account. Forgetting the name
        // here is what used to throw away the preview's place on every logout.
        windows[0] = Window(1, "");
        tracker.Refresh();

        var client = One(tracker, 1);
        Assert.Equal(ClientPresence.Remembered, client.Presence);
        Assert.Equal("Fake Pilot 14", client.EffectiveCharacter);
        Assert.True(client.LoggedOut);
        Assert.Same(client, tracker.ByCharacter("Fake Pilot 14"));
    }

    [Fact]
    public void SwappingPilotsInOneWindowMovesEverythingToTheNewOne()
    {
        using var dir = new TempFolder("octo-tracker");
        var config = AppConfig.Load(dir.File("config.json"));
        var windows = new List<WindowInfo> { Window(1, "Fake Pilot 14") };

        var tracker = Fake(config, windows);
        tracker.Refresh();

        windows[0] = Window(1, "Fake Pilot 24");
        tracker.Refresh();

        var client = One(tracker, 1);
        Assert.Equal("Fake Pilot 24", client.EffectiveCharacter);
        Assert.Same(client, tracker.ByCharacter("Fake Pilot 24"));
        Assert.Null(tracker.ByCharacter("Fake Pilot 14"));
    }

    [Fact]
    public void APilotIsInOnePlaceAtATime()
    {
        using var dir = new TempFolder("octo-tracker");
        var config = AppConfig.Load(dir.File("config.json"));
        var windows = new List<WindowInfo> { Window(1, "Fake Pilot 14"), Window(2, "") };

        var tracker = Fake(config, windows);
        tracker.Refresh();

        // Logged out of the first client and into the second. Both windows would
        // otherwise answer to the name, and the hotkey would land on whichever
        // came first out of a dictionary.
        windows[0] = Window(1, "");
        windows[1] = Window(2, "Fake Pilot 14");
        tracker.Refresh();

        Assert.Equal(new IntPtr(2), tracker.ByCharacter("Fake Pilot 14")!.Handle);
        Assert.Equal("", One(tracker, 1).EffectiveCharacter);
        Assert.Equal(ClientPresence.Blank, One(tracker, 1).Presence);
    }

    [Fact]
    public void ALiveWindowWinsOverARememberedName()
    {
        using var dir = new TempFolder("octo-tracker");
        var config = AppConfig.Load(dir.File("config.json"));
        var windows = new List<WindowInfo> { Window(1, "Fake Pilot 14") };

        var tracker = Fake(config, windows);
        tracker.Refresh();

        windows[0] = Window(1, "");                    // logged out, still remembers Fake Pilot 14
        windows.Add(Window(2, "Fake Pilot 14"));               // and logged in over here
        tracker.Refresh();

        Assert.Equal(new IntPtr(2), tracker.ByCharacter("Fake Pilot 14")!.Handle);
    }

    [Fact]
    public void ClosingAWindowDropsIt()
    {
        using var dir = new TempFolder("octo-tracker");
        var config = AppConfig.Load(dir.File("config.json"));
        var windows = new List<WindowInfo> { Window(1, "Fake Pilot 14"), Window(2, "Fake Pilot 24") };

        var tracker = Fake(config, windows);
        tracker.Refresh();
        Assert.Equal(2, tracker.Clients.Count);

        windows.RemoveAt(0);
        tracker.Refresh();

        Assert.Single(tracker.Clients);
        Assert.Null(tracker.ByCharacter("Fake Pilot 14"));
    }

    [Fact]
    public void TheMemorySurvivesTheToolBeingRestarted()
    {
        using var dir = new TempFolder("octo-tracker");
        var path = dir.File("config.json");
        var config = AppConfig.Load(path);
        var started = new DateTime(2026, 9, 12, 16, 42, 29, DateTimeKind.Local);
        var windows = new List<WindowInfo> { Window(1, "Fake Pilot 14", started) };

        var tracker = Fake(config, windows);
        tracker.Refresh();
        windows[0] = Window(1, "", started);           // dropped to the character screen
        tracker.Refresh();
        config.Save(path);

        // A fresh tool, the same client still sitting on the character screen.
        // Its title says nothing; the process is all there is to file under.
        var second = AppConfig.Load(path);
        var reborn = new ClientTracker(second)
        {
            Source = () => new List<WindowInfo> { Window(1, "", started) },
            HealthSource = _ => ClientHealth.Ok,
        };
        reborn.Refresh();

        Assert.Equal(ClientPresence.Remembered, One(reborn, 1).Presence);
        Assert.Equal("Fake Pilot 14", One(reborn, 1).EffectiveCharacter);
    }

    [Fact]
    public void HealthIsSampledEveryPassEvenWhenTheTitleNeverChanges()
    {
        using var dir = new TempFolder("octo-tracker");
        var config = AppConfig.Load(dir.File("config.json"));
        var windows = new List<WindowInfo> { Window(1, "Fake Pilot 14") };

        var health = ClientHealth.Ok;
        var tracker = new ClientTracker(config)
        {
            Source = () => windows,
            HealthSource = _ => health,
        };

        tracker.Refresh();
        Assert.Equal(ClientHealth.Ok, One(tracker, 1).Health);
        Assert.True(One(tracker, 1).Reachable);

        // A client wedges and recovers without ever renaming its window, so the
        // early exit on an unchanged title must not skip this.
        health = ClientHealth.Cloaked;
        tracker.Refresh();
        Assert.Equal(ClientHealth.Cloaked, One(tracker, 1).Health);
        Assert.True(One(tracker, 1).Reachable);

        health = ClientHealth.Ok;
        tracker.Refresh();
        Assert.True(One(tracker, 1).Reachable);
    }

    [Theory]
    [InlineData(ClientHealth.Ok, true)]
    [InlineData(ClientHealth.Minimised, true)]
    [InlineData(ClientHealth.Hung, true)]
    [InlineData(ClientHealth.Cloaked, true)]
    public void NoHealthTakesAWindowOutOfReach(ClientHealth health, bool reachable)
    {
        var client = new EveClient { Handle = new IntPtr(1), ProcessId = 1, Character = "Fake Pilot 14", Health = health };

        // The owner's rule (06.12): a press switches to any window, even one
        // that is not answering. Switching to a minimised window restores it;
        // a frozen one comes forward and is live when it thaws; one on another
        // desktop is still the pilot the player asked for.
        Assert.Equal(reachable, client.Reachable);
    }
}
