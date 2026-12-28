using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OctoPreview.Logs.Index;
using OctoPreview.Logs.Report;
using Xunit;

namespace OctoPreview.Tests.Logs;

/// <summary>
/// A report reads once, for one request, and keeps only what was asked for.
///
/// The index this replaced lived for the life of the process and grew in
/// place; on a tester's two and a half years of logs that was 840 MB resident
/// and 1.7 GB at the seam of a rebuild, for a tab nobody had opened. Every
/// promise the report makes instead has a test here: files outside the period
/// are not opened, a pilot not asked for is not read past their header, a kind
/// not asked for is not kept, a line half-written is not a line, the cap stops
/// the reader and says so, and a cancel returns what was read so far.
/// </summary>
public sealed class ReportBuilderTests
{
    private static DateTime Today => DateTime.UtcNow.Date;

    private static ReportRequest Everything(DateTime from, DateTime to, bool chat = true) =>
        new(from, to, null, ReportKinds.All, chat);

    private static int Find(LogIndex index, string fragment) =>
        Enumerable.Range(0, index.Count).FirstOrDefault(i => index.TextOf(i).Contains(fragment), -1);

    /// <summary>
    /// A year in miniature: today, five days ago, forty days ago, two hundred
    /// days ago - one file inside each of the periods on offer.
    /// </summary>
    private static Corpus Spread()
    {
        var corpus = new Corpus("octo-report");

        corpus.WriteGamelogLines(Today, 3);                        // every period
        corpus.WriteGamelogLines(Today.AddDays(-5), 2, "124");     // a week and wider
        corpus.WriteGamelogLines(Today.AddDays(-40), 4, "125");    // a quarter, not a month
        corpus.WriteGamelogLines(Today.AddDays(-200), 5, "126");   // only a custom period reaches it

        corpus.WriteChatlogLines(Today, 2);                        // banner + 2
        corpus.WriteChatlogLines(Today.AddDays(-40), 1);           // banner + 1

        return corpus;
    }

    [Fact]
    public void OnlyFilesNamedForThePeriodAreOpened()
    {
        using var corpus = Spread();
        var builder = new ReportBuilder(corpus.Folders);

        var (from, to) = ReportPeriod.Week.Range(DateTime.UtcNow)!.Value;
        var week = builder.Build(Everything(from, to));

        Assert.Equal(8, week.Count);                   // 5 gamelog lines + 3 chat
        Assert.Equal(3, week.FilesRead);               // the two gamelogs and one chatlog in range

        var (qFrom, qTo) = ReportPeriod.Quarter.Range(DateTime.UtcNow)!.Value;
        var quarter = builder.Build(Everything(qFrom, qTo));
        Assert.Equal(14, quarter.Count);
        Assert.Equal(5, quarter.FilesRead);

        var all = builder.Build(Everything(DateTime.MinValue, DateTime.MaxValue));
        Assert.Equal(19, all.Count);
        Assert.Equal(6, all.FilesRead);
    }

    [Fact]
    public void TheDayBeforeThePeriodIsOpenedBecauseAFileSpansMidnight()
    {
        using var corpus = new Corpus("octo-report");

        // A session that started at 23:59 yesterday and ran into today: the
        // file is named for yesterday, half its lines belong to today.
        var yesterday = Today.AddDays(-1);
        corpus.WriteGamelog(yesterday,
            $"[ {yesterday:yyyy.MM.dd} 23:59:58 ] (notify) Following Fleet Boss in warp\r\n" +
            $"[ {Today:yyyy.MM.dd} 00:00:02 ] (notify) Following Fleet Boss in warp\r\n");

        var (from, to) = ReportPeriod.Today.Range(DateTime.UtcNow)!.Value;
        var report = new ReportBuilder(corpus.Folders).Build(Everything(from, to));

        Assert.Equal(1, report.FilesRead);
        Assert.Equal(1, report.Count);
        Assert.Equal(Today.AddSeconds(2), report.Index.First);
    }

