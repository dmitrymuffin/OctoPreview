using System;
using System.Diagnostics;
using System.IO;
using OctoPreview.Diagnostics;
using Xunit;
using Xunit.Abstractions;

namespace OctoPreview.Tests.Diagnostics;

/// <summary>
/// What a line of the dev log costs the thread that writes it - the window's
/// thread, most of the time - and that the log thread keeps up with a fight's
/// worth of them. Measured, not assumed: a tool that lags because it is busy
/// describing itself is worse than one that says nothing.
/// </summary>
[Collection("dev log")]
public sealed class LogCostTests
{
    private readonly ITestOutputHelper _out;
    public LogCostTests(ITestOutputHelper output) => _out = output;

    [Fact]
    public void ALineCostsTheCallerAFewMicrosecondsAndTheDiskKeepsUp()
    {
        using var dir = new TempFolder("octo-logcost");
        var wasEnabled = DevLog.Enabled;
        DevLog.PathOverride = dir.File("dev.log");
        DevLog.Enabled = true;

        try
        {
            const int Lines = 100_000;

            // Warm: the first call pays for the JIT and the log thread starting.
            for (var i = 0; i < 1000; i++) DevLog.Note("bench", "warm " + i);
            LogQueue.Flush(TimeSpan.FromSeconds(10));

            var caller = Stopwatch.StartNew();
            for (var i = 0; i < Lines; i++)
                DevLog.Note("switch", $"#{i} SwitchToThisWindow + AttachThreadInput target=A066A was=80708 LANDED tries=0 5ms");
            caller.Stop();

            var disk = Stopwatch.StartNew();
            Assert.True(LogQueue.Flush(TimeSpan.FromSeconds(30)), "the log thread did not catch up");
            disk.Stop();

            var perLine = caller.Elapsed.TotalMilliseconds * 1000 / Lines;
            _out.WriteLine($"caller: {perLine:0.00} us per line; the rest on disk in {disk.ElapsedMilliseconds} ms; file {new FileInfo(DevLog.LogPath).Length / 1024} KB");

            // A rotation on a fast hand is a dozen lines a second, a fight a
            // few hundred: at this cost both are a rounding error of a frame.
            Assert.True(perLine < 5, $"{perLine:0.00} us per line on the caller's thread");
            Assert.True(new FileInfo(DevLog.LogPath).Length > Lines * 50L, "lines went missing");
        }
        finally
        {
            DevLog.Enabled = wasEnabled;
            LogQueue.Flush(TimeSpan.FromSeconds(10));
            DevLog.PathOverride = null;
        }
    }
}
