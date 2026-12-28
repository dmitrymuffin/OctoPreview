using System;
using System.Linq;
using System.Text;
using OctoPreview.Logs.Index;
using OctoPreview.Logs.Report;
using OctoPreview.Logs.Sessions;
using Xunit;

namespace OctoPreview.Tests.Logs;

/// <summary>
/// Sessions and fights, owner 08.12: a pause longer than fifteen minutes ends
/// one and nothing else does; what the pause splits wrongly the player joins,
/// and the join is kept.
/// </summary>
public sealed class SessionsTests
{
    private static readonly DateTime Day = new(2026, 12, 8, 0, 0, 0, DateTimeKind.Utc);

    private static string At(string time, string channel, string body) => $"[ 2026.12.08 {time} ] ({channel}) {body}\r\n";

    private static string Hit(string time, int amount, string target, string weapon = "Mega Pulse Laser II") =>
        At(time, "combat", $"<color=0xff00ffff><b>{amount}</b> <color=0x77ffffff><font size=10>to</font> <b><color=0xffffffff>{target}</b><font size=10><color=0x77ffffff> - {weapon} - Hits");

    private static string Taken(string time, int amount, string from, string weapon = "Small Gun") =>
        At(time, "combat", $"<color=0xffcc0000><b>{amount}</b> <color=0x77ffffff><font size=10>from</font> <b><color=0xffffffff>{from}</b><font size=10><color=0x77ffffff> - {weapon} - Hits");

    private static string Three(string minute, int amount) =>
        Hit(minute + "1", amount, "Awakened Escort") + Hit(minute + "2", amount, "Awakened Escort") + Hit(minute + "3", amount, "Awakened Escort");

    private static string Mined(string time, int units, string ore) => At(time, "mining", $"You mined {units} units of {ore}");

    private static LogIndex Read(Corpus corpus) =>
        new ReportBuilder(corpus.Folders).Build(new ReportRequest(Day, Day.AddDays(1), null, ReportKinds.All, IncludeChat: false) { Places = true }).Index;

    [Fact]
    public void A_pause_past_the_break_ends_a_session_and_a_new_system_does_not()
    {
        using var corpus = new Corpus("octo-sessions");
        corpus.WriteGamelog(Day,
            Hit("10:00:00", 100, "Awakened Escort") +
            Hit("10:10:00", 100, "Awakened Escort") +
            Hit("10:20:00", 100, "Awakened Escort") +        // after the jump
            Hit("10:40:01", 100, "Awakened Escort") +        // twenty minutes on: a new session
            Hit("10:40:02", 100, "Awakened Escort") +
            Hit("10:40:03", 100, "Awakened Escort"),
            listener: "Test Pilot");                           // the chatlog's listener
        corpus.WriteChatlog(Day,
            "﻿[ 2026.12.08 09:59:00 ] EVE System > Channel changed to Local : J160410\r\n" +
            "﻿[ 2026.12.08 10:12:00 ] EVE System > Channel changed to Local : J999999\r\n" +
            "﻿[ 2026.12.08 10:12:30 ] Some Guy > private talk\r\n");

        var sessions = SessionFinder.Pve(Read(corpus), Array.Empty<LogJoin>());

        Assert.Equal(2, sessions.Count);
        var first = sessions[1];
        Assert.Equal(new[] { "J160410", "J999999" }, first.Systems);
        Assert.Equal(300, first.DamageOut);
        Assert.Equal(TimeSpan.FromMinutes(20), first.Length);
        Assert.Equal(SessionWork.Combat, first.Work);
        Assert.False(first.Pvp);
    }

    [Fact]
    public void Local_is_read_for_the_system_and_nothing_else_of_the_chat_is_kept()
    {
        using var corpus = new Corpus("octo-sessions");
        corpus.WriteGamelog(Day, Hit("10:00:00", 100, "Awakened Escort"), listener: "Test Pilot");
        corpus.WriteChatlog(Day,
            "﻿[ 2026.12.08 09:59:00 ] EVE System > Channel changed to Local : J160410\r\n" +
            "﻿[ 2026.12.08 09:59:30 ] Some Guy > private talk\r\n");
        corpus.WriteChatlog(Day, "﻿[ 2026.12.08 09:59:40 ] Some Guy > corp talk\r\n", channel: "Corp");

        var index = Read(corpus);

        Assert.Equal(2, index.Count);
        Assert.DoesNotContain(Enumerable.Range(0, index.Count), i => index.Records[i].Kind == RecordKind.Chat);
        Assert.Equal(index.Names.Find("J160410"), index.Records[1].SystemId);
    }

