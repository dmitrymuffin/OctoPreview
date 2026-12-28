using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using OctoPreview.Diagnostics;
using OctoPreview.Localization;
using OctoPreview.Updates;

namespace OctoPreview.Controls;

/// <summary>
/// The update screen: a newer build is out, and three answers. At the start -
/// update now, ask me when I close, skip this build. On the way out (when the
/// player asked for that) - update and close, close without updating, skip
/// this build and close. Under them our crab walks to and fro while the player
/// decides (<see cref="CrabStrip"/>).
///
/// What "update" does depends on the copy, and the button says which: an
/// installed copy downloads the build here, with the progress on this screen,
/// and puts it in (and starts again, at the start); a copy run from a zip
/// cannot, and its button says it opens the release page.
///
/// The screen only reports the answer (<see cref="Chosen"/>) and shows how the
/// download goes (<see cref="ShowState"/>); the window decides and closes it
/// (<see cref="Finish"/>). Its X is an answer too: "not now" at the start,
/// "close without updating" on the way out - the player was leaving. While the
/// build is downloading or going in, the X does nothing: the progress is the
/// answer the player is waiting for.
///
/// Its own window with no owner: at the start the main window may be in the
/// tray. Shown the ordinary way - never on top of everything, never pulled in
/// front of a game that has the focus; Windows then lights it in the taskbar.
/// </summary>
public sealed class UpdateWindow : Window
{
    private const double ScreenWidth = 440, Inside = Ui.Gap6;

