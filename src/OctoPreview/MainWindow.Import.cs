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
/// The import from EVE-O or EVE-X Preview, or from a file of OctoPreview's own
/// settings, over the whole window - see Controls/ImportWindow. One window for the three ways in: the first start's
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
            read: chosen => ReadForImport(chosen, made),
            welcome, file);
        window.Closed += _ =>
        {
            layers.Children.Remove(window);
            closed?.Invoke();
        };

        // Under the window's own buttons: it can still be moved, minimised and closed.
        layers.Children.Insert(layers.Children.Count - 1, window);
    }

    /// <summary>
    /// Whose file it is, and what a yes to it does. A file of another tool makes
    /// a new profile beside the player's own; a file of OctoPreview's settings -
    /// the zip, or the settings file itself - replaces the settings whole and
    /// starts the program again (see MainWindow.Move).
    /// </summary>
    private (ImportOffer? Offer, string? Failure) ReadForImport(string file, Action<Profile> made)
    {
        if (SettingsMove.LooksOurs(file))
        {
            if (SamePath(file, AppConfig.DefaultPath))
            {
                DevLog.Note("import", $"{file} is the settings file in use");
                return (null, Localization.L.T("ImportOwnSame"));
            }
            if (GlobalPanel.ReadSettings(file, out var notOurs) is not { } package) return (null, notOurs);
            return (new ImportOffer("OctoPreview", SettingsMove.Describe(package),
                $"{package.Profiles} profiles, {package.Groups} groups, {package.Pilots} pilots - the settings replaced whole",
                () => PutInPlace(package)), null);
        }

        if (ForeignImport.TryRead(file, out var failure) is not { } plan) return (null, failure);
        return (new ImportOffer(plan.Source, ForeignImport.Describe(plan),
            $"{plan.Previews.Count} previews, {plan.Groups.Count} groups",
            () =>
            {
                var profile = ForeignImport.Make(_config, plan);
                Save();
                made(profile);
            }), null);
    }

    private static bool SamePath(string one, string other)
    {
        try { return string.Equals(Path.GetFullPath(one), Path.GetFullPath(other), StringComparison.OrdinalIgnoreCase); }
        catch (Exception caught) when (caught is ArgumentException or NotSupportedException or PathTooLongException)
        {
            ExceptionWatch.Caught(caught);
            return false;
        }
    }

    /// <summary>The file choice for either tool, opened where such a file is likely to lie.</summary>
    private string? PickForeign()
    {
        var (folder, found) = ForeignTool.WhereAny();
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "EVE-O / EVE-X Preview, OctoPreview (*.json;*.zip)|*.json;*.zip",
            InitialDirectory = Directory.Exists(folder) ? folder : "",
            FileName = found is null ? "" : Path.GetFileName(found),
        };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }
}
