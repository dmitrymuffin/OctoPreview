using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using OctoPreview.Logs;
using Xunit;

namespace OctoPreview.Tests.Logs;

/// <summary>
/// The channels the intel rule picks from, and the chat watcher following the
/// picked ones: what is written from now on is handed on, line by line; what
/// the file already held, and what the client itself says, is not.
/// </summary>
public sealed class ChatChannelsTests
{
    private static readonly DateTime Today = new(2026, 12, 15, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void TheChannelsOfferedAreTheOnesLoggedLatelyNewestFirst()
    {
        var names = new[]
        {
            "Fake Intel_20261214_101500_2100000001.txt",
            "Fake Intel_20261201_101500_2100000002.txt",
            "Corp_20261215_090000_2100000001.txt",
            "Old Channel_20260901_090000_2100000001.txt",        // months ago
            "Local_20261215_090000_2100000001.txt",              // every system's own, no intel channel
            "Локальный_20261215_090000_2100000001.txt",
            "Private Chat (2)_20261215_090000_2100000001.txt",   // not a channel
            "wc.Fake+Tr_20261210_090000_2100000001.txt",
            "notes.txt",
        };

        Assert.Equal(new[] { "Corp", "Fake Intel", "wc.Fake+Tr" }, ChatChannels.Recent(names, 30, Today));
    }

    [Fact]
    public void AFolderThatIsNotThereOffersNothing() =>
        Assert.Empty(ChatChannels.Recent(@"X:\no such folder\Chatlogs"));

    [Fact]
    public void WhatTheClientItselfSaysIsNotSomebodysReport()
    {
        var lines = new[]
        {
            "\uFEFF---",
            "\uFEFF  Listener:        Fake Pilot 23",
            "\uFEFF[ 2026.12.15 10:00:00 ] Fake Pilot 99 > RO-0PZ  the message of the day, whoever it says wrote it",
            "\uFEFF[ 2026.12.15 10:00:05 ] EVE System > Connection to chat server lost",
            "\uFEFF[ 2026.12.15 10:00:09 ] Fake Pilot 31 > RO-0PZ nv",
        };

        var spoken = ChatLogWatcher.Spoken(lines, fromStart: true).ToList();
        Assert.Equal("RO-0PZ nv", Assert.Single(spoken).Text);

        // Part way down a file the first line is somebody's.
        Assert.Equal(2, ChatLogWatcher.Spoken(lines.Skip(2).Where(l => !l.Contains("EVE System")), fromStart: false).Count());
        Assert.Equal("Fake Pilot 23", ChatLogWatcher.ListenerOf(lines));
    }

    // ---- on a disk ---------------------------------------------------------------

    private static readonly Encoding Utf16 = new UnicodeEncoding(false, false);

    private static string Header(string listener) =>
        "\uFEFF\r\n\uFEFF---\r\n\uFEFF  Channel ID:      player_0123456789\r\n\uFEFF  Channel Name:    Fake Intel\r\n" +
        $"\uFEFF  Listener:        {listener}\r\n\uFEFF---\r\n" +
        "\uFEFF[ 2026.12.15 10:00:00 ] EVE System > Channel MOTD: report RO-0PZ here\r\n";

    private static void Append(string path, string line)
    {
        using var stream = new System.IO.FileStream(path, System.IO.FileMode.Append, System.IO.FileAccess.Write, System.IO.FileShare.ReadWrite);
        var bytes = Utf16.GetBytes("\uFEFF" + line + "\r\n");
        stream.Write(bytes, 0, bytes.Length);
    }

    private static bool Wait(Func<bool> until, int seconds = 6)
    {
        for (var i = 0; i < seconds * 20 && !until(); i++) Thread.Sleep(50);
        return until();
    }

    [Fact]
    public void AFollowedChannelHandsOnWhatIsWrittenFromNowOn()
    {
        using var dir = new TempFolder("octo-intel");
        var stamp = DateTime.UtcNow.AddMinutes(-30).ToString("yyyyMMdd_HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        var path = dir.File($"Fake Intel_{stamp}_2100000023.txt");
        System.IO.File.WriteAllText(path, Header("Fake Pilot 23") +
            "\uFEFF[ 2026.12.15 10:05:00 ] Fake Pilot 31 > RO-0PZ old news\r\n", Utf16);
        System.IO.File.WriteAllText(dir.File($"Fake Corp_{stamp}_2100000023.txt"), Header("Fake Pilot 23"), Utf16);

        var said = new List<ChatLogWatcher.ChannelSaid>();
        using var watcher = new ChatLogWatcher(dir.Path, TimeSpan.FromMilliseconds(50));
        watcher.Said += line => { lock (said) said.Add(line); };
        watcher.Channels = new[] { "Fake Intel" };
        watcher.Start();

        Thread.Sleep(600);                                        // the file is met, and its end taken
        Append(path, "[ 2026.12.15 10:30:00 ] Fake Pilot 31 > 1ACJ-6  Fake Pilot 40 nv");
        Append(dir.File($"Fake Corp_{stamp}_2100000023.txt"), "[ 2026.12.15 10:30:01 ] Fake Pilot 31 > 1ACJ-6 in a channel nobody picked");

        Assert.True(Wait(() => { lock (said) return said.Count > 0; }));
        Thread.Sleep(300);
        ChatLogWatcher.ChannelSaid only;
        lock (said) only = Assert.Single(said);
        Assert.Equal(new ChatLogWatcher.ChannelSaid("Fake Intel", "Fake Pilot 23",
            new DateTime(2026, 12, 15, 10, 30, 0), "Fake Pilot 31", "1ACJ-6  Fake Pilot 40 nv"), only);

        // The client is started again: a new file of the same pilot, read from its top - less the message of the day.
        var later = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        System.IO.File.WriteAllText(dir.File($"Fake Intel_{later}_2100000023.txt"), Header("Fake Pilot 23") +
            "\uFEFF[ 2026.12.15 11:00:00 ] Fake Pilot 31 > RO-0PZ +3\r\n", Utf16);

        Assert.True(Wait(() => { lock (said) return said.Count > 1; }));
        lock (said) Assert.Equal(new[] { "1ACJ-6  Fake Pilot 40 nv", "RO-0PZ +3" }, said.Select(s => s.Text));

        // Un-picked, it is let go.
        watcher.Channels = Array.Empty<string>();
        Thread.Sleep(400);
        Append(dir.File($"Fake Intel_{later}_2100000023.txt"), "[ 2026.12.15 11:05:00 ] Fake Pilot 31 > RO-0PZ nobody listens");
        Thread.Sleep(500);
        lock (said) Assert.Equal(2, said.Count);
    }

    [Fact]
    public void WhatWasWrittenWhileTheWatchWasOffIsNotReplayed()
    {
        // "Notifications off", an hour of intel, "on" again: the old lines are
        // over. They rang as fresh ones, one system after another.
        using var dir = new TempFolder("octo-intel");
        var stamp = DateTime.UtcNow.AddMinutes(-30).ToString("yyyyMMdd_HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        var path = dir.File($"Fake Intel_{stamp}_2100000023.txt");
        System.IO.File.WriteAllText(path, Header("Fake Pilot 23"), Utf16);

        var said = new List<ChatLogWatcher.ChannelSaid>();
        using var watcher = new ChatLogWatcher(dir.Path, TimeSpan.FromMilliseconds(50));
        watcher.Said += line => { lock (said) said.Add(line); };
        watcher.Channels = new[] { "Fake Intel" };
        watcher.Start();
        Thread.Sleep(600);                                        // the file is met, and its end taken

        watcher.Stop();
        Append(path, "[ 2026.12.15 10:30:00 ] Fake Pilot 31 > RO-0PZ while nobody listened");
        watcher.Start();
        Thread.Sleep(900);
        lock (said) Assert.Empty(said);

        Append(path, "[ 2026.12.15 11:30:00 ] Fake Pilot 31 > 1ACJ-6 now");
        Assert.True(Wait(() => { lock (said) return said.Count > 0; }));
        lock (said) Assert.Equal("1ACJ-6 now", Assert.Single(said).Text);
    }
}
