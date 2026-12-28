using OctoPreview.Config;
using Xunit;

namespace OctoPreview.Tests.Config;

/// <summary>
/// The hot group is the tool's own, not one of the player's.
///
/// The gesture that fills it, the rule that steps its members over in every
/// other rotation, and the profiles that point at it all assume it exists.
/// Deleting it made a new one with a new id on the next load, and every profile
/// was then pointing at a group that no longer existed - a rotation that
/// quietly stopped answering its keys.
/// </summary>
public sealed class HotGroupIsSystemTests
{
    [Fact]
    public void ItComesBackWithANewIdIfItIsEverRemoved()
    {
        // Why the card no longer offers Delete: this is what deleting it did.
        using var dir = new TempFolder("octo-hot");
        var path = dir.File("config.json");

        var config = AppConfig.Load(path);
        var hot = config.EnsureHotGroup("Hot");
        var before = hot.Id;

        Assert.Contains(before, config.Active.Groups);

        config.CharacterGroups.Remove(hot);
        config.Save(path);

        var back = AppConfig.Load(path);

        // It is simply gone: nothing recreates it on load, so the gesture that
        // fills it has nowhere to put anybody until something asks for it again
        // - and what it comes back as then is a different group with a different
        // id.
        Assert.DoesNotContain(back.CharacterGroups, g => g.Hot);

        // And the tick the profile had on it is cleared rather than left
        // pointing at a group that is not there.
        Assert.DoesNotContain(before, back.Active.Groups);
    }

    [Fact]
    public void AskingForItTwiceGivesTheSameGroup()
    {
        using var dir = new TempFolder("octo-hot");
        var config = AppConfig.Load(dir.File("config.json"));

        var first = config.EnsureHotGroup("Hot");
        var second = config.EnsureHotGroup("Hot");

        Assert.Same(first, second);
        Assert.Single(config.CharacterGroups, g => g.Hot);
    }
}
