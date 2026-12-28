using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Threading;
using OctoPreview.Config;
using OctoPreview.Controls;
using OctoPreview.Diagnostics;
using OctoPreview.Localization;

namespace OctoPreview;

/// <summary>
/// Taking in the settings brought from another computer (owner 29.11). Three
/// ways in, one way through: the settings page's button, a file dropped on
/// the window, and - on the first start on a new computer - a file left
/// beside the program or in Downloads. Each says what the file holds and asks;
/// a yes puts the settings in place of these and starts the program again.
/// See Config/SettingsMove.
/// </summary>
public partial class MainWindow
{
    private void StartSettingsMove()
    {
        AllowDrop = true;
        DragOver += (_, e) =>
        {
            e.Effects = DroppedSettings(e) is null ? DragDropEffects.None : DragDropEffects.Copy;
            e.Handled = true;
        };
        Drop += (_, e) =>
        {
            if (DroppedSettings(e) is not { } file) return;
            e.Handled = true;
            DevLog.Note("move", $"dropped on the window: {file}");
            if (GlobalPanel.ReadSettings(file, out var failure) is { } package) TakeSettings(package, found: false);
            else MessageBox.Show(this, failure, L.T("MoveAskTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
        };

        if (!AppConfig.FirstRun || FakeClients.Wanted || FakeClients.NoneWanted)
        {
            OfferFirstRun();
            return;
        }

        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            var folders = new[]
            {
                AppContext.BaseDirectory,
                Path.GetDirectoryName(Environment.ProcessPath ?? "") ?? "",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
            };
            var package = SettingsMove.FindNearby(folders.Where(f => f.Length > 0));
            DevLog.Note("move", package is null ? "first start here - no settings file lying about" : $"first start here - found {package.Path}");
            if (package is not null) TakeSettings(package, found: true);

            // One question at a time: the settings of another computer first, and
            // the first start's own only when those were not taken.
            OfferFirstRun();
        });
    }

    /// <summary>The one .zip being dragged in, or null.</summary>
    private static string? DroppedSettings(DragEventArgs e) =>
        e.Data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } files &&
        files[0].EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? files[0] : null;

    /// <summary>Says what the file holds, and on a yes puts it in place and starts again.</summary>
    private void TakeSettings(SettingsMove.Package package, bool found)
    {
        var said = L.T("MoveAsk",
            Path.GetFileName(package.Path),
            package.ExportedAt == default ? "?" : package.ExportedAt.ToString("dd.MM.yyyy HH:mm"),
            package.ExportedBy.Length > 0 ? package.ExportedBy : "?",
            package.Profiles, package.Groups, package.Pilots, package.Accounts, package.Rules, package.Sounds);
        if (found) said = L.T("MoveFound") + "\n\n" + said;

        var answer = MessageBox.Show(this, said, L.T("MoveAskTitle"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes);
        if (answer != MessageBoxResult.Yes)
        {
            DevLog.Note("move", $"declined: {package.Path}");
            return;
        }

        PutInPlace(package);
    }

    /// <summary>
    /// The settings of a file the player said yes to, in place of these, and the
    /// program started again on them. The yes is the caller's: the question
    /// above, or the import's window, which shows the same before its button.
    /// </summary>
    private void PutInPlace(SettingsMove.Package package)
    {
        // What waits goes down first, then nothing of these settings may be
        // written again: the new ones are about to be on disk.
        AppConfig.FlushSaves();
        ConfigWriter.Close();
        try
        {
            var backup = SettingsMove.Apply(package, AppConfig.DefaultPath);
            DevLog.Note("move", $"settings from {package.Path} in place, the old ones kept as {backup} - restarting");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException)
        {
            ConfigWriter.Reopen();
            var failure = Problems.SettingsApply.ReportAndTell(L.T("MoveApplyFailed", ex.Message), package.Path, ex);
            MessageBox.Show(this, failure, L.T("MoveAskTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        Restart();
    }
}
