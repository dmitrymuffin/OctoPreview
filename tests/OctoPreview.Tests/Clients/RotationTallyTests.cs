using System;
using System.Collections.Generic;
using System.Linq;
using OctoPreview.Clients;
using OctoPreview.Config;
using Xunit;

namespace OctoPreview.Tests.Clients;

/// <summary>
/// What the status line promises about the rotation keys.
///
/// The number that matters is not how many pilots are in a group but how many
/// a press can land on. Everything that eats the difference - a skip, a pilot
/// who is not logged in, a window that cannot be brought forward, a group no
/// profile claims - has to come out of it, or the line is a lie.
/// </summary>
public sealed class RotationTallyTests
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
        public readonly Dictionary<string, ClientHealth> Health = new(StringComparer.OrdinalIgnoreCase);

        public Fleet(AppConfig config, params string[] running)
        {
            Config = config;

            var windows = running.Select((p, i) => Window(i + 1, p)).ToList();
            foreach (var p in running) Health[p] = ClientHealth.Ok;

            Tracker = new ClientTracker(config)
            {
                Source = () => windows,
                HealthSource = c => Health.TryGetValue(c.EffectiveCharacter, out var h) ? h : ClientHealth.Ok,
            };
            Tracker.Refresh();
        }

        public HotkeyGroup Group(string name, params string[] members)
        {
            var group = Config.AddCharacterGroup(name);
            foreach (var m in members) group.Members.Add(m);
            return group;
        }

        public RotationTally Count()
        {
            Tracker.Refresh();
            return RotationTally.Of(Config, Tracker);
        }
    }

    [Fact]
    public void EverybodyRunningAndNobodySkippedIsAllOfThem()
    {
        using var dir = new TempFolder("octo-tally");
        var fleet = new Fleet(AppConfig.Load(dir.File("config.json")), "A", "B", "C");
        fleet.Group("dps", "A", "B", "C");

        Assert.Equal(new RotationTally(3, 3, 0, 0), fleet.Count());
    }

    [Fact]
    public void ASkipAndAPilotWhoIsNotLoggedInBothComeOutOfIt()
    {
        using var dir = new TempFolder("octo-tally");
        var fleet = new Fleet(AppConfig.Load(dir.File("config.json")), "A", "B");
        var group = fleet.Group("dps", "A", "B", "C");     // C was never launched
        group.SetSkipped("B", true);

        var tally = fleet.Count();

        Assert.Equal(1, tally.Turning);
        Assert.Equal(3, tally.Total);
        Assert.Equal(1, tally.Skipped);
        Assert.Equal(1, tally.Away);
    }

    [Fact]
    public void AWindowInAnyStateStillTurns()
    {
        using var dir = new TempFolder("octo-tally");
        var fleet = new Fleet(AppConfig.Load(dir.File("config.json")), "A", "B");
        fleet.Group("dps", "A", "B");

        fleet.Health["A"] = ClientHealth.Hung;
        fleet.Health["B"] = ClientHealth.Cloaked;

        var tally = fleet.Count();
        Assert.Equal(2, tally.Turning);
        Assert.Equal(0, tally.Away);
    }

    [Fact]
    public void APilotInTwoGroupsIsOnePilot()
    {
        using var dir = new TempFolder("octo-tally");
        var fleet = new Fleet(AppConfig.Load(dir.File("config.json")), "A", "B");
        fleet.Group("dps", "A", "B");
        var logi = fleet.Group("logi", "A");

        Assert.Equal(new RotationTally(2, 2, 0, 0), fleet.Count());

        // Stepped over in one group and turning in the other: still reachable.
        logi.SetSkipped("A", true);
        Assert.Equal(new RotationTally(2, 2, 0, 0), fleet.Count());
    }

    [Fact]
    public void AGroupWithNoKeysToAnswerPromisesNothing()
    {
        using var dir = new TempFolder("octo-tally");
        var fleet = new Fleet(AppConfig.Load(dir.File("config.json")), "A", "B", "C");
        fleet.Group("dps", "A", "B");
        var off = fleet.Group("mining", "C");

        off.Enabled = false;
        Assert.Equal(new RotationTally(2, 2, 0, 0), fleet.Count());

        // And the same for a group the profile in force does not claim.
        off.Enabled = true;
        fleet.Config.Active.Groups.Remove(off.Id);
        Assert.Equal(new RotationTally(2, 2, 0, 0), fleet.Count());
    }

    [Fact]
    public void NoGroupsAtAllIsNothingToSay()
    {
        using var dir = new TempFolder("octo-tally");
        var fleet = new Fleet(AppConfig.Load(dir.File("config.json")), "A");

        Assert.Equal(0, fleet.Count().Total);
    }
}
