using OctoPreview.Clients;
using OctoPreview.Config;
using OctoPreview.Preview;
using Xunit;

namespace OctoPreview.Tests.Preview;

/// <summary>
/// "Own size" means the player asked for this preview to be a size of its own.
/// Nudging the wheel and nudging it back is not asking for anything.
///
/// It used to be: the wheel wrote a number every notch, so a preview returned
/// to exactly the global size kept the tag and stayed pinned to a number that
/// merely happened to match - and the next change of the global dial moved
/// every other preview and left that one behind.
/// </summary>
public sealed class OwnSizeTests
{
    private static PreviewManager Manager(AppConfig config) =>
        new(config, new ClientTracker(config));

    [Fact]
    public void AWheelTurnedAwayAndBackLeavesNoSizeOfItsOwn()
    {
        var config = new AppConfig { Preview = { Scale = 25 } };
        using var previews = Manager(config);

        previews.SetClientScale("Fake Pilot 14", 30);
        Assert.True(previews.HasClientScale("Fake Pilot 14"));
        Assert.Equal(30, previews.EffectiveScale("Fake Pilot 14"));

        previews.SetClientScale("Fake Pilot 14", 25);
        Assert.False(previews.HasClientScale("Fake Pilot 14"));
        Assert.Equal(25, previews.EffectiveScale("Fake Pilot 14"));

        // And it follows the global dial again, which is the part that matters:
        // a pilot pinned to 25 would have stayed at 25 here.
        config.Preview.Scale = 60;
        Assert.Equal(60, previews.EffectiveScale("Fake Pilot 14"));
    }

    [Fact]
    public void ASizeThatIsNotTheGlobalOneIsStillTheirOwn()
    {
        var config = new AppConfig { Preview = { Scale = 25 } };
        using var previews = Manager(config);

        previews.SetClientScale("Fake Pilot 14", 40);

        Assert.True(previews.HasClientScale("Fake Pilot 14"));
        Assert.Equal(40, previews.EffectiveScale("Fake Pilot 14"));

        config.Preview.Scale = 60;
        Assert.Equal(40, previews.EffectiveScale("Fake Pilot 14"));
    }

    [Fact]
    public void AskingForNoSizeOfTheirOwnStillWorks()
    {
        var config = new AppConfig { Preview = { Scale = 25 } };
        using var previews = Manager(config);

        previews.SetClientScale("Fake Pilot 14", 40);
        previews.SetClientScale("Fake Pilot 14", null);

        Assert.False(previews.HasClientScale("Fake Pilot 14"));
    }
}
