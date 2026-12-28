using System;
using OctoPreview.Logs;
using Xunit;

namespace OctoPreview.Tests.Logs;

/// <summary>
/// The banner scan behind the live Local watcher - the source that names the
/// system a wormhole pass reaches, which the game log never does. Pure and
/// static, so it is tested on lines rather than on a disk and a timer.
/// </summary>
public sealed class ChatLogWatcherTests
{
    // Real EVE writes UTF-16 with a U+FEFF in front of every line; ChatLogReader.Clean
    // strips it, and the watcher hands it whole lines. These carry the BOM so the
    // test exercises the same cleaning the file does.
    private static string Line(string ts, string who, string text) =>
        $"﻿[ {ts} ] {who} > {text}";

    private static string Banner(string ts, string system) =>
        Line(ts, "EVE System", "Channel changed to Local : " + system);

    [Fact]
    public void TheLatestBannerNamesTheCurrentSystem()
    {
        var lines = new[]
        {
            Banner("2026.09.20 07:33:13", "J900303"),
            Banner("2026.09.20 07:46:06", "J900606"),
            Banner("2026.09.20 07:54:43", "Oyeman"),   // out to k-space
            Banner("2026.09.20 07:55:08", "J900606"),  // back in
        };

        var latest = ChatLogWatcher.LatestBanner(lines, DateTime.MinValue);

        Assert.NotNull(latest);
        Assert.Equal("J900606", latest!.Value.System);
        Assert.Equal(new DateTime(2026, 9, 20, 7, 55, 8), latest.Value.When);
    }

    [Fact]
    public void NothingNewerThanTheCursorIsReported()
    {
        var lines = new[] { Banner("2026.09.20 07:33:13", "J900303") };

        var latest = ChatLogWatcher.LatestBanner(lines, new DateTime(2026, 9, 20, 7, 33, 13));

        Assert.Null(latest);
    }

    [Fact]
    public void OnlyBannersCount_NotOrdinaryChat()
    {
        var lines = new[]
        {
            Banner("2026.09.20 07:33:13", "J900303"),
            Line("2026.09.20 07:40:00", "Some Pilot", "anyone home? : nope"),
        };

        var latest = ChatLogWatcher.LatestBanner(lines, DateTime.MinValue);

        Assert.NotNull(latest);
        Assert.Equal("J900303", latest!.Value.System);
    }

    /// <summary>
    /// Jita, a tester's desk: the watcher read on from where it had stopped, the
    /// first of the new lines was somebody's sale, and it was taken for the
    /// file's own banner. "Avalanche", "Babaroga", "Moros Navy Issue" went up as
    /// the system, once a minute, while the pilot sat in Jita.
    /// </summary>
    [Fact]
    public void ALookThatStartsPartWayDownIsNotTakenForTheFilesBanner()
    {
        var lines = new[]
        {
            Line("2026.10.01 12:04:38", "Some Trader", "WTS Moros, Zirnitra, cheap: Avalanche"),
            Line("2026.10.01 12:04:40", "Another", "pc: Babaroga"),
        };

        Assert.Null(ChatLogWatcher.LatestBanner(lines, DateTime.MinValue, fromStart: false));
    }

    [Theory]
    [InlineData("Unknown command: /addsp. Use /help. Suggestions: /addlp, /addisk")]
    [InlineData("Usage: /spawnsite   (e.g. eve-survival:Score1gu)")]
    [InlineData("Connection to chat server lost")]
    [InlineData("Template not found: core citadel")]
    [InlineData("Adjusted PLEX by +1,000,000 PLEX. New balance: 1,002,222 PLEX.")]
    public void TheSystemsOtherWordsInLocalAreNotABanner(string text)
    {
        var lines = new[] { Line("2026.10.01 12:04:38", "EVE System", text) };

        Assert.Null(ChatLogWatcher.LatestBanner(lines, DateTime.MinValue));
    }

    [Theory]
    [InlineData("Channel changed to Local : J900707", "J900707")]
    [InlineData("Channel changed to Local : Jita", "Jita")]
    [InlineData("Channel changed to Local : B-DXO9", "B-DXO9")]
    [InlineData("Канал изменен на Локальный: J900707*", "J900707")]
    [InlineData("Канал изменён на Локальный: Джита*", "Джита")]
    public void TheBannerInBothLanguagesNamesTheSystem(string text, string system)
    {
        var lines = new[] { Line("2026.10.01 12:04:38", "EVE System", text) };

        Assert.Equal(system, ChatLogWatcher.LatestBanner(lines, DateTime.MinValue)!.Value.System);
    }
}

/// <summary>
/// The watcher reads only what the game has written since its last look, and
/// never a line the game is half way through writing.
/// </summary>
public sealed class ChatLogTailTests
{
    private static readonly System.Text.Encoding Utf16 = new System.Text.UnicodeEncoding(false, true);

    [Fact]
    public void OnlyWholeNewLinesAreReadAndTheCursorStopsAtTheLastOfThem()
    {
        using var dir = new TempFolder("octo-chat");
        var path = dir.File("Local_20260930_120000_1.txt");

        System.IO.File.WriteAllText(path, "\uFEFF---\r\n\uFEFFChannel ID: local\r\n\uFEFF[ 2026.09.30 12:00:00 ] EVE System > Channel changed to Local : Jita\r\n", Utf16);

        var (lines, consumed) = ChatLogWatcher.ReadNew(path, 0);
        Assert.Equal(3, lines.Length);
        Assert.Equal(new System.IO.FileInfo(path).Length, consumed);

        // Half a line: nothing to report yet, and the cursor does not move past it.
        System.IO.File.AppendAllText(path, "\uFEFF[ 2026.09.30 12:05:00 ] EVE System > Channel chang", Utf16);
        var (partial, still) = ChatLogWatcher.ReadNew(path, consumed);
        Assert.Empty(partial);
        Assert.Equal(consumed, still);

        // The rest of it: one new line, read from where the last complete one ended.
        System.IO.File.AppendAllText(path, "ed to Local : Amarr\r\n", Utf16);
        var (whole, end) = ChatLogWatcher.ReadNew(path, still);
        Assert.Single(whole);
        Assert.Contains("Amarr", whole[0]);
        Assert.Equal(new System.IO.FileInfo(path).Length, end);
        Assert.Contains("Amarr", ChatLogWatcher.LatestBanner(whole, DateTime.MinValue)!.Value.System);
    }
}
