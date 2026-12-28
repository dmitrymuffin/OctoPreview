using System;
using System.Linq;
using System.Windows.Controls;
using OctoPreview.Config;
using OctoPreview.Controls;
using OctoPreview.Localization;
using OctoPreview.Logs;
using OctoPreview.Updates;
using Xunit;
using static OctoPreview.Tests.Page;

namespace OctoPreview.Tests.Controls;

/// <summary>
/// "Check for updates" in Settings → General: on by default, written straight
/// into the settings, and under it where the check stands - with the one button
/// that fits this copy, and only while there is something for it to do.
/// </summary>
public sealed class GlobalPanelUpdatesTests
{
    private static readonly Found Next = new(ReleaseVersion.Parse("1.0.1-beta")!, Branding.RepoUrl + "/releases/tag/1.0.1-beta");

    private static GlobalPanel Panel(AppConfig config, TempFolder logs, Action? save = null) =>
        new(config, LogFolders.Resolve(logs.Path), save ?? (() => { }));

    private static CheckBox Switch(GlobalPanel panel) => ById<CheckBox>(panel, "settings.updates");

    [Fact]
    public void TheSwitchIsOnByDefaultAndSaysWhatGoesOut()
    {
        Sta.Run(() =>
        {
            using var logs = new TempFolder("octo-updates");
            var config = new AppConfig();
            Assert.True(config.CheckForUpdates);

            var panel = Panel(config, logs);
            Assert.True(Switch(panel).IsChecked);
            var texts = Texts(panel);
            Assert.Contains(L.T("UpdatesRow"), texts);
            Assert.Contains(L.T("UpdatesLine"), texts);
            Assert.False(Has<Button>(panel, "update.go"));
        });
    }

    [Fact]
    public void FlippingItIsWrittenAndPassedOn()
    {
        Sta.Run(() =>
        {
            using var logs = new TempFolder("octo-updates");
            var config = new AppConfig();
            var saves = 0;
            var panel = Panel(config, logs, () => saves++);
            var switched = 0;
            panel.UpdatesSwitched += () => switched++;

            Switch(panel).IsChecked = false;
            Assert.False(config.CheckForUpdates);
            Switch(panel).IsChecked = true;
            Assert.True(config.CheckForUpdates);

            Assert.Equal(2, saves);
            Assert.Equal(2, switched);
        });
    }

    [Fact]
    public void OffSaysNothingAndOffersNothing()
    {
        Sta.Run(() =>
        {
            using var logs = new TempFolder("octo-updates");
            var panel = Panel(new AppConfig { CheckForUpdates = false }, logs);

            Assert.False(Switch(panel).IsChecked);
            Assert.Equal(("", (string?)null), panel.UpdateShown);
        });
    }

    [Fact]
    public void AnInstalledCopyIsOfferedTheDownloadAndAZipCopyThePage()
    {
        Sta.Run(() =>
        {
            using var logs = new TempFolder("octo-updates");
            var panel = Panel(new AppConfig(), logs);
            var asked = 0;
            panel.UpdateAsked += () => asked++;

            panel.ShowUpdate(new UpdateState(UpdateStage.Available, Next, CanInstall: true, At: DateTime.Now));
            Assert.Equal((L.T("UpdateAvailable", "1.0.1-beta"), L.T("UpdateInstall")), panel.UpdateShown);
            Click(ById<Button>(panel, "update.go"));
            Assert.Equal(1, asked);

            panel.ShowUpdate(new UpdateState(UpdateStage.Available, Next, CanInstall: false, At: DateTime.Now));
            Assert.Equal((L.T("UpdateAvailable", "1.0.1-beta"), L.T("UpdateOpenPage")), panel.UpdateShown);

            var picture = PictureWanted("OCTOPREVIEW_SHOT_UPDATES");
            if (picture is not null) Picture(panel, picture, width: 900, height: 700);
        });
    }

    [Fact]
    public void NoButtonWhileThereIsNothingToDo()
    {
        Sta.Run(() =>
        {
            using var logs = new TempFolder("octo-updates");
            var panel = Panel(new AppConfig(), logs);
            var at = new DateTime(2026, 12, 6, 14, 5, 0);

            foreach (var state in new[]
            {
                new UpdateState(UpdateStage.Waiting),
                new UpdateState(UpdateStage.Checking),
                new UpdateState(UpdateStage.Latest, At: at),
                new UpdateState(UpdateStage.CheckFailed, At: at, Code: "UPD-02"),
                new UpdateState(UpdateStage.Downloading, Next, true, at, 40),
                new UpdateState(UpdateStage.Restarting, Next, true, at, 100),
            })
            {
                panel.ShowUpdate(state);
                Assert.False(Has<Button>(panel, "update.go"), state.Stage.ToString());
            }
        });
    }

    [Fact]
    public void AFailedLookIsQuietAndCarriesItsCode()
    {
        Sta.Run(() =>
        {
            using var logs = new TempFolder("octo-updates");
            var panel = Panel(new AppConfig(), logs);

            panel.ShowUpdate(new UpdateState(UpdateStage.CheckFailed, At: new DateTime(2026, 12, 6, 14, 5, 0), Code: "UPD-01"));

            var said = panel.UpdateShown.Said;
            Assert.StartsWith(L.T("UpdateCheckFailed", "14:05"), said);
            Assert.Contains("UPD-01", said);
            Assert.Equal(Ui.Sub, ById<TextBlock>(panel, "update.said").Foreground);
        });
    }

    [Fact]
    public void AFailedDownloadCanBeTriedAgain()
    {
        Sta.Run(() =>
        {
            using var logs = new TempFolder("octo-updates");
            var panel = Panel(new AppConfig(), logs);

            panel.ShowUpdate(new UpdateState(UpdateStage.DownloadFailed, Next, CanInstall: true, Code: "UPD-04"));

            Assert.Contains("UPD-04", panel.UpdateShown.Said);
            Assert.Equal(L.T("UpdateInstall"), panel.UpdateShown.Button);
        });
    }

    /// <summary>The public updates by versions; builds are the working repository's count and are not in these words.</summary>
    [Fact]
    public void TheUpdateWordsSpeakOfVersionsNotBuilds()
    {
        var builds = L.All
            .Where(pair => pair.Key.StartsWith("Update", StringComparison.Ordinal) || pair.Key == "StatusUpdate")
            .Where(pair => pair.Value.Any(words => words.Contains("build", StringComparison.OrdinalIgnoreCase)
                                                   || words.Contains("сборк", StringComparison.OrdinalIgnoreCase)))
            .Select(pair => pair.Key)
            .ToList();

        Assert.Empty(builds);
        Assert.Contains("1.0.1-beta", L.T("UpdateAvailable", "1.0.1-beta"));
    }

    [Fact]
    public void ANewBuildIsOnTheStatusLineAndNothingElseIs()
    {
        Sta.Run(() =>
        {
            var line = new StatusLine();
            line.Show(new StatusFacts { LogsWanted = true, LogsFound = true, LogsRunning = true });
            Assert.False(Has<TextBlock>(line, "status.update"));

            line.Show(new StatusFacts { LogsWanted = true, LogsFound = true, LogsRunning = true, NewBuild = "1.0.1-beta" });
            Assert.Equal(L.T("StatusUpdate", "1.0.1-beta"), ById<TextBlock>(line, "status.update").Text);
        });
    }
}
