using System;
using System.Linq;
using System.Text;
using OctoPreview.Logs.Index;
using OctoPreview.Logs.Report;
using OctoPreview.Logs.Sessions;
using Xunit;

namespace OctoPreview.Tests.Logs;

/// <summary>
/// The pilots read together (owner, 28.12): sessions that ran at the same
/// time as one, each pilot's role read off his own lines, what was done
/// beside the damage per step of the chart, and what the days of PvE brought.
/// Fake logs in, numbers out.
/// </summary>
public sealed class TogetherTests
{
    internal static readonly DateTime Day = new(2026, 12, 8, 0, 0, 0, DateTimeKind.Utc);

    private static string At(DateTime day, string time, string channel, string body) => $"[ {day:yyyy.MM.dd} {time} ] ({channel}) {body}\r\n";

    internal static string Hit(string time, int amount, string target) =>
        At(Day, time, "combat", $"<color=0xff00ffff><b>{amount}</b> <color=0x77ffffff><font size=10>to</font> <b><color=0xffffffff>{target}</b><font size=10><color=0x77ffffff> - Mega Pulse Laser II - Hits");

    private static string Taken(string time, int amount, string from) =>
        At(Day, time, "combat", $"<color=0xffcc0000><b>{amount}</b> <color=0x77ffffff><font size=10>from</font> <b><color=0xffffffff>{from}</b><font size=10><color=0x77ffffff> - Small Gun - Hits");

    private static string RepairTo(string time, int amount, string whom) =>
        At(Day, time, "combat", $"<color=0xffccff66><b>{amount}</b><color=0x77ffffff><font size=10> remote armor repaired to </font><b><color=0xffffffff><font size=12><color=0xFFFFFFFF><b>{whom}</b></color></font> </b><color=0x77ffffff><font size=10> - Large Remote Armor Repairer II</font>");

    private static string NeutBy(string time, int gj, string whom) =>
        At(Day, time, "combat", $"<color=0xff7fffff><b>+{gj} GJ</b><color=0x77ffffff><font size=10> energy drained from </font><b><color=0xffffffff><font size=12><color=0xFFFFFFFF><b>{whom}</b></color></font> </b><color=0x77ffffff><font size=10> - Small Energy Nosferatu II</font>");

    private static string NeutOn(string time, int gj, string from) =>
        At(Day, time, "combat", $"<color=0xffe57f7f><b>{gj} GJ</b><color=0x77ffffff><font size=10> energy neutralized </font><b><color=0xffffffff><font size=12><color=0xFFFFFFFF><b>{from}</b></color></font> </b><color=0x77ffffff><font size=10> - Heavy Energy Neutralizer II</font>");

    private static string ScramOn(string time, string from) =>
        At(Day, time, "combat", "<color=0xffffffff><b>Warp scramble attempt</b> <color=0x77ffffff><font size=10>from</font> " +
                                $"<color=0xffffffff><b>{from}</b> <color=0x77ffffff><font size=10>to</font> <color=0xffffffff><b>you!</b>");

    private static string ScramBy(string time, string target) =>
        At(Day, time, "combat", "<color=0xffffffff><b>Warp scramble attempt</b> <color=0x77ffffff><font size=10>from</font> <color=0xffffffff><b>you</b> " +
                                $"<color=0x77ffffff><font size=10>to</font> <color=0xffffffff><b>{target}</b>");

    private static string Mined(string time, int units) => At(Day, time, "mining", $"You mined {units} units of Fullerite-C320");

    private static string Bounty(DateTime day, string time, string isk) =>
        At(day, time, "bounty", $"<font size=12><b><color=0xff00aa00>{isk} ISK</b><color=0x77ffffff> added to next bounty payout (payment adjusted)");

    private static LogIndex Read(Corpus corpus, int days = 1) =>
        new ReportBuilder(corpus.Folders).Build(new ReportRequest(Day.AddDays(1 - days), Day.AddDays(1), null, ReportKinds.Combat | ReportKinds.Mining, IncludeChat: false) { Places = true }).Index;

