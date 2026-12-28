using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Controls;
using OctoPreview.Config;
using OctoPreview.Controls;
using OctoPreview.Killmails;
using OctoPreview.Localization;
using OctoPreview.Logs.Index;
using OctoPreview.Tests.Killmails;
using OctoPreview.Tests.Logs;
using Xunit;
using static OctoPreview.Tests.Page;

namespace OctoPreview.Tests.Controls;

/// <summary>
/// The wall of kills in the logs section (owner, 28.12): off until the player
/// turns it on, asked on a press, a kill opening into its page with the logs
/// beside the killmail, and a fight listing the kills inside it. zKillboard
/// and CCP are answered by the test; nothing leaves the machine.
/// OCTOPREVIEW_SHOT_WALL gets pictures.
/// </summary>
public sealed class LogsPanelWallTests
{
    private static readonly DateTime Day = new(2026, 12, 8, 0, 0, 0, DateTimeKind.Utc);

    private static string At(string time, string body) => $"[ 2026.12.08 {time} ] (combat) {body}\r\n";

    private static string Hit(string time, int amount, string target, string weapon = "Mega Pulse Laser II") =>
        At(time, $"<color=0xff00ffff><b>{amount}</b> <color=0x77ffffff><font size=10>to</font> <b><color=0xffffffff>{target}</b><font size=10><color=0x77ffffff> - {weapon} - Hits");

    private static string Taken(string time, int amount, string from, string weapon = "Heavy Pulse Laser II") =>
        At(time, $"<color=0xffcc0000><b>{amount}</b> <color=0x77ffffff><font size=10>from</font> <b><color=0xffffffff>{from}</b><font size=10><color=0x77ffffff> - {weapon} - Hits");

    private static string ScramOn(string time, string from) =>
        At(time, "<color=0xffffffff><b>Warp scramble attempt</b> <color=0x77ffffff><font size=10>from</font> " +
                 $"<color=0xffffffff><b>{from}</b> <color=0x77ffffff><font size=10>to</font> <color=0xffffffff><b>you!</b>");

    private static string NeutOn(string time, int gj, string from) =>
        At(time, $"<color=0xffe57f7f><b>{gj} GJ</b><color=0x77ffffff><font size=10> energy neutralized </font><b><color=0xffffffff><font size=12><color=0xFFFFFFFF><b>{from}</b></color></font> </b><color=0x77ffffff><font size=10> - Heavy Energy Neutralizer II</font>");

    private static string Repair(string time, int amount, string way, string who) =>
        At(time, $"<color=0xffccff66><b>{amount}</b><color=0x77ffffff><font size=10> remote armor repaired {way} </font><b><color=0xffffffff><font size=12><color=0xFFFFFFFF><b>{who}</b></color></font> </b><color=0x77ffffff><font size=10> - Large Remote Armor Repairer II</font>");

    private static string Clock(int seconds) => $"{seconds / 3600:00}:{seconds / 60 % 60:00}:{seconds % 60:00}";

