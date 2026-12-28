using System.Linq;
using OctoPreview.Config;
using Xunit;

namespace OctoPreview.Tests.Config;

/// <summary>
/// A rotation and the setup that claims it.
///
/// A group lives in one global list and is switched on per profile. That is
/// deliberate - the same rotation is wanted in roaming and not in mining - but
/// it means a group no profile claims has no hotkeys at all, and nothing on
/// the groups tab says so.
/// </summary>
public sealed class GroupTests
{
    [Fact]
    public void ANewGroupIsClaimedByTheProfileInForce()
    {
        using var dir = new TempFolder("octo-groups");
        var c = AppConfig.Load(dir.File("config.json"));

        var group = c.AddCharacterGroup("dps");

        Assert.Contains(group, c.CharacterGroups);

        // Without this the player fills the group with pilots, binds Mouse4 to
        // it, presses Mouse4 and nothing happens - and the fix lives on a tab
        // they had no reason to open.
        Assert.True(c.Active.Uses(group));
    }

    [Fact]
    public void ItIsClaimedByTheProfileInForceAndNotByTheOthers()
    {
        using var dir = new TempFolder("octo-groups");
        var c = AppConfig.Load(dir.File("config.json"));
        var mining = c.AddProfile("Mining");
        c.SwitchTo(mining.Id);

        var group = c.AddCharacterGroup("dps");

        Assert.True(mining.Uses(group));
        Assert.False(c.Profiles[0].Uses(group));
    }

    [Fact]
    public void ItSurvivesASaveAndAReload()
    {
        using var dir = new TempFolder("octo-groups");
        var path = dir.File("config.json");

        var c = AppConfig.Load(path);
        var group = c.AddCharacterGroup("dps");
        group.Next = "Alt+F1";
        c.Save(path);

        var loaded = AppConfig.Load(path);
        Assert.Single(loaded.CharacterGroups);
        Assert.True(loaded.Active.Uses(loaded.CharacterGroups[0]));
        Assert.Equal("Alt+F1", loaded.CharacterGroups[0].Next);
    }

    [Fact]
    public void EachNewGroupGetsAnIdOfItsOwn()
    {
        using var dir = new TempFolder("octo-groups");
        var c = AppConfig.Load(dir.File("config.json"));

        var ids = Enumerable.Range(1, 3).Select(i => c.AddCharacterGroup("g" + i).Id).ToArray();

        Assert.Equal(3, ids.Distinct().Count());
        Assert.All(ids, id => Assert.NotEmpty(id));
        Assert.Equal(3, c.Active.Groups.Count);
    }
}