    /// <summary>
    /// From ten: Test Pilot shoots rats, Fake Pilot 2 repairs him, Fake Pilot 3
    /// scrams and drains a rat with a drone's worth of damage, Fake Pilot 4
    /// mines. At two, Fake Pilot 5 rats alone.
    /// </summary>
    internal static Corpus Fleet()
    {
        var corpus = new Corpus("octo-together");
        var a = new StringBuilder();
        var b = new StringBuilder();
        var c = new StringBuilder();
        var d = new StringBuilder();
        for (var m = 0; m < 10; m++)
        {
            a.Append(Hit($"10:{m:00}:00", 1000, "Sleepless Guardian")).Append(Taken($"10:{m:00}:05", 400, "Sleepless Guardian"));
            b.Append(RepairTo($"10:{m:00}:10", 350, "Test Pilot"));
            c.Append(ScramBy($"10:{m:00}:20", "Sleepless Guardian")).Append(NeutBy($"10:{m:00}:21", 30, "Sleepless Guardian"));
            d.Append(Mined($"10:{m:00}:30", 40));
        }
        a.Append(ScramOn("10:04:00", "Sleepless Guardian")).Append(NeutOn("10:04:01", 120, "Sleepless Guardian"));
        a.Append(Bounty(Day, "10:09:50", "1 200 000"));
        b.Append(Bounty(Day, "10:09:51", "300 000"));
        c.Append(Hit("10:05:00", 50, "Sleepless Guardian"));
        corpus.WriteGamelog(Day, a.ToString(), listener: "Test Pilot", charId: "1");
        corpus.WriteGamelog(Day, b.ToString(), listener: "Fake Pilot 2", charId: "2");
        corpus.WriteGamelog(Day, c.ToString(), listener: "Fake Pilot 3", charId: "3");
        corpus.WriteGamelog(Day, d.ToString(), listener: "Fake Pilot 4", charId: "4");

        var e = new StringBuilder();
        for (var m = 0; m < 5; m++) e.Append(Hit($"14:{m:00}:00", 700, "Emergent Patroller"));
        corpus.WriteGamelog(Day, e.ToString(), listener: "Fake Pilot 5", charId: "5");
        return corpus;
    }

    [Fact]
    public void SessionsAtTheSameTimeAreOneAndAPilotAloneIsNot()
    {
        using var corpus = Fleet();
        var index = Read(corpus);
        var pve = SessionFinder.Pve(index, Array.Empty<LogJoin>());
        var together = SessionFinder.Together(pve);

        Assert.Equal(5, pve.Count);
        var fleet = Assert.Single(together);
        Assert.Equal(Session.FleetScope, fleet.Scope);
        Assert.Equal(new[] { "Fake Pilot 2", "Fake Pilot 3", "Fake Pilot 4", "Test Pilot" }, fleet.Pilots.OrderBy(p => p));
        Assert.Equal(Day.AddHours(10), fleet.From);
        Assert.Equal(1_500_000, fleet.Bounty);
        Assert.Equal(SessionWork.Mixed, fleet.Work);
    }

    [Fact]
    public void EachPilotGetsTheRoleHisLinesSpeakOf()
    {
        using var corpus = Fleet();
        var index = Read(corpus);
        var fleet = SessionFinder.Together(SessionFinder.Pve(index, Array.Empty<LogJoin>())).Single();
        var r = SessionReport.Build(index, fleet.From, fleet.To, fleet.Pilots, SessionFocus.Pve);

        PilotRow Of(string name) => r.Pilots.Single(p => p.Name == name);
        Assert.Equal(PilotRole.Damage, Of("Test Pilot").Role);
        Assert.Equal(PilotRole.Logistics, Of("Fake Pilot 2").Role);
        Assert.Equal(PilotRole.Support, Of("Fake Pilot 3").Role);          // fifty damage of a drone does not make a damage dealer
        Assert.Equal(PilotRole.Mining, Of("Fake Pilot 4").Role);

        Assert.Equal(3500, Of("Fake Pilot 2").RepairOut);
        Assert.Equal(10, Of("Fake Pilot 3").Tackles);
        Assert.Equal(300, Of("Fake Pilot 3").NeutOut);
        Assert.Equal(1, Of("Test Pilot").TacklesOn);
        Assert.Equal(120, Of("Test Pilot").NeutIn);
        Assert.Equal(1_200_000, Of("Test Pilot").Bounty);
        Assert.Equal(1_500_000, r.Bounty);
        Assert.Equal(10, r.TacklesByUs);
    }

