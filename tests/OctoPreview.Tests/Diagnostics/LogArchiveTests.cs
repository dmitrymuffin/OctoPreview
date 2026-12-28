using System;
using System.IO;
using System.Linq;
using OctoPreview.Diagnostics;
using Xunit;

namespace OctoPreview.Tests.Diagnostics;

/// <summary>
/// The logs of the last three days: the file a log would have deleted is moved
/// into the history folder under its name and the time it was last written,
/// and the folder lets go of what is older than three days or too much.
/// </summary>
public sealed class LogArchiveTests
{
    [Fact]
    public void TheOldFileIsKeptUnderItsLogsNameAndTime()
    {
        using var dir = new TempFolder("octo-archive");
        var history = Path.Combine(dir.Path, "history");
        var old = dir.File("dev.log.old");
        File.WriteAllText(old, "the fight at half past two");
        File.SetLastWriteTime(old, new DateTime(2026, 11, 1, 2, 24, 0));

        LogArchive.Take(old, history, now: new DateTime(2026, 11, 1, 18, 0, 0));

        Assert.False(File.Exists(old));
        var kept = Path.Combine(history, "dev 2026-11-01 02-24-00.log");
        Assert.Equal("the fight at half past two", File.ReadAllText(kept));

        // A second file with the same time does not overwrite the first.
        File.WriteAllText(old, "another");
        File.SetLastWriteTime(old, new DateTime(2026, 11, 1, 2, 24, 0));
        LogArchive.Take(old, history, now: new DateTime(2026, 11, 1, 18, 0, 0));
        Assert.Equal("another", File.ReadAllText(Path.Combine(history, "dev 2026-11-01 02-24-00 (2).log")));

        // Nothing there: nothing happens.
        LogArchive.Take(dir.File("events.log.old"), history);
        Assert.Equal(2, Directory.GetFiles(history).Length);
    }

    [Fact]
    public void OlderThanThreeDaysAndOverTheCapGoOldestFirst()
    {
        using var dir = new TempFolder("octo-archive-prune");
        var now = new DateTime(2026, 11, 4, 12, 0, 0);
        string Made(string name, double hoursAgo, int bytes)
        {
            var path = dir.File(name);
            File.WriteAllBytes(path, new byte[bytes]);
            File.SetLastWriteTime(path, now.AddHours(-hoursAgo));
            return path;
        }

        var fresh = Made("dev a.log", 1, 100);
        var day = Made("dev b.log", 30, 100);
        var nearly = Made("dev c.log", 71, 100);
        var stale = Made("dev d.log", 73, 100);

        LogArchive.Prune(dir.Path, now);
        Assert.True(File.Exists(fresh) && File.Exists(day) && File.Exists(nearly));
        Assert.False(File.Exists(stale));

        LogArchive.Prune(dir.Path, now, maxBytes: 250);                 // room for two: the newest stay
        Assert.Equal(new[] { "dev a.log", "dev b.log" }, Directory.GetFiles(dir.Path).Select(Path.GetFileName).OrderBy(n => n));
    }
}
