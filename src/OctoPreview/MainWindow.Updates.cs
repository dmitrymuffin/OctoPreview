using System;
using System.Diagnostics;
using OctoPreview.Config;
using OctoPreview.Controls;
using OctoPreview.Diagnostics;
using OctoPreview.Localization;
using OctoPreview.Updates;

namespace OctoPreview;

/// <summary>
/// The update check, wired to the window. A look at once at the start, and the
/// update screen if it found a build the player has not skipped; then a look
/// every quarter of an hour, which only changes the settings row, the status
/// line and the side menu - there an update button comes up, and a press on it
/// opens the same screen.
/// On the player's own way out - the tray's Exit, or the window's X when it
/// does not close to the tray - the screen comes back if they asked for that.
/// The answers turn into the release page (a zip copy) or a download and the
/// updater (an installed copy). See Updates/UpdateCheck and Updates/UpdateFlow.
/// </summary>
public sealed partial class MainWindow
{
    private UpdateCheck? _updates;
    private UpdateFlow? _updateFlow;
    private UpdateWindow? _updateScreen;

    /// <summary>The player left from the tray: their own Exit, not a restart, a reset or an update.</summary>
    private bool _playerQuits;

    /// <summary>The way out was asked about and answered: closing now goes through.</summary>
    private bool _exitAnswered;

    /// <summary>
    /// The looks after the one at the start, while the program runs - a tray
    /// copy can run for days (owner, 28.12: at every start, then about every
    /// quarter of an hour). GitHub gives an address without a login 60 requests
    /// an hour; this is four of them.
    /// </summary>
    internal static readonly TimeSpan UpdateLookEvery = TimeSpan.FromMinutes(15);

    private void StartUpdates()
    {
        // A load bench of made-up clients is not a copy anybody updates.
        if (FakeClients.Wanted) return;

        var current = ReleaseVersion.Current;
        IReleaseFeed feed = (IReleaseFeed?)InstalledUpdates.TryCreate(Branding.RepoUrl, prerelease: current?.IsPrerelease ?? true)
                            ?? new GitHubReleases(Branding.RepoUrl);
        DevLog.Note("update", $"this is {current?.ToString() ?? Branding.Version}, {(feed.CanInstall ? "installed" : "run from a zip")}; " +
                              $"check {(_config.CheckForUpdates ? "on" : "off")}, releases of {Branding.RepoUrl}" +
                              (_config.SkippedUpdate is { } skipped ? $"; skipped {skipped}" : ""));

        _updates = new UpdateCheck(() => _config.CheckForUpdates, feed, current);
        _updates.Changed += state => Dispatcher.BeginInvoke(() => ShowUpdate(state));
        _updateFlow = new UpdateFlow(_updates,
            skipped: () => _config.SkippedUpdate,
            skip: build => Dispatcher.Invoke(() =>
            {
                _config.SkippedUpdate = build;
                Save();
            }),
            show: (found, moment) => Dispatcher.BeginInvoke(() => OpenUpdateScreen(found, moment)));
        ShowUpdate(_updates.State);

        // The look at the start is the flow's, made now; the timer's first turn is a quarter of an hour away.
        _updates.Start(UpdateLookEvery, UpdateLookEvery);
        _ = _updateFlow.Launch();
    }

    private void ShowUpdate(UpdateState state)
    {
        _globalPanel?.ShowUpdate(state);
        _updateScreen?.ShowState(state);
        _shell?.ShowUpdate(Shell.UpdateOffer.From(state, skipped: state.Found is { } found && _updateFlow?.IsSkipped(found) == true));
        UpdateStatus();
    }

    /// <summary>
    /// The update button of the side menu: the update screen, with the three
    /// answers of the start - the button itself updates nothing, so a stray
    /// press in a fight is a window to close.
    /// </summary>
    private void OnUpdateMenuPressed()
    {
        if (_updateFlow?.Offer() is { } found) OpenUpdateScreen(found, UpdateMoment.Launch);
    }

    /// <summary>A newer build for the status line, while one is on offer.</summary>
    private string? NewBuild() =>
        _updates?.State is { Found: { } found, Stage: UpdateStage.Available or UpdateStage.DownloadFailed or UpdateStage.ApplyFailed }
            ? found.Version.Shown
            : null;

    /// <summary>The button under "Check for updates": the page, or the download and the restart. Skipped builds too.</summary>
    private void OnUpdateAsked()
    {
        if (_updates is not { State.Found: { } found } updates) return;

        if (!updates.CanInstall) OpenReleasePage(found.Page);
        else Install(restart: true);
    }

