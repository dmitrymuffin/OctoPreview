using System.Collections.Generic;
using System.Linq;
using OctoPreview.Alerts;
using OctoPreview.Config;
using OctoPreview.Logs;
using Xunit;

namespace OctoPreview.Tests.Alerts;

/// <summary>
/// Incoming damage is one line in the log and two things to the player: rats
/// are the sound of farming, a capsuleer is the alert. The client tells them
/// apart by how it writes the name - "Pilot[CORP](Ship)" for a capsuleer, a
/// bare name for a rat - and the tool routes the same event to one of two
/// rules on that. Every line here is a real one from the players' logs.
/// </summary>
public sealed class AlertRoutingTests
{
    private const string Pilot = "Test Pilot";

    // Russian client, a Stiletto's autocannon: a capsuleer.
    private const string RuPlayer =
        "[ 2026.02.26 20:00:45 ] (combat) <color=0xffcc0000><b>94</b> <color=0x77ffffff><font size=10>из</font> " +
        "<b><color=0xffffffff>Fake Pilot 36[FAKE.](<localized hint=\"Stiletto\">Stiletto*)</b><font size=10>" +
        "<color=0x77ffffff> - <localized hint=\"200mm AutoCannon II\">200mm AutoCannon II*</localized> - Скользнул";

    // English client, an Eris's blaster: a capsuleer.
    private const string EnPlayer =
        "[ 2026.03.09 13:34:17 ] (combat) <color=0xffcc0000><b>210</b> <color=0x77ffffff><font size=10>from</font> " +
        "<b><color=0xffffffff>Fake Pilot 32[FAKE4](Eris)</b><font size=10><color=0x77ffffff> - Light Neutron Blaster II - Grazes";

    // A Sleeper: a rat, by its bare name.
    private const string Rat =
        "[ 2026.03.09 13:34:18 ] (combat) <color=0xffcc0000><b>523</b> <color=0x77ffffff><font size=10>from</font> " +
        "<b><color=0xffffffff>Awakened Sentinel</b><font size=10><color=0x77ffffff> - Hits";

    [Theory]
    [InlineData(RuPlayer, true, "Fake Pilot 36[FAKE.](Stiletto)", 94)]
    [InlineData(EnPlayer, true, "Fake Pilot 32[FAKE4](Eris)", 210)]
    [InlineData(Rat, false, "Awakened Sentinel", 523)]
    public void ACapsuleerIsToldFromARatByHowTheClientWritesTheName(string line, bool player, string actor, int amount)
    {
        var ev = CombatParser.Parse(line, Pilot);

        Assert.NotNull(ev);
        Assert.Equal(EventKind.DamageIn, ev!.Kind);
        Assert.Equal(player, ev.FromPlayer);
        Assert.Equal(actor, ev.Actor);
        Assert.Equal(amount, ev.Amount);
    }

    [Fact]
    public void TheSameEventAnswersToTwoRules()
    {
        Assert.Equal(AlertEngine.DamageInPvp, AlertEngine.RuleFor(CombatParser.Parse(EnPlayer, Pilot)!));
        Assert.Equal(AlertEngine.DamageInPve, AlertEngine.RuleFor(CombatParser.Parse(Rat, Pilot)!));
    }

    private static (AlertEngine Engine, List<Alert> Raised) Engine(params AlertRule[] rules)
    {
        var config = new AppConfig { Alerts = rules.ToList() };
        var engine = new AlertEngine(config, previews: null);
        var raised = new List<Alert>();
        engine.Raised += raised.Add;
        return (engine, raised);
    }

    [Fact]
    public void OnlyThePvpRuleHearsACapsuleer()
    {
        var (engine, raised) = Engine(
            new AlertRule { Kind = AlertEngine.DamageInPvp, Sound = false, CooldownMs = 0 });

        engine.Handle(CombatParser.Parse(EnPlayer, Pilot)!);
        engine.Handle(CombatParser.Parse(Rat, Pilot)!);

        var alert = Assert.Single(raised);
        Assert.StartsWith("PvP damage", alert.Message);
    }

