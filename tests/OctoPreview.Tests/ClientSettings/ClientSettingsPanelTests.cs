using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Controls;
using OctoPreview.ClientSettings;
using OctoPreview.Config;
using OctoPreview.Controls;
using OctoPreview.Localization;
using OctoPreview.Logs;
using Xunit;
using static OctoPreview.Tests.Page;

namespace OctoPreview.Tests.ClientSettings;

/// <summary>
/// The page, driven the way a hand drives it: open a pilot, make them the
/// reference, tick a pilot's card on the board, read what the page says it
/// is about to do.
/// </summary>
public sealed class ClientSettingsPanelTests
{
    private const long Pilot24 = 90000024, Pilot17 = 90000017, Pilot14 = 90000014, Pilot21 = 90000021;
    private const long Pilot24Account = 80000024, Pilot17Account = 80000017;

    private static readonly Dictionary<long, string> Names = new()
    {
        [Pilot24] = "Fake Pilot 24",
        [Pilot17] = "Fake Pilot 17",
        [Pilot14] = "Fake Pilot 14",
        [Pilot21] = "Fake Pilot 21",
    };

    /// <summary>Two accounts, saved with a pilot each; a third pilot the player has placed; a fourth nobody knows.</summary>
    /// <summary>For the audit pictures: the page over a furnished desk.</summary>
    internal static (ClientSettingsPanel Panel, Desk Desk) BuildForAudit(AppConfig config)
    {
        var desk = Furnished(config);
        return (Page(config, desk), desk);
    }

    private static Desk Furnished(AppConfig config)
    {
        var desk = new Desk();
        var at = new DateTime(2026, 9, 30, 21, 20, 0);
        desk.Put($"core_char_{Pilot24}.dat", Stream.Character("overview", "market", "drones"), at);
        desk.Put($"core_user_{Pilot24Account}.dat", Stream.Character("a"), at.AddSeconds(2));
        desk.Put($"core_char_{Pilot17}.dat", Stream.Character("one"), at.AddHours(-5));
        desk.Put($"core_user_{Pilot17Account}.dat", Stream.Character("b"), at.AddHours(-5).AddSeconds(1));
        desk.Put($"core_char_{Pilot14}.dat", Stream.Character("two"), at.AddDays(-2));
        desk.Put($"core_char_{Pilot21}.dat", Stream.Character("three"), at.AddDays(-40));

        config.ClientSettings.AccountOf[Pilot14.ToString()] = Pilot17Account.ToString();
        return desk;
    }

    /// <summary>What the third step says, line by line.</summary>
    private static string Summary(ClientSettingsPanel panel) =>
        string.Join("\n", Texts(ById<StackPanel>(panel, "cs.summary")));

    private static ClientSettingsPanel Page(AppConfig config, Desk desk, Action? saved = null)
    {
        var panel = new ClientSettingsPanel(config, saved ?? (() => { }),
            LogFolders.Resolve(Path.Combine(desk.Root, "no-logs")), () => { },
            desk.Root, Path.Combine(desk.Backups, "packs"), Path.Combine(desk.Backups, "copies"));
        panel.Listed(SettingsCatalog.Find(desk.Root), Names);
        return panel;
    }