    private void OpenUpdateScreen(Found found, UpdateMoment moment)
    {
        if (_updates is null) return;
        if (_updateScreen is { } open)
        {
            open.Activate();
            return;
        }

        var screen = new UpdateWindow(found, moment, _updates.CanInstall, ReleaseVersion.Current?.Shown ?? Branding.Shown);
        screen.Chosen += choice => OnUpdateChosen(screen, choice);
        screen.Closed += (_, _) =>
        {
            if (_updateScreen == screen) _updateScreen = null;
        };
        _updateScreen = screen;
        DevLog.Note("update", $"update screen shown ({moment.ToString().ToLowerInvariant()}) for {found.Version}, " +
                              $"{(_updates.CanInstall ? "installed" : "zip")} copy");
        screen.Show();
        screen.ShowState(_updates.State);
    }

    private void OnUpdateChosen(UpdateWindow screen, UpdateChoice choice)
    {
        if (_updates is null || _updateFlow is null) return;
        var found = screen.Found;

        // The screen's X while the build was downloading: the download stops,
        // and the answer is the X's usual one - the program stays, or closes.
        if (choice is UpdateChoice.NotNow or UpdateChoice.JustClose) _updates.CancelDownload();
        _updateFlow.Chose(choice, found, screen.Moment);

        switch (choice)
        {
            case UpdateChoice.UpdateNow when _updates.CanInstall:
                Install(restart: true);
                break;
            case UpdateChoice.UpdateNow:
                // A page that would not open is said on the screen, which stays for another answer.
                if (OpenReleasePage(found.Page)) screen.Finish();
                break;
            case UpdateChoice.UpdateAndClose when _updates.CanInstall:
                Install(restart: false);
                break;
            case UpdateChoice.UpdateAndClose:
                if (OpenReleasePage(found.Page))
                {
                    screen.Finish();
                    LeaveNow();
                }
                break;
            case UpdateChoice.Skip when screen.Moment == UpdateMoment.Exit:
            case UpdateChoice.JustClose:
                screen.Finish();
                LeaveNow();
                break;
            default:
                // Ask me when I close, skip at the start, or the X at the start: the screen goes, the program stays.
                screen.Finish();
                break;
        }

        // A version just skipped leaves the menu.
        if (choice == UpdateChoice.Skip) ShowUpdate(_updates.State);
    }

    /// <summary>
    /// Downloads the build on offer and starts the updater; the progress shows in
    /// Settings and on the update screen, if it is up. <paramref name="restart"/>
    /// false is the update chosen on the way out: put in, not started.
    /// </summary>
    private void Install(bool restart)
    {
        if (_updates is not { } updates) return;
        _ = updates.Download(prepare: found => Dispatcher.Invoke(() =>
            {
                // What the new build reads at its start is what is on disk.
                DevLog.Note("life", $"update to {found.Version}: saving, then the updater, then closing");
                Save();
                AppConfig.FlushSaves();
            }),
            close: _ => Dispatcher.BeginInvoke(() => CloseForUpdate()),
            restart);
    }

    /// <summary>
    /// The update screen on the player's own way out, when they asked for it at
    /// the start and the build is still on offer. True when it is up (and the
    /// close is to wait for the answer); false to close as usual.
    /// </summary>
    private bool AskBeforeLeaving()
    {
        // A restart, a reset, an update or a failed start is not the player leaving.
        if (_exitAnswered || (_quitting && !_playerQuits)) return false;

        if (_updateScreen is { Moment: UpdateMoment.Exit } asking)
        {
            asking.Activate();
            return true;
        }
        if (_updateFlow?.AtExit() is not { } found) return false;

        // The screen from the start, still up and unanswered, gives way to this one.
        _updateScreen?.Finish();
        _updateScreen = null;
        DevLog.Note("update", $"leaving: asked at the start to ask now about {found.Version}");
        Dispatcher.BeginInvoke(() => OpenUpdateScreen(found, UpdateMoment.Exit));
        return true;
    }

    /// <summary>The way out was answered: close, this time without asking.</summary>
    private void LeaveNow()
    {
        _exitAnswered = true;
        _quitting = true;
        Dispatcher.BeginInvoke(() => Close());
    }

    /// <summary>
    /// The updater has started and waits for this process to leave; it then
    /// puts the new build in place and, unless this was the update on the way
    /// out, starts it. Closing the ordinary way saves the rest and lets go of
    /// the hotkeys and the single-instance claim.
    /// </summary>
    private void CloseForUpdate()
    {
        _updateScreen?.Finish();
        _exitAnswered = true;
        _quitting = true;
        _hotkeys.UnregisterAll();
        SingleInstance.Release();
        Close();
    }

    /// <summary>Opens the release page in the browser; false, said in Settings and on the screen, when it would not open.</summary>
    private bool OpenReleasePage(string page)
    {
        try
        {
            Process.Start(new ProcessStartInfo(page) { UseShellExecute = true });
            DevLog.Note("update", $"release page opened: {page}");
            return true;
        }
        catch (Exception ex)
        {
            var said = Problems.UpdatePage.ReportAndTell(L.T("UpdatePageFailed", page), page, ex);
            _globalPanel?.SayUpdate(said);
            _updateScreen?.Say(said);
            return false;
        }
    }
}
