using System;
using System.IO;
using OctoPreview.Diagnostics;
using Xunit;

namespace OctoPreview.Tests.Diagnostics;

/// <summary>
/// The log thread writes what it was handed, in the order it was handed it,
/// and a flush waits for the last of it.
/// </summary>
public sealed class LogQueueTests
{
    [Fact]
    public void LinesLandInOrderAndAFlushWaitsForThem()
    {
        using var dir = new TempFolder("octo-logq");
        var path = dir.File("a.log");

        for (var i = 1; i <= 200; i++)
        {
            var line = "line " + i;
            LogQueue.Post(() => File.AppendAllText(path, line + Environment.NewLine));
        }

        Assert.True(LogQueue.Flush(TimeSpan.FromSeconds(10)));

        var lines = File.ReadAllLines(path);
        Assert.Equal(200, lines.Length);
        Assert.Equal("line 1", lines[0]);
        Assert.Equal("line 200", lines[^1]);
    }

    [Fact]
    public void AWriteThatThrowsDoesNotStopTheOnesAfterIt()
    {
        using var dir = new TempFolder("octo-logq");
        var path = dir.File("b.log");

        LogQueue.Post(() => throw new IOException("disk on fire"));
        LogQueue.Post(() => File.WriteAllText(path, "after"));

        Assert.True(LogQueue.Flush(TimeSpan.FromSeconds(10)));
        Assert.Equal("after", File.ReadAllText(path));
    }
}
