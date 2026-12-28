using System;
using System.Linq;
using OctoPreview.Diagnostics;
using Xunit;

namespace OctoPreview.Tests.Diagnostics;

/// <summary>
/// The resource log names the client: under the totals, a line for each one
/// with its share of the processor and the cores' worth, its memory and its
/// share of the card - so a client choking in a fight shows as itself.
/// </summary>
public sealed class ResourceLogTests
{
    private static ResourceMeter.Sample Reading(bool gpu = true) => new(
        new DateTime(2026, 11, 1, 2, 21, 0, DateTimeKind.Local).ToUniversalTime(),
        0.5, 90, 140, 20, 2, 1.2, 51, 2, 31.4, 6434, 6698, 0,
        OwnGpu: 0.5, DwmGpu: 0.6, EveGpu: 59, GpuKnown: gpu,
        PerClient: new[]
        {
            new ResourceMeter.ClientSample("Fake Pilot 17", 23356, 8.4, 1.01, 3410, 41.2, Minimised: false, Front: false, CommitMb: 4380),
            new ResourceMeter.ClientSample("Fake Pilot 24", 9312, 3.1, 0.37, 3024, 17.9, Minimised: false, Front: true, CommitMb: 4529),
        },
        EveCommitMb: 8909, RamUsedMb: 22118, CommitMb: 49459, CommitLimitMb: 52429, CommitCeilingMb: 64614);

    [Fact]
    public void EachClientHasItsOwnLineUnderTheTotals()
    {
        var lines = ResourceMeter.Lines(Reading()).Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(3, lines.Length);
        Assert.StartsWith("2026-11-01 02:21:00", lines[0]);
        Assert.Matches(@"^\s+> Fake Pilot 17\s+cpu%\s+8[.,]4\s+cores\s+1[.,]01\s+MB\s+3410\s+commit\s+4380\s+gpu%\s+41[.,]2$", lines[1]);
        Assert.Matches(@"^\s+> Fake Pilot 24\s+cpu%\s+3[.,]1\s+cores\s+0[.,]37\s+MB\s+3024\s+commit\s+4529\s+gpu%\s+17[.,]9\s+front$", lines[2]);
        Assert.Equal(lines[1].IndexOf("cpu%", StringComparison.Ordinal), lines[2].IndexOf("cpu%", StringComparison.Ordinal));   // columns line up
    }

    /// <summary>
    /// The memory the clients asked for, and the machine's: the memory column
    /// alone made seven clients look like 7.5 GB when they held 30 (06.12).
    /// New columns go at the end, so a reader of older files still lines up.
    /// </summary>
    [Fact]
    public void TheTotalsEndWithWhatWasAskedForAndWhatCanBeHandedOut()
    {
        var totals = ResourceMeter.Lines(Reading()).Split(Environment.NewLine)[0];
        Assert.Matches(@"\s8909\s+22118\s+49459\s+52429\s+64614$", totals);
    }

    [Fact]
    public void WithoutTheCardsCountersTheClientsSayDash()
    {
        var lines = ResourceMeter.Lines(Reading(gpu: false)).Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.All(lines.Skip(1), line => Assert.Matches(@"gpu%\s+-", line));
    }
}
