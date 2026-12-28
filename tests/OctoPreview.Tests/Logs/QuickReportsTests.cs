using System;
using System.IO;
using System.Linq;
using OctoPreview.Logs;
using OctoPreview.Logs.Report;
using Xunit;
using Xunit.Abstractions;

namespace OctoPreview.Tests.Logs;

/// <summary>
/// The quick reports: the questions a fight leaves, answered from the report's
/// lines. The owner asked the first of them by hand - how much did Fake Pilot 24 do
/// from the Cenotaph - and it took a script; now it takes two clicks.
/// </summary>
public sealed class QuickReportsTests
{
    private readonly ITestOutputHelper _out;
    public QuickReportsTests(ITestOutputHelper output) => _out = output;

    private static string Hit(string time, int amount, string target, string weapon) =>
        $"[ 2026.10.06 {time} ] (combat) <color=0xff00ffff><b>{amount}</b> <color=0x77ffffff><font size=10>to</font> <b><color=0xffffffff>{target}</b><font size=10><color=0x77ffffff> - {weapon} - Hits";

    private static string Taken(string time, int amount, string from, string weapon) =>
        $"[ 2026.10.06 {time} ] (combat) <color=0xffcc0000><b>{amount}</b> <color=0x77ffffff><font size=10>from</font> <b><color=0xffffffff>{from}</b><font size=10><color=0x77ffffff> - {weapon} - Hits";

    private static string Repped(string time, int amount, string by) =>
        $"[ 2026.10.06 {time} ] (combat) <color=0xffccff66><b>{amount}</b><color=0x77ffffff><font size=10> remote shield boosted by </font><b><color=0xffffffff><font size=12><color=0xFF70FF40><b>{by}</b></color></font></b><color=0x77ffffff><font size=10> - Pithum B-Type Medium Remote Shield Booster</font>";

    private static LogFolders Corpus(TempFolder dir, params string[] lines)
    {
        var game = Path.Combine(dir.Path, "Gamelogs");
        Directory.CreateDirectory(game);
        Directory.CreateDirectory(Path.Combine(dir.Path, "Chatlogs"));
        File.WriteAllLines(Path.Combine(game, "20261006_162238_90000024.txt"), new[]
        {
            "------------------------------------------------------------",
            "  Gamelog",
            "  Listener: Fake Pilot 24",
            "  Session Started: 2026.10.06 16:22:38",
            "------------------------------------------------------------",
        }.Concat(lines));
        return new LogFolders(dir.Path, game, Path.Combine(dir.Path, "Chatlogs"));
    }

    private static OctoPreview.Logs.Index.LogIndex Index(LogFolders folders) =>
        new ReportBuilder(folders).Build(new ReportRequest(
            new DateTime(2026, 10, 6, 0, 0, 0, DateTimeKind.Utc), new DateTime(2026, 10, 7, 0, 0, 0, DateTimeKind.Utc),
            null, ReportKinds.Combat, false)).Index;

    [Fact]
    public void MyDamageIsSummedByTargetAndWeapon()
    {
        using var dir = new TempFolder("octo-quick");
        var index = Index(Corpus(dir,
            Hit("16:32:51", 131, "fake pilot 34[FAKE1](Legion)", "Medium Breacher Pod Launcher"),
            Hit("16:32:52", 131, "fake pilot 34[FAKE1](Legion)", "Medium Breacher Pod Launcher"),
            Hit("16:32:52", 750, "Fake Pilot 31[FAKE1](Phoenix Navy Issue)", "Medium Breacher Pod Launcher"),
            Taken("16:32:53", 400, "fake pilot 34[FAKE1](Legion)", "Federation Navy Garde")));

        var s = QuickReports.Build(index, QuickReport.DamageOut, "Fake Pilot 24");

        Assert.Equal(1012, s.Total);
        Assert.Equal(881, s.PeakSecond);                       // the second two pods and the big tick landed
        var byTarget = s.Tables.Single(t => t.Rows.Any(r => r[0].StartsWith("Fake Pilot 31")));
        Assert.Equal("Fake Pilot 31 [FAKE1] (Phoenix Navy Issue)", byTarget.Rows[0][0]);    // the biggest first
        Assert.Equal("fake pilot 34 [FAKE1] (Legion)", byTarget.Rows[1][0]);
        Assert.Contains(s.Tables, t => t.Rows.Any(r => r[0] == "Medium Breacher Pod Launcher"));
        Assert.Contains("1", s.ToText());
    }

