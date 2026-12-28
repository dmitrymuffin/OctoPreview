using System;
using System.Linq;
using OctoPreview.Diagnostics;
using Xunit;

namespace OctoPreview.Tests.Diagnostics;

/// <summary>
/// The graphics card at its limit (owner 26.11: the clients drop to thirty
/// frames now and then). Readings two seconds apart, as the meter takes them.
/// </summary>
public sealed class GpuLimitTests
{
    private static readonly DateTime T0 = new(2026, 11, 26, 14, 0, 0, DateTimeKind.Utc);

    private static readonly (string, double)[] Clients = { ("Fake Pilot 17", 20), ("Fake Pilot 24", 35) };

    private static string?[] Play(GpuLimit limit, params double[] cards) =>
        cards.Select((card, i) => limit.Note(T0.AddSeconds(2 * i), card, Clients)).ToArray();

    [Fact]
    public void OneHotReadingIsNotALimit()
    {
        var limit = new GpuLimit();
        Assert.All(Play(limit, 60, 99, 70, 60), Assert.Null);
        Assert.Null(limit.Now);
        Assert.Null(limit.Last);
    }

    [Fact]
    public void SixSecondsAtTheLimitStartItOnceAndTheDropEndsIt()
    {
        var limit = new GpuLimit();
        var lines = Play(limit, 97, 100, 98, 99, 96, 60);

        Assert.Null(lines[0]); Assert.Null(lines[1]); Assert.Null(lines[2]);
        Assert.Contains("at its limit", lines[3]);
        Assert.Contains("Fake Pilot 24", lines[3]);
        Assert.Null(lines[4]);
        Assert.Contains("back under", lines[5]);

        Assert.Null(limit.Now);
        Assert.Equal(TimeSpan.FromSeconds(10), limit.Last!.Length);
        Assert.Equal(100, limit.Last.Peak);
        Assert.Equal("Fake Pilot 24", limit.Last.Busiest);
    }

    [Fact]
    public void HoveringAtTheLineIsOneStretch()
    {
        var limit = new GpuLimit();
        var lines = Play(limit, 96, 96, 96, 96, 92, 96, 93, 96, 80);
        Assert.Equal(2, lines.Count(l => l is not null));
        Assert.Equal(TimeSpan.FromSeconds(16), limit.Last!.Length);
    }

    [Theory]
    [InlineData("pid_1234_luid_0x00000000_0x00012A45_phys_0_eng_0_engtype_3D", "luid_0x00000000_0x00012A45")]
    [InlineData("_Total", "")]
    public void AnInstanceNamesItsCard(string instance, string card) =>
        Assert.Equal(card, GpuMeter.CardOf(instance));
}
