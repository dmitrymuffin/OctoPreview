using System.IO;
using System.Linq;
using OctoPreview.Config;
using Xunit;

namespace OctoPreview.Tests.Config;

/// <summary>
/// A group no longer has an on/off of its own: whether it works is whether the
/// profile in force uses it. These hold down the move from the old switch to
/// the new one, and the few things that now belong to a profile rather than to
/// the whole tool.
/// </summary>
public sealed class GroupInProfileTests
{
    [Fact]
    public void AGroupThatWasSwitchedOffLeavesEveryProfileAndIsOnAgain()
    {
        using var dir = new TempFolder("octo-enabled");
        var path = dir.File("config.json");

        var c = AppConfig.Load(path);
        var dps = c.AddCharacterGroup("DPS");
        var logi = c.AddCharacterGroup("Logi");
        var roam = c.AddProfile("Roam");
        Assert.True(roam.Uses(logi));
        logi.Enabled = false;
        c.Save(path);

        var back = AppConfig.Load(path);
        var loadedLogi = back.CharacterGroups.Single(g => g.Name == "Logi");
        var loadedDps = back.CharacterGroups.Single(g => g.Name == "DPS");

        Assert.True(loadedLogi.Enabled);
        Assert.All(back.Profiles, p => Assert.False(p.Uses(loadedLogi)));
        Assert.All(back.Profiles, p => Assert.True(p.Uses(loadedDps)));
        Assert.Contains(loadedLogi, back.CharacterGroups);           // the group itself stays
        Assert.Equal(dps.Id, loadedDps.Id);
    }

    [Fact]
    public void TheSwitchBesideAGroupKeepsTheGroupsOwnOrderInTheProfile()
    {
        var c = new AppConfig();
        var a = c.AddCharacterGroup("A");
        var b = c.AddCharacterGroup("B");
        var hot = c.EnsureHotGroup("Hot");

        c.SetGroupInProfile(c.Active, a, false);
        Assert.False(c.Active.Uses(a));

        c.SetGroupInProfile(c.Active, a, true);
        Assert.Equal(new[] { a.Id, b.Id, hot.Id }, c.Active.Groups.ToArray());
    }

    [Fact]
    public void AHotGroupTakenOutOfTheProfileStaysOutAtTheNextStartButTheGestureBringsItBack()
    {
        var c = new AppConfig();
        var hot = c.EnsureHotGroup("Hot");
        c.SetGroupInProfile(c.Active, hot, false);

        c.EnsureHotGroup("Hot", adopt: false);         // what the start of a session does
        Assert.False(c.Active.Uses(hot));

        c.EnsureHotGroup("Hot");                       // what the gesture does
        Assert.True(c.Active.Uses(hot));
    }

    [Fact]
    public void AHotGroupOutOfTheProfileMutesNobody()
    {
        var c = new AppConfig();
        var dps = new HotkeyGroup { Name = "dps", Members = { "A", "B" } };
        c.CharacterGroups.Add(dps);
        c.Active.Groups.Add(dps.Id);

        var hot = c.EnsureHotGroup("Hot");
        hot.Members.Add("A");
        c.ReconcileHotGroup();
        Assert.True(dps.IsSkipped("A"));

        c.SetGroupInProfile(c.Active, hot, false);
        Assert.True(c.ReconcileHotGroup());
        Assert.False(dps.IsSkipped("A"));
    }

    [Fact]
    public void WhereNewPreviewsGoIsEachProfilesOwn()
    {
        using var dir = new TempFolder("octo-stack");
        var path = dir.File("config.json");

        var c = AppConfig.Load(path);
        c.Preview.NewPreviewAnchor = PreviewAnchor.BottomRight;
        c.Preview.NewPreviewFlow = PreviewFlow.Column;

        var roam = c.AddProfile("Roam");              // a copy starts where its source stood
        c.SwitchTo(roam.Id);
        Assert.Equal(PreviewAnchor.BottomRight, c.Preview.NewPreviewAnchor);

        c.Preview.NewPreviewAnchor = PreviewAnchor.TopLeft;
        c.Preview.NewPreviewFlow = PreviewFlow.Row;

        c.SwitchTo(c.Profiles[0].Id);
        Assert.Equal(PreviewAnchor.BottomRight, c.Preview.NewPreviewAnchor);
        Assert.Equal(PreviewFlow.Column, c.Preview.NewPreviewFlow);

        c.Save(path);
        var back = AppConfig.Load(path);
        back.SwitchTo(back.Profiles.Single(p => p.Name == "Roam").Id);
        Assert.Equal(PreviewAnchor.TopLeft, back.Preview.NewPreviewAnchor);
        Assert.Equal(PreviewFlow.Row, back.Preview.NewPreviewFlow);
    }

    [Fact]
    public void AProfileThatIsNotInForceCanBeDuplicatedWithoutSwitching()
    {
        var c = new AppConfig();
        var roam = c.AddProfile("Roam");
        roam.Scale = 33;
        roam.Placements["Alpha"] = new PreviewPlacement { Label = "scout" };

        var copy = c.CopyProfile(roam, "Roam 2");

        Assert.NotSame(roam, c.Active);
        Assert.NotSame(copy, c.Active);
        Assert.Equal(33, copy.Scale);
        Assert.Equal("scout", copy.Placements["Alpha"].Label);
        Assert.NotSame(roam.Placements["Alpha"], copy.Placements["Alpha"]);
    }
}