    [Fact]
    public void EwarNamedByTheShipAloneIsAFightOnceACapsuleerWasSeenInThatShip()
    {
        // The overview writes who shoots in full and everybody else by the ship alone.
        using var corpus = new Corpus();
        corpus.WriteGamelog(Day,
            Taken("13:00:00", 500, "Fake Hostile 1[BAD](Devoter)") +
            ScramOn("13:00:10", "Devoter") + ScramOn("13:00:20", "Devoter") +
            NeutOn("13:00:30", 300, "Devoter") +
            Taken("13:00:40", 500, "Fake Hostile 1[BAD](Devoter)") +
            // Hours later, a rat's scram: nobody flew a "Sleepless Guardian".
            Hit("18:00:00", 400, "Sleepless Guardian") + ScramOn("18:00:05", "Sleepless Guardian") + Hit("18:00:30", 400, "Sleepless Guardian"),
            listener: "Test Pilot", charId: "1");
        var index = Read(corpus);

        Assert.Contains("Devoter", SessionFinder.PlayerShips(index));
        Assert.DoesNotContain("Sleepless Guardian", SessionFinder.PlayerShips(index));

        var fight = Assert.Single(SessionFinder.Pvp(index, Array.Empty<LogJoin>()));
        var r = SessionReport.Build(index, fight.From, fight.To, fight.Pilots, SessionFocus.Pvp);
        Assert.Equal(2, r.Pilots.Sum(p => p.TacklesOn));
        Assert.Equal(300, r.Pilots.Sum(p => p.NeutIn));           // "neutralized Devoter": the whole name is the actor's
        Assert.Equal(1, fight.Enemies);                           // the ship is not a second enemy

        var pve = Assert.Single(SessionFinder.Pve(index, Array.Empty<LogJoin>()));
        Assert.Equal(18, pve.From.Hour);                          // the fight's lines are not PvE; the rat's scram is
    }

    [Fact]
    public void WhatWasDoneBesideTheDamageIsKeptPerStepOfTheChart()
    {
        using var corpus = Fleet();
        var index = Read(corpus);
        var fleet = SessionFinder.Together(SessionFinder.Pve(index, Array.Empty<LogJoin>())).Single();
        var r = SessionReport.Build(index, fleet.From, fleet.To, fleet.Pilots, SessionFocus.Pve);

        Assert.Equal(r.OutSeries.Count, r.TackledSeries.Count);
        Assert.Equal(1, r.TackledSeries.Sum());
        Assert.Equal(120, r.NeutedSeries.Sum());
        Assert.Equal(10, r.TackleSeries.Sum());
        Assert.Equal(300, r.NeutSeries.Sum());
        Assert.Equal(0, r.JammedSeries.Sum());

        // The scram on us was four minutes in: its step is lit, the first is not.
        var step = (int)(TimeSpan.FromMinutes(4).Ticks / r.Bucket.Ticks);
        Assert.Equal(1, r.TackledSeries[step]);
        Assert.Equal(0, r.TackledSeries[0]);
    }