    /// <summary>
    /// At one, Test Pilot and Fake Pilot 2 kill Fake Hostile 1's Loki in
    /// Amamake; Fake Hostile 2 kills Fake Pilot 2 a minute and a half later.
    /// </summary>
    private static Corpus Logs()
    {
        var corpus = new Corpus("octo-logs-wall");
        var a = new StringBuilder();
        var b = new StringBuilder();
        for (var s = 13 * 3600; s < 13 * 3600 + 60; s += 3)
        {
            a.Append(Hit(Clock(s), 800 + s % 90, "Fake Hostile 1[BAD](Loki)"));
            b.Append(Hit(Clock(s + 1), 500 + s % 70, "Fake Hostile 1[BAD](Loki)", "Heavy Assault Missile"));
        }
        for (var s = 13 * 3600 + 20; s < 13 * 3600 + 150; s += 4)
            b.Append(Taken(Clock(s), 900 + s % 200, "Fake Hostile 2[BAD](Legion)"));
        a.Append(Hit("13:01:30", 700, "Fake Hostile 2[BAD](Legion)"));

        // The overview names who shoots in full and everybody else by the ship alone:
        // the Legion holds and drains Fake Pilot 2, and Test Pilot repairs him.
        for (var s = 13 * 3600 + 30; s < 13 * 3600 + 150; s += 10) b.Append(ScramOn(Clock(s), "Legion"));
        for (var s = 13 * 3600 + 44; s < 13 * 3600 + 100; s += 12) b.Append(NeutOn(Clock(s), 280, "Legion"));
        b.Append("[ 2026.12.08 13:01:45 ] (notify) Heavy Assault Missile Launcher II requires 12,0 units of charge. The capacitor has only 0,0 units.\r\n");
        for (var s = 13 * 3600 + 60; s < 13 * 3600 + 120; s += 6)
        {
            b.Append(Repair(Clock(s), 420, "by", "Test Pilot[FLT](Legion)"));
            a.Append(Repair(Clock(s), 420, "to", "Fake Pilot 2[FLT](Legion)"));
        }
        corpus.WriteGamelog(Day, a.ToString(), listener: "Test Pilot", charId: "1");
        corpus.WriteGamelog(Day, b.ToString(), listener: "Fake Pilot 2", charId: "2");
        corpus.WriteChatlog(Day, "﻿[ 2026.12.08 12:58:00 ] EVE System > Channel changed to Local : Amamake\r\n");
        return corpus;
    }

    private sealed class Bench : IDisposable
    {
        private readonly TempFolder _folder = new("octo-wall");
        public FakeWeb Web { get; } = new();
        public bool Allowed { get; set; }
        public KillFeed Feed { get; }
        public List<string> Opened { get; } = new();

        public Bench()
        {
            var http = new HttpClient(Web);
            Feed = new KillFeed(new KillStore(_folder.File("killmails.json")), () => Allowed,
                _ => new Dictionary<long, string> { [90000001] = "Test Pilot", [90000002] = "Fake Pilot 2" },
                new ZkillClient(http, (_, _) => Task.CompletedTask), http, () => Day.AddHours(18));

            var kill = FakeWeb.Kill(124000001, Day.AddHours(13).AddSeconds(61), 91000001, 29990, value: 1.42e9, system: 30002537,
                attackers: new[] { (90000001L, 29986L, 16800L, true), (90000002L, 29986L, 10600L, false), (92000007L, 29986L, 2100L, false) });
            var loss = FakeWeb.Kill(124000002, Day.AddHours(13).AddSeconds(152), 90000002, 29986, value: 0.61e9, system: 30002537,
                attackers: new[] { (91000002L, 29986L, 33000L, true) });
            Web.Answer = request => request.RequestUri!.Host == "esi.evetech.net"
                ? (HttpStatusCode.OK, FakeWeb.Names("91000001:character:Fake Hostile 1", "91000002:character:Fake Hostile 2", "92000007:character:Fake Stranger 7",
                                                    "29990:inventory_type:Loki", "29986:inventory_type:Legion", "30002537:solar_system:Amamake",
                                                    "98000001:corporation:Fake Hostile Corp", "98000002:corporation:Fake Fleet Corp"))
                : request.RequestUri.AbsolutePath.Contains("/90000001/")
                    ? (HttpStatusCode.OK, FakeWeb.List(kill))
                    : (HttpStatusCode.OK, FakeWeb.List(loss, kill));
        }

        public LogsPanel Panel(Corpus corpus)
        {
            var settings = new ReportSettings();
            var reports = new LogToolPanel(() => new LogIndex(), settings, () => new[] { "Test Pilot" }, () => { }) { ExportFolders = corpus.Folders };
            var panel = new LogsPanel(corpus.Folders, settings, () => { }, () => new[] { "Test Pilot" }, faces: null, reports,
                                      Feed, on => Allowed = on)
            {
                Clock = () => Day.AddHours(18),
                OpenPage = Opened.Add,
            };
            panel.ReadNow();
            ById<RadioButton>(panel.HeaderAction, "logs.pvp").IsChecked = true;
            return panel;
        }

