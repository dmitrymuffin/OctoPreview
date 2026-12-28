using OctoPreview.Preview;
using Xunit;

namespace OctoPreview.Tests.Preview;

/// <summary>
/// The columns of a compact list: one plan for every line, decided by the
/// list's width and the player's switches, never by what is happening.
/// </summary>
public sealed class CompactColumnsTests
{
    [Theory]
    [InlineData(150)]
    [InlineData(260)]
    [InlineData(400)]
    [InlineData(520)]
    [InlineData(640)]
    public void TheColumnsFillTheLineAndTheNameKeepsItsFloor(double width)
    {
        var plan = CompactColumns.For(width, meterWanted: true, systemWanted: true);

        var used = CompactColumns.Lead + plan.Name + plan.System + plan.Readings + plan.Meter + plan.Stack;
        Assert.True(used <= width - CompactColumns.Chrome + 0.01, $"{used} of {width}");
        Assert.True(plan.Name >= CompactColumns.NameFloor);
    }

    [Fact]
    public void AWideListHasEverything()
    {
        var plan = CompactColumns.For(520, meterWanted: true, systemWanted: true);

        Assert.Equal(CompactColumns.StackWidth, plan.Stack);
        Assert.Equal(CompactColumns.ReadingsWidth, plan.Readings);
        Assert.Equal(CompactColumns.SystemWidth, plan.System);
        Assert.Equal(CompactColumns.MeterWidth, plan.Meter);
    }

    [Fact]
    public void ANarrowListLetsGoOfTheMeterFirstAndKeepsTheStack()
    {
        var plan = CompactColumns.For(260, meterWanted: true, systemWanted: true);

        Assert.Equal(CompactColumns.StackWidth, plan.Stack);
        Assert.Equal(0, plan.Meter);
        Assert.True(plan.Readings > 0);
    }

    [Fact]
    public void TheMeterNeverTakesTheRoomTheSystemCouldNot()
    {
        var plan = CompactColumns.For(340, meterWanted: true, systemWanted: true);

        Assert.Equal(0, plan.System);
        Assert.Equal(0, plan.Meter);
    }

    [Fact]
    public void WhatIsSwitchedOffTakesNoRoom()
    {
        var plan = CompactColumns.For(520, meterWanted: false, systemWanted: false);

        Assert.Equal(0, plan.Meter);
        Assert.Equal(0, plan.System);
        Assert.True(plan.Name > CompactColumns.For(520, true, true).Name);
    }
}
