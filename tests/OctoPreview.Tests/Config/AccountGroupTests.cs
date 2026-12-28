using System;
using System.Linq;
using OctoPreview.Clients;
using OctoPreview.Config;
using Xunit;

namespace OctoPreview.Tests.Config;

public sealed class AccountGroupTests
{
    [Fact]
    public void AnAccountJoinsAGroupAsItselfInThePlaceOfItsPilotsAndKeepsTheirLayouts()
    {
        using var dir = new TempFolder("octo-account-group");
        var path = dir.File("config.json");
        var config = AppConfig.Load(path);
        var group = config.AddCharacterGroup("Prime");
        group.Members.AddRange(new[] { "Alpha", "Unknown", "Beta" });
        group.SetHotkey("Alpha", "F8");
        config.ClientSettings.Names["1"] = "Alpha";
        config.ClientSettings.Names["2"] = "Beta";
        config.ClientSettings.AccountOf["1"] = "42";
        config.ClientSettings.Sightings["2"] = new() { ["42"] = 3 };
        config.Placements["Alpha"] = new() { Left = 15, Positioned = true, Scale = 24 };
        config.Placements["Beta"] = new() { Left = 45, Positioned = true, Scale = 31 };

        var account = Assert.IsType<string>(config.AccountKey("Alpha"));
        config.SeedAccountPlacement(account, config.Placements["Beta"]);

        // The account dropped at the end: it takes its first pilot's place and key; its pilots go.
        Assert.Equal(new[] { account }, config.JoinMembers(group, new[] { account }, group.Members.Count));
        config.Save();

        config = AppConfig.Load(path);
        group = Assert.Single(config.CharacterGroups);
        Assert.Equal(new[] { account, "Unknown" }, group.Members);
        Assert.Equal("F8", group.HotkeyFor(account));
        Assert.Null(group.HotkeyFor("Alpha"));

        // Standing in a group in force, the account's preview settings are its pilots'.
        Assert.Same(config.SavedGeometry("Alpha"), config.SavedGeometry("Beta"));
        Assert.Equal(45, config.SavedGeometry("Alpha")!.Left);
        Assert.Equal(31, config.SavedGeometry("Alpha")!.Scale);
        Assert.Equal(15, config.Placements["Alpha"].Left);

        // A pilot of an account the group holds is not put in beside it - one window, one place.
        Assert.Empty(config.JoinMembers(group, new[] { "Alpha" }, 0));
        Assert.Equal(new[] { account, "Unknown" }, group.Members);

        // Out of every group, the pilots wear their own settings again.
        group.Members.Remove(account);
        Assert.Equal(15, config.SavedGeometry("Alpha")!.Left);
    }

    /// <summary>
    /// 02.12, a tester: the previews page and the roll asked whose account a pilot is
    /// on thousands of times a second, and each answer weighed every pair of
    /// pilots ever seen together. One pass now asks each pilot once - and must
    /// still see what the player changes in it, and nothing outside it.
    /// </summary>
    [Fact]
    public void OnePassRemembersEachPilotsAccountButSeesALinkMadeInIt()
    {
        using var dir = new TempFolder("octo-account-remember");
        var config = AppConfig.Load(dir.File("config.json"));
        config.ClientSettings.Names["1"] = "Alpha";
        config.ClientSettings.AccountOf["1"] = "42";
        var mine = AppConfig.NewAccount();

        using (config.RememberAccounts())
        {
            Assert.Equal("account:42", config.AccountKey("Alpha"));

            // Remembered: what the evidence says is not read again inside the pass...
            config.ClientSettings.AccountOf["1"] = "43";
            Assert.Equal("account:42", config.AccountKey("Alpha"));

            // ...but another thread is never answered from it.
            string? fromAnother = null;
            var other = new System.Threading.Thread(() => fromAnother = config.AccountKey("Alpha"));
            other.Start();
            other.Join();
            Assert.Equal("account:43", fromAnother);

            // A pass inside the pass is the same pass.
            using (config.RememberAccounts()) Assert.Equal("account:42", config.AccountKey("Alpha"));
            Assert.Equal("account:42", config.AccountKey("Alpha"));

            // Linking here is seen at once.
            config.AssignPilotToAccount("Alpha", mine);
            Assert.Equal(mine, config.AccountKey("Alpha"));
            config.UnlinkPilotFromAccount("Alpha");
            Assert.Null(config.AccountKey("Alpha"));
        }

        // Out of the pass, every question is worked out afresh.
        config.UnlinkedAccountPilots.Clear();
        Assert.Equal("account:43", config.AccountKey("Alpha"));
    }