        public void Dispose() => _folder.Dispose();
    }

    private static int Rows(LogsPanel panel, string id) => All<Border>(panel).Count(b => AutomationProperties.GetAutomationId(b) == id);

    private static string Title(LogsPanel panel) => ById<TextBlock>(panel, "logs.title").Text;

    private static void OpenWall(LogsPanel panel) => ClickRow(panel, L.T("KillWall"));

    [Fact]
    public void Without_a_feed_the_page_has_no_wall()
    {
        using var corpus = Logs();
        Sta.Run(() =>
        {
            var settings = new ReportSettings();
            var reports = new LogToolPanel(() => new LogIndex(), settings, () => new[] { "Test Pilot" }, () => { }) { ExportFolders = corpus.Folders };
            var panel = new LogsPanel(corpus.Folders, settings, () => { }, () => new[] { "Test Pilot" }, faces: null, reports) { Clock = () => Day.AddHours(18) };
            panel.ReadNow();
            ById<RadioButton>(panel.HeaderAction, "logs.pvp").IsChecked = true;

            Assert.Equal(0, Rows(panel, "logs.wall"));
            Assert.Equal(1, Rows(panel, "logs.fight"));
            Assert.False(Has<Border>(panel, "logs.fight.kills"));
        });
    }

    [Fact]
    public void Switched_off_the_wall_says_what_it_would_send_and_asks_nothing()
    {
        using var corpus = Logs();
        using var bench = new Bench();
        Sta.Run(() =>
        {
            var panel = bench.Panel(corpus);

            // The fight is still what opens first: the wall is a row above it.
            Assert.Equal(1, Rows(panel, "logs.wall"));
            Assert.Equal("Amamake", Title(panel));
            Assert.Contains(L.T("KillWallOff"), Texts(panel));

            OpenWall(panel);

            Assert.Equal(L.T("KillWall"), Title(panel));
            Assert.True(Has<Border>(panel, "logs.kills.off"));
            Assert.False(Has<Button>(panel, "logs.kills.refresh"));       // nothing to press that would ask
            Assert.False(Has<Border>(panel, "logs.wall.block"));
            Assert.Empty(bench.Web.Asked);
        });
    }

    [Fact]
    public void Turned_on_from_the_wall_it_asks_and_lists_the_kill_and_the_loss()
    {
        using var corpus = Logs();
        using var bench = new Bench();
        Sta.Run(() =>
        {
            var panel = bench.Panel(corpus);
            OpenWall(panel);

            Click(ById<Button>(panel, "logs.kills.allow"));

            Assert.True(bench.Allowed);
            Assert.Equal(2, bench.Web.Asked.Count(a => a.Contains("zkillboard.com")));
            Assert.Equal(1, bench.Web.Asked.Count(a => a.Contains("esi.evetech.net")));
            Assert.False(Has<Border>(panel, "logs.kills.off"));
            Assert.Equal(2, Rows(panel, "logs.kill"));
            Assert.True(Has<Button>(panel, "logs.kills.refresh"));

            var texts = Texts(panel);
            Assert.Contains(L.T("KillWallSub", 1, 1), texts);             // the row in the list
            Assert.Contains(L.T("KillWallKilled", 1, Ui.Short(1.42e9)), texts);
            Assert.Contains(L.T("KillWallLost", 1, Ui.Short(0.61e9)), texts);
            Assert.Contains("Fake Hostile 1", texts);
            Assert.Contains(L.T("KillOurs", 2), texts);
            Assert.Contains(L.T("KillLoss"), texts);
            Assert.Contains(L.T("KillsDone", "18:00", 2), texts);
            Assert.Contains(texts, t => t.Contains("Loki") && t.Contains("Fake Hostile Corp") && t.Contains("Amamake") && t.Contains("13:01"));
        });
    }