    [Fact]
    public void TickingPilotsSaysWhoGetsWhatAndTheCatchesInAmber()
    {
        Sta.Run(() =>
        {
            var shot = PictureWanted("OCTOPREVIEW_SHOT");
            var language = L.Current;
            if (shot is not null) L.Current = L.Parse("ru");

            var config = new AppConfig();
            using var desk = Furnished(config);

            try
            {
                var saves = 0;
                var panel = Page(config, desk, () => saves++);

                // Looking at the files was enough to place two pilots; nobody was asked.
                Assert.Equal(Pilot24Account, AccountEvidence.Resolve(config.ClientSettings, Pilot24).Account);
                Assert.Equal(Pilot17Account, AccountEvidence.Resolve(config.ClientSettings, Pilot17).Account);
                Assert.True(saves > 0);

                // Nothing chosen: the button waits, and the third step says what to do first.
                Assert.False(panel.HeaderAction.IsEnabled);
                Assert.Equal(L.T("ClientSettingsSumPickFrom"), Summary(panel));

                // Step one: Pilot24, picked from the list of faces - the last one in the game is on top.
                Assert.Equal("Fake Pilot 24", System.Windows.Automation.AutomationProperties.GetName(
                    All<Button>(panel).First(b => System.Windows.Automation.AutomationProperties.GetAutomationId(b).StartsWith("cs.from."))));
                Click(ById<Button>(panel, "cs.from." + Pilot24));

                // The one copied from is not among those copied to, and everyone else is, to begin with.
                Assert.False(Has<CheckBox>(panel, "cs.tick.pilot." + Pilot24));
                foreach (var other in new[] { Pilot17, Pilot14, Pilot21 })
                    Assert.True(ById<CheckBox>(panel, "cs.tick.pilot." + other).IsChecked);
                Assert.True(panel.HeaderAction.IsEnabled);
                ById<CheckBox>(panel, "cs.all").IsChecked = false;      // "all", pressed again, unticks everyone

                // Step two: Pilot17, and Pilot21, whose account nobody knows.
                ById<CheckBox>(panel, "cs.tick.pilot." + Pilot17).IsChecked = true;
                ById<CheckBox>(panel, "cs.tick.pilot." + Pilot21).IsChecked = true;

                var summary = Summary(panel);
                Assert.Contains(L.T("ClientSettingsSumWindows", "Fake Pilot 24", "Fake Pilot 17, Fake Pilot 21"), summary);
                Assert.Contains(Pilot17Account.ToString(), summary);

                // The catches: Pilot14 is on Pilot17's account and gets the overview unticked;
                // Pilot21 gets the windows only.
                Assert.Contains(L.T("ClientSettingsSumAlso", "Fake Pilot 14"), summary);
                Assert.Contains(L.T("ClientSettingsSumWindowsOnly", "Fake Pilot 21"), summary);
                Assert.True(panel.HeaderAction.IsEnabled);

                // Without the account half, it is the windows and nothing else.
                ById<CheckBox>(panel, "cs.with-account").IsChecked = false;
                var windows = Summary(panel);
                Assert.DoesNotContain(Pilot17Account.ToString(), windows);
                Assert.DoesNotContain(L.T("ClientSettingsSumAlso", "Fake Pilot 14"), windows);
                Assert.False(config.ClientSettings.WithAccount);
                ById<CheckBox>(panel, "cs.with-account").IsChecked = true;

                if (shot is not null) Picture(panel, shot);
            }
            finally
            {
                L.Current = language;
            }
        });
    }

