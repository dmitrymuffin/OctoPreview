using System;
using System.Collections.Generic;
using System.Linq;
using OctoPreview.Clients;
using Xunit;

namespace OctoPreview.Tests.Clients;

/// <summary>
/// Two rotations, 1-5 and 6-8. Stopped on 3, rolled the second group, came back
/// to the first: it carries on from 3 when the group remembers its place, and
/// starts over from 1 when it does not. A fast hand carries on either way.
/// </summary>
public sealed class RotationResumeTests
{
    private static readonly DateTime T0 = new(2026, 10, 5, 20, 0, 0, DateTimeKind.Utc);

    private static List<(string Key, EveClient Client)> Pilots(params string[] names) =>
        names.Select((n, i) => (n, new EveClient { Handle = new IntPtr(100 + i), ProcessId = (uint)(100 + i), Character = n })).ToList();

    private static string Press(List<(string Key, EveClient Client)> live, ref GroupService.Sent? last, IntPtr front, DateTime now, bool resume, int direction = 1) =>
        GroupService.Step(live, direction, ref last, front, now, resume)!.Character;

    [Theory]
    [InlineData(true, "4")]      // carries on from 3
    [InlineData(false, "1")]     // starts over
    public void ComingBackFromAnotherGroupCarriesOnOrStartsOver(bool resume, string expected)
    {
        var first = Pilots("1", "2", "3", "4", "5");
        GroupService.Sent? last = null;

        // Rolled to 3, a press at a time, each landing.
        Assert.Equal("1", Press(first, ref last, IntPtr.Zero, T0, resume));
        Assert.Equal("2", Press(first, ref last, first[0].Client.Handle, T0.AddSeconds(2), resume));
        Assert.Equal("3", Press(first, ref last, first[1].Client.Handle, T0.AddSeconds(4), resume));

        // A while in the second group: the window in front is 7, not one of these.
        var seven = new IntPtr(999);
        Assert.Equal(expected, Press(first, ref last, seven, T0.AddSeconds(30), resume));
    }

    /// <summary>
    /// The owner's case: groups share pilots. Coming back to the first group
    /// with a pilot in front who is in it too is still a new roll of it.
    /// </summary>
    [Fact]
    public void ANewRollStartsFromTheFirstEvenWithOneOfItsPilotsInFront()
    {
        var first = Pilots("1", "2", "3", "4", "5");
        GroupService.Sent? last = new("3", T0);

        // In front: 4, who is in this group and in the other one.
        Assert.Equal("1", GroupService.Step(first, 1, ref last, first[3].Client.Handle, T0.AddSeconds(30), resume: false, fresh: true)!.Character);

        // And from there it goes round as usual.
        Assert.Equal("2", Press(first, ref last, first[0].Client.Handle, T0.AddSeconds(32), resume: false));
    }

    /// <summary>The same, through the service, with two real groups and their keys pressed in turn.</summary>
    [Theory]
    [InlineData(false, "1,2,3 | 6 | 1,2")]
    [InlineData(true,  "1,2,3 | 6 | 4,5")]
    public void TwoGroupsPressedInTurn(bool resume, string expected)
    {
        using var dir = new TempFolder("octo-resume");
        var config = OctoPreview.Config.AppConfig.Load(dir.File("config.json"));
        var names = new[] { "1", "2", "3", "4", "5", "6", "7", "8" };
        var windows = names.Select((n, i) => new WindowInfo
        {
            Handle = new IntPtr(500 + i), ProcessId = (uint)(500 + i), StartedAt = T0.AddSeconds(i), Title = "EVE - " + n, Character = n,
        }).ToList();
        var tracker = new ClientTracker(config) { Source = () => windows, HealthSource = _ => ClientHealth.Ok };
        tracker.Refresh();
        var service = new GroupService(tracker, config);

        var first = config.AddCharacterGroup("first");
        first.Members.AddRange(new[] { "1", "2", "3", "4", "5" });
        first.ResumeWhereLeft = resume;
        var second = config.AddCharacterGroup("second");
        second.Members.AddRange(new[] { "6", "7", "8" });

        string Press(OctoPreview.Config.HotkeyGroup g) => service.Advance(g, GroupKind.Character, 1)!.EffectiveCharacter;

        var walk = $"{Press(first)},{Press(first)},{Press(first)} | {Press(second)} | {Press(first)},{Press(first)}";
        Assert.Equal(expected, walk);
    }

    [Fact]
    public void StartingOverBackwardsStartsFromTheLast()
    {
        var first = Pilots("1", "2", "3", "4", "5");
        GroupService.Sent? last = new("3", T0);

        Assert.Equal("5", Press(first, ref last, new IntPtr(999), T0.AddSeconds(30), resume: false, direction: -1));
    }

    [Fact]
    public void AFastHandCarriesOnEvenWhenTheGroupStartsOver()
    {
        var first = Pilots("1", "2", "3", "4", "5");
        GroupService.Sent? last = new("3", T0);

        // Pressed again 200 ms later, the switch still in flight and the front
        // window nowhere in the rotation yet: that is the hand, not a return.
        Assert.Equal("4", Press(first, ref last, IntPtr.Zero, T0.AddMilliseconds(200), resume: false));
    }

    [Fact]
    public void AClickOnOneOfItsPilotsStillStartsFromThatPilot()
    {
        var first = Pilots("1", "2", "3", "4", "5");
        GroupService.Sent? last = new("3", T0);

        // The player clicked 2 by hand: either way, the next press goes from 2.
        Assert.Equal("3", Press(first, ref last, first[1].Client.Handle, T0.AddSeconds(30), resume: false));
    }
}
