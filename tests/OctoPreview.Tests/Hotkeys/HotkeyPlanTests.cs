using System;
using System.Collections.Generic;
using System.Linq;
using OctoPreview.Config;
using OctoPreview.Hotkeys;
using OctoPreview.Input;
using Xunit;

namespace OctoPreview.Tests.Hotkeys;

/// <summary>
/// Which binding gets a key that two of them share.
///
/// The player had Tab on a rotation and, from some earlier setup, Tab on "next
/// client" as well. Next client was bound first and always claimed the press, so
/// Tab walked every client in alphabetical order and the rotation - the order the
/// player had arranged on the board - never saw a single press. The narrower
/// meaning wins now, and the global cycle only gets the key when the rotation has
/// nobody to go to.
/// </summary>
public sealed class HotkeyPlanTests
{
    private static (AppConfig Config, HotkeyGroup Prime) TabOnBoth()
    {
        var config = new AppConfig();
        config.Hotkeys.Add(new HotkeyBinding { Action = "NextClient", Gesture = "Tab" });
        config.Hotkeys.Add(new HotkeyBinding { Action = "PreviousClient", Gesture = "Shift+Tab" });

        var prime = config.AddCharacterGroup("Prime");
        prime.Next = "Tab";
        prime.Previous = "Shift+Tab";
        return (config, prime);
    }

    /// <summary>Offers a press the way the hotkey manager does: in order, until one takes it.</summary>
    private static string? Press(IReadOnlyList<HotkeyPlan.Entry> plan, string key)
    {
        var gesture = Gesture.Parse(key);
        foreach (var entry in plan.Where(e => Gesture.Parse(e.Gesture) == gesture))
            if (entry.Run()) return entry.What;
        return null;
    }

    private static HotkeyPlan.Actions Recording(List<string> log, Func<HotkeyGroup, bool>? groupHasSomebody = null) => new()
    {
        Global = action => () => { log.Add(action); },
        Advance = (group, direction) =>
        {
            if (groupHasSomebody is not null && !groupHasSomebody(group)) return false;
            log.Add($"{group.Name}{(direction > 0 ? "+" : "-")}");
            return true;
        },
        Direct = key => { log.Add("direct:" + key); return true; },
        Blank = _ => false,
        Skip = () => log.Add("skip"),
        Hot = () => log.Add("hot"),
    };

    /// <summary>
    /// 02.12, a tester against EVE-X Preview: a held rotation key there steps on every
    /// auto-repeat, at an even pace. The rotations repeat now; a toggle, the skip
    /// and a key straight to one pilot still act once per press.
    /// </summary>
    [Fact]
    public void OnlyTheRotationsStepAgainWhileTheKeyIsHeld()
    {
        var (config, prime) = TabOnBoth();
        config.Hotkeys.Add(new HotkeyBinding { Action = "ToggleLock", Gesture = "F9" });
        prime.SetHotkey("Alpha", "F5");
        config.Preview.BlankNext = "F6";
        config.Preview.SkipGestureEnabled = true;
        config.Preview.SkipGesture = "F7";

        var plan = HotkeyPlan.Build(config, Recording(new List<string>()));
        bool Repeats(string what) => plan.Where(e => e.What == what).Select(e => e.Repeats).Distinct().Single();

        Assert.True(Repeats("Prime forward"));
        Assert.True(Repeats("Prime back"));
        Assert.True(Repeats("BlankNext"));
        Assert.True(Repeats("NextClient"));
        Assert.True(Repeats("PreviousClient"));
        Assert.False(Repeats("ToggleLock"));
        Assert.False(Repeats("Skip"));
        Assert.False(Repeats("Prime -> Alpha"));
    }

    [Fact]
    public void AKeyOnBothARotationAndNextClientCyclesTheRotation()
    {
        var (config, _) = TabOnBoth();
        var log = new List<string>();

        var plan = HotkeyPlan.Build(config, Recording(log));

        Press(plan, "Tab");
        Press(plan, "Shift+Tab");

        Assert.Equal(new[] { "Prime+", "Prime-" }, log);
    }

    [Fact]
    public void NextClientStillGetsTheKeyWhenTheRotationHasNobodyToGoTo()
    {
        var (config, _) = TabOnBoth();
        var log = new List<string>();

        var plan = HotkeyPlan.Build(config, Recording(log, groupHasSomebody: _ => false));

        Press(plan, "Tab");

        Assert.Equal(new[] { "NextClient" }, log);
    }

    [Fact]
    public void ARotationTheProfileDoesNotUseLeavesTheKeyToNextClient()
    {
        var (config, prime) = TabOnBoth();
        config.Active.Groups.Remove(prime.Id);
        var log = new List<string>();

        Press(HotkeyPlan.Build(config, Recording(log)), "Tab");

        Assert.Equal(new[] { "NextClient" }, log);
    }

    [Fact]
    public void TheClashIsNamedForTheGlobalKey()
    {
        var (config, _) = TabOnBoth();

        var clashes = HotkeyPlan.ClashesWith(config, "Tab");

        Assert.Equal(new[] { "Prime" }, clashes.Select(c => c.Group.Name));
        Assert.Equal(HotkeyPlan.Role.Forward, clashes.Single().Role);
    }

    [Fact]
    public void NoClashIsReportedForAKeyNobodyElseUses()
    {
        var (config, _) = TabOnBoth();

        Assert.Empty(HotkeyPlan.ClashesWith(config, "Alt+F11"));
        Assert.Empty(HotkeyPlan.ClashesWith(config, ""));
    }

    [Fact]
    public void AMemberKeyIsAClashToo()
    {
        var (config, prime) = TabOnBoth();
        prime.Members.Add("Fake Pilot 11");
        prime.SetHotkey("Fake Pilot 11", "F1");

        var clash = HotkeyPlan.ClashesWith(config, "F1").Single();

        Assert.Equal(HotkeyPlan.Role.Member, clash.Role);
        Assert.Equal("Fake Pilot 11", clash.Member);
    }

    // ---- the pause key (owner 20.11)

    [Fact]
    public void ThePauseKeyComesFirstAndWorksThroughThePause()
    {
        var (config, _) = TabOnBoth();
        config.Preview.PauseKeysEnabled = true;
        var paused = 0;

        var plan = HotkeyPlan.Build(config, Recording(new List<string>()));
        Assert.DoesNotContain(plan, e => e.What == "PauseKeys");   // no action given, no key

        var actions = new HotkeyPlan.Actions
        {
            Global = _ => () => { }, Advance = (_, _) => true, Direct = _ => true, Blank = _ => false,
            Skip = () => { }, Hot = () => { }, PauseKeys = () => paused++,
        };
        plan = HotkeyPlan.Build(config, actions);

        Assert.Equal("PauseKeys", plan[0].What);
        Assert.Equal("Pause", plan[0].Gesture);
        Assert.True(plan[0].Always);
        Assert.All(plan.Skip(1), e => Assert.False(e.Always));

        plan[0].Run();
        Assert.Equal(1, paused);
    }

    [Fact]
    public void ThePauseKeyIsNotClaimedUntilSwitchedOn()
    {
        var config = new AppConfig();
        var actions = new HotkeyPlan.Actions
        {
            Global = _ => () => { }, Advance = (_, _) => true, Direct = _ => true, Blank = _ => false,
            Skip = () => { }, Hot = () => { }, PauseKeys = () => { },
        };

        Assert.DoesNotContain(HotkeyPlan.Build(config, actions), e => e.What == "PauseKeys");
    }
}