    [Fact]
    public void Joined_sessions_stay_one_until_the_join_is_dropped()
    {
        using var corpus = new Corpus("octo-sessions");
        corpus.WriteGamelog(Day,
            Three("10:00:0", 100) + Three("10:30:0", 200) + Three("11:00:0", 400),
            listener: "Fake Pilot 1");
        var index = Read(corpus);

        var three = SessionFinder.Pve(index, Array.Empty<LogJoin>());
        Assert.Equal(3, three.Count);

        var join = SessionFinder.JoinOf(three[2], three[1]);
        var two = SessionFinder.Pve(index, new[] { join });
        Assert.Equal(2, two.Count);
        var joined = two[1];
        Assert.Equal(2, joined.Parts);
        Assert.Equal(900, joined.DamageOut);
        Assert.Equal(new[] { join }, SessionFinder.JoinsIn(joined, new[] { join }));

        // Another pilot's join does nothing to this one.
        var stranger = join with { Scope = Session.PveScope("Fake Pilot 2") };
        Assert.Equal(3, SessionFinder.Pve(index, new[] { stranger }).Count);
    }

    [Fact]
    public void A_fight_is_shooting_at_capsuleers_by_every_pilot_and_rats_are_not_one()
    {
        using var corpus = new Corpus("octo-sessions");
        corpus.WriteGamelog(Day,
            Hit("09:00:00", 500, "Awakened Escort") +
            Hit("10:00:00", 300, "Fake Hostile 1[BAD](Loki)") +
            Taken("10:00:05", 200, "Fake Hostile 2[BAD](Legion)"),
            listener: "Fake Pilot 1", charId: "1");
        corpus.WriteGamelog(Day,
            Hit("10:00:03", 250, "Fake Hostile 1[BAD](Loki)") +
            Hit("10:20:00", 999, "Awakened Escort"),
            listener: "Fake Pilot 2", charId: "2");

        var fights = SessionFinder.Pvp(Read(corpus), Array.Empty<LogJoin>());

        var fight = Assert.Single(fights);
        Assert.True(fight.Pvp);
        Assert.Equal(new[] { "Fake Pilot 1", "Fake Pilot 2" }, fight.Pilots.OrderBy(p => p));
        Assert.Equal(550, fight.DamageOut);
        Assert.Equal(2, fight.Enemies);
        Assert.Equal(new DateTime(2026, 12, 8, 10, 0, 0, DateTimeKind.Utc), fight.From);
        Assert.Equal(new DateTime(2026, 12, 8, 10, 0, 5, DateTimeKind.Utc), fight.To);
    }

    [Fact]
    public void Mining_counts_units_and_cubic_metres_and_admits_what_it_cannot_weigh()
    {
        using var corpus = new Corpus("octo-sessions");
        corpus.WriteGamelog(Day,
            Mined("10:00:00", 20, "Fullerite-C320") +
            Mined("10:01:00", 12, "Fullerite-C540") +
            Mined("10:02:00", 125, "Gneiss IV-Grade") +
            Mined("10:03:00", 7, "Unobtainium") +
            At("10:04:00", "notify", "Your Gas Cloud Harvester II has completed operations. Ship's cargo hold is full."),
            listener: "Fake Pilot 1");
        var index = Read(corpus);

        var session = Assert.Single(SessionFinder.Pve(index, Array.Empty<LogJoin>()));
        Assert.Equal(SessionWork.Mining, session.Work);
        Assert.Equal(164, session.MinedUnits);

        var report = SessionReport.Build(index, session.From, session.To, session.Pilots, SessionFocus.Pve);
        Assert.Equal(100 + 120 + 625, report.MinedCubic);
        Assert.True(report.UnknownVolume);
        Assert.Equal("Gneiss IV-Grade", report.Ores[0].Name);
        Assert.Null(report.Ores.Single(o => o.Name == "Unobtainium").Cubic);
        Assert.Equal(1, report.HoldFull);
    }

