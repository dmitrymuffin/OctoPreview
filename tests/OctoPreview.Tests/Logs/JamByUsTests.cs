using System.Collections.Generic;
using System.Linq;
using OctoPreview.Alerts;
using OctoPreview.Config;
using OctoPreview.Logs;
using Xunit;

namespace OctoPreview.Tests.Logs;

/// <summary>
/// Our own ECM landing. The client writes one line for it, and only for a
/// success - Fake Pilot 17's log of 13.09, two Bustards:
/// "Bustard jammed - Gravimetric ECM II". It opens in the same white as a
/// tackle line, and was read as somebody else's tackle and dropped.
/// </summary>
public sealed class JamByUsTests
{
    private const string Pilot = "Fake Pilot 17";

    private const string OnARat =
        "[ 2026.09.13 08:55:02 ] (combat) <color=0xffffffff><b><font size=12><color=0xFF70FF40><b>Bustard</b></color></font> jammed</b><color=0x77ffffff><font size=10> - Gravimetric ECM II</font>";

    private const string OnAPilot =
        "[ 2026.09.13 08:55:28 ] (combat) <color=0xffffffff><b><font size=12><color=0xFF70FF40><b>Hunter[CORP](Bustard)</b></color></font> jammed</b><color=0x77ffffff><font size=10> - Radar ECM II</font>";

    private const string OnUs =
        "[ 2026.10.01 20:00:00 ] (combat) <color=0x77ffffff>You're jammed by Scorpion - Radar ECM II";

    [Fact]
    public void OurJamIsItsOwnEvent()
    {
        var ev = CombatParser.Parse(OnARat, Pilot)!;

        Assert.Equal(EventKind.JamByUs, ev.Kind);
        Assert.Equal("Bustard", ev.Actor);
        Assert.Equal("Gravimetric ECM II", ev.Module);
        Assert.False(ev.FromPlayer);

        var pilot = CombatParser.Parse(OnAPilot, Pilot)!;
        Assert.Equal(EventKind.JamByUs, pilot.Kind);
        Assert.True(pilot.FromPlayer);
    }

    [Fact]
    public void BeingJammedIsStillBeingJammed()
    {
        Assert.Equal(EventKind.Jammed, CombatParser.Parse(OnUs, Pilot)!.Kind);
    }

    [Fact]
    public void ItRaisesItsWordQuietlyByDefault()
    {
        var rule = AppConfig.DefaultAlerts().Single(r => r.Kind == nameof(EventKind.JamByUs));
        Assert.False(rule.Enabled);
        Assert.False(rule.Sound);
        rule.Enabled = true;   // the player's press; the rest is how it comes

        var engine = new AlertEngine(new AppConfig { Alerts = new() { rule } }, previews: null);
        var raised = new List<Alert>();
        engine.Raised += raised.Add;
        engine.Handle(CombatParser.Parse(OnARat, Pilot)!);

        var alert = Assert.Single(raised);
        Assert.Equal(Pilot, alert.Character);
        Assert.Equal("JAMMED", AlertEngine.LabelFor(CombatParser.Parse(OnARat, Pilot)!));
        Assert.False(AlertEngine.IsAlarm(nameof(EventKind.JamByUs)));
    }
}