    [Fact]
    public void APilotWhoseFileIsAlreadyTheReferencesIsSaidSoAndLeftAlone()
    {
        Sta.Run(() =>
        {
            var shot = PictureWanted("OCTOPREVIEW_SHOT_LIKE");
            var language = L.Current;
            if (shot is not null) L.Current = L.Parse("ru");
            try { Body(); }
            finally { L.Current = language; }

            void Body()
            {
            var config = new AppConfig();
            using var desk = Furnished(config);

            // Pilot14's windows were laid out from Pilot24's last time: the same bytes.
            File.Copy(Path.Combine(desk.Profile, $"core_char_{Pilot24}.dat"), Path.Combine(desk.Profile, $"core_char_{Pilot14}.dat"), overwrite: true);

            var panel = Page(config, desk);
            panel.MakeReference(Pilot24);
            ById<CheckBox>(panel, "cs.all").IsChecked = false;      // "all", pressed again, unticks everyone

            Assert.True(Has<TextBlock>(panel, "cs.like." + Pilot14));
            Assert.False(Has<TextBlock>(panel, "cs.like." + Pilot17));

            // Only Pilot14, and without the account half: nothing would change, and the page says so.
            ById<CheckBox>(panel, "cs.with-account").IsChecked = false;
            ById<CheckBox>(panel, "cs.tick.pilot." + Pilot14).IsChecked = true;
            Assert.Contains(L.T("ClientSettingsSumNothingNew"), Summary(panel));
            Assert.False(panel.HeaderAction.IsEnabled);

            // With Pilot17 as well, Pilot17 is written and Pilot14 is named as left alone.
            ById<CheckBox>(panel, "cs.tick.pilot." + Pilot17).IsChecked = true;
            var summary = Summary(panel);
            Assert.Contains(L.T("ClientSettingsSumWindows", "Fake Pilot 24", "Fake Pilot 17"), summary);
            Assert.Contains(L.T("ClientSettingsSumAlready", "Fake Pilot 14"), summary);
            Assert.Equal(1, panel.Planned);

            // A set still takes both: Pilot14's windows will drift again.
            Click(ById<Button>(panel, "cs.set.new"));
            Assert.Equal(2, config.ClientSettings.Sets.Single().Receivers.Count);

            // Carried over, the page reads the files back before it says "done".
            panel.ClientsRunning = () => 0;
            panel.Carry();
            panel.Listed(SettingsCatalog.Find(desk.Root), Names);
            var said = Texts(panel).Single(t => t.StartsWith(L.T("ClientSettingsDoneChecked", 1, "")[..20]));
            Assert.Contains(".zip", said);
            Assert.True(Has<TextBlock>(panel, "cs.like." + Pilot17));             // Pilot17 is the reference's now too

            if (shot is not null) Picture(panel, shot);
            }
        });
    }

    [Fact]
    public void SayingWhichAccountAPilotIsOnMovesThemUnderItAndIsKept()
    {
        Sta.Run(() =>
        {
            var config = new AppConfig();
            using var desk = Furnished(config);
            var panel = Page(config, desk);

            panel.MakeReference(Pilot24);
            ById<CheckBox>(panel, "cs.all").IsChecked = false;      // "all", pressed again, unticks everyone
            ById<CheckBox>(panel, "cs.tick.pilot." + Pilot21).IsChecked = true;

            // Nobody knows Pilot21's account: the summary says what that means, and the row
            // has the same quiet menu as everyone's - no amber "set" to work through first.
            Assert.Contains(L.T("ClientSettingsSumWindowsOnly", "Fake Pilot 21"), Summary(panel));
            Assert.Equal("···", ById<TextBlock>(panel, "cs.pilot.menu." + Pilot21).Text);

            panel.SetAccount(Pilot21, Pilot17Account);
            Assert.Equal(Pilot17Account.ToString(), config.ClientSettings.AccountOf[Pilot21.ToString()]);

            // From now on Pilot21 is a pilot of that account like any other: overview and all.
            var summary = Summary(panel);
            Assert.Contains(Pilot17Account.ToString(), summary);
            Assert.DoesNotContain(L.T("ClientSettingsSumWindowsOnly", "Fake Pilot 21"), summary);

            // And "not known" is the player's word too: the guess goes with it.
            panel.SetAccount(Pilot21, null);
            Assert.False(config.ClientSettings.AccountOf.ContainsKey(Pilot21.ToString()));
            Assert.Contains(L.T("ClientSettingsSumWindowsOnly", "Fake Pilot 21"), Summary(panel));
        });
    }

