using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using OctoPreview.Diagnostics;
using OctoPreview.Localization;
using OctoPreview.Updates;

namespace OctoPreview.Controls;

/// <summary>
/// "Check for updates" in General: the switch, and under it where the check
/// stands - the latest build, a newer one with the one button that fits this
/// copy (download and restart for an installed copy, the release page for one
/// run from a zip), or a check that failed, quietly and with its code.
///
/// The panel makes no request itself. The switch and the button are passed to
/// the window (<see cref="UpdatesSwitched"/>, <see cref="UpdateAsked"/>), which
/// owns the check; the window shows what it found through <see cref="ShowUpdate"/>.
/// </summary>
public sealed partial class GlobalPanel
{
    /// <summary>The switch was flipped; the setting is already written.</summary>
    public event Action? UpdatesSwitched;

    /// <summary>The button under the switch was pressed: download and restart, or open the release page.</summary>
    public event Action? UpdateAsked;

    private readonly TextBlock _updateSaid = new()
    {
        Foreground = Ui.Sub,
        FontSize = Ui.CaptionSize,
        TextWrapping = TextWrapping.Wrap,
        VerticalAlignment = VerticalAlignment.Center,
        Visibility = Visibility.Collapsed,
    };

    /// <summary>The one button; in the row only while it can do something, so the page holds no button that does nothing.</summary>
    private readonly Button _updateGo = Ui.Button("");

    private readonly StackPanel _updateUnder = new() { Margin = new Thickness(0, Ui.Gap1, 0, 0) };

    private Border UpdatesRow()
    {
        var on = Switched(L.T("UpdatesRow"), _config.CheckForUpdates, on =>
        {
            _config.CheckForUpdates = on;
            _save();
            DevLog.Note("setting", $"check for updates {(on ? "on" : "off")}");
            UpdatesSwitched?.Invoke();
        });
        AutomationProperties.SetAutomationId(on, "settings.updates");

        AutomationProperties.SetAutomationId(_updateGo, "update.go");
        AutomationProperties.SetAutomationId(_updateSaid, "update.said");
        _updateGo.Margin = new Thickness(0, Ui.Gap2, 0, 0);
        _updateGo.HorizontalAlignment = HorizontalAlignment.Left;
        _updateGo.Click += (_, _) =>
        {
            DevLog.Note("setting", $"update button: {_updateGo.Content}");
            UpdateAsked?.Invoke();
        };

        _updateUnder.Children.Add(_updateSaid);

        ShowUpdate(_config.CheckForUpdates ? new UpdateState(UpdateStage.Waiting) : UpdateState.Off);
        return Ui.SettingRow(L.T("UpdatesRow"), L.T("UpdatesLine"), on, _updateUnder);
    }

    /// <summary>Shows where the check stands. Called on the window's thread.</summary>
    public void ShowUpdate(UpdateState state)
    {
        var build = state.Found?.Version.Shown ?? "";
        var at = state.At?.ToString("HH:mm") ?? "";

        (string text, Brush ink) = state.Stage switch
        {
            UpdateStage.Checking       => (L.T("UpdateChecking"), Ui.Sub),
            UpdateStage.Latest         => (L.T("UpdateLatest", at), Ui.Sub),
            UpdateStage.CheckFailed    => (Tell(L.T("UpdateCheckFailed", at), state.Code), Ui.Sub),
            UpdateStage.Available      => (L.T("UpdateAvailable", build), Ui.Accent),
            UpdateStage.Downloading    => (L.T("UpdateDownloading", build, state.Percent), Ui.Accent),
            UpdateStage.DownloadFailed => (Tell(L.T("UpdateDownloadFailed", build), state.Code), Ui.Ailing),
            UpdateStage.Restarting     => (L.T(state.Restarts ? "UpdateRestarting" : "UpdateClosing", build), Ui.Accent),
            UpdateStage.ApplyFailed    => (Tell(L.T("UpdateApplyFailed"), state.Code), Ui.Ailing),
            _                          => ("", Ui.Sub),
        };

        _updateSaid.Text = text;
        _updateSaid.Foreground = ink;
        _updateSaid.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        // The button only while there is something it can do: a build found, and
        // not already on its way in.
        var offer = state.Found is not null &&
                    state.Stage is UpdateStage.Available or UpdateStage.DownloadFailed or UpdateStage.ApplyFailed;
        _updateGo.Content = L.T(state.CanInstall ? "UpdateInstall" : "UpdateOpenPage");
        var there = _updateUnder.Children.Contains(_updateGo);
        if (offer && !there) _updateUnder.Children.Add(_updateGo);
        else if (!offer && there) _updateUnder.Children.Remove(_updateGo);
    }

    /// <summary>A word under the button that is not the check's: the browser would not open.</summary>
    public void SayUpdate(string text)
    {
        _updateSaid.Text = text;
        _updateSaid.Foreground = Ui.Ailing;
        _updateSaid.Visibility = Visibility.Visible;
    }

    /// <summary>What the row says now - for a test.</summary>
    internal (string Said, string? Button) UpdateShown =>
        (_updateSaid.Visibility == Visibility.Visible ? _updateSaid.Text : "",
         _updateUnder.Children.Contains(_updateGo) ? _updateGo.Content as string : null);

    private static string Tell(string message, string? code) =>
        code is null ? message : message + " " + L.T("ProblemCode", code);
}
