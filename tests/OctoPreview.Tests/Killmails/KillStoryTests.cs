using System;
using System.Collections.Generic;
using System.Linq;
using OctoPreview.Killmails;
using OctoPreview.Logs.Index;
using OctoPreview.Logs.Report;
using OctoPreview.Tests.Logs;
using Xunit;

namespace OctoPreview.Tests.Killmails;

/// <summary>
/// What the logs add to a killmail (owner, 05.11: zKillboard knows who died,
/// the logs know how): the shots at the victim in the stretch that ends in
/// his death, per pilot, beside the killmail's own numbers.
/// </summary>
public sealed class KillStoryTests
{
    private static readonly DateTime Day = new(2026, 12, 8, 0, 0, 0, DateTimeKind.Utc);

    private static readonly Dictionary<long, string> Own = new() { [90000001] = "Test Pilot", [90000002] = "Fake Pilot 2" };

    private static readonly Dictionary<long, string> Names = new()
    {
        [91000001] = "Fake Hostile 1", [91000002] = "Fake Hostile 2", [29990] = "Loki", [29986] = "Legion", [670] = "Capsule",
        [30193] = "Sleepless Guardian", [12017] = "Devoter", [33472] = "Nestor",
    };

    private static string? NameOf(long id) => Names.GetValueOrDefault(id);

    private static string At(string time, string body) => $"[ 2026.12.08 {time} ] (combat) {body}\r\n";

    private static string Hit(string time, int amount, string target, string weapon = "Mega Pulse Laser II") =>
        At(time, $"<color=0xff00ffff><b>{amount}</b> <color=0x77ffffff><font size=10>to</font> <b><color=0xffffffff>{target}</b><font size=10><color=0x77ffffff> - {weapon} - Hits");

    private static string Missed(string time, string target, string weapon = "Mega Pulse Laser II") =>
        At(time, $"Your {weapon} misses {target} completely - {weapon}");

    private static string Taken(string time, int amount, string from, string weapon = "Heavy Pulse Laser II") =>
        At(time, $"<color=0xffcc0000><b>{amount}</b> <color=0x77ffffff><font size=10>from</font> <b><color=0xffffffff>{from}</b><font size=10><color=0x77ffffff> - {weapon} - Hits");

    private static string ScramBy(string time, string target) =>
        At(time, "<color=0xffffffff><b>Warp scramble attempt</b> <color=0x77ffffff><font size=10>from</font> <color=0xffffffff><b>you</b> " +
                 $"<color=0x77ffffff><font size=10>to</font> <color=0xffffffff><b>{target}</b>");

    private static string ScramOn(string time, string from) =>
        At(time, "<color=0xffffffff><b>Warp scramble attempt</b> <color=0x77ffffff><font size=10>from</font> " +
                 $"<color=0xffffffff><b>{from}</b> <color=0x77ffffff><font size=10>to</font> <color=0xffffffff><b>you!</b>");

    private static LogIndex Read(Corpus corpus) =>
        new ReportBuilder(corpus.Folders).Build(new ReportRequest(Day, Day.AddDays(1), null, ReportKinds.Combat, IncludeChat: false)).Index;

    private static Killmail Kill(string time, long victim, long ship, params (long Pilot, long Ship, long Damage, bool Final)[] attackers) => new()
    {
        Id = 500,
        Time = Day + TimeSpan.Parse(time),
        SolarSystem = 31000001,
        Victim = new KillParty(victim, 98000001, 0, ship, 0, attackers.Sum(a => a.Damage), false),
        Attackers = attackers.Select(a => new KillParty(a.Pilot, 98000002, 0, a.Ship, 3001, a.Damage, a.Final)).ToList(),
        Value = 1e9,
    };

    private const string Hostile1 = "Fake Hostile 1[BAD](Loki)";