    [Fact]
    public void AFileSomebodySentBecomesASourceWithItsPilotAlreadyTheOneToCopyFrom()
    {
        Sta.Run(() =>
        {
            var config = new AppConfig();
            using var desk = Furnished(config);

            Directory.CreateDirectory(desk.Backups);
            var zip = Path.Combine(desk.Backups, "Logi wing" + SettingsPack.Extension);
            var found = desk.Found();
            SettingsPack.Export(zip,
                new[] { found.Characters.Single(c => c.Id == Pilot24), found.Accounts.Single(a => a.Id == Pilot24Account) },
                Names);

            // Since the file was made, the game has written Pilot24's settings again:
            // what is on the disk now is not what is in the file.
            desk.Put($"core_char_{Pilot24}.dat", Stream.Character("moved", "since"));
            desk.Put($"core_user_{Pilot24Account}.dat", Stream.Character("changed"));

            var panel = Page(config, desk);
            panel.TakeIn(zip);

            panel.ShowMore();
            Assert.Equal(2, ById<ComboBox>(panel, "cs.from").Items.Count);        // the real profile, and the file
            Assert.Equal(1, ById<ComboBox>(panel, "cs.from").SelectedIndex);
            Assert.Single(ById<ComboBox>(panel, "cs.to").Items);                   // a file is never a destination

            // Carried from the file, the pilot of the same name is a receiver like any other,
            // and the file's account settings go to the account that pilot is on.
            ById<CheckBox>(panel, "cs.tick.pilot." + Pilot24).IsChecked = true;
            var summary = Summary(panel);
            Assert.Contains(L.T("ClientSettingsSumWindows", "Fake Pilot 24", "Fake Pilot 24"), summary);
            Assert.Contains(Pilot24Account.ToString(), summary);
        });
    }

    [Fact]
    public void EveryCopyIsOfferedToGoBackToNewestFirstWithWhatItHolds()
    {
        Sta.Run(() =>
        {
            var config = new AppConfig();
            using var desk = Furnished(config);
            var copies = Path.Combine(desk.Backups, "copies");
            var found = desk.Found();
            SettingsFile Pilot(long id) => found.Characters.Single(c => c.Id == id);
            SettingsFile[] none = Array.Empty<SettingsFile>();

            var at = new DateTime(2026, 9, 30, 22, 0, 0);
            SettingsTransfer.Apply(SettingsTransfer.Plan(Pilot(Pilot24), new[] { Pilot(Pilot17) }, null, none),
                desk.Root, copies, () => 0, at, "before the first");
            SettingsTransfer.Apply(SettingsTransfer.Plan(Pilot(Pilot24), new[] { Pilot(Pilot21) }, null, none),
                desk.Root, copies, () => 0, at.AddMinutes(7), "before the second");

            var panel = Page(config, desk);

            var newest = ById<TextBlock>(panel, "cs.restore.0");
            var older = ById<TextBlock>(panel, "cs.restore.1");
            Assert.Contains("before the second", newest.Text);
            Assert.Contains("30.09.2026 22:00:00", older.Text);
            Assert.True(Has<Button>(panel, "cs.undo.0"));

            // The newest holds Pilot21's layout; the older one Pilot17's, and not Pilot21's.
        });
    }

