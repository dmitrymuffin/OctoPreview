using System;
using System.IO;

namespace OctoPreview;

/// <summary>
/// Where the tool keeps its files, and the one-time move from the name it used to
/// have.
///
/// The folder is part of the tool's identity in the same way the window title is,
/// so renaming the tool renames it - but everything the player has set up lives
/// inside: the layout, the groups, the profiles, and a log index that costs a
/// minute of disk to rebuild. Carrying it over is the whole reason this exists.
/// </summary>
internal static class Storage
{
    private const string Name = "OctoPreview";

    /// <summary>What the folder was called when the tool was EveOverwatch.</summary>
    private const string FormerName = "EveOverwatch";

    /// <summary>
    /// The tool's folder - or, for a copy run against a settings file of its
    /// own (OCTOPREVIEW_CONFIG), the folder that file is in. Such a copy is a
    /// test bench or a second setup, and its logs, backups and switch journal
    /// are its own: written into the player's folder, every start of one pushed
    /// the player's last session out of dev.log.old.
    /// </summary>
    public static string Folder => FolderFor(Environment.GetEnvironmentVariable("OCTOPREVIEW_CONFIG"), Home);

    /// <summary>True for a copy run against a settings file of its own: its folder is not the player's.</summary>
    public static bool IsOwn => !string.Equals(Folder, Home, StringComparison.OrdinalIgnoreCase);

    /// <summary>The rule above, apart from the environment, for a test.</summary>
    internal static string FolderFor(string? custom, string home) =>
        custom is { Length: > 0 } && Path.GetDirectoryName(Path.GetFullPath(custom)) is { Length: > 0 } beside
            ? beside
            : home;

    /// <summary>The player's own folder under AppData, whatever the settings file in use.</summary>
    private static string Home => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Name);

    private static string Former => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), FormerName);

    /// <summary>
    /// Moves the old folder across, once, and only when there is nothing to lose:
    /// an existing new folder means the tool has already run under this name and
    /// the old one is history somebody else can delete.
    ///
    /// A rename is atomic within a volume and takes the index with it. If it fails
    /// - a file held open by a copy that is still shutting down - the settings are
    /// copied instead, because a config carried over without its index costs a
    /// rebuild, and a config not carried over costs the player their whole setup.
    /// </summary>
    public static void Migrate()
    {
        try
        {
            if (Folder != Home || Directory.Exists(Home) || !Directory.Exists(Former)) return;

            try
            {
                Directory.Move(Former, Home);
                return;
            }
            catch (IOException caught)
            {
                Diagnostics.ExceptionWatch.Caught(caught);
                // fall through to the narrower rescue below
            }
            catch (UnauthorizedAccessException caught)
            {
            Diagnostics.ExceptionWatch.Caught(caught);
            }

            Directory.CreateDirectory(Folder);
            foreach (var name in new[] { "config.json", "config.broken.json" })
            {
                var source = Path.Combine(Former, name);
                if (File.Exists(source)) File.Copy(source, Path.Combine(Folder, name), overwrite: false);
            }
        }
        catch (Exception caught)
        {
            Diagnostics.ExceptionWatch.Caught(caught);
            // A tool that refuses to start because it could not tidy up its own
            // folder is worse than one that starts with default settings.
        }
    }
}
