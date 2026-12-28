using System;
using System.Windows;
using OctoPreview.Config;
using OctoPreview.Diagnostics;
using OctoPreview.Localization;

namespace OctoPreview;

/// <summary>
/// "Remove OctoPreview" in the app's settings (owner 28.12): two questions in
/// the system's own boxes, as the reset asks - remove the program? the
/// settings too? - then the installer's uninstall is started with the answer
/// left for it, and the program closes. What is removed and what stays is
/// Updates/Uninstall.
/// </summary>
public partial class MainWindow
{
    private void AskToUninstall()
    {
        DevLog.Note("uninstall", "asked for in the settings");
        if (MessageBox.Show(this, L.T("UninstallAsk"), L.T("UninstallTitle"),
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
        {
            DevLog.Note("uninstall", "declined");
            return;
        }

        // "No" is the answer that loses nothing, so it is the one under Enter.
        var settingsToo = MessageBox.Show(this, L.T("UninstallSettingsAsk"), L.T("UninstallTitle"),
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

        // Nothing of these settings may be written after the uninstall has
        // them: a save landing late would put back a file just removed.
        AppConfig.FlushSaves();
        ConfigWriter.Close();
        if (!Updates.Uninstall.Start(Environment.ProcessPath, settingsToo))
        {
            ConfigWriter.Reopen();
            MessageBox.Show(this, Problems.UninstallStart.Tell(L.T("UninstallFailed")), L.T("UninstallTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _quitting = true;
        _hotkeys.UnregisterAll();
        SingleInstance.Release();
        Close();
    }

    /// <summary>
    /// The uninstall was started from Windows while the program sits in the
    /// tray, and asked it to go (SingleInstance.AskRunningToLeave). Saved and
    /// closed like "Exit" in the tray, with no question on the way out: the
    /// uninstall waits for this process to end before it touches a file.
    /// </summary>
    public void LeaveForUninstall()
    {
        DevLog.Note("life", "the uninstall asked this copy to close");
        _quitting = true;
        Close();
    }
}