    [Fact]
    public void ARoleIsReadFromTheNumbers()
    {
        static PilotRow Row(long dmg = 0, long rep = 0, int shots = 0, int tackles = 0, long neut = 0, int cycles = 0, int salvaged = 0, long cap = 0) =>
            new("Test Pilot", dmg, 0, rep, 0, shots, 0, tackles, 0, TimeSpan.Zero, cycles * 10, 0) { NeutOut = neut, Cycles = cycles, Salvaged = salvaged, CapOut = cap };

        Assert.Equal(PilotRole.Damage, PilotRow.RoleOf(Row(dmg: 9000, shots: 30, tackles: 5), 10000));     // a damage dealer with a scram
        Assert.Equal(PilotRole.Support, PilotRow.RoleOf(Row(dmg: 500, shots: 5, tackles: 5), 10000));
        Assert.Equal(PilotRole.Support, PilotRow.RoleOf(Row(neut: 400), 10000));
        Assert.Equal(PilotRole.Logistics, PilotRow.RoleOf(Row(dmg: 300, shots: 4, rep: 5000), 10000));
        Assert.Equal(PilotRole.Logistics, PilotRow.RoleOf(Row(cap: 800), 10000));
        Assert.Equal(PilotRole.Mining, PilotRow.RoleOf(Row(dmg: 800, shots: 20, cycles: 40), 10000));       // drones on the belt rats
        Assert.Equal(PilotRole.Damage, PilotRow.RoleOf(Row(dmg: 8000, shots: 400, cycles: 10), 10000));
        Assert.Equal(PilotRole.Salvage, PilotRow.RoleOf(Row(salvaged: 6), 10000));
        Assert.Equal(PilotRole.Other, PilotRow.RoleOf(Row(), 10000));
    }

    [Fact]
    public void TheDaysOfPveAreSummedWithTheirTimeBountyAndSites()
    {
        using var corpus = Fleet();

        // The day before: Test Pilot ran two sites five minutes apart, and was paid for both.
        var before = new StringBuilder();
        var yesterday = Day.AddDays(-1);
        string Shot(string time) => At(yesterday, time, "combat", "<color=0xff00ffff><b>500</b> <color=0x77ffffff><font size=10>to</font> <b><color=0xffffffff>Sleepless Guardian</b><font size=10><color=0x77ffffff> - Mega Pulse Laser II - Hits");
        for (var s = 0; s < 60; s += 10) before.Append(Shot($"20:00:{s:00}"));
        before.Append(Bounty(yesterday, "20:01:00", "2 000 000"));
        for (var s = 0; s < 60; s += 10) before.Append(Shot($"20:06:{s:00}"));
        before.Append(Bounty(yesterday, "20:07:00", "3 000 000"));
        corpus.WriteGamelog(yesterday, before.ToString(), listener: "Test Pilot", charId: "1");

        var earnings = Earnings.Build(Read(corpus, days: 2));

        Assert.Equal(new[] { Day, yesterday }, earnings.Days.Select(d => d.Day));
        var today = earnings.Of(Day.AddHours(18));
        Assert.Equal(1_500_000, today.Bounty);
        Assert.Equal(1_200_000, today.ByPilot["Test Pilot"]);
        Assert.Equal(300_000, today.ByPilot["Fake Pilot 2"]);
        Assert.Equal(2, today.Sites);                                      // the fleet's ten minutes, and Fake Pilot 5 at two
        Assert.True(today.MinedCubic > 0);

        var was = earnings.Of(yesterday);
        Assert.Equal(5_000_000, was.Bounty);
        Assert.Equal(2, was.Sites);
        Assert.Equal(TimeSpan.FromSeconds(100), was.InCombat);
        Assert.Equal(TimeSpan.FromSeconds(100).Ticks, was.TimeByPilot["Test Pilot"]);      // alone that day: the day's time is the pilot's
        Assert.Single(was.TimeByPilot);

        var both = earnings.Of(yesterday, Day);
        Assert.Equal(6_500_000, both.Bounty);
        Assert.Equal(4, both.Sites);
        Assert.Equal(6_200_000, both.ByPilot["Test Pilot"]);
        Assert.Equal(today.InCombat + was.InCombat, both.InCombat);
        Assert.Equal(today.TimeByPilot["Test Pilot"] + was.TimeByPilot["Test Pilot"], both.TimeByPilot["Test Pilot"]);

        // Every pilot that fought today has a time of their own, and none longer than the day's.
        Assert.True(today.TimeByPilot.Count > 1);
        Assert.All(today.TimeByPilot.Values, ticks => Assert.InRange(ticks, TimeSpan.TicksPerSecond, today.InCombat.Ticks));

        Assert.Equal(0, earnings.Of(Day.AddDays(-5)).Bounty);              // a day with nothing is an empty day, not an error
    }
}
