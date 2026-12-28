using System;
using System.IO;
using System.Linq;
using System.Windows.Controls;
using OctoPreview.Config;
using OctoPreview.Controls;
using OctoPreview.Diagnostics;
using OctoPreview.Import;

namespace OctoPreview;

/// <summary>
/// The import from EVE-O or EVE-X Preview, over the whole window - see
/// Controls/ImportWindow. One window for the three ways in: the first start's
/// question, the profile menu and Settings.
///
/// The first start asks once, of a player with nothing of their own - no
/// preview placed, no group made - and never again after either answer.
/// </summary>
public partial class MainWindow
{
    /// <summary>Everything the window shows, one over another; the window's own buttons are the last and stay on top.</summary>
    private Grid? _layers;

    private void OfferFirstRun()
    {
        var fresh = !_config.Welcomed
            && _config.Placements.Count == 0
            && _config.CharacterGroups.All(g => g.Hot);
        if (!fresh || _layers is null || _quitting) return;

        // A test run with made-up clients has work to do in the window.
        if (FakeClients.Wanted || FakeClients.NoneWanted) return;

        ShowImport(welcome: true, file: null,
            made: profile => Dispatcher.BeginInvoke(() => SwitchProfile(profile.Id)),
            closed: () =>
            {
                _config.Welcomed = true;
                Save();
            });
        DevLog.Note("first-run", "offered");
    }

    /// <summary>
    /// The import asked for, from the profile menu or Settings: the file first,
    /// in the system's own dialog, then our window with what the file holds -
    /// or with why it does not fit and the way to choose another.
    /// </summary>
    /// <param name="made">Told of the profile made, to put it in force and say so where the import was asked for.</param>
    private void StartImport(Action<Profile> made)
    {
        if (_layers is null || _layers.Children.OfType<ImportWindow>().Any()) return;
        DevLog.Note("import", "asked for the other tool's file");
        if (PickForeign() is not { } file)
        {
            DevLog.Note("import", "no file chosen");
            return;
        }
        ShowImport(welcome: false, file, made, closed: null);
    }

    private void ShowImport(bool welcome, string? file, Action<Profile> made, Action? closed)
    {
        if (_layers is not { } layers) return;

        ImportWindow? window = null;
        window = new ImportWindow(
            pick: PickForeign,
            read: chosen => (ForeignImport.TryRead(chosen, out var failure), failure),
            take: plan =>
            {
                var profile = ForeignImport.Make(_config, plan);
                Save();
                made(profile);
            },
            welcome, file);
        window.Closed += _ =>
        {
            layers.Children.Remove(window);
            closed?.Invoke();
        };

        // Under the window's own buttons: it can still be moved, minimised and closed.
        layers.Children.Insert(layers.Children.Count - 1, window);
    }

    /// <summary>The file choice for either tool, opened where such a file is likely to lie.</summary>
    private string? PickForeign()
    {
        var (folder, found) = ForeignTool.WhereAny();
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "EVE-O / EVE-X Preview (*.json)|*.json",
            InitialDirectory = Directory.Exists(folder) ? folder : "",
            FileName = found is null ? "" : Path.GetFileName(found),
        };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }
}
