using System;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using OctoPreview.Config;
using OctoPreview.Controls;
using OctoPreview.Input;
using OctoPreview.Localization;
using OctoPreview.Logs;
using OctoPreview.Preview;
using Xunit;
using static OctoPreview.Tests.Page;

namespace OctoPreview.Tests.Controls;

/// <summary>
/// The sweep of 28.12: every setting stands with what it is about, a thing is
/// said one way on every page, and nothing is told by a glyph alone. One test
/// a decision, so a later tidy-up cannot quietly put a row back where it was.
/// </summary>
public sealed class SettingsPlacesTests
{
    private static void Run(Action<AppConfig, PreviewManager, PreviewsPanel> test) => Sta.Run(() =>
    {
        var (config, previews, panel) = PreviewsPanelTests.Build();
        using (previews) test(config, previews, panel);
    });

    private static void Press(GestureBox box, string key) =>
        typeof(GestureBox).GetMethod("Commit", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(box, new object[] { Gesture.Parse(key) });

    [Fact]
    public void ThePauseKeyIsAKeyLikeItsNeighboursSetItWorksEmptyThereIsNone() => Run((config, _, panel) =>
    {
        var bound = 0;
        panel.GesturesChanged += () => bound++;
        panel.ShowPlacement();

        // Off by default: the field is empty, though a key is remembered, and there is no switch.
        var box = ById<GestureBox>(panel, "keys.pause");
        Assert.False(config.Preview.PauseKeysEnabled);
        Assert.True(box.Gesture.IsEmpty);
        Assert.DoesNotContain(All<CheckBox>(panel), c => AutomationProperties.GetAutomationId(c) == "keys.pause");

        Press(box, "F9");
        Assert.True(config.Preview.PauseKeysEnabled);
        Assert.Equal("F9", config.Preview.PauseKeysGesture);
        Assert.Equal(1, bound);

        box.Clear();
        Assert.False(config.Preview.PauseKeysEnabled);
        Assert.Equal(2, bound);

        // On in the settings, it is shown.
        config.Preview.PauseKeysEnabled = true;
        panel.Rebuild();
        panel.ShowPlacement();
        Assert.Equal(Gesture.Parse("F9"), ById<GestureBox>(panel, "keys.pause").Gesture);
    });

    [Fact]
    public void TheCornersStandWithSizeAndColoursAndTheListsPreviewSizeWithTheList() => Run((_, _, panel) =>
    {
        panel.ShowPlacement();
        var look = ById<Border>(panel, "block.look");
        var texts = Texts(look).ToList();

        Assert.True(Has<CheckBox>(look, "all.round-corners"));
        Assert.True(Has<ScaleSlider>(look, "all.peek"));

        // The order on the page: the corners before "Active frame", the list's size after it, under its own heading.
        var corners = texts.IndexOf(L.T("RoundCorners"));
        var frame = texts.IndexOf(L.T("ActiveFrame"));
        var list = texts.IndexOf(L.T("CompactListPart"));
        var peek = texts.IndexOf(L.T("PeekLower"));
        Assert.True(corners >= 0 && corners < frame, "the corners are under 'Size and colours'");
        Assert.True(frame < list && list < peek, "the list's preview size is under 'Compact list'");
    });

    [Fact]
    public void SkippedPilotSwitchesAreNamedOneWay()
    {
        // Three nouns: before, two were orders ("make more transparent", "strike the name") and one a thing ("cross").
        Assert.Equal(new[] { "Прозрачность", "Крест", "Зачёркнутое имя" },
            new[] { "SkipFadeTitle", "SkipCrossTitle", "SkipStrikeTitle" }.Select(key => L.All[key][1]));
    }

    [Fact]
    public void AClashIsSaidInOneSentenceWithoutTwoColons()
    {
        foreach (var language in new[] { 0, 1 })
        {
            var who = string.Format(L.All["ClashForward"][language], "Logi");
            Assert.DoesNotContain(":", string.Format(L.All["ClashGroupWins"][language], who));
            Assert.DoesNotContain(":", string.Format(L.All["ClashGlobalWins"][language], who));
        }
    }

    [Fact]
    public void APilotsKeyInAGroupIsCaptioned() => Run((_, _, panel) =>
    {
        ClickRow(panel, "Fake Pilot 17");
        var groups = ById<Border>(panel, "block.pilot-groups");
        Assert.True(Has<GestureBox>(groups, "pilot.member-key"));
        Assert.Contains(L.T("MemberKeyPilot"), Texts(groups));
    });

    [Fact]
    public void AnAccountsPageHasItsGroupsAndTheWayIntoAnother() => Run((config, _, panel) =>
    {
        var account = AppConfig.NewAccount();
        config.AccountNames[account] = "Fleet account";
        var logi = config.CharacterGroups.Single(g => g.Name == "Logi");
        foreach (var pilot in logi.Members.ToArray()) config.PilotAccounts[pilot] = account;
        config.JoinMembers(logi, new[] { account }, 0);
        var roam = config.AddCharacterGroup("Roam");
        panel.Rebuild();
        ClickRow(panel, "Fleet account");

        var groups = ById<Border>(panel, "block.account-groups");
        Assert.Equal(L.T("Groups"), AutomationProperties.GetName(groups));
        Assert.Contains("Logi", Texts(groups));
        Assert.Contains(L.T("MemberKeyAccount"), Texts(groups));

        // The foot no longer repeats what the page is: only the way to the client.
        Assert.DoesNotContain(L.T("AccountSharedPreview"), Texts(panel));

        // Into another group, as the account - the menu's action is what a drop does.
        Assert.True(ById<Button>(groups, "pilot.add-to-group").IsEnabled);
        config.JoinMembers(roam, new[] { account }, roam.Members.Count);
        panel.Rebuild();
        ClickRow(panel, "Fleet account");
        Assert.Contains("Roam", Texts(ById<Border>(panel, "block.account-groups")));
    });

    [Fact]
    public void TheHeadsButtonsKeepTheirWordsOnANarrowWindow() => Run((_, _, panel) =>
    {
        panel.Measure(new Size(760, 600));
        panel.Arrange(new Rect(0, 0, 760, 600));
        panel.UpdateLayout();

        // No hover hints in the program, so a glyph alone told nothing (28.12).
        foreach (var id in new[] { "previews.accounts", "previews.all" })
        {
            var button = ById<Button>(panel.HeaderAction, id);
            var words = All<TextBlock>(button).Where(t => t.Text == (string)AutomationProperties.GetName(button)).ToList();
            Assert.Single(words);
            Assert.Equal(Visibility.Visible, words[0].Visibility);
        }
        Assert.Equal(L.T("AllPreviews"), AutomationProperties.GetName(ById<Button>(panel.HeaderAction, "previews.all")));
    });

    [Fact]
    public void AProfileIsOpenedFromTheMenuByAWordNotAGear() => Run((_, _, panel) =>
    {
        panel.FillProfileMenu();
        var open = All<Button>(panel.ProfileMenuCard).First(b => AutomationProperties.GetAutomationId(b) == "profile.gear");
        Assert.Contains(L.T("ProfileOpenShort"), Texts(open).Concat(new[] { open.Content as string ?? "" }));

        // The base profile's page speaks of crops only to a developer: nobody else has them.
        Click(open);
        Assert.Contains(L.T("ProfileClearHint"), Texts(panel));
        Assert.DoesNotContain("кроп", L.All["ProfileClearHint"][1]);
        Assert.DoesNotContain("crop", L.All["ProfileClearHint"][0]);
    });

    [Fact]
    public void GroupAndProfilePagesNameTheSameActionsTheSameWay()
    {
        Assert.Equal(L.All["ProfileDuplicate"], L.All["GroupDuplicate"]);
        Assert.Equal(L.All["Delete"], L.All["GroupDelete"]);
        Assert.Equal(L.All["EmptyHot"], L.All["ProfileReset"]);
    }

    [Fact]
    public void TheProfileMenusImportGoesThroughTheWindowAndOpensWhatWasMade() => Run((config, _, panel) =>
    {
        Action<Profile>? made = null;
        var restructured = 0;
        panel.Import = done => made = done;
        panel.ProfilesRestructured += () => restructured++;

        panel.FillProfileMenu();
        Click(All<Button>(panel.ProfileMenuCard).First(b => AutomationProperties.GetAutomationId(b) == "profile.import"));

        // Asked, nothing made yet: the window has the file and the question.
        Assert.NotNull(made);
        Assert.Equal(0, restructured);

        var profile = config.AddProfile("EVE-O Preview");
        made!(profile);
        Assert.Same(profile, config.Active);
        Assert.Equal(1, restructured);
    });

    [Fact]
    public void NoButtonEndsWithAnEllipsis()
    {
        // The owner's rule (28.12), in texts.md: an ellipsis is for something going on, not for a button.
        foreach (var key in new[]
                 {
                     "ClientSettingsImport", "ClientSettingsExport", "MoveExport", "MoveImport", "ImportButton", "ResetAll",
                     "AlertPickSound", "LogExport", "LogPathPick", "ProfileImport", "FirstRunImport",
                 })
            Assert.All(L.All[key], text => Assert.False(text.EndsWith('…') || text.EndsWith("..."), key));
    }

    // ---- the program's settings --------------------------------------------------------------

    private static StackPanel Group(GlobalPanel panel, string key) =>
        All<StackPanel>(panel).First(g => g.Children.Count > 0 && g.Children[0] is TextBlock heading && heading.Text == L.T(key));

    [Fact]
    public void TheProgramsOwnSettingsAreOneGroupAndTheLogsAnother() => Sta.Run(() =>
    {
        using var logs = new TempFolder("octo-global");
        var panel = new GlobalPanel(new AppConfig(), LogFolders.Resolve(logs.Path), () => { });

        var own = Group(panel, "AppSettingsSection");
        Assert.True(Has<Button>(own, "move.export"));
        Assert.True(Has<Button>(own, "settings.import"));
        Assert.True(Has<Button>(own, "settings.reset"));
        Assert.False(Has<Button>(Group(panel, "DiagnosticsSection"), "settings.reset"));

        var game = Group(panel, "GameLogsSection");
        Assert.True(Has<TextBox>(game, "settings.log-path"));
        Assert.False(Has<Button>(game, "settings.import"));

        // What goes over the network says where it goes, each in a line of its own.
        var texts = Texts(panel);
        Assert.Contains(L.T("ShowPortraitsLine"), texts);
        Assert.Contains(L.T("KillmailsRowLine"), texts);
        Assert.Contains("images.evetech.net", L.T("ShowPortraitsLine"));
    });

    [Fact]
    public void AnEmptyLogFolderShowsTheUsualOneInTheField() => Sta.Run(() =>
    {
        using var logs = new TempFolder("octo-global");
        var config = new AppConfig();
        var panel = new GlobalPanel(config, LogFolders.Resolve(logs.Path), () => { });

        var box = ById<TextBox>(panel, "settings.log-path");
        var usual = ById<TextBlock>(panel, "settings.log-path-usual");
        Assert.Equal("", box.Text);
        Assert.Equal(Visibility.Visible, usual.Visibility);
        Assert.Equal(LogFolders.Resolve("").Root, usual.Text);

        box.Text = logs.Path;
        Assert.Equal(Visibility.Collapsed, usual.Visibility);
        Assert.Equal(logs.Path, config.GameLogDirectory);

        box.Text = "";
        Assert.Equal(Visibility.Visible, usual.Visibility);
        Assert.Null(config.GameLogDirectory);
    });

    [Fact]
    public void TheSettingsImportAsksTheWindowAndSaysWhatWasMade() => Sta.Run(() =>
    {
        using var logs = new TempFolder("octo-global");
        var config = new AppConfig();
        var panel = new GlobalPanel(config, LogFolders.Resolve(logs.Path), () => { });
        Action<Profile>? made = null;
        string? switched = null;
        panel.Import = done => made = done;
        panel.ImportedProfile += id => switched = id;

        Click(ById<Button>(panel, "settings.import"));
        Assert.NotNull(made);
        Assert.Null(switched);
        Assert.DoesNotContain(L.T("ImportDone", "EVE-X Preview"), Texts(panel));

        var profile = new Profile { Name = "EVE-X Preview" };
        made!(profile);
        Assert.Equal(profile.Id, switched);
        Assert.Contains(L.T("ImportDone", "EVE-X Preview"), Texts(panel));
    });
}