    [Fact]
    public void The_filters_narrow_the_wall()
    {
        using var corpus = Logs();
        using var bench = new Bench { Allowed = true };
        Sta.Run(() =>
        {
            var panel = bench.Panel(corpus);
            OpenWall(panel);
            Click(ById<Button>(panel, "logs.kills.refresh"));
            Assert.Equal(2, Rows(panel, "logs.kill"));

            ById<RadioButton>(panel, "logs.wall.losses").IsChecked = true;
            Assert.Equal(1, Rows(panel, "logs.kill"));
            Assert.Contains("Fake Pilot 2", Texts(panel));

            ById<RadioButton>(panel, "logs.wall.kills").IsChecked = true;
            Assert.Equal(1, Rows(panel, "logs.kill"));
            Assert.Contains(L.T("KillWallLost", 1, Ui.Short(0.61e9)), Texts(panel));      // the totals stay the period's
        });
    }

    [Fact]
    public void A_kill_opens_into_its_page_with_the_logs_beside_the_killmail()
    {
        using var corpus = Logs();
        using var bench = new Bench { Allowed = true };
        Sta.Run(() =>
        {
            var panel = bench.Panel(corpus);
            OpenWall(panel);
            Click(ById<Button>(panel, "logs.kills.refresh"));

            ClickRow(panel, "Fake Hostile 1");

            Assert.Equal("Fake Hostile 1 · Loki", Title(panel));
            Assert.True(Has<Border>(panel, "logs.kill.story"));
            Assert.True(Has<Border>(panel, "logs.kill.chart"));
            Assert.True(Has<Border>(panel, "logs.kill.attackers"));
            var texts = Texts(panel);
            Assert.Contains(All<Border>(panel), b => AutomationProperties.GetName(b) == L.T("KillFirstShot") + ": 13:00:00");   // from the logs
            Assert.Contains(L.T("KillLogsOf", 2, 2), texts);
            Assert.Contains(texts, t => t.StartsWith("Legion") && t.EndsWith(L.T("KillFinal")));        // under Test Pilot's name
            Assert.Contains("Fake Stranger 7", texts);                     // on the killmail, with no log here
            Assert.Contains(Ui.Whole(16800), texts);                       // by the killmail
            Assert.Contains(Ui.Whole(Enumerable.Range(0, 20).Sum(i => 800 + (13 * 3600 + i * 3) % 90)), texts);   // by the logs

            Click(ById<Button>(panel, "logs.kill.open"));
            Assert.Equal(new[] { "https://zkillboard.com/kill/124000001/" }, bench.Opened);

            Click(ById<Button>(panel, "logs.kill.back"));
            Assert.Equal(L.T("KillWall"), Title(panel));
            Assert.Equal(2, Rows(panel, "logs.kill"));
        });
    }

    [Fact]
    public void A_loss_is_told_from_the_victims_own_log()
    {
        using var corpus = Logs();
        using var bench = new Bench { Allowed = true };
        Sta.Run(() =>
        {
            var panel = bench.Panel(corpus);
            OpenWall(panel);
            Click(ById<Button>(panel, "logs.kills.refresh"));

            ClickRow(panel, "Fake Pilot 2");

            Assert.Equal("Fake Pilot 2 · Legion", Title(panel));
            var texts = Texts(panel);
            Assert.Contains(L.T("KillDpsIn"), texts);
            Assert.Contains(L.T("KillBuiltLoss"), texts);
            Assert.Contains("Fake Hostile 2", texts);
        });
    }

    [Fact]
    public void A_loss_page_tells_how_it_went_moment_by_moment()
    {
        using var corpus = Logs();
        using var bench = new Bench { Allowed = true };
        Sta.Run(() =>
        {
            var panel = bench.Panel(corpus);
            OpenWall(panel);
            Click(ById<Button>(panel, "logs.kills.refresh"));
            ClickRow(panel, "Fake Pilot 2");

            Assert.True(Has<Border>(panel, "logs.kill.moments"));
            var texts = Texts(panel);
            Assert.Contains(L.T("KillScram"), texts);                      // the Legion, named by the ship alone in the log...
            Assert.Contains(L.T("KillNeut"), texts);
            Assert.Contains(L.T("KillCapEmpty"), texts);
            Assert.Contains(L.T("KillRepairs"), texts);
            Assert.Contains(Ui.Whole(5 * 280) + " " + L.T("AlertGj"), texts);
            Assert.Contains(texts, t => t.Contains(L.T("KillScram")) && t.Contains(L.T("KillNeut")) && t.StartsWith("Legion"));   // ...is Fake Hostile 2's line under his name

            // Under the chart: when he was held, drained and repaired.
            var lanes = Assert.Single(All<ReportLanes>(panel));
            Assert.Equal(new[] { L.T("LogsStatTackled"), L.T("LogsStatNeuted"), L.T("LogsStatRepIn") }, lanes.Shown.Select(l => l.Caption));
        });
    }