    [Fact]
    public void APilotNotAskedForIsNotReadPastTheirHeader()
    {
        using var corpus = new Corpus("octo-report");
        corpus.WriteGamelogLines(Today, 3, "123");
        corpus.WriteGamelog(Today, $"[ {Today:yyyy.MM.dd} 10:00:00 ] (notify) Following Fleet Boss in warp\r\n",
            listener: "Other Pilot", charId: "999");

        var request = new ReportRequest(Today, Today.AddDays(1),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Test Pilot" }, ReportKinds.All, false);

        var report = new ReportBuilder(corpus.Folders).Build(request);

        Assert.Equal(3, report.Count);
        Assert.All(Enumerable.Range(0, report.Count),
            i => Assert.Equal("Test Pilot", report.Index.NameOf(report.Index.Records[i].CharacterId)));
    }

    [Fact]
    public void KindsNotAskedForAreNotKept()
    {
        using var corpus = new Corpus("octo-report");
        corpus.WriteGamelog(Today,
            $"[ {Today:yyyy.MM.dd} 10:00:01 ] (combat) {Corpus.Damage}\r\n" +
            $"[ {Today:yyyy.MM.dd} 10:00:02 ] (notify) Following Fleet Boss in warp\r\n" +
            $"[ {Today:yyyy.MM.dd} 10:00:03 ] (mining) You mined 1000 units of Veldspar\r\n");

        var builder = new ReportBuilder(corpus.Folders);

        var combat = builder.Build(new ReportRequest(Today, Today.AddDays(1), null, ReportKinds.Combat, false));
        Assert.Equal(1, combat.Count);
        Assert.Equal(RecordKind.DamageIn, combat.Index.Records[0].Kind);

        var mining = builder.Build(new ReportRequest(Today, Today.AddDays(1), null, ReportKinds.Mining, false));
        Assert.Equal(1, mining.Count);
        Assert.Equal(RecordKind.Mining, mining.Index.Records[0].Kind);

        var moving = builder.Build(new ReportRequest(Today, Today.AddDays(1), null, ReportKinds.Navigation, false));
        Assert.Equal(1, moving.Count);
        Assert.Equal(RecordKind.FleetWarp, moving.Index.Records[0].Kind);
    }

    /// <summary>
    /// The game groups digits with a no-break space. With only the plain space
    /// known, every bounty of a thousand and more read as nothing; and residue
    /// - ore lost - was counted as ore mined.
    /// </summary>
    [Fact]
    public void AmountsAreReadAsTheGameWritesThem()
    {
        using var corpus = new Corpus("octo-report");
        corpus.WriteGamelog(Today,
            $"[ {Today:yyyy.MM.dd} 10:00:01 ] (bounty) 1\u00A0234\u00A0567 ISK added to next bounty payout\r\n" +
            $"[ {Today:yyyy.MM.dd} 10:00:02 ] (bounty) 950 ISK added to next bounty payout\r\n" +
            $"[ {Today:yyyy.MM.dd} 10:00:03 ] (mining) You mined 1\u00A0000 units of Veldspar\r\n" +
            $"[ {Today:yyyy.MM.dd} 10:00:04 ] (mining) Additional 320 units depleted from Asteroid as residue\r\n");

        var index = new ReportBuilder(corpus.Folders).Build(Everything(Today, Today.AddDays(1), chat: false)).Index;

        Assert.Equal(1_234_567, index.Records[Find(index, "1\u00A0234")].Amount);
        Assert.Equal(950, index.Records[Find(index, "950 ISK")].Amount);
        Assert.Equal(1000, index.Records[Find(index, "You mined")].Amount);
        Assert.Equal(0, index.Records[Find(index, "residue")].Amount);
        Assert.Equal(RecordKind.Mining, index.Records[Find(index, "residue")].Kind);
    }

    [Fact]
    public void ChatIsASeparateSwitchAndBringsTheSystemWithIt()
    {
        using var corpus = new Corpus("octo-report");
        corpus.WriteGamelog(Today, $"[ {Today:yyyy.MM.dd} 10:00:01 ] (combat) {Corpus.Damage}\r\n");
        corpus.WriteChatlog(Today,
            $"﻿[ {Today:yyyy.MM.dd} 10:00:00 ] EVE System > Channel changed to Local : Jita\r\n" +
            $"﻿[ {Today:yyyy.MM.dd} 10:00:05 ] Some Guy > hello\r\n");

        var builder = new ReportBuilder(corpus.Folders);

        var without = builder.Build(Everything(Today, Today.AddDays(1), chat: false));
        Assert.Equal(1, without.Count);
        Assert.Equal(1, without.FilesRead);
        Assert.Equal(0, without.Index.Records[0].SystemId);

        // Which system a character was in exists nowhere but the chat logs, so
        // the gamelog line has to borrow it from them.
        var with = builder.Build(Everything(Today, Today.AddDays(1), chat: true));
        Assert.Equal(3, with.Count);
        var damage = Find(with.Index, "120");
        Assert.Equal(with.Index.Names.Find("Jita"), with.Index.Records[damage].SystemId);
        Assert.Equal(RecordKind.Chat, with.Index.Records[Find(with.Index, "hello")].Kind);
    }

    [Fact]
    public void AHalfWrittenLineIsNotALine()
    {
        using var corpus = new Corpus("octo-report");
        var game = corpus.WriteGamelog(Today,
            $"[ {Today:yyyy.MM.dd} 10:00:01 ] (notify) Following Fleet Boss in warp\r\n" +
            $"[ {Today:yyyy.MM.dd} 10:00:03 ] (combat) partial line without newl");

        var builder = new ReportBuilder(corpus.Folders);

        var before = builder.Build(Everything(Today, Today.AddDays(1)));
        Assert.Equal(1, before.Count);

        Corpus.AppendGame(game, "ine\r\n");
        var after = builder.Build(Everything(Today, Today.AddDays(1)));
        Assert.Equal(2, after.Count);
        Assert.Contains("without newline", after.Index.TextOf(Find(after.Index, "partial")));
    }

    [Fact]
    public void RecordsComeOutInTimeOrderWhateverOrderTheFilesWereRead()
    {
        using var corpus = new Corpus("octo-report");

        // Two pilots, interleaved seconds, in two files: the report is one
        // timeline, not two files back to back.
        corpus.WriteGamelog(Today,
            $"[ {Today:yyyy.MM.dd} 10:00:01 ] (notify) Following Fleet Boss in warp\r\n" +
            $"[ {Today:yyyy.MM.dd} 10:00:03 ] (notify) Following Fleet Boss in warp\r\n", charId: "123");
        corpus.WriteGamelog(Today,
            $"[ {Today:yyyy.MM.dd} 10:00:00 ] (notify) Following Fleet Boss in warp\r\n" +
            $"[ {Today:yyyy.MM.dd} 10:00:02 ] (notify) Following Fleet Boss in warp\r\n", listener: "Second", charId: "124");

        var report = new ReportBuilder(corpus.Folders).Build(Everything(Today, Today.AddDays(1), chat: false));

        Assert.Equal(4, report.Count);
        Assert.All(Enumerable.Range(1, 3),
            i => Assert.True(report.Index.Records[i].Ticks >= report.Index.Records[i - 1].Ticks));
    }

    [Fact]
    public void TheCapStopsTheReaderAndSaysSo()
    {
        using var corpus = new Corpus("octo-report");
        corpus.WriteGamelogLines(Today, 50);

        var request = new ReportRequest(Today, Today.AddDays(1), null, ReportKinds.All, false, MaxRecords: 20);
        var report = new ReportBuilder(corpus.Folders).Build(request);

        Assert.True(report.Truncated);
        Assert.Equal(20, report.Count);
    }

    [Fact]
    public void ACancelledBuildReturnsWhatItHadAndSaysSo()
    {
        using var corpus = Spread();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var report = new ReportBuilder(corpus.Folders)
            .Build(Everything(DateTime.MinValue, DateTime.MaxValue), ct: cts.Token);

        Assert.True(report.Cancelled);
        Assert.Equal(0, report.FilesRead);
        Assert.Equal(0, report.Count);
    }

    [Fact]
    public void TheServiceReadsOnlyWhenAskedAndReplacesTheLastReport()
    {
        using var corpus = Spread();
        using var service = new ReportService(corpus.Folders);

        Assert.Same(Report.None, service.Current);

        var done = new ManualResetEventSlim();
        service.Completed += _ => done.Set();

        var (from, to) = ReportPeriod.Week.Range(DateTime.UtcNow)!.Value;
        Assert.True(service.Build(Everything(from, to)));
        Assert.True(done.Wait(TimeSpan.FromSeconds(10)));
        var week = service.Current;
        Assert.Equal(8, week.Count);

        done.Reset();
        var (dFrom, dTo) = ReportPeriod.Today.Range(DateTime.UtcNow)!.Value;
        Assert.True(service.Build(Everything(dFrom, dTo)));
        Assert.True(done.Wait(TimeSpan.FromSeconds(10)));

        // Replaced, not merged: the small report is all there is now.
        Assert.NotSame(week, service.Current);
        Assert.Equal(6, service.Current.Count);

        service.Release();
        Assert.Same(Report.None, service.Current);
    }
}
