using System;
using System.Collections.Generic;
using System.Linq;
using OctoPreview.Alerts;
using OctoPreview.Config;
using OctoPreview.Logs;
using Xunit;

namespace OctoPreview.Tests.Alerts;

/// <summary>
/// The demo hands the tool made-up events through the same door a log line
/// uses. Every rule the tool ships with has to have one, or its "show me"
/// button does nothing.
/// </summary>
public sealed class DemoStandTests
{
    [Fact]
    public void EveryDefaultRuleHasADemoEventOfItsOwnKind()
    {
        var random = new Random(1);

        foreach (var rule in AppConfig.DefaultAlerts())
        {
            var ev = DemoStand.Event(rule.Kind, "Fake Pilot 24", random);

            Assert.True(ev is not null, rule.Kind + " has no demo event");
            Assert.Equal("Fake Pilot 24", ev!.Character);
        }
    }

    [Fact]
    public void TheTwoDamageRulesDifferByWhoIsShooting()
    {
        var random = new Random(1);

        var pvp = DemoStand.Event(AlertEngine.DamageInPvp, "Fake Pilot 24", random)!;
        var pve = DemoStand.Event(AlertEngine.DamageInPve, "Fake Pilot 24", random)!;

        Assert.Equal(EventKind.DamageIn, pvp.Kind);
        Assert.Equal(EventKind.DamageIn, pve.Kind);
        Assert.True(pvp.FromPlayer);
        Assert.False(pve.FromPlayer);
    }

    [Fact]
    public void TheSystemDemoIsAJumpThatNamesASystem()
    {
        var ev = DemoStand.Event("system", "Fake Pilot 24", new Random(1))!;

        Assert.Equal(EventKind.Jump, ev.Kind);
        Assert.False(string.IsNullOrEmpty(ev.Actor));
    }

    [Fact]
    public void AnUnknownKindIsNoEvent() =>
        Assert.Null(DemoStand.Event("NotARule", "Fake Pilot 24", new Random(1)));

    [Fact]
    public void PlayingFeedsEveryPilotEveryKindAtOnceAndNobodyMeansNothing()
    {
        Sta.Run(() =>
        {
            var fed = new List<LogEvent>();

            var stand = new DemoStand(() => new[] { "Fake Pilot 24", "Fake Pilot 17" }, (ev, _) => fed.Add(ev));
            stand.Play(nameof(EventKind.Decloak), nameof(EventKind.Jammed));
            stand.Stop();

            // The first round is played at once, before the timer's first tick.
            Assert.Equal(4, fed.Count);
            Assert.Equal(new[] { "Fake Pilot 24", "Fake Pilot 24", "Fake Pilot 17", "Fake Pilot 17" }, fed.Select(e => e.Character));

            fed.Clear();
            var empty = new DemoStand(() => Array.Empty<string>(), (ev, _) => fed.Add(ev));
            empty.Play(nameof(EventKind.Decloak));
            empty.Stop();

            Assert.Empty(fed);
        });
    }
}