    [Fact]
    public void A_fight_shows_incoming_repairs_the_ewar_and_the_pilots_by_role()
    {
        using var corpus = Logs();
        using var bench = new Bench { Allowed = true };
        Sta.Run(() =>
        {
            var panel = bench.Panel(corpus);
            ClickRow(panel, "Amamake");

            var tiles = All<Border>(panel).Select(AutomationProperties.GetName).ToList();
            Assert.Contains(L.T("LogsStatRepIn") + ": " + Ui.Short(10 * 420), tiles);
            Assert.Contains(L.T("LogsStatTackled") + ": 12", tiles);        // "from Legion", and a capsuleer was seen in one
            Assert.Contains(tiles, t => t.StartsWith(L.T("LogsStatNeuted") + ": "));

            Assert.True(Has<Border>(panel, "logs.role.damage"));
            Assert.False(Has<Border>(panel, "logs.pilots"));                // the one table gave way to the roles
            var lanes = Assert.Single(All<ReportLanes>(panel));
            Assert.Contains(L.T("LogsStatTackled"), lanes.Shown.Select(l => l.Caption));
        });
    }

    [Fact]
    public void A_fight_lists_the_kills_inside_it_and_goes_back_to_itself()
    {
        using var corpus = Logs();
        using var bench = new Bench { Allowed = true };
        Sta.Run(() =>
        {
            var panel = bench.Panel(corpus);
            OpenWall(panel);
            Click(ById<Button>(panel, "logs.kills.refresh"));

            ClickRow(panel, "Amamake");                                   // the fight

            Assert.Equal("Amamake", Title(panel));
            var block = ById<Border>(panel, "logs.fight.kills");
            Assert.Equal(2, All<Border>(block).Count(b => AutomationProperties.GetAutomationId(b) == "logs.kill"));
            Assert.Contains(L.T("KillKill"), Texts(panel));                // the chart's key for the marks

            ClickRow(block, "Fake Hostile 1");
            Assert.Equal("Fake Hostile 1 · Loki", Title(panel));

            Click(ById<Button>(panel, "logs.kill.back"));
            Assert.Equal("Amamake", Title(panel));
            Assert.True(Has<Border>(panel, "logs.fight.kills"));
        });
    }

    [Fact]
    public void A_refusal_is_said_on_the_wall_with_its_code_and_what_was_kept_stays()
    {
        using var corpus = Logs();
        using var bench = new Bench { Allowed = true };
        Sta.Run(() =>
        {
            var panel = bench.Panel(corpus);
            OpenWall(panel);
            Click(ById<Button>(panel, "logs.kills.refresh"));

            bench.Web.Answer = _ => ((HttpStatusCode)429, "");
            // The answers kept say nothing of how long they last, so both pilots are asked again.
            Click(ById<Button>(panel, "logs.kills.refresh"));

            Assert.Contains(L.T("KillsFailed") + " " + L.T("ProblemCode", "KIL-02"), Texts(panel));
            Assert.Equal(2, Rows(panel, "logs.kill"));
        });
    }

