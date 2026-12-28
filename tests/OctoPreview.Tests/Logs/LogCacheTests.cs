using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using OctoPreview.Controls;
using OctoPreview.Logs.Index;
using OctoPreview.Logs.Report;
using Xunit;

namespace OctoPreview.Tests.Logs;

/// <summary>
/// The reports' cache: a log file is read once, and after that only what is
/// new - with the folder's own listing, not the cache, saying what there is.
/// </summary>
public sealed class LogCacheTests
{
    private static readonly DateTime Day = TogetherTests.Day;
    private static readonly DateTime Now = Day.AddHours(18);

    /// <summary>The fleet's day, with Local saying where and a private talk beside it.</summary>
    private static Corpus Logs()
    {
        var corpus = TogetherTests.Fleet();
        corpus.WriteChatlog(Day,
            "﻿[ 2026.12.08 09:58:00 ] EVE System > Channel changed to Local : J160410\r\n" +
            "﻿[ 2026.12.08 10:03:00 ] Some Guy > hello in local\r\n");
        corpus.WriteChatlog(Day, "﻿[ 2026.12.08 10:04:00 ] Fake Pilot 2 > the secret words of a private talk\r\n", channel: "Private");
        return corpus;
    }

    private static Report Read(Corpus corpus, LogCache? cache, int days = 1, int most = LogsPanel.MostLines) =>
        new ReportBuilder(corpus.Folders, cache).Build(LogsPanel.SectionRequest(Now, days) with { MaxRecords = most });

    /// <summary>Every line as words, so two readings can be told apart whatever ids they gave the names.</summary>
    private static List<string> Lines(LogIndex index)
    {
        var lines = new List<string>();
        for (var i = 0; i < index.Count; i++)
        {
            var r = index.Records[i];
            lines.Add($"{r.Ticks}|{r.Kind}|{r.Source}|{r.Amount}|{index.NameOf(r.CharacterId)}|{index.NameOf(r.ActorId)}|{index.NameOf(r.SubjectId)}|" +
                      $"{index.NameOf(r.ChannelId)}|{index.NameOf(r.QualityId)}|{index.NameOf(r.SystemId)}");
        }
        return lines;
    }

    [Fact]
    public void TheSecondReadingOpensNoFileAndGivesTheSameLines()
    {
        using var corpus = Logs();
        using var kept = new TempFolder("octo-logcache");
        var cache = new LogCache(kept.Path, "165");

        var plain = Read(corpus, null);
        var first = Read(corpus, cache);
        var second = Read(corpus, cache);

        Assert.True(plain.Count > 40);
        Assert.Equal(0, first.FilesFromCache);
        Assert.Equal(7, second.FilesRead);                              // five gamelogs, Local, the private talk
        Assert.Equal(second.FilesRead, second.FilesFromCache);
        Assert.Equal(Lines(plain.Index), Lines(first.Index));
        Assert.Equal(Lines(plain.Index), Lines(second.Index));
        Assert.Contains(Lines(second.Index), l => l.EndsWith("|J160410") && l.Contains("|DamageOut|"));   // the place is stamped as before
        Assert.Equal(plain.Index.Characters, second.Index.Characters);
        Assert.Equal(1, cache.Size().Files);                            // one day of logs, one file
    }

    [Fact]
    public void AFileThatGrewIsReadAgainAndANewOneIsFound()
    {
        using var corpus = Logs();
        using var kept = new TempFolder("octo-logcache");
        var cache = new LogCache(kept.Path, "165");
        var before = Read(corpus, cache);

        // The game wrote on: the same file, longer.
        Corpus.AppendGame(corpus.GamelogPath(Day, "5"), TogetherTests.Hit("15:00:00", 900, "Emergent Patroller") + TogetherTests.Hit("15:00:05", 900, "Emergent Patroller"));
        var grown = Read(corpus, cache);
        Assert.Equal(1, grown.FilesRead - grown.FilesFromCache);
        Assert.Equal(before.Count + 2, grown.Count);

        // A pilot logged in: a file the cache has never seen.
        corpus.WriteGamelog(Day, TogetherTests.Hit("16:00:00", 500, "Emergent Patroller"), listener: "Fake Pilot 6", charId: "6");
        var found = Read(corpus, cache);
        Assert.Equal(1, found.FilesRead - found.FilesFromCache);
        Assert.Equal(before.Count + 3, found.Count);
        Assert.Contains("Fake Pilot 6", found.Index.Characters);

        // And with nothing new, nothing is opened - and it is all still there.
        var again = Read(corpus, cache);
        Assert.Equal(again.FilesRead, again.FilesFromCache);
        Assert.Equal(Lines(Read(corpus, null).Index), Lines(again.Index));
    }

    [Fact]
    public void AFileThatIsGoneLeavesTheCache()
    {
        using var corpus = Logs();
        using var kept = new TempFolder("octo-logcache");
        var cache = new LogCache(kept.Path, "165");
        Read(corpus, cache);

        File.Delete(corpus.GamelogPath(Day, "5"));
        var after = Read(corpus, cache);
        Assert.DoesNotContain("Fake Pilot 5", after.Index.Characters);
        Assert.Equal(Lines(Read(corpus, null).Index), Lines(after.Index));

        // Every log of the day gone: the day's cache file goes too.
        foreach (var file in Directory.GetFiles(corpus.Folders.Gamelogs).Concat(Directory.GetFiles(corpus.Folders.Chatlogs))) File.Delete(file);
        Assert.Equal(0, Read(corpus, cache).Count);
        Assert.Equal(0, cache.Size().Files);
    }

