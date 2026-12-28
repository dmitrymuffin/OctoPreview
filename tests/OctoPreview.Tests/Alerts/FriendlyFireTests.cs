using OctoPreview.Alerts;
using Xunit;

namespace OctoPreview.Tests.Alerts;

/// <summary>
/// Reading the pilot out of a combat-line actor, so damage from the player's
/// own alt - a smartbomb fleet splashing its neighbours while farming - can be
/// told apart from a gank. Both land on the "from a capsuleer" branch; only the
/// roster can separate them, and it needs a clean name to look up.
/// </summary>
public sealed class FriendlyFireTests
{
    [Theory]
    [InlineData("Fake Pilot 37[FAKE2](Megathron)", "Fake Pilot 37")]                 // damage line
    [InlineData("Nighthawk = Fake Pilot 39 [FAKE6] =", "Fake Pilot 39")]            // capacitor warfare
    [InlineData("Some Pilot [CORP] <ALLY> (Loki)", "Some Pilot")]         // alliance ticker allowed for
    public void ThePilotIsTheNameBeforeTheBracket(string actor, string expected)
    {
        Assert.Equal(expected, AlertEngine.PilotNameOf(actor));
    }

    [Theory]
    [InlineData("Sleepless Sentinel")]   // a rat: bare name, no pilot to take
    [InlineData("")]
    [InlineData(null)]
    public void ARatOrNothingGivesNoName(string? actor)
    {
        Assert.Equal("", AlertEngine.PilotNameOf(actor));
    }
}
