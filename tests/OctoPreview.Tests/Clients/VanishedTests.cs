using System;
using System.Collections.Generic;
using System.Linq;
using OctoPreview.Clients;
using OctoPreview.Config;
using Xunit;

namespace OctoPreview.Tests.Clients;

/// <summary>
/// A client that stopped existing.
///
/// It happens constantly and the only sign of it used to be a preview that was
/// no longer on screen. The tracker cannot tell a crash from a client somebody
/// closed on purpose - a window that is not there looks the same either way -
/// but it knows which pilot was in it, and that is the part worth saying.
/// </summary>
public sealed class VanishedTests
{
    private static WindowInfo Window(int handle, string character) => new()
    {
        Handle = new IntPtr(handle),
        ProcessId = (uint)handle,
        StartedAt = new DateTime(2026, 9, 12, 16, 0, handle, DateTimeKind.Local),
        Title = character.Length > 0 ? "EVE - " + character : "EVE",
        Character = character,
    };

    private static ClientTracker Fake(AppConfig config, List<WindowInfo> windows) => new(config)
    {
        Source = () => windows,
        HealthSource = _ => ClientHealth.Ok,
    };

    [Fact]
    public void AWindowThatWentAwayIsReportedWithWhoWasInIt()
    {
        using var dir = new TempFolder("octo-vanish");
        var windows = new List<WindowInfo> { Window(1, "Fake Pilot 14"), Window(2, "Fake Pilot 24") };
        var tracker = Fake(AppConfig.Load(dir.File("config.json")), windows);

        var gone = new List<string>();
        tracker.Vanished += c => gone.Add(c.EffectiveCharacter);

        tracker.Refresh();
        Assert.Empty(gone);

        windows.RemoveAll(w => w.Character == "Fake Pilot 14");
        tracker.Refresh();

        Assert.Equal(new[] { "Fake Pilot 14" }, gone);
    }

    [Fact]
    public void ALoginScreenThatWentAwayIsReportedToo()
    {
        using var dir = new TempFolder("octo-vanish");
        var windows = new List<WindowInfo> { Window(1, "") };
        var tracker = Fake(AppConfig.Load(dir.File("config.json")), windows);

        var gone = new List<EveClient>();
        tracker.Vanished += gone.Add;

        tracker.Refresh();
        windows.Clear();
        tracker.Refresh();

        Assert.Single(gone);
        Assert.Equal(ClientPresence.Blank, gone[0].Presence);
    }

    [Fact]
    public void APilotWhoLoggedOutHasNotVanished()
    {
        using var dir = new TempFolder("octo-vanish");
        var windows = new List<WindowInfo> { Window(1, "Fake Pilot 14") };
        var tracker = Fake(AppConfig.Load(dir.File("config.json")), windows);

        var gone = new List<string>();
        tracker.Vanished += c => gone.Add(c.EffectiveCharacter);

        tracker.Refresh();

        // Dropped to the character screen. The window is still there, which is
        // the whole difference between this and a client that is gone.
        windows[0] = Window(1, "");
        tracker.Refresh();

        Assert.Empty(gone);
    }

    [Fact]
    public void SeveralGoingAtOnceAreAllReported()
    {
        using var dir = new TempFolder("octo-vanish");
        var windows = new List<WindowInfo> { Window(1, "A"), Window(2, "B"), Window(3, "C") };
        var tracker = Fake(AppConfig.Load(dir.File("config.json")), windows);

        var gone = new List<string>();
        tracker.Vanished += c => gone.Add(c.EffectiveCharacter);

        tracker.Refresh();
        windows.RemoveAll(w => w.Character != "B");
        tracker.Refresh();

        Assert.Equal(new[] { "A", "C" }, gone.OrderBy(x => x).ToArray());
    }

    [Fact]
    public void AHandlerMayLookAtTheTrackerWithoutDeadlocking()
    {
        using var dir = new TempFolder("octo-vanish");
        var windows = new List<WindowInfo> { Window(1, "Fake Pilot 14"), Window(2, "Fake Pilot 24") };
        var tracker = Fake(AppConfig.Load(dir.File("config.json")), windows);

        var leftBehind = -1;

        // The window's own handler does exactly this: it asks who is still
        // running so it can drop the ones that came back.
        tracker.Vanished += _ => leftBehind = tracker.Clients.Count;

        tracker.Refresh();
        windows.RemoveAt(0);
        tracker.Refresh();

        Assert.Equal(1, leftBehind);
    }
}