    private readonly TextBlock _said = new()
    {
        Foreground = Ui.Accent,
        FontSize = Ui.CaptionSize,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, Ui.Gap3, 0, 0),
        Visibility = Visibility.Collapsed,
    };

    private readonly List<(Button Button, UpdateChoice Choice)> _buttons = new();
    private readonly CrabStrip _crab;
    private bool _busy, _downloading, _done, _closing;

    public UpdateWindow(Found found, UpdateMoment moment, bool canInstall, string currentBuild)
    {
        Found = found;
        Moment = moment;
        CanInstall = canInstall;

        Title = L.T("UpdateScreenTitle");
        Width = ScreenWidth;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Ui.PageFill;
        Icon = Branding.WindowIcon();
        ShowInTaskbar = true;

        var body = new StackPanel { Margin = new Thickness(Inside, Ui.Gap4 + 4, Inside, Ui.Gap4) };
        body.Children.Add(Ui.Heading(L.T("UpdateScreenHeading", found.Version.Shown)));
        body.Children.Add(Ui.Hint(Lead(moment, canInstall, currentBuild), top: Ui.Gap2));
        AutomationProperties.SetAutomationId(_said, "updatescreen.said");
        body.Children.Add(_said);

        var choices = new StackPanel { Margin = new Thickness(0, Ui.Gap4, 0, 0) };
        foreach (var (choice, key, id, primary) in Choices(moment, canInstall))
        {
            var button = Ui.Button(L.T(key));
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.Padding = new Thickness(12, 8, 12, 8);
            button.Margin = new Thickness(0, choices.Children.Count == 0 ? 0 : Ui.Gap2, 0, 0);
            if (primary) Ui.Primary(button);
            AutomationProperties.SetAutomationId(button, id);
            button.Click += (_, _) => Pick(choice);
            _buttons.Add((button, choice));
            choices.Children.Add(button);
        }
        body.Children.Add(choices);
        body.Children.Add(Ui.Hint(L.T("UpdateSkipHelp"), top: Ui.Gap2));

        _crab = new CrabStrip(ScreenWidth - 2 * Inside - 20) { Margin = new Thickness(0, Ui.Gap4, 0, 0) };
        AutomationProperties.SetAutomationId(_crab, "updatescreen.crab");
        body.Children.Add(_crab);

        var page = new Border { Child = body };
        page.Resources.Add(typeof(Button), Ui.ButtonStyle());
        Content = page;

        SourceInitialized += (_, _) =>
            Interop.Dwm.UseDarkTitleBar(new System.Windows.Interop.WindowInteropHelper(this).Handle);
        Closed += (_, _) => _crab.Stop();
    }

    /// <summary>The build on offer.</summary>
    public Found Found { get; }

    /// <summary>At the start or on the way out.</summary>
    public UpdateMoment Moment { get; }

    /// <summary>An installed copy: "update" downloads and puts the build in. A zip copy opens the page.</summary>
    public bool CanInstall { get; }

    /// <summary>The player answered - a button, or the X. Raised on the window's thread.</summary>
    public event Action<UpdateChoice>? Chosen;

    /// <summary>The walking crab, for a test.</summary>
    internal CrabStrip Crab => _crab;

    /// <summary>The buttons, top to bottom: what each is, and what it says. For a test.</summary>
    internal IReadOnlyList<(UpdateChoice Choice, string Text, bool Enabled)> Buttons =>
        _buttons.Select(b => (b.Choice, (string)b.Button.Content, b.Button.IsEnabled)).ToList();

    /// <summary>The line under the text: how the download goes, or what went wrong. Empty when hidden.</summary>
    internal string Said => _said.Visibility == Visibility.Visible ? _said.Text : "";

    /// <summary>The buttons, in order, for a moment and a copy: (choice, text key, id, the page's main one).</summary>
    internal static IEnumerable<(UpdateChoice, string, string, bool)> Choices(UpdateMoment moment, bool canInstall) => moment switch
    {
        UpdateMoment.Launch => new[]
        {
            (UpdateChoice.UpdateNow, canInstall ? "UpdateNowRestart" : "UpdateOpenPage", "updatescreen.update", true),
            (UpdateChoice.AskOnClose, "UpdateAskOnClose", "updatescreen.ask", false),
            (UpdateChoice.Skip, "UpdateSkip", "updatescreen.skip", false),
        },
        _ => new[]
        {
            (UpdateChoice.UpdateAndClose, canInstall ? "UpdateAndClose" : "UpdatePageAndClose", "updatescreen.update", true),
            (UpdateChoice.JustClose, "UpdateJustClose", "updatescreen.close", false),
            (UpdateChoice.Skip, "UpdateSkipAndClose", "updatescreen.skip", false),
        },
    };

    private static string Lead(UpdateMoment moment, bool canInstall, string currentBuild) => (moment, canInstall) switch
    {
        (UpdateMoment.Launch, true) => L.T("UpdateScreenLaunch", currentBuild),
        (UpdateMoment.Launch, false) => L.T("UpdateScreenLaunchZip", currentBuild),
        (_, true) => L.T("UpdateScreenExit"),
        _ => L.T("UpdateScreenExitZip"),
    };

    private void Pick(UpdateChoice choice)
    {
        if (_busy || _done) return;
        Chosen?.Invoke(choice);
    }

    /// <summary>
    /// How the check stands, while the screen is up: the download's progress,
    /// the build going in, or why it did not. The buttons wait while it is
    /// under way and come back after a failure, to try again or to choose
    /// otherwise.
    /// </summary>
    public void ShowState(UpdateState state)
    {
        if (state.Found is { } found && !found.Version.Equals(Found.Version)) return;

        var build = Found.Version.Shown;
        (string text, bool busy, bool failed) = state.Stage switch
        {
            UpdateStage.Downloading => (L.T("UpdateDownloading", build, state.Percent), true, false),
            UpdateStage.Restarting => (L.T(state.Restarts ? "UpdateRestarting" : "UpdateClosing", build), true, false),
            UpdateStage.DownloadFailed => (Tell(L.T("UpdateDownloadFailed", build), state.Code), false, true),
            UpdateStage.ApplyFailed => (Tell(L.T("UpdateApplyFailed"), state.Code), false, true),
            _ => ("", false, false),
        };

        _busy = busy;
        _downloading = state.Stage == UpdateStage.Downloading;
        foreach (var (button, _) in _buttons) button.IsEnabled = !busy;
        _said.Text = text;
        _said.Foreground = failed ? Ui.Ailing : Ui.Accent;
        _said.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>A word that is not the check's: the browser would not open.</summary>
    public void Say(string text)
    {
        _said.Text = text;
        _said.Foreground = Ui.Ailing;
        _said.Visibility = Visibility.Visible;
    }

    /// <summary>Closes the screen with the answer already given - or with the program, unanswered.</summary>
    public void Finish()
    {
        _done = true;
        _crab.Stop();
        if (!_closing) Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_done)
        {
            _closing = true;
            return;
        }

        // The build is going in and the program is about to close: nothing to
        // answer. While it is still downloading the X is an answer, the same as
        // ever - not now, or just close - and whoever hears it stops the
        // download: a connection that stalled left no way out of this screen.
        if (_busy && !_downloading)
        {
            DevLog.Note("update", "update screen: X while the build is on its way in - kept open");
            e.Cancel = true;
            return;
        }
        if (_downloading) DevLog.Note("update", "update screen: X while downloading - the download is stopped");

        _closing = true;
        _done = true;
        Chosen?.Invoke(Moment == UpdateMoment.Launch ? UpdateChoice.NotNow : UpdateChoice.JustClose);
    }

    private static string Tell(string message, string? code) =>
        code is null ? message : message + " " + L.T("ProblemCode", code);
}