    [Fact]
    public void AGroupHoldsPilotsAndAccountsSideBySide()
    {
        using var dir = new TempFolder("octo-account-mixed");
        var config = AppConfig.Load(dir.File("config.json"));
        var account = AppConfig.NewAccount();
        config.PilotAccounts["Alpha"] = account;
        config.PilotAccounts["Beta"] = account;
        var group = config.AddCharacterGroup("Mixed");
        group.Members.Add("Gamma");

        Assert.Equal(new[] { account, "Delta" }, config.JoinMembers(group, new[] { account, "Alpha", "Delta" }, 1));
        Assert.Equal(new[] { "Gamma", account, "Delta" }, group.Members);
        Assert.True(config.HoldsPilot(group, "Beta"));                  // through the account
        Assert.Equal(account, config.MemberKey(group, "Beta"));
        Assert.Equal("Gamma", config.MemberKey(group, "Gamma"));

        // Linking a pilot already in the group to the account there: the pilot's own line goes.
        config.AssignPilotToAccount("Gamma", account);
        Assert.Equal(new[] { account, "Delta" }, group.Members);

        // Unlinking one: they come back beside the account.
        config.UnlinkPilotFromAccount("Beta");
        Assert.Equal(new[] { account, "Beta", "Delta" }, group.Members);
    }

    [Fact]
    public void AnAccountSlotResolvesToWhicheverLinkedPilotIsInGame()
    {
        using var dir = new TempFolder("octo-account-rotation");
        var config = AppConfig.Load(dir.File("config.json"));
        var account = AppConfig.NewAccount();
        config.PilotAccounts["Alpha"] = account;
        config.PilotAccounts["Beta"] = account;
        var first = new EveClient { Handle = (IntPtr)1, ProcessId = 1, Character = "Alpha" };
        var second = new EveClient { Handle = (IntPtr)2, ProcessId = 2, Character = "", LastCharacter = "Beta" };
        var clients = new[] { first, second };

        Assert.Same(first, GroupService.ResolveAccount(config, clients, account));
        first.Character = "";
        first.LastCharacter = "Alpha";
        second.Character = "Beta";
        Assert.Same(second, GroupService.ResolveAccount(config, clients, account));
        first.Character = "Alpha";
        Assert.Null(GroupService.ResolveAccount(config, clients, account));
    }

    [Fact]
    public void TheHotGroupMovesItsTemporarySkipWhenAnAccountLinkIsCorrected()
    {
        using var dir = new TempFolder("octo-account-bench");
        var config = AppConfig.Load(dir.File("config.json"));
        var group = config.AddCharacterGroup("Prime");
        var first = AppConfig.NewAccount();
        var second = AppConfig.NewAccount();
        group.Members.AddRange(new[] { first, second });
        config.PilotAccounts["Alpha"] = first;
        var hot = config.EnsureHotGroup("Hot");
        hot.Members.Add("Alpha");
        config.ReconcileHotGroup();
        Assert.True(group.IsSkipped(first));

        config.PilotAccounts["Alpha"] = second;
        config.ReconcileHotGroup();
        Assert.False(group.IsSkipped(first));
        Assert.True(group.IsSkipped(second));
    }

    [Fact]
    public void DeletingAnAccountUnlinksItsPilotsAndExpandsTheGroupSlot()
    {
        using var dir = new TempFolder("octo-account-delete");
        var path = dir.File("config.json");
        var config = AppConfig.Load(path);
        config.ClientSettings.Names["1"] = "Alpha";
        config.ClientSettings.Names["2"] = "Beta";
        config.ClientSettings.AccountOf["1"] = "42";
        config.ClientSettings.AccountOf["2"] = "42";
        var account = Assert.IsType<string>(config.AccountKey("Alpha"));
        config.AccountNames[account] = "Fleet";
        config.Placements["Alpha"] = new() { Left = 55, Positioned = true };
        config.SeedAccountPlacement(account, config.Placements["Alpha"]);
        var group = config.AddCharacterGroup("Prime");
        group.Members.Add(account);
        group.SetHotkey(account, "F8");

        config.DeleteAccount(account);
        config.Save();
        config = AppConfig.Load(path);

        group = Assert.Single(config.CharacterGroups);
        Assert.Equal(new[] { "Alpha", "Beta" }, group.Members);
        Assert.Equal("F8", group.HotkeyFor("Alpha"));
        Assert.Null(group.HotkeyFor("Beta"));
        Assert.Empty(config.Accounts());
        Assert.Null(config.AccountKey("Alpha"));
        Assert.Null(config.AccountKey("Beta"));
        Assert.Empty(config.Active.AccountPlacements);
        Assert.Equal(55, config.Placements["Alpha"].Left);
    }

