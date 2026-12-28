using System.Linq;
using System.Windows;
using System.Windows.Controls;
using OctoPreview.Config;
using OctoPreview.Controls;
using OctoPreview.Localization;
using OctoPreview.Logs;
using Xunit;
using static OctoPreview.Tests.Page;

namespace OctoPreview.Tests.Controls;

/// <summary>
/// The tool-wide settings page writes what it can decide on its own and asks
/// the window for the rest.
///
/// The logging and rendering switches are left alone here: they flip state
/// that belongs to the whole process, and a test run is not the place.
/// </summary>
public sealed class GlobalPanelTests
{
    private static GlobalPanel Panel(AppConfig config, TempFolder logs, System.Action save) =>
        new(config, LogFolders.Resolve(logs.Path), save);

    private static T Captioned<T>(DependencyObject page, string key) where T : ContentControl =>
        All<T>(page).Single(c => (c.Content as string) == L.T(key));

    private static ComboBox Choice(DependencyObject page, string id) =>
        All<ComboBox>(page).Single(c => System.Windows.Automation.AutomationProperties.GetAutomationId(c) == id);

    [Fact]
    public void EveryBlockIsOnThePage()
    {
        Sta.Run(() =>
        {
            using var logs = new TempFolder("octo-global");
            var panel = Panel(new AppConfig(), logs, () => { });

            var picture = PictureWanted("OCTOPREVIEW_SHOT_GLOBAL");
            if (picture is not null) Picture(panel, picture, width: 900, height: 1200);

            var headings = Texts(panel);
            foreach (var key in new[] { "GeneralSection", "Language", "OnCloseRow", "AppSettingsSection", "GameLogsSection", "LogPath", "DiagnosticsSection", "Support" })
                Assert.Contains(L.T(key), headings);
        });
    }

    /// <summary>
    /// The licence the portraits, icons and names come under asks that CCP's
    /// notice stay with them, in its own words - in either language.
    /// </summary>
    [Fact]
    public void CcpNoticeIsAtTheFootInItsOwnWords()
    {
        Sta.Run(() =>
        {
            const string theirs = "© 2014 CCP hf. All rights reserved. \"EVE\", \"EVE Online\", \"CCP\", and all related logos and images are trademarks or registered trademarks of CCP hf.";
            using var logs = new TempFolder("octo-global");
            var panel = Panel(new AppConfig(), logs, () => { });

            var notice = All<TextBlock>(panel).Single(t => System.Windows.Automation.AutomationProperties.GetAutomationId(t) == "settings.notice");
            Assert.Equal(theirs, notice.Text);
            Assert.All(L.All["CcpNotice"], words => Assert.Equal(theirs, words));
        });
    }

    [Fact]
    public void WindowChoicesAreWrittenStraightIntoTheSettings()
    {
        Sta.Run(() =>
        {
            using var logs = new TempFolder("octo-global");
            var config = new AppConfig();
            var saves = 0;
            var panel = Panel(config, logs, () => saves++);

            // Closing goes to the tray on a fresh setup, and the choice shows it.
            Assert.Equal(1, Choice(panel, "settings.close").SelectedIndex);

            Choice(panel, "settings.close").SelectedIndex = 0;
            Assert.False(config.CloseToTray);

            Choice(panel, "settings.start").SelectedIndex = 1;
            Assert.True(config.StartMinimisedToTray);

            Choice(panel, "settings.close").SelectedIndex = 1;
            Assert.True(config.CloseToTray);

            Assert.Equal(3, saves);
        });
    }

    /// <summary>
    /// Where the hotkeys work and whether inactive clients are minimized are
    /// about the clients, and moved to every preview's settings: they are not
    /// on this page any more.
    /// </summary>
    [Fact]
    public void TheClientsSettingsAreNotHereAnyMore()
    {
        Sta.Run(() =>
        {
            using var logs = new TempFolder("octo-global");
            var panel = Panel(new AppConfig(), logs, () => { });

            Assert.DoesNotContain(All<ComboBox>(panel), c => System.Windows.Automation.AutomationProperties.GetAutomationId(c) == "settings.scope");
            Assert.DoesNotContain(All<CheckBox>(panel), c => System.Windows.Automation.AutomationProperties.GetName(c) == L.T("MinimizeInactive"));
            var texts = Texts(panel);
            Assert.DoesNotContain(L.T("MinimizeInactive"), texts);
        });
    }

    [Fact]
    public void AnotherAccentIsSavedAndOffersARestart()
    {
        Sta.Run(() =>
        {
            using var logs = new TempFolder("octo-global");
            var config = new AppConfig();
            var saves = 0;
            var panel = Panel(config, logs, () => saves++);
            var restarts = 0;
            panel.RestartRequested += () => restarts++;

            var pick = All<ComboBox>(panel).Single(c => System.Windows.Automation.AutomationProperties.GetAutomationId(c) == "settings.accent");
            Assert.Equal((int)AccentChoice.Copper, pick.SelectedIndex);
            var hidden = All<Button>(panel).Where(b => b.Visibility == Visibility.Collapsed).ToList();

            pick.SelectedIndex = (int)AccentChoice.DryRose;
            Assert.Equal(AccentChoice.DryRose, config.Accent);
            Assert.True(saves > 0);
            var offer = Assert.Single(hidden, b => b.Visibility == Visibility.Visible);
            Click(offer);
            Assert.Equal(1, restarts);

            // Back to the one in force: nothing to restart for.
            pick.SelectedIndex = (int)AccentChoice.Copper;
            Assert.Equal(Visibility.Collapsed, offer.Visibility);
        });
    }

    [Fact]
    public void ADifferentLogFolderIsSavedAndOffersARestart()
    {
        Sta.Run(() =>
        {
            using var logs = new TempFolder("octo-global");
            using var other = new TempFolder("octo-global-other");
            var config = new AppConfig();
            var panel = Panel(config, logs, () => { });

            var restarts = 0;
            panel.RestartRequested += () => restarts++;

            // Three restart buttons on the page - the language's, the accent's and the log folder's; all out of sight.
            var offers = All<Button>(panel).Where(b => b.Visibility == Visibility.Collapsed).ToList();
            Assert.Equal(3, offers.Count);

            var path = All<TextBox>(panel).First(t => !t.IsReadOnly);
            path.Text = other.Path;

            Assert.Equal(other.Path, config.GameLogDirectory);
            var offer = Assert.Single(offers, b => b.Visibility == Visibility.Visible);

            Click(offer);
            Assert.Equal(1, restarts);

            // Back to the folder in force: nothing to restart for.
            path.Text = logs.Path;
            Assert.Equal(Visibility.Collapsed, offer.Visibility);

            // Emptied means "wherever the game keeps them".
            path.Text = "";
            Assert.Null(config.GameLogDirectory);
        });
    }

    [Fact]
    public void ResetIsAskedOfTheWindow()
    {
        Sta.Run(() =>
        {
            using var logs = new TempFolder("octo-global");
            var panel = Panel(new AppConfig(), logs, () => { });

            var asked = 0;
            panel.ResetRequested += () => asked++;

            Click(Captioned<Button>(panel, "ResetAll"));

            Assert.Equal(1, asked);
        });
    }
}
