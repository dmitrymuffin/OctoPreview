using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Controls;
using OctoPreview.Config;
using OctoPreview.Controls;
using OctoPreview.Localization;
using OctoPreview.Logs.Index;
using OctoPreview.Logs.Sessions;
using OctoPreview.Tests.Logs;
using Xunit;
using static OctoPreview.Tests.Page;

namespace OctoPreview.Tests.Controls;

/// <summary>
/// The logs section (owner, 08.12): PvE sessions and PvP fights in a list, a
/// head switch between them, the report builder behind the head's main
/// button, and sessions joined and split by hand. Read from a corpus of fake
/// logs; nothing leaves the machine. OCTOPREVIEW_SHOT_LOGS gets pictures.
/// </summary>
public sealed class LogsPanelTests
{
    private static readonly DateTime Day = new(2026, 12, 8, 0, 0, 0, DateTimeKind.Utc);

    private static string At(string time, string channel, string body) => $"[ 2026.12.08 {time} ] ({channel}) {body}\r\n";

    private static string Hit(string time, int amount, string target, string weapon = "Mega Pulse Laser II", string quality = "Hits") =>
        At(time, "combat", $"<color=0xff00ffff><b>{amount}</b> <color=0x77ffffff><font size=10>to</font> <b><color=0xffffffff>{target}</b><font size=10><color=0x77ffffff> - {weapon} - {quality}");

    private static string Taken(string time, int amount, string from, string weapon = "Small Gun") =>
        At(time, "combat", $"<color=0xffcc0000><b>{amount}</b> <color=0x77ffffff><font size=10>from</font> <b><color=0xffffffff>{from}</b><font size=10><color=0x77ffffff> - {weapon} - Hits");

    private static string Mined(string time, int units, string ore) => At(time, "mining", $"You mined {units} units of {ore}");

    private static string Clock(int seconds) => $"{seconds / 3600:00}:{seconds / 60 % 60:00}:{seconds % 60:00}";

    /// <summary>
    /// Test Pilot rats in J160410 from ten, breaks for twenty minutes and rats
    /// again; Fake Pilot 2 mines gas; at one the two of them fight capsuleers.
    /// </summary>
    private static Corpus Logs()
    {
        var corpus = new Corpus("octo-logs-panel");
        var rats = new[] { "Awakened Escort", "Emergent Patroller", "Sleepless Guardian", "Awakened Sentinel" };
        var qualities = new[] { "Hits", "Penetrates", "Smashes", "Glances Off", "Wrecks", "Grazes" };

        var a = new StringBuilder();
        for (var s = 10 * 3600; s < 10 * 3600 + 25 * 60; s += 4)
        {
            if (s % 600 > 420) continue;                                                         // a warp between sites
            a.Append(Hit(Clock(s), 300 + s % 211, rats[s / 97 % rats.Length], quality: qualities[s / 7 % qualities.Length]));
            if (s % 12 == 0) a.Append(Hit(Clock(s), 120 + s % 50, rats[s / 53 % rats.Length], "Hammerhead II"));
            if (s % 16 == 0) a.Append(Taken(Clock(s + 1), 200 + s % 340, rats[s / 61 % rats.Length]));
        }
        for (var s = 11 * 3600; s < 11 * 3600 + 8 * 60; s += 5)                                  // after the break
            a.Append(Hit(Clock(s), 380, "Emergent Patroller"));
        a.Append(Hit("13:00:02", 900, "Fake Hostile 1[BAD](Loki)"));
        a.Append(Taken("13:00:04", 1400, "Fake Hostile 2[BAD](Legion)", "Heavy Pulse Laser II"));
        a.Append(Hit("13:00:06", 880, "Fake Hostile 1[BAD](Loki)"));
        a.Append(Taken("13:00:09", 1200, "Fake Hostile 2[BAD](Legion)", "Heavy Pulse Laser II"));
        corpus.WriteGamelog(Day, a.ToString(), listener: "Test Pilot", charId: "1");

        var b = new StringBuilder();
        for (var s = 10 * 3600 + 300; s < 10 * 3600 + 3600; s += 30)
            b.Append(Mined(Clock(s), 20 + s % 7, s % 90 == 0 ? "Fullerite-C540" : "Fullerite-C320"));
        b.Append(At("10:40:00", "notify", "Your Gas Cloud Harvester II has completed operations. Ship's cargo hold is full."));
        b.Append(Hit("13:00:03", 650, "Fake Hostile 1[BAD](Loki)", "Heavy Assault Missile"));
        b.Append(Hit("13:00:07", 640, "Fake Hostile 3[OTHR](Sabre)", "Heavy Assault Missile"));
        corpus.WriteGamelog(Day, b.ToString(), listener: "Fake Pilot 2", charId: "2");

        corpus.WriteChatlog(Day,
            "﻿[ 2026.12.08 09:58:00 ] EVE System > Channel changed to Local : J160410\r\n" +
            "﻿[ 2026.12.08 12:58:00 ] EVE System > Channel changed to Local : Amamake\r\n");
        return corpus;
    }