    [Fact]
    public void OnlyThePveRuleHearsARat()
    {
        var (engine, raised) = Engine(
            new AlertRule { Kind = AlertEngine.DamageInPve, Sound = false, CooldownMs = 0 });

        engine.Handle(CombatParser.Parse(EnPlayer, Pilot)!);
        engine.Handle(CombatParser.Parse(Rat, Pilot)!);

        var alert = Assert.Single(raised);
        Assert.StartsWith("PvE damage", alert.Message);
    }

    [Fact]
    public void TheTwoRulesKeepSeparateCooldowns()
    {
        // A rat volley must not silence the capsuleer's shot a second later.
        var (engine, raised) = Engine(
            new AlertRule { Kind = AlertEngine.DamageInPve, Sound = false, CooldownMs = 60_000 },
            new AlertRule { Kind = AlertEngine.DamageInPvp, Sound = false, CooldownMs = 60_000 });

        engine.Handle(CombatParser.Parse(Rat, Pilot)!);
        engine.Handle(CombatParser.Parse(EnPlayer, Pilot)!);
        engine.Handle(CombatParser.Parse(Rat, Pilot)!);

        Assert.Equal(2, raised.Count);
    }

    // Real lines from the owner's own clients: a scrambler and a disruptor.
    private const string Scram =
        "[ 2026.09.13 07:36:25 ] (combat) <color=0xffffffff><b>Warp scramble attempt</b> <color=0x77ffffff><font size=10>from</font> " +
        "<color=0xffffffff><b>Stork</b> <color=0x77ffffff><font size=10>to</font> <color=0xffffffff><b>you!</b>";
    private const string Point =
        "[ 2026.09.13 07:36:25 ] (combat) <color=0xffffffff><b>Warp disruption attempt</b> <color=0x77ffffff><font size=10>from</font> " +
        "<color=0xffffffff><b>Lachesis</b> <color=0x77ffffff><font size=10>to</font> <color=0xffffffff><b>you!</b>";

    [Fact]
    public void AScramblerAndADisruptorAreTwoRules()
    {
        var scram = CombatParser.Parse(Scram, Pilot)!;
        var point = CombatParser.Parse(Point, Pilot)!;

        Assert.Equal(EventKind.TackleOnUs, scram.Kind);
        Assert.Equal(EventKind.TackleOnUs, point.Kind);
        Assert.Equal(AlertEngine.TackleScram, AlertEngine.RuleFor(scram));
        Assert.Equal(AlertEngine.TacklePoint, AlertEngine.RuleFor(point));
        Assert.Equal("SCRAM", AlertEngine.LabelFor(scram));
        Assert.Equal("POINT", AlertEngine.LabelFor(point));
        Assert.True(AlertEngine.RankFor(AlertEngine.TackleScram) > AlertEngine.RankFor(AlertEngine.TacklePoint));
    }

    [Fact]
    public void TheTwoUnfocusedSwitchesDoTwoDifferentThings()
    {
        // The complaint that started this: "only off-screen" was read as "do
        // not show it on the window I am looking at" and only ever silenced
        // the sound. Both now exist, and the sight one is off by default, so
        // nobody's previews go quiet because a setting appeared.
        var quiet = new AlertRule { Kind = AlertEngine.DamageInPvp };
        Assert.True(quiet.OnlyWhenUnfocused);
        Assert.False(quiet.ShowOnlyWhenUnfocused);
        Assert.True(AlertEngine.Shows(quiet, EventKind.DamageIn, inFront: true));

        var hidden = new AlertRule { Kind = AlertEngine.DamageInPvp, ShowOnlyWhenUnfocused = true };
        Assert.False(AlertEngine.Shows(hidden, EventKind.DamageIn, inFront: true));
        Assert.True(AlertEngine.Shows(hidden, EventKind.DamageIn, inFront: false));

        // Losing the server is shown wherever it happens.
        Assert.True(AlertEngine.Shows(hidden, EventKind.Disconnect, inFront: true));
    }