    [Fact]
    public void DamageOnMeIsSplitCapsuleersAndRatsAndRepairsByWhoGaveThem()
    {
        using var dir = new TempFolder("octo-quick");
        var index = Index(Corpus(dir,
            Taken("16:40:00", 400, "fake pilot 34[FAKE1](Legion)", "Federation Navy Garde"),
            Taken("16:40:01", 100, "Guristas Despoiler", "Guristas Despoiler"),
            Repped("16:40:02", 300, "Loki"),
            Repped("16:40:04", 300, "Loki")));

        var hurt = QuickReports.Build(index, QuickReport.DamageIn, (string?)null);
        Assert.Equal(500, hurt.Total);
        var split = hurt.Tables[0];
        Assert.Equal(new[] { "400", "100" }, split.Rows.Select(r => r[1].Replace(" ", "")));

        var held = QuickReports.Build(index, QuickReport.RepairIn, "Fake Pilot 24");
        Assert.Equal(600, held.Total);
        Assert.Equal("Loki", held.Tables[0].Rows.Single()[0]);
        Assert.Equal("2", held.Tables[0].Rows.Single()[3]);      // two cycles
    }

    /// <summary>
    /// Fake Pilot 17's fight of 01.11: seven thousand taken, nothing fired. The summary
    /// said "total 0 HP" on its card and in its head, as if nothing had happened.
    /// </summary>
    [Fact]
    public void AFightSaysBothWaysOfTheDamageEvenWhenNothingWasFired()
    {
        using var dir = new TempFolder("octo-quick");
        var index = Index(Corpus(dir,
            Taken("16:40:00", 7000, "Fake Pilot 33[F-Z](Nightmare)", "Tachyon Beam Laser II"),
            Taken("16:40:01", 838, "fake pilot 38[F-K-X](Sabre)", "125mm Gatling AutoCannon II")));

        var fight = QuickReports.Build(index, QuickReport.Fight, "Fake Pilot 24");

        Assert.Equal(0, fight.Total);
        Assert.Equal(7838, fight.Taken);
        var digits = new string(QuickReports.Amount(fight).Where(c => char.IsDigit(c) || c is '↑' or '↓').ToArray());
        Assert.Equal("↑0↓7838", digits);
        Assert.Contains("7", QuickReports.Totals(fight));
        Assert.DoesNotContain("/", QuickReports.Totals(fight));      // no rate of an outgoing nobody fired
    }

    [Fact]
    public void TheLastFightEndsWhereTheLinesStopForFiveMinutes()
    {
        var t0 = new DateTime(2026, 10, 6, 16, 0, 0, DateTimeKind.Utc).Ticks;
        long At(int minute, int second = 0) => t0 + TimeSpan.FromMinutes(minute).Ticks + TimeSpan.FromSeconds(second).Ticks;

        var fight = QuickReports.LastFight(new[] { At(0), At(1), At(20), At(22), At(26, 30), At(30) })!.Value;

        Assert.Equal(new DateTime(At(20), DateTimeKind.Utc), fight.From);       // 1 -> 20 is a gap; 20 -> 30 is not
        Assert.Equal(new DateTime(At(30), DateTimeKind.Utc).AddSeconds(1), fight.To);
        Assert.Null(QuickReports.LastFight(Array.Empty<long>()));
    }

    /// <summary>
    /// The owner's own fight, when the run points at the logs: Fake Pilot 24 on the
    /// Cenotaph, 06.10 16:32-16:50, worked out by hand at 426 590.
    /// </summary>
    [Fact]
    public void TheCenotaphEvening()
    {
        var root = Environment.GetEnvironmentVariable("OCTOPREVIEW_REAL_LOGS");
        if (string.IsNullOrEmpty(root)) return;

        var folders = new LogFolders(root, Path.Combine(root, "Gamelogs"), Path.Combine(root, "Chatlogs"));
        var index = Index(folders);
        var fight = QuickReports.LastFight(index, "Fake Pilot 24");
        var s = QuickReports.Build(index, QuickReport.DamageOut, "Fake Pilot 24", fight);
        _out.WriteLine(s.ToText());

        Assert.Equal(426_590, s.Total);
    }
}
