using System;
using System.Collections.Generic;
using System.Linq;
using OctoPreview.Alerts;
using OctoPreview.Config;
using OctoPreview.Logs;
using Xunit;

namespace OctoPreview.Tests.Alerts;

/// <summary>
/// A dread farming: rats sip at its capacitor all evening. The neut rule can
/// be told a size to start from, and to hear capsuleers only.
/// </summary>
public sealed class NeutThresholdTests
{
    private static LogEvent Neut(int gj, bool player, string pilot = "Dread Pilot") => new()
    {
        Timestamp = DateTime.UtcNow,
        Character = pilot,
        Text = "",
        Kind = EventKind.CapDrainedFromUs,
        Amount = gj,
        Actor = player ? "Hunter[CORP](Curse)" : "Guristas Despoiler",
        FromPlayer = player,
    };

    private static List<Alert> Run(AlertRule rule, params LogEvent[] events)
    {
        var engine = new AlertEngine(new AppConfig { Alerts = new() { rule } }, previews: null);
        var raised = new List<Alert>();
        engine.Raised += raised.Add;
        foreach (var ev in events) engine.Handle(ev);
        return raised;
    }

    [Fact]
    public void BelowTheThresholdANeutIsLeftOut()
    {
        var rule = new AlertRule { Kind = nameof(EventKind.CapDrainedFromUs), CooldownMs = 0, MinAmount = 100 };

        var raised = Run(rule, Neut(40, player: false), Neut(60, player: true), Neut(250, player: false, pilot: "Other"));

        Assert.Equal(new[] { "Other" }, raised.Select(a => a.Character));
    }

    [Fact]
    public void OnlyFromPlayersLeavesTheRatsOutWhateverTheirSize()
    {
        var rule = new AlertRule { Kind = nameof(EventKind.CapDrainedFromUs), CooldownMs = 0, OnlyFromPlayers = true };

        var raised = Run(rule, Neut(900, player: false), Neut(30, player: true, pilot: "Hunted"));

        Assert.Equal(new[] { "Hunted" }, raised.Select(a => a.Character));
    }
}
