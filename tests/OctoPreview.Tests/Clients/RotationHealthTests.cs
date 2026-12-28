using System;
using System.Collections.Generic;
using System.Linq;
using OctoPreview.Clients;
using OctoPreview.Config;
using Xunit;

namespace OctoPreview.Tests.Clients;

/// <summary>
/// What a rotation does about a window it cannot use.
///
/// One of the four health states means a press would achieve nothing: a
/// window the shell is hiding on another virtual desktop cannot be brought
/// forward at all. It is stepped over, the way a skipped member is - not
/// counted, not landed on.
///
/// "Not answering" is deliberately not stepped over. It was, and the rotation
/// stopped turning in the field: IsHungAppWindow said it of clients that were
/// fine, and a rotation with nobody left in it lands nowhere. The label stays;
/// the skip does not.
/// </summary>
public sealed class RotationHealthTests
{
    private static WindowInfo Window(int handle, string character) => new()
    {
        Handle = new IntPtr(handle),
        ProcessId = (uint)handle,
        StartedAt = new DateTime(2026, 9, 12, 16, 0, handle, DateTimeKind.Local),
        Title = "EVE - " + character,
        Character = character,
    };

    private sealed class Fleet
    {
        public readonly AppConfig Config;
        public readonly ClientTracker Tracker;
        public readonly GroupService Service;
        public readonly HotkeyGroup Group;
        public readonly Dictionary<string, ClientHealth> Health = new();

        public Fleet(AppConfig config, params string[] pilots)
        {
            Config = config;

            var windows = pilots.Select((p, i) => Window(i + 1, p)).ToList();
            foreach (var p in pilots) Health[p] = ClientHealth.Ok;

            Tracker = new ClientTracker(config)
            {
                Source = () => windows,
                HealthSource = c => Health[c.EffectiveCharacter],
            };
            Tracker.Refresh();

            Service = new GroupService(Tracker, config);
            Group = config.AddCharacterGroup("dps");
            foreach (var p in pilots) Group.Members.Add(p);
        }

        /// <summary>Where the rotation lands, pressed the given number of times.</summary>
        public string[] Walk(int presses, int direction = 1)
        {
            Tracker.Refresh();
            return Enumerable.Range(0, presses)
                .Select(_ => Service.Advance(Group, GroupKind.Character, direction)?.EffectiveCharacter ?? "-")
                .ToArray();
        }
    }

    [Fact]
    public void AWindowThatIsNotAnsweringStaysInTheRotation()
    {
        using var dir = new TempFolder("octo-rotation");
        var fleet = new Fleet(AppConfig.Load(dir.File("config.json")), "A", "B", "C");

        Assert.Equal(3, fleet.Walk(3).Distinct().Count());

        // The verdict is a label, not a skip. Skipping on it emptied whole
        // rotations on a machine where every client was fine.
        fleet.Health["B"] = ClientHealth.Hung;
        var landed = fleet.Walk(3);

        Assert.Contains("B", landed);
        Assert.Equal(3, landed.Distinct().Count());
    }

    [Fact]
    public void AWindowOnAnotherDesktopIsStillLandedOn()
    {
        using var dir = new TempFolder("octo-rotation");
        var fleet = new Fleet(AppConfig.Load(dir.File("config.json")), "A", "B", "C");

        fleet.Health["C"] = ClientHealth.Cloaked;

        // The owner's rule (06.12): a press goes to the pilot it names, in
        // whatever state the window is. Stepping over one is a roll that
        // "does not work".
        var landed = fleet.Walk(3);
        Assert.Contains("C", landed);
        Assert.Equal(3, landed.Distinct().Count());
    }

    [Fact]
    public void AMinimisedWindowStaysInTheRotation()
    {
        using var dir = new TempFolder("octo-rotation");
        var fleet = new Fleet(AppConfig.Load(dir.File("config.json")), "A", "B", "C");

        fleet.Health["A"] = ClientHealth.Minimised;

        var landed = fleet.Walk(6);

        // Switching to a minimised window restores it, which is exactly what
        // the key was pressed for.
        Assert.Contains("A", landed);
        Assert.Contains("B", landed);
        Assert.Contains("C", landed);
    }

    [Fact]
    public void ARotationOfWindowsInEveryStateStillTurns()
    {
        using var dir = new TempFolder("octo-rotation");
        var fleet = new Fleet(AppConfig.Load(dir.File("config.json")), "A", "B", "C");

        fleet.Health["A"] = ClientHealth.Cloaked;
        fleet.Health["B"] = ClientHealth.Hung;
        fleet.Health["C"] = ClientHealth.Minimised;

        var landed = fleet.Walk(3);
        Assert.DoesNotContain("-", landed);
        Assert.Equal(3, landed.Distinct().Count());
    }

    [Fact]
    public void TheLoginScreenRotationLandsOnThemToo()
    {
        using var dir = new TempFolder("octo-rotation");
        var config = AppConfig.Load(dir.File("config.json"));

        var windows = new List<WindowInfo>
        {
            new() { Handle = new IntPtr(1), ProcessId = 1, StartedAt = new DateTime(2026, 9, 12, 16, 0, 1), Title = "EVE", Character = "" },
            new() { Handle = new IntPtr(2), ProcessId = 2, StartedAt = new DateTime(2026, 9, 12, 16, 0, 2), Title = "EVE", Character = "" },
        };

        var health = new Dictionary<IntPtr, ClientHealth>
        {
            [new IntPtr(1)] = ClientHealth.Ok,
            [new IntPtr(2)] = ClientHealth.Ok,
        };

        var tracker = new ClientTracker(config) { Source = () => windows, HealthSource = c => health[c.Handle] };
        tracker.Refresh();

        var service = new GroupService(tracker, config);
        Assert.Equal(2, service.Blanks().Count);

        health[new IntPtr(1)] = ClientHealth.Hung;
        health[new IntPtr(2)] = ClientHealth.Cloaked;
        tracker.Refresh();

        Assert.Equal(2, service.Blanks().Count);
    }
}
