using OctoPreview.Diagnostics;
using Xunit;

namespace OctoPreview.Tests.Diagnostics;

/// <summary>
/// A switch that does nothing because the client outranks the tool is the one
/// stuck cause with a name and a remedy. The decision is pure - given whether the
/// tool is elevated and the integrity of each client - so it can be pinned down
/// here without a second process to launch above the test.
/// </summary>
public sealed class ElevationTests
{
    [Fact]
    public void AMediumToolIsBlockedByAHighClient()
    {
        Assert.True(Elevation.Blocks(toolElevated: false, new[] { "medium", "high", "medium" }));
    }

    [Fact]
    public void AMediumToolAmongMediumClientsIsFine()
    {
        Assert.False(Elevation.Blocks(toolElevated: false, new[] { "medium", "medium" }));
    }

    [Fact]
    public void AnElevatedToolIsNeverBlockedThisWay()
    {
        Assert.False(Elevation.Blocks(toolElevated: true, new[] { "high", "system" }));
    }

    [Theory]
    [InlineData("high")]
    [InlineData("system")]
    [InlineData("denied")]
    public void EveryLevelAboveMediumCounts(string level)
    {
        Assert.True(Elevation.Blocks(toolElevated: false, new[] { level }));
    }

    [Fact]
    public void NoClientsMeansNothingToBlockOn()
    {
        Assert.False(Elevation.Blocks(toolElevated: false, System.Array.Empty<string>()));
    }
}