    [Fact]
    public void ATackleLineWeCannotReadRaisesTheLouderAlarm()
    {
        // A wording CCP changes, or a client language nobody has fed us yet:
        // the line is coloured as a tackle and says it is on us, but the words
        // do not parse. Calling that a point would demote it below the scram
        // rule at the exact moment it matters, so it goes the other way.
        const string unreadable =
            "[ 2026.09.13 07:36:25 ] (combat) <color=0xffffffff><b>Warp inhibition attempt</b> " +
            "<color=0x77ffffff><font size=10>by</font> <color=0xffffffff><b>Stork</b> on you!";

        var ev = CombatParser.Parse(unreadable, Pilot)!;

        Assert.Equal(EventKind.TackleOnUs, ev.Kind);
        Assert.Null(ev.Module);
        Assert.Equal(AlertEngine.TackleScram, AlertEngine.RuleFor(ev));
        Assert.Equal("TACKLE", AlertEngine.LabelFor(ev));
    }

    [Fact]
    public void AnOldTackleRuleBecomesTheScramRuleAndThePointRuleArrives()
    {
        using var dir = new TempFolder("octo-alerts");
        var path = dir.File("config.json");
        System.IO.File.WriteAllText(path, """
            { "Alerts": [ { "Kind": "TackleOnUs", "Enabled": false, "CooldownMs": 7000 } ] }
            """);

        var config = AppConfig.Load(path);

        Assert.DoesNotContain(config.Alerts, r => r.Kind == "TackleOnUs");
        var scram = Assert.Single(config.Alerts, r => r.Kind == AlertEngine.TackleScram);
        Assert.False(scram.Enabled);
        Assert.Equal(7000, scram.CooldownMs);
        Assert.False(Assert.Single(config.Alerts, r => r.Kind == AlertEngine.TacklePoint).Enabled);   // a rule that arrives is off, like a fresh one
    }

    [Fact]
    public void OnlyTheFlowsMayLast()
    {
        // Damage and repair coming in are flows and may hold while they last; a
        // scram is written once per attempt and gets seconds, whatever an older
        // file said.
        using var dir = new TempFolder("octo-alerts");
        var path = dir.File("config.json");

        System.IO.File.WriteAllText(path, """
            { "Alerts": [
                { "Kind": "TackleOnUs",  "Look": { "DurationMs": 0 } },
                { "Kind": "DamageInPvp", "Look": { "DurationMs": 0 } },
                { "Kind": "Decloak",     "Look": { "DurationMs": 2000 } }
            ] }
            """);

        var config = AppConfig.Load(path);

        Assert.Equal(5000, Assert.Single(config.Alerts, r => r.Kind == AlertEngine.TackleScram).Look.DurationMs);
        Assert.True(Assert.Single(config.Alerts, r => r.Kind == AlertEngine.DamageInPvp).Look.WhileItLasts);
        Assert.Equal(2000, Assert.Single(config.Alerts, r => r.Kind == "Decloak").Look.DurationMs);

        Assert.True(AlertLook.CanLast("RemoteRepairReceived"));
        Assert.False(AlertLook.CanLast("Decloak"));
    }

    [Fact]
    public void AnOldDamageRuleBecomesThePveRuleAndThePvpRuleArrives()
    {
        using var dir = new TempFolder("octo-alerts");
        var path = dir.File("config.json");

        System.IO.File.WriteAllText(path, """
            { "Alerts": [ { "Kind": "DamageIn", "Enabled": false, "MinAmount": 250, "CooldownMs": 9000 } ] }
            """);

        var config = AppConfig.Load(path);

        Assert.DoesNotContain(config.Alerts, r => r.Kind == "DamageIn");

        var pve = Assert.Single(config.Alerts, r => r.Kind == AlertEngine.DamageInPve);
        Assert.False(pve.Enabled);
        Assert.Equal(250, pve.MinAmount);
        Assert.Equal(9000, pve.CooldownMs);

        var pvp = Assert.Single(config.Alerts, r => r.Kind == AlertEngine.DamageInPvp);
        Assert.False(pvp.Enabled);   // a rule that arrives is off, like a fresh one

        // Quiet on the window you are fighting in, like the PvE rule: the
        // tile is lit anyway, and a chime every three seconds there is noise.
        Assert.True(pvp.OnlyWhenUnfocused);
    }
}