    [Fact]
    public void AKillIsToldByTheShotsOfOurPilotsAtTheVictim()
    {
        using var corpus = new Corpus("octo-story");
        corpus.WriteGamelog(Day,
            Hit("12:30:00", 5000, Hostile1) +                              // half an hour before: another meeting
            ScramBy("13:00:01", Hostile1) +
            Hit("13:00:02", 900, Hostile1) +
            Missed("13:00:04", Hostile1) +
            Hit("13:00:06", 880, Hostile1) +
            Hit("13:00:07", 700, "Fake Hostile 2[BAD](Legion)") +          // somebody else
            Hit("13:00:40", 300, "Awakened Escort"),                       // a rat
            listener: "Test Pilot", charId: "1");
        corpus.WriteGamelog(Day,
            Hit("13:00:03", 650, Hostile1, "Heavy Assault Missile") +
            Hit("13:00:08", 640, Hostile1, "Heavy Assault Missile"),
            listener: "Fake Pilot 2", charId: "2");
        var kill = Kill("13:00:09", 91000001, 29990,
            (90000001, 29986, 1781, true), (90000002, 29986, 1290, false), (91000009, 29986, 400, false));

        var story = KillStory.Build(Read(corpus), kill, NameOf, Own);

        Assert.False(story.Loss);
        Assert.True(story.HasLogs);
        Assert.Equal(Day + TimeSpan.Parse("13:00:01"), story.From);          // the scram is the first line of it
        Assert.Equal(Day + TimeSpan.Parse("13:00:02"), story.FirstShot);
        Assert.Equal("Test Pilot", story.FirstShooter);
        Assert.Equal(Day + TimeSpan.Parse("13:00:01"), story.FirstTackle);
        Assert.Equal("Test Pilot", story.Tackler);
        Assert.Equal(900 + 880 + 650 + 640, story.ByLogs);
        Assert.Equal(1781 + 1290, story.ByKillmail);                         // of the two the logs saw, not the stranger's 400
        Assert.Equal(5, story.Shots);
        Assert.Equal(1, story.Misses);
        Assert.Equal(2, story.Ours);
        Assert.Equal(2, story.OursWithLogs);
        Assert.InRange(story.Apart!.Value, 0, 0.001);

        Assert.Equal(new[] { "Test Pilot", "Fake Pilot 2", "" }, story.Rows.Select(r => r.Name));     // a stranger CCP has not named yet
        var first = story.Rows[0];
        Assert.True(first.Ours);
        Assert.Equal(1780, first.ByLogs);
        Assert.Equal(3, first.Shots);
        Assert.Equal(1, first.Misses);
        Assert.Equal(1, first.Tackles);
        Assert.Equal("Legion", first.Ship);
        Assert.Null(story.Rows[2].ByLogs);                                   // not ours: no log of his here
        Assert.False(story.Rows[2].Ours);

        // The damage as it built up ends at all of it.
        Assert.Equal(story.ByLogs, story.Built[^1]);
        Assert.True(story.Built.Zip(story.Built.Skip(1)).All(p => p.First <= p.Second));
    }

    [Fact]
    public void ALossIsToldByTheVictimsOwnLog()
    {
        using var corpus = new Corpus("octo-story");
        corpus.WriteGamelog(Day,
            ScramOn("13:00:03", "Fake Hostile 2[BAD](Legion)") +
            Taken("13:00:04", 1400, "Fake Hostile 2[BAD](Legion)") +
            Taken("13:00:06", 300, "Sleepless Guardian", "Small Gun") +
            Taken("13:00:09", 1200, "Fake Hostile 2[BAD](Legion)") +
            Hit("13:00:05", 900, Hostile1),                                  // his own shots are not his death
            listener: "Test Pilot", charId: "1");
        corpus.WriteGamelog(Day, Taken("13:00:05", 9999, "Fake Hostile 2[BAD](Legion)"), listener: "Fake Pilot 2", charId: "2");
        var kill = Kill("13:00:10", 90000001, 29986, (91000002, 29986, 2610, true), (0, 30193, 300, false));

        var story = KillStory.Build(Read(corpus), kill, NameOf, Own);

        Assert.True(story.Loss);
        Assert.Equal(2900, story.ByLogs);                                    // not the other pilot's 9999
        Assert.Equal(2910, story.ByKillmail);
        Assert.Equal("Fake Hostile 2", story.FirstShooter);
        Assert.Equal("Fake Hostile 2", story.Tackler);
        Assert.Equal(new long?[] { 2600, 300 }, story.Rows.Select(r => r.ByLogs));
        Assert.Equal("Sleepless Guardian", story.Rows[1].Name);              // a rat goes by its type
        Assert.Equal("", story.Rows[1].Ship);
        Assert.Equal(1, story.Rows[0].Tackles);
    }