    [Fact]
    public void ADamagedDayIsReadAgainFromTheLogsAndWrittenAnew()
    {
        using var corpus = Logs();
        using var kept = new TempFolder("octo-logcache");
        var cache = new LogCache(kept.Path, "165");
        var whole = Read(corpus, cache);

        var file = Directory.GetFiles(kept.Path, "*.bin").Single();
        File.WriteAllBytes(file, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 });

        var mended = Read(corpus, cache);
        Assert.Equal(0, mended.FilesFromCache);
        Assert.Equal(Lines(whole.Index), Lines(mended.Index));

        var after = Read(corpus, cache);
        Assert.Equal(after.FilesRead, after.FilesFromCache);

        // Cut short - a crash while it was written would leave the old file, but a disk can do this.
        var bytes = File.ReadAllBytes(file);
        File.WriteAllBytes(file, bytes[..(bytes.Length / 2)]);
        Assert.Equal(Lines(whole.Index), Lines(Read(corpus, cache).Index));
    }

    [Fact]
    public void AnotherBuildsCacheIsNotTrusted()
    {
        using var corpus = Logs();
        using var kept = new TempFolder("octo-logcache");
        Read(corpus, new LogCache(kept.Path, "165"));

        // A newer build may read a line differently: it reads the logs itself, once.
        var newer = new LogCache(kept.Path, "166");
        Assert.Equal(0, Read(corpus, newer).FilesFromCache);
        var second = Read(corpus, newer);
        Assert.Equal(second.FilesRead, second.FilesFromCache);
    }

    [Fact]
    public void TheCacheHoldsNoWordsOfAnyLine()
    {
        using var corpus = Logs();
        using var kept = new TempFolder("octo-logcache");
        Read(corpus, new LogCache(kept.Path, "165"));

        using var packed = new GZipStream(File.OpenRead(Directory.GetFiles(kept.Path, "*.bin").Single()), CompressionMode.Decompress);
        using var plain = new MemoryStream();
        packed.CopyTo(plain);
        var text = Encoding.UTF8.GetString(plain.ToArray());

        Assert.Contains("J160410", text);                               // where a pilot was: kept
        Assert.Contains("Sleepless Guardian", text);                    // who was shot: kept
        Assert.DoesNotContain("secret", text);                          // a private talk: not a word
        Assert.DoesNotContain("hello in local", text);
        Assert.DoesNotContain("Some Guy", text);                        // nor who spoke
    }

    [Fact]
    public void ThePeriodIsCutFromWhatTheCacheHoldsWhole()
    {
        using var corpus = Logs();
        corpus.WriteGamelog(Day.AddDays(-3), TogetherTests.Hit("10:00:00", 500, "Emergent Patroller").Replace("2026.12.08", "2026.12.05"), listener: "Fake Pilot 7", charId: "7");
        using var kept = new TempFolder("octo-logcache");
        var cache = new LogCache(kept.Path, "165");

        var week = Read(corpus, cache, days: 7);
        Assert.Contains("Fake Pilot 7", week.Index.Characters);
        Assert.Equal(2, cache.Size().Files);

        // A shorter period afterwards: from the cache, and without the far day.
        var day = Read(corpus, cache, days: 1);
        Assert.Equal(day.FilesRead, day.FilesFromCache);
        Assert.DoesNotContain("Fake Pilot 7", day.Index.Characters);
        Assert.Equal(Lines(Read(corpus, null, days: 1).Index), Lines(day.Index));

        // And back to the week: nothing is opened.
        var back = Read(corpus, cache, days: 7);
        Assert.Equal(back.FilesRead, back.FilesFromCache);
        Assert.Equal(Lines(week.Index), Lines(back.Index));
    }

    [Fact]
    public void TooManyLinesLeaveOutTheFarEndNotTheLastDays()
    {
        using var corpus = Logs();
        corpus.WriteGamelog(Day.AddDays(-3), TogetherTests.Hit("10:00:00", 500, "Emergent Patroller").Replace("2026.12.08", "2026.12.05"), listener: "Fake Pilot 7", charId: "7");
        using var kept = new TempFolder("octo-logcache");
        var cache = new LogCache(kept.Path, "165");
        var all = Read(corpus, null, days: 7).Count;

        foreach (var with in new[] { null, cache, cache })
        {
            var cut = Read(corpus, with, days: 7, most: all - 1);
            Assert.True(cut.Truncated);
            Assert.DoesNotContain("Fake Pilot 7", cut.Index.Characters);          // three days ago is what did not fit
            Assert.Contains("Fake Pilot 5", cut.Index.Characters);
        }

        // The cut reading kept every file it opened whole: the next one, uncut, is complete.
        Assert.Equal(all, Read(corpus, cache, days: 7).Count);
    }

    [Fact]
    public void OnlyTheSectionsOwnRequestGoesThroughTheCache()
    {
        var section = LogsPanel.SectionRequest(Now, 30);
        Assert.True(LogCache.Serves(section));
        Assert.Equal(Now.AddDays(-LogsPanel.Step), section.From);

        Assert.False(LogCache.Serves(section with { KeepText = true }));                 // a kill's minutes, with their words
        Assert.False(LogCache.Serves(section with { IncludeChat = true }));
        Assert.False(LogCache.Serves(section with { Kinds = ReportKinds.All }));
        Assert.False(LogCache.Serves(section with { Pilots = new HashSet<string> { "Test Pilot" } }));

        // Such a request reads the logs and leaves the cache as it was.
        using var corpus = Logs();
        using var kept = new TempFolder("octo-logcache");
        var cache = new LogCache(kept.Path, "165");
        var report = new ReportBuilder(corpus.Folders, cache).Build(section with { KeepText = true });
        Assert.Equal(0, report.FilesFromCache);
        Assert.Equal(0, cache.Size().Files);
        Assert.Contains("Sleepless Guardian", report.Index.TextOf(0) + report.Index.TextOf(1) + report.Index.TextOf(2));
    }
}