    [Fact]
    public void A_stretch_of_misses_with_nothing_to_count_is_not_a_session()
    {
        using var corpus = new Corpus("octo-sessions");
        corpus.WriteGamelog(Day,
            At("10:00:00", "combat", "Awakened Escort misses you completely - Small Gun") +
            At("10:00:10", "combat", "Awakened Escort misses you completely - Small Gun") +
            At("10:00:20", "combat", "Awakened Escort misses you completely - Small Gun") +
            Three("11:00:0", 100),
            listener: "Fake Pilot 1");

        var session = Assert.Single(SessionFinder.Pve(Read(corpus), Array.Empty<LogJoin>()));
        Assert.Equal(300, session.DamageOut);
    }

    [Theory]
    [InlineData("Fullerite-C540", 10.0)]
    [InlineData("Gneiss IV-Grade", 5.0)]
    [InlineData("Concentrated Veldspar", 0.1)]
    [InlineData("Dense Veldspar III-Grade", 0.1)]
    [InlineData("Golden Cytoserocin", 10.0)]
    [InlineData("Glacial Mass", 1000.0)]
    [InlineData("Something New", null)]
    public void A_unit_of_ore_takes_its_room_whatever_its_grade(string ore, double? cubic) =>
        Assert.Equal(cubic, Ores.VolumeOf(ore));

    [Fact]
    public void A_session_report_finds_its_sites_and_who_held_fire_while_the_rest_shot()
    {
        using var corpus = new Corpus("octo-sessions");
        var a = new StringBuilder();
        for (var s = 0; s <= 120; s += 5) a.Append(Hit($"10:{s / 60:00}:{s % 60:00}", 100, "Awakened Escort"));
        a.Append(Hit("10:10:00", 100, "Emergent Patroller"));                      // the next site
        corpus.WriteGamelog(Day, a.ToString(), listener: "Fake Pilot 1", charId: "1");
        corpus.WriteGamelog(Day,
            Hit("10:00:00", 50, "Awakened Escort", "Hammerhead II") +
            Hit("10:01:00", 50, "Awakened Escort", "Hammerhead II") +
            Taken("10:01:10", 700, "Sleepless Guardian") +
            Taken("10:01:11", 300, "Sleepless Guardian"),
            listener: "Fake Pilot 2", charId: "2");
        var index = Read(corpus);

        var report = SessionReport.Build(index, Day.AddHours(10), Day.AddHours(10).AddMinutes(10), null, SessionFocus.All);

        Assert.Equal(2, report.Sites.Count);
        Assert.Equal(2600 + 100, report.DamageOut);
        Assert.Equal(1000, report.DamageIn);
        Assert.Equal(700, report.PeakIn);
        Assert.Equal("Awakened Escort", report.Targets[0].Who.Name);
        Assert.Equal("Sleepless Guardian", report.Attackers[0].Who.Name);

        // Fake Pilot 2 fired at 10:00 and 10:01 while Fake Pilot 1 kept going:
        // the minute between, less the fifteen-second pause, is quiet.
        var quiet = report.Pilots.Single(p => p.Name == "Fake Pilot 2").Quiet;
        Assert.InRange(quiet.TotalSeconds, 40, 44);
        Assert.Equal(TimeSpan.Zero, report.Pilots.Single(p => p.Name == "Fake Pilot 1").Quiet);
    }

    [Theory]
    [InlineData("Fake Hostile 1[BAD](Loki)", "Fake Hostile 1", "BAD", "Loki", true)]
    [InlineData("Fake Hostile 1 [BAD] (Loki)", "Fake Hostile 1", "BAD", "Loki", true)]
    [InlineData("Awakened Escort", "Awakened Escort", "", "", false)]
    public void A_capsuleer_comes_apart_into_name_corporation_and_ship(string actor, string name, string corp, string ship, bool player)
    {
        var parsed = ActorName.Parse(actor);
        Assert.Equal((name, corp, ship, player), (parsed.Name, parsed.Corp, parsed.Ship, parsed.Player));
    }
}