    [Fact]
    public void ACapsuleDoesNotTakeTheShotsThatKilledTheShip()
    {
        using var corpus = new Corpus("octo-story");
        corpus.WriteGamelog(Day,
            Hit("13:00:02", 900, Hostile1) + Hit("13:00:06", 880, Hostile1) +
            Hit("13:00:20", 400, "Fake Hostile 1[BAD](Capsule)"),
            listener: "Test Pilot", charId: "1");
        var ship = Kill("13:00:07", 91000001, 29990, (90000001, 29986, 1780, true));
        var pod = Kill("13:00:21", 91000001, 670, (90000001, 29986, 400, true));

        var ofShip = KillStory.Build(Read(corpus), ship, NameOf, Own);
        var ofPod = KillStory.Build(Read(corpus), pod, NameOf, Own, notBefore: ship.Time);

        Assert.Equal(1780, ofShip.ByLogs);                                   // the death ends it: what came after is not his ship
        Assert.Equal(400, ofPod.ByLogs);
        Assert.Equal(Day + TimeSpan.Parse("13:00:20"), ofPod.From);
    }

    [Fact]
    public void WithoutLinesAboutItTheKillmailStandsAlone()
    {
        using var corpus = new Corpus("octo-story");
        corpus.WriteGamelog(Day, Hit("13:00:02", 900, "Awakened Escort"), listener: "Test Pilot", charId: "1");
        var kill = Kill("13:00:09", 91000001, 29990, (90000001, 29986, 1781, true));

        foreach (var story in new[] { KillStory.Build(Read(corpus), kill, NameOf, Own), KillStory.Build(null, kill, NameOf, Own) })
        {
            Assert.False(story.HasLogs);
            Assert.Null(story.FirstShot);
            Assert.Null(story.Apart);
            Assert.Null(Assert.Single(story.Rows).ByLogs);
            Assert.Equal(1, story.Ours);
            Assert.Equal(0, story.OursWithLogs);
        }
    }

    [Theory]
    [InlineData("Fake Hostile 1[BAD](Loki)", "Fake Hostile 1", true)]
    [InlineData("Flycatcher [Fake Hostile 1] -", "Fake Hostile 1", true)]            // another overview setting
    [InlineData("fake hostile 1", "Fake Hostile 1", true)]
    [InlineData("Fake Hostile 12[BAD](Loki)", "Fake Hostile 1", false)]              // a longer name is another pilot
    [InlineData("Loki", "Fake Hostile 1", false)]                                    // the ship type alone names nobody
    [InlineData("", "Fake Hostile 1", false)]
    public void ALineNamesAPilotHoweverTheOverviewWritesHim(string written, string name, bool names) =>
        Assert.Equal(names, KillStory.Mentions(written, name));
    // ---- the moments (owner, 28.12: "EWAR, points and the moments of the logs matter") ----

    private static string PointOn(string time, string from) =>
        At(time, "<color=0xffffffff><b>Warp disruption attempt</b> <color=0x77ffffff><font size=10>from</font> " +
                 $"<color=0xffffffff><b>{from}</b> <color=0x77ffffff><font size=10>to</font> <color=0xffffffff><b>you!</b>");

    private static string NeutOn(string time, int gj, string from) =>
        At(time, $"<color=0xffe57f7f><b>{gj} GJ</b><color=0x77ffffff><font size=10> energy neutralized </font><b><color=0xffffffff><font size=12><color=0xFFFFFFFF><b>{from}</b></color></font> </b><color=0x77ffffff><font size=10> - Heavy Energy Neutralizer II</font>");

    private static string RepairedBy(string time, int amount, string by) =>
        At(time, $"<color=0xffccff66><b>{amount}</b><color=0x77ffffff><font size=10> remote armor repaired by </font><b><color=0xffffffff><font size=12><color=0xFFFFFFFF><b>{by}</b></color></font> </b><color=0x77ffffff><font size=10> - Large Remote Armor Repairer II</font>");

    private static string CapOnly(string time, string left) =>
        $"[ 2026.12.08 {time} ] (notify) Tracking Disruptor II requires 14,4 units of charge. The capacitor has only {left} units.\r\n";

    private static LogIndex ReadAll(Corpus corpus) =>
        new ReportBuilder(corpus.Folders).Build(new ReportRequest(Day, Day.AddDays(1), null, ReportKinds.Combat | ReportKinds.Other, IncludeChat: false)).Index;

