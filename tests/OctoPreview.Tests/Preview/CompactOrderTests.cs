using System.Collections.Generic;
using OctoPreview.Preview;
using Xunit;

namespace OctoPreview.Tests.Preview;

/// <summary>
/// Dragging lines sets the rotation's order. A list shows only who is in the
/// game; the ones who are not keep their turn where it was.
/// </summary>
public sealed class CompactOrderTests
{
    [Fact]
    public void TheDraggedOrderBecomesTheRotation()
    {
        var members = new List<string> { "1", "2", "3", "4", "5" };

        Assert.Equal(new[] { "3", "1", "2", "4", "5" }, CompactOrder.Apply(members, new[] { "3", "1", "2", "4", "5" }));
    }

    [Fact]
    public void WhoIsNotLoggedInKeepsTheirPlace()
    {
        // 2 and 4 are not in the game tonight; 5 was dragged to the top of the three shown.
        var members = new List<string> { "1", "2", "3", "4", "5" };

        Assert.Equal(new[] { "5", "2", "1", "4", "3" }, CompactOrder.Apply(members, new[] { "5", "1", "3" }));
    }

    [Fact]
    public void APilotTheGroupDoesNotHoldIsNotAdded()
    {
        var members = new List<string> { "1", "2", "3" };

        Assert.Equal(new[] { "2", "1", "3" }, CompactOrder.Apply(members, new[] { "2", "Stranger", "1", "3" }));
    }

    [Fact]
    public void NamesAreMatchedWithoutCaseAndKeptInTheGroupsSpelling()
    {
        var members = new List<string> { "Fake Pilot 24", "Fake Pilot 13" };

        Assert.Equal(new[] { "Fake Pilot 13", "Fake Pilot 24" },
                     CompactOrder.Apply(members, new[] { "fake pilot 13", "fake pilot 24" }));
    }
}
