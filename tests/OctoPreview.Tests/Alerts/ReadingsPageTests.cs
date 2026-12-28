using System;
using System.Linq;
using System.Text.Json;
using OctoPreview.Alerts;
using OctoPreview.Config;
using OctoPreview.Logs;
using OctoPreview.Preview;
using Xunit;

namespace OctoPreview.Tests.Alerts;

/// <summary>
/// The readings page: every live figure on a row with the places it can go,
/// neuts and the capacitor chain among them - and the capacitor no longer read
/// as repair.
/// </summary>
public sealed class ReadingsPageTests
{
    private const string Pilot = "Fake Pilot 17";

    private const string CapIn =
        "[ 2026.06.06 15:42:30 ] (combat) <color=0xffccff66><b>311</b><color=0x77ffffff><font size=10> remote capacitor transmitted by </font><b><color=0xffffffff><font size=12><color=0xFF70FF40><b>Basilisk</b></color></font></b><color=0x77ffffff><font size=10> - Large Inductive Compact Remote Capacitor Transmitter</font>";

    private const string CapOut =
        "[ 2026.06.06 15:42:38 ] (combat) <color=0xffccff66><b>311</b><color=0x77ffffff><font size=10> remote capacitor transmitted to </font><b><color=0xffffffff><font size=12><color=0xFF70FF40><b>Basilisk</b></color></font></b><color=0x77ffffff><font size=10> - Large Inductive Compact Remote Capacitor Transmitter</font>";

    [Fact]
    public void CapacitorDownTheChainIsNotRepair()
    {
        var inbound = CombatParser.Parse(CapIn, Pilot)!;
        Assert.Equal(EventKind.CapTransferReceived, inbound.Kind);
        Assert.Equal(311, inbound.Amount);
        Assert.Equal("Basilisk", inbound.Actor);

        Assert.Equal(EventKind.CapTransferGiven, CombatParser.Parse(CapOut, Pilot)!.Kind);
    }

    [Fact]
    public void NeutsAndTheChainAreFiguresOfTheirOwn()
    {
        var stats = new LiveStats { Window = TimeSpan.FromSeconds(2) };
        var t = new DateTime(2026, 6, 6, 15, 42, 30, DateTimeKind.Utc);
        LogEvent Ev(EventKind kind, int amount) => new() { Timestamp = t, Character = Pilot, Kind = kind, Text = "", Amount = amount };

        for (var i = 0; i < 60; i++)
        {
            stats.Note(Ev(EventKind.CapDrainedFromUs, 40), t);
            stats.Note(Ev(EventKind.CapTransferReceived, 300), t);
            stats.Note(Ev(EventKind.CapTransferGiven, 150), t);
            t = t.AddSeconds(1);
        }

        var rates = stats.Rates(Pilot, t.AddSeconds(-0.5));
        Assert.InRange(rates.NeutIn, 36, 44);
        Assert.InRange(rates.CapIn, 270, 330);
        Assert.InRange(rates.CapOut, 135, 165);
        Assert.Equal(0, rates.HealPs);       // the chain is not repair
        Assert.True(rates.InQuiet);         // and not what the scales weigh
    }

    [Fact]
    public void TheOldSwitchesBecomeRowsKeepingWhatWasShownWhere()
    {
        const string old = """{ "Pvp": true, "Pve": false, "Heal": true, "DamageOut": true, "RepsOut": false, "InCaption": false, "OnTile": true }""";
        var settings = JsonSerializer.Deserialize<ReadingsSettings>(old)!;
        settings.Normalise();

        Assert.True(settings.Row(ReadingKind.Pvp).Tile);
        Assert.False(settings.Row(ReadingKind.Pvp).Caption);       // the name bar was off for all
        Assert.True(settings.Row(ReadingKind.Pvp).Compact);
        Assert.False(settings.Row(ReadingKind.Pve).Tile);           // switched off stays off
        Assert.False(settings.Row(ReadingKind.Pve).Compact);
        Assert.False(settings.Row(ReadingKind.RepsOut).Tile);

        // The new ones arrive with their defaults: the neut where the damage is, the chain off.
        Assert.True(settings.Row(ReadingKind.NeutIn).Tile);
        Assert.False(settings.Row(ReadingKind.CapIn).Tile);
        Assert.False(settings.Row(ReadingKind.CapOut).Compact);

        // And the old switches are not written back.
        Assert.DoesNotContain("\"OnTile\"", JsonSerializer.Serialize(settings));
    }

    [Fact]
    public void ARowSaysWhereItsFigureGoes()
    {
        var settings = new ReadingsSettings();
        settings.Edit(ReadingKind.CapIn).Tile = true;
        settings.Edit(ReadingKind.Pve).Caption = true;           // nothing goes to the name bar unless asked

        var rates = new IncomingRates(820, 310, 410, 510, 300, NeutIn: 40, CapIn: 311, CapOut: 150);
        var tile = rates.Only(k => settings.Row(k).Tile);
        var caption = rates.Only(k => settings.Row(k).Caption);

        Assert.Equal(311, tile.CapIn);
        Assert.Equal(0, tile.CapOut);
        Assert.Equal(0, caption.PvpDps);
        Assert.Equal(310, caption.PveDps);

        var words = ReadingText.Words(tile).Select(w => w.Text.Replace(" ", "").Replace(",", "").Replace(" ", " ")).ToList();
        Assert.Equal(new[] { "PVP 820", "PVE 310", "LOGI 410", "NEUT 40", "CAP 311", "DMG 510", "REP 300" }, words);
    }

    [Fact]
    public void TheChainHasAQuietRuleOfItsOwn()
    {
        var rule = AppConfig.DefaultAlerts().Single(r => r.Kind == nameof(EventKind.CapTransferReceived));
        Assert.False(rule.Enabled);
        Assert.False(rule.Sound);
        Assert.True(AlertEngine.IsFlow(rule.Kind));
        Assert.Equal("CAP", AlertEngine.LabelFor(CombatParser.Parse(CapIn, Pilot)!));
    }
}