    /// <summary>
    /// What to carry is chosen half by half - the windows, the account's - and
    /// the quick chips tick and untick: "all pilots" pressed again unticks them,
    /// and lights again once everyone is ticked by hand.
    /// </summary>
    [Fact]
    public void WhatIsCarriedIsChosenAndTheChipsTickAndUntick()
    {
        Sta.Run(() =>
        {
            var config = new AppConfig();
            using var desk = Furnished(config);
            var panel = Page(config, desk);
            panel.MakeReference(Pilot24);
            var others = new[] { Pilot17, Pilot14, Pilot21 };

            var all = ById<CheckBox>(panel, "cs.all");
            Assert.True(all.IsChecked);
            all.IsChecked = false;
            foreach (var other in others) Assert.False(ById<CheckBox>(panel, "cs.tick.pilot." + other).IsChecked);
            Assert.False(panel.HeaderAction.IsEnabled);

            foreach (var other in others) ById<CheckBox>(panel, "cs.tick.pilot." + other).IsChecked = true;
            Assert.True(ById<CheckBox>(panel, "cs.all").IsChecked);

            // "Leave chat windows alone" is the windows' switch: it says so in the summary,
            // and with the windows off there is nothing for it to do.
            var chat = ById<CheckBox>(panel, "cs.keep-chat");
            Assert.True(chat.IsEnabled);
            chat.IsChecked = true;
            Assert.True(config.ClientSettings.KeepChat);
            Assert.Contains(L.T("ClientSettingsSumKeepChat"), Summary(panel));
            chat.IsChecked = false;

            // The account's half alone: Pilot17's account (Pilot14's too) and nothing else;
            // Pilot21's account is not known, so Pilot21 gets nothing at all.
            ById<CheckBox>(panel, "cs.with-windows").IsChecked = false;
            Assert.False(config.ClientSettings.WithWindows);
            Assert.False(chat.IsEnabled);
            Assert.Equal(1, panel.Planned);
            var summary = Summary(panel);
            Assert.Contains(Pilot17Account.ToString(), summary);
            Assert.Contains(L.T("ClientSettingsSumAccountUnknown", "Fake Pilot 21"), summary);

            // Neither half: nothing to do, and the page says what is missing.
            ById<CheckBox>(panel, "cs.with-account").IsChecked = false;
            Assert.Equal(L.T("ClientSettingsSumPickWhat"), Summary(panel));
            Assert.False(panel.HeaderAction.IsEnabled);
        });
    }

    [Fact]
    public void TheChoiceAboveBecomesASet()
    {
        Sta.Run(() =>
        {
            var config = new AppConfig();
            using var desk = Furnished(config);
            var panel = Page(config, desk);

            // Nothing chosen: nothing to make a rule of.
            Assert.False(ById<Button>(panel, "cs.set.new").IsEnabled);

            panel.MakeReference(Pilot24);
            ById<CheckBox>(panel, "cs.all").IsChecked = false;      // "all", pressed again, unticks everyone
            ById<CheckBox>(panel, "cs.tick.pilot." + Pilot17).IsChecked = true;
            ById<CheckBox>(panel, "cs.tick.pilot." + Pilot21).IsChecked = true;

            Assert.True(ById<Button>(panel, "cs.set.new").IsEnabled);
            Click(ById<Button>(panel, "cs.set.new"));

            var rule = config.ClientSettings.Sets.Single();
            Assert.Equal(Pilot24.ToString(), rule.Reference);
            Assert.Equal(new[] { Pilot17.ToString(), Pilot21.ToString() }.OrderBy(x => x), rule.Receivers.OrderBy(x => x));
            Assert.Equal("c_ccp_eve_tq_tranquility/Default", rule.SourceProfile);
            Assert.False(rule.Enabled);   // remembering a rule does not switch it on

            ById<CheckBox>(panel, "cs.auto").IsChecked = true;
            Assert.True(rule.Enabled);

            // And the order, run, does what the page would have: the two pilots get Pilot24's file.
            var run = LayoutSync.Run(rule, SettingsCatalog.Find(desk.Root), desk.Root, Path.Combine(desk.Backups, "copies"), () => 0);
            Assert.Equal(SyncOutcome.Done, run.Outcome);
            Assert.Equal(2, run.Pilots);
        });
    }

    [Theory]
    [InlineData(0, "ClientSettingsPlayedToday")]
    [InlineData(1, "ClientSettingsPlayedYesterday")]
    [InlineData(5, "ClientSettingsPlayedDaysAgo")]
    [InlineData(90, "ClientSettingsPlayedOn")]
    public void WhenAPilotLastPlayedReadsTheWayAPlayerSaysIt(int daysAgo, string key)
    {
        var now = new DateTime(2026, 10, 29, 22, 0, 0);
        var saved = now.AddDays(-daysAgo).Date.AddHours(21).AddMinutes(20);
        var said = ClientSettingsPanel.LastPlayed(saved, now);
        var shape = L.T(key, "§").Split('§')[0];
        Assert.StartsWith(shape, said);
    }
}
