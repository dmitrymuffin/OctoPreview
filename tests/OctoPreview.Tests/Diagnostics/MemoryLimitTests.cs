using System;
using System.Linq;
using OctoPreview.Diagnostics;
using Xunit;

namespace OctoPreview.Tests.Diagnostics;

/// <summary>
/// Memory close to all Windows can hand out: a light warning (owner 06.12).
/// The figures are the owner's desk that evening - 31.1 GB of RAM, a page file
/// set by hand to 16-32 GB, seven clients committing 30 GB between them.
/// </summary>
public sealed class MemoryLimitTests
{
    private const double Ram = 31_846;                     // 31.1 GB
    private static readonly DateTime T0 = new(2026, 12, 6, 14, 0, 0, DateTimeKind.Utc);

    private static string?[] Play(MemoryLimit limit, double ceiling, params double[] commits) =>
        commits.Select((c, i) => limit.Note(T0.AddSeconds(10 * i), c, ceiling)).ToArray();

    [Fact]
    public void APageFileSetByHandCountsAtItsLargest() =>
        Assert.Equal(Ram + 32_768, MemoryLimit.Ceiling(new[] { @"c:\pagefile.sys 16384 32768" }, Ram, 52_429));

    [Theory]
    [InlineData(@"?:\pagefile.sys")]
    [InlineData(@"c:\pagefile.sys 0 0")]
    [InlineData(@"c:\pagefile.sys")]
    public void APageFileWindowsSizesMayReachThreeTimesTheRam(string entry) =>
        Assert.Equal(4 * Ram, MemoryLimit.Ceiling(new[] { entry }, Ram, 40_000));

    [Fact]
    public void NoPageFileLeavesTheRam() =>
        Assert.Equal(Ram, MemoryLimit.Ceiling(Array.Empty<string>(), Ram, Ram));

    [Fact]
    public void TheCeilingIsNeverBelowTheLimitWindowsReportsNow() =>
        Assert.Equal(70_000, MemoryLimit.Ceiling(new[] { @"c:\pagefile.sys 1024 2048" }, Ram, 70_000));

    [Fact]
    public void TheOwnersEveningWasNoWarning()
    {
        // 48.3 GB committed, 94% of the limit Windows reported then - but the
        // page file could still grow to 32 GB, so 77% of what can be had.
        var limit = new MemoryLimit();
        var ceiling = MemoryLimit.Ceiling(new[] { @"c:\pagefile.sys 16384 32768" }, Ram, 52_429);
        Assert.All(Play(limit, ceiling, 49_459, 49_459, 49_459, 49_459, 49_459), Assert.Null);
        Assert.Null(limit.Now);
    }

    [Fact]
    public void HalfAMinuteNearTheCeilingStartsItOnceAndTheDropEndsIt()
    {
        var limit = new MemoryLimit();
        var lines = Play(limit, 64_614, 59_000, 59_500, 60_000, 60_500, 61_000, 61_000, 50_000);

        Assert.All(lines.Take(3), Assert.Null);
        Assert.Contains("running low", lines[3]);
        Assert.Null(lines[4]); Assert.Null(lines[5]);
        Assert.Contains("back under", lines[6]);
        Assert.Null(limit.Now);
    }

    [Fact]
    public void WhileItLastsTheStatusHasIt()
    {
        var limit = new MemoryLimit();
        Play(limit, 64_614, 60_000, 60_000, 60_000, 61_000);
        Assert.Equal(61_000, limit.Now!.PeakMb);
        Assert.Equal(TimeSpan.FromSeconds(30), limit.Now.Length);
    }

    [Fact]
    public void HoveringAtTheLineIsOneStretch()
    {
        var limit = new MemoryLimit();
        // 90% starts it, and only under 85% ends it.
        var lines = Play(limit, 10_000, 9_100, 9_100, 9_100, 9_100, 8_700, 9_100, 8_600, 9_000, 8_000);
        Assert.Equal(2, lines.Count(l => l is not null));
    }

    [Fact]
    public void AnUnknownCeilingSaysNothing()
    {
        var limit = new MemoryLimit();
        Assert.All(Play(limit, 0, 9_999, 9_999, 9_999, 9_999, 9_999), Assert.Null);
    }
}
