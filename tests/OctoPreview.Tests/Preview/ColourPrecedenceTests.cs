using OctoPreview.Config;
using OctoPreview.Preview;
using Xunit;

namespace OctoPreview.Tests.Preview;

/// <summary>
/// Which colour a preview actually wears, when three places can name one.
///
/// The order nobody has to be told: the pilot's own beats the group's, the
/// group's beats the global. The order somebody does have to be told, and so
/// it is a tick on the group rather than a rule in a manual: a group may be
/// set to beat its members' own colours, for "tonight these six are one fleet".
/// </summary>
public sealed class ColourPrecedenceTests
{
    private const string Yellow = "#FFFFD54A";
    private const string Green  = "#FF4ADE80";
    private const string Red    = "#FFEB5050";

    private static (AppConfig Config, FrameColours Colours, HotkeyGroup Group) Fixture()
    {
        var config = new AppConfig();
        config.Preview.FrameColour = Red;

        var group = new HotkeyGroup { Name = "Logi", Colour = Yellow };
        group.Members.Add("Fake Pilot 14");
        config.CharacterGroups.Add(group);

        return (config, new FrameColours(config), group);
    }

    [Fact]
    public void APilotsOwnColourBeatsTheGroupAndTheGroupBeatsTheGlobal()
    {
        var (config, colours, _) = Fixture();

        // In the group, nothing of their own: the group dresses them.
        Assert.Equal(ColourText.Parse(Yellow), colours.FrameFor("Fake Pilot 14"));

        // Outside every group: the global one.
        Assert.Equal(ColourText.Parse(Red), colours.FrameFor("Stranger"));

        // Their own: theirs.
        config.ClientFrameColours["Fake Pilot 14"] = Green;
        Assert.Equal(ColourText.Parse(Green), colours.FrameFor("Fake Pilot 14"));
        Assert.Equal(ColourText.Parse(Green), colours.OwnFrame("Fake Pilot 14"));
        Assert.Null(colours.OwnFrame("Stranger"));
    }

    [Fact]
    public void ATickedGroupBeatsThePilotsOwnColourAndGivesItBackAfterwards()
    {
        var (config, colours, group) = Fixture();

        config.ClientFrameColours["Fake Pilot 14"] = Green;
        Assert.Null(colours.BackdropForcedBy("Fake Pilot 14"));

        group.ColourOverridesMembers = true;
        Assert.Equal(ColourText.Parse(Yellow), colours.FrameFor("Fake Pilot 14"));
        Assert.Same(group, colours.BackdropForcedBy("Fake Pilot 14"));

        // Nothing was repainted or lost - the personal colour is still there.
        Assert.Equal(Green, config.ClientFrameColours["Fake Pilot 14"]);

        group.ColourOverridesMembers = false;
        Assert.Equal(ColourText.Parse(Green), colours.FrameFor("Fake Pilot 14"));
    }

    [Fact]
    public void BetweenTwoTickedGroupsTheFirstInTheListWins()
    {
        var (config, colours, first) = Fixture();
        first.ColourOverridesMembers = true;

        var second = new HotkeyGroup { Name = "Fleet", Colour = Green, ColourOverridesMembers = true };
        second.Members.Add("Fake Pilot 14");
        config.CharacterGroups.Add(second);

        Assert.Same(first, colours.BackdropForcedBy("Fake Pilot 14"));
        Assert.Equal(ColourText.Parse(Yellow), colours.FrameFor("Fake Pilot 14"));
    }

    [Fact]
    public void ATickedGroupWithNoColourOfItsOwnForcesNothing()
    {
        var (config, colours, group) = Fixture();
        group.Colour = "";
        group.ColourOverridesMembers = true;
        config.ClientFrameColours["Fake Pilot 14"] = Green;

        Assert.Null(colours.BackdropForcedBy("Fake Pilot 14"));
        Assert.Equal(ColourText.Parse(Green), colours.FrameFor("Fake Pilot 14"));
    }

    [Fact]
    public void TheSettingsPageIsToldWhereAnInheritedColourComesFrom()
    {
        var (config, colours, group) = Fixture();

        var (colour, from) = colours.InheritedFrame("Fake Pilot 14");
        Assert.Equal(ColourText.Parse(Yellow), colour);
        Assert.Same(group, from);

        var (global, nobody) = colours.InheritedFrame("Stranger");
        Assert.Equal(ColourText.Parse(Red), global);
        Assert.Null(nobody);

        // The active frame resolves the same way, from its own three settings.
        config.Preview.ActiveColour = Green;
        Assert.Equal(ColourText.Parse(Green), colours.ActiveFor("Stranger"));
    }

    [Fact]
    public void AColourIsWrittenAsItIsReadAndABadStringIsNoColour()
    {
        Assert.Equal(Yellow, ColourText.Describe(ColourText.Parse(Yellow)));
        Assert.Equal("", ColourText.Describe(null));
        Assert.Null(ColourText.Parse(""));
        Assert.Null(ColourText.Parse("not a colour"));
    }
}
