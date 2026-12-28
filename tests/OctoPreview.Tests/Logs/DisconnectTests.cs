using System;
using OctoPreview.Logs;
using Xunit;

namespace OctoPreview.Tests.Logs;

/// <summary>
/// Losing the server, in the words the client actually writes.
///
/// The phrases here are not invented: they were counted over a year of one
/// player's gamelogs. The clean close appeared 27 times and the interrupted
/// socket 20, and only the first was being matched - so nearly half of the
/// disconnects this tool exists to shout about went by in silence.
/// </summary>
public sealed class DisconnectTests
{
    private static string Line(string channel, string text) =>
        $"[ 2026.09.12 17:04:11 ] ({channel}) {text}";

    [Theory]
    [InlineData("The connection to the server was closed.")]
    [InlineData("Network communication between your computer and the EVE Online server has been interrupted.")]
    public void TheTwoWaysTheServerGoesAwayAreBothCaught(string text)
    {
        var ev = CombatParser.Parse(Line("info", text), "Fake Pilot 14");

        Assert.NotNull(ev);
        Assert.Equal(EventKind.Disconnect, ev!.Kind);
        Assert.Equal("Fake Pilot 14", ev.Character);
        Assert.Equal(new DateTime(2026, 9, 12, 17, 4, 11), ev.Timestamp);
    }

    [Theory]
    [InlineData("The cluster is not currently accepting connections")]
    [InlineData("Could not connect to the specified address. Odds are that you have not established an internet connection.")]
    [InlineData("The transport has not yet been connected, or authentication was not successful.")]
    [InlineData("You appear to be already in a fleet.")]
    [InlineData("Starting up...(0 sec.)")]
    public void TheOtherConnectionNoisesAreNotDisconnects(string text)
    {
        // All of these happen at the login screen, to somebody who is looking
        // straight at it and does not need telling.
        var ev = CombatParser.Parse(Line("info", text), "Fake Pilot 14");

        Assert.True(ev is null || ev.Kind != EventKind.Disconnect);
    }

    [Fact]
    public void ADisconnectInAnotherChannelIsNotOne()
    {
        Assert.Null(CombatParser.Parse(Line("chat", "The connection to the server was closed."), "Fake Pilot 14"));
    }
}