    [Fact]
    public void ALossIsToldMomentByMomentAndEwarNamedByShipFindsItsPilot()
    {
        // The overview names the shooters by pilot and everybody else by ship alone: "Devoter", "Nestor".
        using var corpus = new Corpus("octo-story-moments");
        corpus.WriteGamelog(Day,
            Taken("13:00:00", 1500, Hostile1) +
            ScramOn("13:00:05", "Devoter") +
            PointOn("13:00:06", "Devoter") +
            PointOn("13:00:09", "Devoter") +
            NeutOn("13:00:10", 500, "Devoter") +
            NeutOn("13:00:14", 300, "Devoter") +
            CapOnly("13:00:18", "6,1") +                                   // low, not empty
            CapOnly("13:00:20", "0,0") +
            RepairedBy("13:00:22", 700, "Nestor") +
            Hit("13:00:25", 400, Hostile1) +                               // what he did back
            Taken("13:00:40", 3500, Hostile1),
            listener: "Fake Pilot 2", charId: "2");

        var kill = Kill("13:00:45", 90000002, 29986, (91000001, 29990, 5000, true), (91000002, 12017, 0, false));
        var story = KillStory.Build(ReadAll(corpus), kill, NameOf, Own);

        Assert.True(story.Loss);
        Assert.Equal(
            new[] { MomentKind.FirstShot, MomentKind.Scram, MomentKind.Point, MomentKind.Neut, MomentKind.CapEmpty, MomentKind.Repair },
            story.Moments.Select(m => m.Kind));
        Assert.Equal("Fake Hostile 1", story.Moments[0].Who);
        Assert.Equal("Fake Hostile 2", story.Moments[1].Who);              // the only Devoter on the killmail
        Assert.Equal(2, story.Moments[2].Times);
        Assert.Equal((800L, 2), (story.Moments[3].Amount, story.Moments[3].Times));
        Assert.Equal(Day + TimeSpan.Parse("13:00:20"), story.Moments[4].At);
        Assert.Equal(("Nestor", 700L), (story.Moments[5].Who, story.Moments[5].Amount));

        Assert.Equal("Fake Hostile 2", story.Tackler);
        Assert.Equal(3, story.Tackles);
        Assert.Equal(800, story.Drained);
        Assert.Equal(700, story.Repaired);
        Assert.Equal(400, story.Returned);
        Assert.Equal(Day + TimeSpan.Parse("13:00:20"), story.CapEmpty);

        var devoter = story.Rows.Single(r => r.Name == "Fake Hostile 2");
        Assert.Null(devoter.ByLogs);                                       // he held and drained, and never shot
        Assert.Equal((3, 2, 800L), (devoter.Tackles, devoter.Points, devoter.Neuted));
        Assert.Equal(5000, story.ByKillmail);                              // and so the killmail's side is the shooter's alone

        Assert.Equal(3, story.TackleSlots.Sum());
        Assert.Equal(800, story.NeutSlots.Sum());
        Assert.Equal(700, story.RepairSlots.Sum());
        Assert.Equal(700, story.RepairBuilt[^1]);
    }

    [Fact]
    public void EwarNamedByShipIsNobodysWhenTwoAttackersFlyIt()
    {
        using var corpus = new Corpus("octo-story-two");
        corpus.WriteGamelog(Day,
            Taken("13:00:00", 1500, Hostile1) + ScramOn("13:00:05", "Devoter") + Taken("13:00:20", 900, Hostile1),
            listener: "Fake Pilot 2", charId: "2");

        var kill = Kill("13:00:25", 90000002, 29986, (91000001, 29990, 2400, true), (91000002, 12017, 0, false), (91000003, 12017, 0, false));
        var story = KillStory.Build(ReadAll(corpus), kill, NameOf, Own);

        Assert.Equal(1, story.Tackles);
        Assert.Equal("Devoter", story.Tackler);                            // said as the log said it
        Assert.All(story.Rows, r => Assert.Equal(0, r.Tackles));
    }

    [Fact]
    public void OnAKillOurScramOnAShipNamedAloneCountsWhenTheVictimIsTheOnlyOneInIt()
    {
        using var corpus = new Corpus("octo-story-ship");
        corpus.WriteGamelog(Day,
            ScramBy("13:00:01", "Loki") + Hit("13:00:02", 900, Hostile1) + Taken("13:00:03", 250, Hostile1) + Hit("13:00:06", 880, Hostile1));

        var story = KillStory.Build(ReadAll(corpus), Kill("13:00:08", 91000001, 29990, (90000001, 29986, 1780, true)), NameOf, Own);

        Assert.False(story.Loss);
        Assert.Equal(1, story.Tackles);
        Assert.Equal(250, story.Returned);                                 // what the victim did to us before he died
        Assert.Contains(story.Moments, m => m.Kind == MomentKind.Scram && m.Who == "Test Pilot");
    }
}