    private static LogsPanel Panel(Corpus corpus, ReportSettings settings, LogIndex? read = null)
    {
        var reports = new LogToolPanel(() => read ?? new LogIndex(), settings, () => new[] { "Test Pilot" }, () => { })
        {
            ExportFolders = corpus.Folders,
        };
        var panel = new LogsPanel(corpus.Folders, settings, () => { }, () => new[] { "Test Pilot" }, faces: null, reports)
        {
            Clock = () => Day.AddHours(18),
        };
        panel.ReadNow();
        return panel;
    }

    private static int Rows(LogsPanel panel, string id) =>
        All<Border>(panel).Count(b => System.Windows.Automation.AutomationProperties.GetAutomationId(b) == id);

    /// <summary>Presses the lowest row of a pilot: the list is newest first, so his earliest session.</summary>
    private static void PickEarliest(LogsPanel panel, string pilot)
    {
        var row = All<Border>(panel).Last(b => System.Windows.Automation.AutomationProperties.GetAutomationId(b) == "logs.session"
                                               && System.Windows.Automation.AutomationProperties.GetName(b) == pilot);
        row.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.InputManager.Current.PrimaryMouseDevice, 0, System.Windows.Input.MouseButton.Left)
        {
            RoutedEvent = System.Windows.UIElement.MouseLeftButtonUpEvent,
        });
    }

    [Fact]
    public void Sessions_are_listed_per_pilot_and_the_newest_is_open()
    {
        using var corpus = Logs();
        Sta.Run(() =>
        {
            var panel = Panel(corpus, new ReportSettings());

            // Test Pilot twice (the break), Fake Pilot 2 once.
            Assert.Equal(3, Rows(panel, "logs.session"));
            Assert.Equal("Test Pilot", ById<TextBlock>(panel, "logs.title").Text);
            Assert.True(Has<Border>(panel, "logs.totals"));
            Assert.True(Has<Border>(panel, "logs.chart"));
        });
    }

    [Fact]
    public void The_lists_reach_a_month_back_and_the_foot_takes_them_a_month_further()
    {
        using var corpus = Logs();
        string Old(int daysAgo, string id, string pilot)
        {
            var day = Day.AddDays(-daysAgo);
            var body = new StringBuilder();
            for (var s = 0; s < 120; s += 5) body.Append($"[ {day:yyyy.MM.dd} 10:{s / 60:00}:{s % 60:00} ] (combat) <color=0xff00ffff><b>400</b> <color=0x77ffffff><font size=10>to</font> <b><color=0xffffffff>Emergent Patroller</b><font size=10><color=0x77ffffff> - Small Gun - Hits\r\n");
            return corpus.WriteGamelog(day, body.ToString(), listener: pilot, charId: id);
        }
        Old(20, "7", "Fake Pilot 7");
        Old(45, "8", "Fake Pilot 8");

        Sta.Run(() =>
        {
            var panel = Panel(corpus, new ReportSettings());

            // Twenty days ago is in the list at once; forty-five is not.
            Assert.Contains(L.T("LogsReach", 30), Texts(panel));
            Assert.Contains("Fake Pilot 7", Texts(panel));
            Assert.DoesNotContain("Fake Pilot 8", Texts(panel));
            Assert.Contains(Day.AddDays(-20).ToString("dd.MM"), Texts(panel));

            var earlier = ById<Button>(panel, "logs.earlier");
            Assert.Equal(L.T("LogsEarlier"), earlier.Content);
            Click(earlier);
            Assert.Contains(L.T("LogsReach", 60), Texts(panel));
            Assert.Contains("Fake Pilot 8", Texts(panel));
        });
    }

    [Fact]
    public void Coming_back_to_the_page_finds_what_the_game_wrote_since()
    {
        using var corpus = Logs();
        using var kept = new TempFolder("octo-logs-panel-cache");
        var cache = new OctoPreview.Logs.Report.LogCache(kept.Path, "test");
        Sta.Run(() =>
        {
            var settings = new ReportSettings();
            var reports = new LogToolPanel(() => new LogIndex(), settings, () => new[] { "Test Pilot" }, () => { }) { ExportFolders = corpus.Folders };
            var panel = new LogsPanel(corpus.Folders, settings, () => { }, () => new[] { "Test Pilot" }, faces: null, reports, cache: cache)
            {
                Clock = () => Day.AddHours(18),
            };
            panel.ReadNow();
            Assert.Equal(3, Rows(panel, "logs.session"));
            Assert.Equal(1, cache.Size().Files);

            // Nothing new: the rows on screen are left as they are, not drawn again.
            var row = All<Border>(panel).First(b => System.Windows.Automation.AutomationProperties.GetAutomationId(b) == "logs.session");
            panel.LookAgain();
            Assert.Same(row, All<Border>(panel).First(b => System.Windows.Automation.AutomationProperties.GetAutomationId(b) == "logs.session"));

            // Test Pilot went out again at five: his file grew, and the list has the new session.
            var more = new StringBuilder();
            for (var s = 17 * 3600; s < 17 * 3600 + 300; s += 5) more.Append(Hit(Clock(s), 410, "Sleepless Guardian"));
            Corpus.AppendGame(corpus.GamelogPath(Day, "1"), more.ToString());
            panel.LookAgain();
            Assert.Equal(4, Rows(panel, "logs.session"));
            Assert.Contains("17:00", Texts(panel));
        });
    }

    [Fact]
    public void Pilots_at_work_at_the_same_time_are_also_one_row_with_one_report()
    {
        using var corpus = Logs();
        Sta.Run(() =>
        {
            var panel = Panel(corpus, new ReportSettings());

            // Test Pilot's first session and Fake Pilot 2's mining overlap; his second, after the break, is his alone.
            Assert.Equal(1, Rows(panel, "logs.fleet"));
            ClickRow(panel, L.T("LogsAllPilots"));

            Assert.Equal(L.T("LogsAllPilots"), ById<TextBlock>(panel, "logs.title").Text);
            var texts = Texts(panel);
            Assert.Contains(L.T("LogsPilotsCount", 2), texts);
            Assert.True(Has<Border>(panel, "logs.role.damage"));
            Assert.True(Has<Border>(panel, "logs.role.mining"));
            Assert.Contains(L.T("RoleDamage") + " · 1", texts);
            Assert.Contains(L.T("RoleMining") + " · 1", texts);
            Assert.True(Has<Border>(panel, "logs.targets"));
            Assert.True(Has<Border>(panel, "logs.ores"));
            Assert.False(Has<Button>(panel, "logs.join"));                  // nothing to join: it is made of the sessions as they are

            // The pilots' own sessions are still there, and open as before.
            Assert.Equal(3, Rows(panel, "logs.session"));
            ClickRow(panel, "Fake Pilot 2");
            Assert.Equal("Fake Pilot 2", ById<TextBlock>(panel, "logs.title").Text);
        });
    }

    [Fact]
    public void What_the_pve_brought_stands_above_the_sessions()
    {
        using var corpus = Logs();
        Corpus.AppendGame(corpus.GamelogPath(Day, "1"),
            At("10:20:00", "bounty", "<font size=12><b><color=0xff00aa00>12 500 000 ISK</b><color=0x77ffffff> added to next bounty payout (payment adjusted)") +
            At("11:07:00", "bounty", "<font size=12><b><color=0xff00aa00>7 500 000 ISK</b><color=0x77ffffff> added to next bounty payout"));
        Sta.Run(() =>
        {
            var panel = Panel(corpus, new ReportSettings());

            Assert.Equal(1, Rows(panel, "logs.earnings"));
            Assert.Contains(Texts(panel), t => t.StartsWith(L.T("LogsToday")) && t.Contains(Ui.Short(20_000_000)));   // the number, on the row itself
            Assert.DoesNotContain(Texts(panel), t => t.Contains("Earnings") || t.Contains("Заработок"));             // it is bounty, and is called that

            ClickRow(panel, L.T("EarnTitle"));
            Assert.Equal(L.T("EarnTitle"), ById<TextBlock>(panel, "logs.title").Text);
            var tiles = All<Border>(panel).Select(System.Windows.Automation.AutomationProperties.GetName).ToList();
            Assert.Contains(L.T("LogsStatBounty") + ": " + Ui.Short(20_000_000) + " ISK", tiles);
            Assert.True(tiles.FindIndex(t => t is not null && t.StartsWith(L.T("EarnPveTime") + ": ")) <
                        tiles.FindIndex(t => t is not null && t.StartsWith(L.T("LogsStatBounty") + ": ")));          // the time comes first
            Assert.True(Has<Border>(panel, "logs.earn.time-days"));
            Assert.True(Has<Border>(panel, "logs.earn.time-pilots"));
            Assert.True(Has<Border>(panel, "logs.earn.days"));
            Assert.True(Has<Border>(panel, "logs.earn.pilots"));
            // Both hints are long enough to fold: their first sentence is what stands on the page.
            static string First(string key) => L.T(key)[..(L.T(key).IndexOf(". ", StringComparison.Ordinal) + 1)];
            var hints = All<TextBlock>(panel)
                .Select(t => string.Concat(t.Inlines.Select(i => i is System.Windows.Documents.Run run ? run.Text : "")))
                .ToList();
            Assert.Contains(hints, t => t.StartsWith(First("EarnHintSites")));       // how the time is counted
            Assert.Contains(hints, t => t.StartsWith(First("EarnHintBounty")));      // the bounty may not match the wallet
            Assert.Contains("wallet", First("EarnHintBounty"));

            // Yesterday there was nothing: zeroes, not an error.
            ById<RadioButton>(panel, "logs.earn.yesterday").IsChecked = true;
            Assert.Contains(L.T("LogsStatBounty") + ": 0 ISK", All<Border>(panel).Select(System.Windows.Automation.AutomationProperties.GetName));
            Assert.False(Has<Border>(panel, "logs.earn.pilots"));
        });
    }

    [Fact]
    public void The_more_line_of_a_list_opens_it_and_folds_it_back()
    {
        Sta.Run(() =>
        {
            var rows = Enumerable.Range(1, 9).Select(i => ("Fake Rat " + i, (double)(1000 - i * 100), (1000 - i * 100).ToString())).ToList();
            var bars = (ContentControl)Ui.Bars(rows, Ui.Accent, most: 6, restCaption: "LogsRest");

            Assert.DoesNotContain("Fake Rat 7", Texts(bars));
            var more = ById<Button>(bars, "bars.more");
            Assert.Equal(L.T("LogsRest", 3), System.Windows.Automation.AutomationProperties.GetName(more));

            Click(more);
            Assert.Contains("Fake Rat 7", Texts(bars));
            Assert.Contains("Fake Rat 9", Texts(bars));
            Assert.False(Has<Button>(bars, "bars.more"));

            Click(ById<Button>(bars, "bars.less"));
            Assert.DoesNotContain("Fake Rat 7", Texts(bars));
            Assert.True(Has<Button>(bars, "bars.more"));

            // A list that fits has neither press.
            var few = (ContentControl)Ui.Bars(rows.Take(6), Ui.Accent, most: 6, restCaption: "LogsRest");
            Assert.False(Has<Button>(few, "bars.more"));
        });
    }

    [Fact]
    public void The_head_switch_shows_the_fights_and_the_reports()
    {
        using var corpus = Logs();
        Sta.Run(() =>
        {
            var panel = Panel(corpus, new ReportSettings());

            ById<RadioButton>(panel.HeaderAction, "logs.pvp").IsChecked = true;
            Assert.Equal(1, Rows(panel, "logs.fight"));
            Assert.True(Has<Border>(panel, "logs.enemies"));
            Assert.Contains("Amamake", ById<TextBlock>(panel, "logs.title").Text);

            Click(ById<Button>(panel.HeaderAction, "logs.reports"));
            Assert.True(Shown(panel.Reports));
            Assert.True(Shown(panel.Reports.HeaderAction));

            // Pressed again, it is the way back.
            Click(ById<Button>(panel.HeaderAction, "logs.reports"));
            Assert.False(Shown(panel.Reports));
            Assert.Equal(true, ById<RadioButton>(panel.HeaderAction, "logs.pvp").IsChecked);
        });
    }

    [Fact]
    public void A_session_joined_with_the_next_stays_one_and_splits_again()
    {
        using var corpus = Logs();
        Sta.Run(() =>
        {
            var settings = new ReportSettings();
            var panel = Panel(corpus, settings);

            // The earlier of Test Pilot's two sessions: the one with a next.
            PickEarliest(panel, "Test Pilot");

            Click(ById<Button>(panel, "logs.join"));
            Assert.Single(settings.Joins);
            Assert.Equal(Session.PveScope("Test Pilot"), settings.Joins[0].Scope);
            Assert.Equal(2, Rows(panel, "logs.session"));
            Assert.Contains(L.T("LogsJoinedPill", 2), Texts(panel));

            Click(ById<Button>(panel, "logs.split"));
            Assert.Empty(settings.Joins);
            Assert.Equal(3, Rows(panel, "logs.session"));
        });
    }

    [Fact]
    public void A_fight_names_the_capsuleers_once_each_with_both_ways_of_damage()
    {
        using var corpus = Logs();
        var index = new OctoPreview.Logs.Report.ReportBuilder(corpus.Folders).Build(
            new OctoPreview.Logs.Report.ReportRequest(Day, Day.AddDays(1), null, OctoPreview.Logs.Report.ReportKinds.All, false) { Places = true }).Index;
        var fight = Assert.Single(SessionFinder.Pvp(index, Array.Empty<LogJoin>()));
        var report = SessionReport.Build(index, fight.From, fight.To, null, SessionFocus.Pvp);

        var enemies = LogsPanel.Enemies(report);

        Assert.Equal(new[] { "Fake Hostile 1", "Fake Hostile 2", "Fake Hostile 3" }, enemies.Select(e => e.Who.Name).OrderBy(n => n));
        var one = enemies.Single(e => e.Who.Name == "Fake Hostile 1");
        Assert.Equal((900 + 880 + 650, 0L, "Loki"), (one.ToThem, one.FromThem, one.Who.Ship));
        Assert.Equal(2600, enemies.Single(e => e.Who.Name == "Fake Hostile 2").FromThem);

        var text = LogsPanel.AsText(fight, report, fight: true);
        Assert.Contains("Amamake", text);
        Assert.Contains("Fake Pilot 2", text);
    }

    /// <summary>Lets the work queued on this thread and the searches on others finish.</summary>
    private static void Pump()
    {
        for (var i = 0; i < 20; i++)
        {
            System.Threading.Thread.Sleep(40);
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }
    }

    [Fact]
    public void Pictures()
    {
        var folder = PictureWanted("OCTOPREVIEW_SHOT_LOGS");
        if (folder is null) return;
        Directory.CreateDirectory(folder);

        using var corpus = Logs();
        Sta.Run(() =>
        {
            var language = L.Current;
            L.Current = Language.Russian;
            try
            {
                Corpus.AppendGame(corpus.GamelogPath(Day, "1"),
                    At("10:20:00", "bounty", "<font size=12><b><color=0xff00aa00>12 500 000 ISK</b><color=0x77ffffff> added to next bounty payout (payment adjusted)") +
                    At("11:07:00", "bounty", "<font size=12><b><color=0xff00aa00>7 500 000 ISK</b><color=0x77ffffff> added to next bounty payout"));
                var panel = Panel(corpus, new ReportSettings());
                foreach (var width in new[] { 1320, 900 })
                {
                    Picture(panel, Path.Combine(folder, $"logs-pve-{width}.png"), width, 1500);
                }
                PickEarliest(panel, "Test Pilot");
                Picture(panel, Path.Combine(folder, "logs-pve-earlier.png"), 1320, 1500);
                ClickRow(panel, "Fake Pilot 2");
                Picture(panel, Path.Combine(folder, "logs-mining.png"), 1320, 1000);

                ClickRow(panel, L.T("LogsAllPilots"));
                Picture(panel, Path.Combine(folder, "logs-together.png"), 1320, 1500);
                Picture(panel, Path.Combine(folder, "logs-together-700.png"), 700, 1700);
                ClickRow(panel, L.T("EarnTitle"));
                Picture(panel, Path.Combine(folder, "logs-earnings.png"), 1320, 900);
                Picture(panel, Path.Combine(folder, "logs-earnings-700.png"), 700, 900);

                ById<RadioButton>(panel.HeaderAction, "logs.pvp").IsChecked = true;
                Picture(panel, Path.Combine(folder, "logs-pvp.png"), 1320, 1100);

                Picture((System.Windows.FrameworkElement)panel.HeaderAction, Path.Combine(folder, "logs-head.png"), 420, 50);
                Click(ById<Button>(panel.HeaderAction, "logs.reports"));
                Picture((System.Windows.FrameworkElement)panel.HeaderAction, Path.Combine(folder, "logs-head-reports.png"), 520, 50);

                // The report builder, with the day read into it.
                var index = new OctoPreview.Logs.Report.ReportBuilder(corpus.Folders).Build(new OctoPreview.Logs.Report.ReportRequest(Day, Day.AddDays(1), null, OctoPreview.Logs.Report.ReportKinds.All, IncludeChat: false)).Index;
                var builder = Panel(corpus, new ReportSettings { Period = OctoPreview.Logs.Report.ReportPeriod.Today }, index);
                Click(ById<Button>(builder.HeaderAction, "logs.reports"));
                builder.Reports.BuildRequested += _ => builder.Reports.IndexChanged();
                builder.Reports.IndexChanged();
                Pump();
                Picture(builder, Path.Combine(folder, "reports-empty.png"), 1320, 1000);
                Click(ById<Button>(builder.Reports, "quick.DamageOut"));
                Pump();
                foreach (var width in new[] { 1320, 900, 700 })
                    Picture(builder, Path.Combine(folder, $"reports-{width}.png"), width, 1000);
                ById<RadioButton>(builder.Reports, "period.Custom").IsChecked = true;
                Picture(builder, Path.Combine(folder, "reports-dates.png"), 1320, 1000);
                ById<RadioButton>(builder.Reports, "period.Today").IsChecked = true;
                ById<RadioButton>(builder.Reports, "report.lines").IsChecked = true;
                builder.Reports.IndexChanged();
                Pump();
                Picture(builder, Path.Combine(folder, "reports-lines.png"), 1320, 1000);

            }
            finally { L.Current = language; }
        });
    }
}