    [Fact]
    public void With_the_live_stream_kills_come_to_the_wall_without_a_press()
    {
        using var corpus = Logs();
        using var bench = new Bench { Allowed = true };
        Sta.Run(() =>
        {
            // zKillboard's stream beside its by-pilot answers: file 500 is a stranger's, 501 is ours.
            var files = new Dictionary<long, string>
            {
                [500] = KillStreamTests.File(500, 7001, Day.AddHours(18), victim: 93000001, attackers: 93000002),
            };
            var byPilot = bench.Web.Answer;
            bench.Web.Answer = request =>
            {
                var uri = request.RequestUri!;
                if (!uri.Host.StartsWith("r2z2")) return byPilot(request);
                if (uri.AbsolutePath.EndsWith("/sequence.json")) return (HttpStatusCode.OK, "{\"sequence\":500}");
                return files.TryGetValue(long.Parse(Path.GetFileNameWithoutExtension(uri.AbsolutePath)), out var file)
                    ? (HttpStatusCode.OK, file) : (HttpStatusCode.NotFound, "");
            };
            var playing = false;
            var stream = new KillStream(bench.Feed, () => playing, ids: null, new HttpClient(bench.Web), (_, _) => Task.CompletedTask, () => Day.AddHours(18));
            void Step()
            {
                Task.Run(() => stream.Once()).GetAwaiter().GetResult();
                System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            }

            var panel = bench.Panel(corpus);
            OpenWall(panel);
            Assert.Equal(0, Rows(panel, "logs.kill"));

            // Nobody in the game: it waits, and says so.
            Step();
            Assert.Empty(bench.Web.Asked);
            Assert.Equal(L.T("KillsLiveWaiting"), ById<TextBlock>(panel, "logs.kills.live").Text);

            // A client starts: the gap comes by pilot, then the stream is read - not one press.
            playing = true;
            Step();
            Assert.Equal(2, Rows(panel, "logs.kill"));
            Assert.Equal(L.T("KillsLive"), ById<TextBlock>(panel, "logs.kills.live").Text);

            files[501] = KillStreamTests.File(501, 7002, Day.AddHours(18), victim: 91000002, value: 3.3e9, attackers: 90000001);
            Step();
            Assert.Equal(3, Rows(panel, "logs.kill"));
            Assert.Contains(L.T("KillWallKilled", 2, Ui.Short(1.42e9 + 3.3e9)), Texts(panel));

            // A stream that is blocked says so on the wall, with its code.
            bench.Web.Answer = _ => ((HttpStatusCode)429, "");
            Step();
            Assert.Equal(L.T("KillsLiveTrouble") + " " + L.T("ProblemCode", "KIL-08"), ById<TextBlock>(panel, "logs.kills.live").Text);
            Assert.Equal(3, Rows(panel, "logs.kill"));
        });
    }

    [Fact]
    public void Pictures()
    {
        var folder = PictureWanted("OCTOPREVIEW_SHOT_WALL");
        if (folder is null) return;
        Directory.CreateDirectory(folder);

        using var corpus = Logs();
        using var bench = new Bench();
        Sta.Run(() =>
        {
            var language = L.Current;
            L.Current = Language.Russian;
            try
            {
                var panel = bench.Panel(corpus);
                OpenWall(panel);
                Picture(panel, Path.Combine(folder, "wall-off.png"), 1320, 760);
                Click(ById<Button>(panel, "logs.kills.allow"));
                Picture(panel, Path.Combine(folder, "wall.png"), 1320, 760);
                Picture(panel, Path.Combine(folder, "wall-700.png"), 700, 760);
                ClickRow(panel, "Fake Hostile 1");
                Picture(panel, Path.Combine(folder, "kill.png"), 1320, 1000);
                Picture(panel, Path.Combine(folder, "kill-700.png"), 700, 1100);
                Click(ById<Button>(panel, "logs.kill.back"));
                ClickRow(panel, "Fake Pilot 2");
                Picture(panel, Path.Combine(folder, "loss.png"), 1320, 1500);
                Picture(panel, Path.Combine(folder, "loss-700.png"), 700, 1700);
                Click(ById<Button>(panel, "logs.kill.back"));
                ClickRow(panel, "Amamake");
                Picture(panel, Path.Combine(folder, "fight.png"), 1320, 1700);
                Picture(panel, Path.Combine(folder, "fight-700.png"), 700, 1900);
            }
            finally { L.Current = language; }
        });
    }
}