    [Fact]
    public void MovingTheLastPilotLeavesTheNamedAccountAvailableForAnotherDrop()
    {
        using var dir = new TempFolder("octo-account-move");
        var config = AppConfig.Load(dir.File("config.json"));
        var first = AppConfig.NewAccount();
        var second = AppConfig.NewAccount();
        config.PilotAccounts["Alpha"] = first;
        config.AccountNames[second] = "New";

        config.AssignPilotToAccount("Alpha", second);
        Assert.Contains(first, config.Accounts());
        Assert.Equal(second, config.AccountKey("Alpha"));
        Assert.Empty(config.AccountPilots(first));

        config.UnlinkPilotFromAccount("Alpha");
        Assert.Null(config.AccountKey("Alpha"));
        Assert.Contains("Alpha", config.UnlinkedAccountPilots);
        Assert.Contains(second, config.Accounts());
    }

    [Fact]
    public void WeakAndConflictingFileEvidenceLeavesPilotsUnlinked()
    {
        using var dir = new TempFolder("octo-account-evidence");
        var config = AppConfig.Load(dir.File("config.json"));
        config.ClientSettings.Names["1"] = "Alpha";
        config.ClientSettings.Sightings["1"] = new() { ["42"] = 2 };
        Assert.Null(config.AccountKey("Alpha"));

        config.ClientSettings.Sightings["1"]["42"] = 4;
        config.ClientSettings.Sightings["1"]["43"] = 4;
        Assert.Null(config.AccountKey("Alpha"));

        config.ClientSettings.AccountOf["1"] = "43";
        Assert.Equal("account:43", config.AccountKey("Alpha"));
    }

    [Fact]
    public void AForgottenPilotLeavesTheGroupsAndTheAccountAndKeepsThePreviewsPlace()
    {
        using var dir = new TempFolder("octo-forget");
        var path = dir.File("config.json");
        var config = AppConfig.Load(path);
        config.KnownCharacters.AddRange(new[] { "Fake Pilot 1", "Fake Pilot 2" });
        var main = config.AddCharacterGroup("Main");
        main.Members.AddRange(new[] { "Fake Pilot 1", "Fake Pilot 2" });
        main.SetHotkey("Fake Pilot 1", "F8");
        main.SetSkipped("Fake Pilot 1", true);
        var scouts = config.AddCharacterGroup("Scouts");
        scouts.Members.Add("fake pilot 1");          // however the name was typed
        var account = AppConfig.NewAccount();
        config.AssignPilotToAccount("Fake Pilot 1", account);
        config.AssignPilotToAccount("Fake Pilot 2", account);
        config.Placements["Fake Pilot 1"] = new() { Left = 15, Top = 20, Positioned = true };

        config.ForgetPilot("Fake Pilot 1");
        config.Save();
        config = AppConfig.Load(path);

        Assert.Equal(new[] { "Fake Pilot 2" }, config.KnownCharacters);
        Assert.All(config.CharacterGroups, g => Assert.False(g.Holds("Fake Pilot 1")));
        main = config.CharacterGroups.Single(g => g.Name == "Main");
        Assert.Equal(new[] { "Fake Pilot 2" }, main.Members);
        Assert.Null(main.HotkeyFor("Fake Pilot 1"));
        Assert.False(main.IsSkipped("Fake Pilot 1"));

        // off the account, which keeps its other pilot
        Assert.Null(config.AccountKey("Fake Pilot 1"));
        Assert.Equal(new[] { "Fake Pilot 2" }, config.AccountPilots(account));

        // the preview's place is what a pilot who logs in again comes back to
        Assert.Equal(15, config.Placements["Fake Pilot 1"].Left);
        Assert.True(config.Placements["Fake Pilot 1"].Positioned);
    }
}
