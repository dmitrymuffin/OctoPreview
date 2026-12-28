using System;
using System.Linq;
using System.Threading;
using System.Windows.Threading;
using OctoPreview.Diagnostics;
using Xunit;

namespace OctoPreview.Tests.Diagnostics;

/// <summary>
/// 02.12: a tester's window thread was late by 300-500 ms on every tick, and the
/// log could only say what the thread called itself. These are the two
/// measurements that say where the time went.
/// </summary>
[Collection("dev log")]
public sealed class UiTimingTests
{
    [Fact]
    public void LapsSumEachPartAcrossALoopAndKeepTheirOrder()
    {
        var laps = UiTiming.Start();
        laps.Mark("setup");
        for (var i = 0; i < 3; i++)
        {
            Thread.Sleep(5);
            laps.Mark("caption");
            Thread.Sleep(15);
            laps.Mark("readings");
        }

        var parts = laps.Describe().Split(", ").Select(p => p.Split(' ')).ToArray();
        Assert.Equal(new[] { "setup", "caption", "readings" }, parts.Select(p => p[0]));
        Assert.InRange(int.Parse(parts[1][1]), 12, 200);   // three sleeps of 5
        Assert.InRange(int.Parse(parts[2][1]), 40, 400);   // three sleeps of 15
    }

    [Fact]
    public void ASlowOperationOnTheWindowThreadIsWrittenDownByName()
    {
        using var dir = new TempFolder("octo-uitiming");
        var wasEnabled = DevLog.Enabled;
        DevLog.PathOverride = dir.File("dev.log");
        DevLog.Enabled = true;

        try
        {
            Sta.Run(() =>
            {
                var dispatcher = Dispatcher.CurrentDispatcher;
                UiTiming.Watch(dispatcher);

                var frame = new DispatcherFrame();
                dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(HoldTheThread));
                dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
                Dispatcher.PushFrame(frame);
            });

            var line = DevLog.Recent().LastOrDefault(l => l.Contains("operation"));
            Assert.NotNull(line);
            Assert.Contains("HoldTheThread", line);
            Assert.Contains("Background", line);
        }
        finally
        {
            DevLog.Enabled = wasEnabled;
            LogQueue.Flush(TimeSpan.FromSeconds(10));
            DevLog.PathOverride = null;
        }
    }

    private static void HoldTheThread() => Thread.Sleep(150);
}
