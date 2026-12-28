using System;
using System.Linq;
using System.Threading;
using OctoPreview.Logs;
using Xunit;

namespace OctoPreview.Tests.Logs;

/// <summary>
/// The log check: for each pilot in a client, whether the game log and the
/// Local log of this session are there. A tester's Local log was never found
/// and nothing said so; the check names it.
/// </summary>
public sealed class LogCheckTests
{
    private static readonly DateTime Now = new(2026, 11, 8, 15, 0, 0, DateTimeKind.Local);

    [Fact]
    public void BothLogsOfThisSessionAreRead()
    {
        var started = Now.AddMinutes(-30);
        var opened = started.ToUniversalTime().AddSeconds(5);

        var check = LogCheck.For("Fake Pilot 24", started, opened, opened, Now);

        Assert.Equal(new PilotLogs("Fake Pilot 24", LogState.Read, LogState.Read), check);
        Assert.False(check.Wrong);
    }

    [Fact]
    public void AGameLogWithoutALocalOneIsTheTestersCase()
    {
        // The game log arrives, the Local log never does: notifications work,
        // and the system stops at the last gate.
        var started = Now.AddMinutes(-30);
        var check = LogCheck.For("Fake Pilot 23", started, started.ToUniversalTime().AddSeconds(5), null, Now);

        Assert.Equal(LogState.Read, check.Game);
        Assert.Equal(LogState.Missing, check.Local);
        Assert.True(check.Wrong);
    }

    [Fact]
    public void ALocalLogFromAnEarlierSessionIsNotThisOne()
    {
        var started = Now.AddMinutes(-30);
        var yesterday = started.ToUniversalTime().AddHours(-20);

        var check = LogCheck.For("Fake Pilot 18", started, started.ToUniversalTime().AddSeconds(5), yesterday, Now);

        Assert.Equal(LogState.Missing, check.Local);
    }

    [Fact]
    public void TheFirstMinuteIsWaitingNotMissing()
    {
        var started = Now.AddSeconds(-20);

        var check = LogCheck.For("Fake Pilot 19", started, null, null, Now);

        Assert.Equal(new PilotLogs("Fake Pilot 19", LogState.Waiting, LogState.Waiting), check);
        Assert.False(check.Wrong);
    }

    [Fact]
    public void AClientOlderThanTheScanIsNotCalledSilent()
    {
        var started = Now - GameLogWatcher.ScanWindow - TimeSpan.FromHours(1);

        var check = LogCheck.For("Fake Pilot 17", started, null, null, Now);

        Assert.False(check.Wrong);
    }

    /// <summary>
    /// The watcher answers the check's question for the Local log the way the
    /// game log's watcher does: the newest Local file of the pilot its header
    /// names, by the time in the file's name.
    /// </summary>
    [Fact]
    public void TheLocalWatcherSaysWhenAPilotsLocalWasOpened()
    {
        using var dir = new TempFolder("octo-localcheck");
        var opened = DateTime.UtcNow.AddMinutes(-3);
        var stamp = opened.ToString("yyyyMMdd_HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        System.IO.File.WriteAllText(dir.File($"Local_{stamp}_2123565844.txt"),
            "﻿\r\n﻿---\r\n﻿  Channel ID:      local\r\n﻿  Channel Name:    Local\r\n﻿  Listener:        Fake Pilot 23\r\n﻿---\r\n" +
            $"﻿[ {opened:yyyy.MM.dd HH:mm:ss} ] EVE System > Channel changed to Local : Thera\r\n",
            new System.Text.UnicodeEncoding(false, true));

        using var watcher = new ChatLogWatcher(dir.Path, TimeSpan.FromMilliseconds(50));
        watcher.Start();

        DateTime? seen = null;
        for (var i = 0; i < 60 && seen is null; i++)
        {
            Thread.Sleep(50);
            seen = watcher.OpenedFor("Fake Pilot 23");
        }

        Assert.NotNull(seen);
        Assert.Equal(opened.ToString("yyyyMMddHHmmss"), seen!.Value.ToString("yyyyMMddHHmmss"));
        Assert.Null(watcher.OpenedFor("Fake Pilot 18"));
    }
}
