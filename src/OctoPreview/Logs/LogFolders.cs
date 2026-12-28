using System;
using System.IO;

namespace OctoPreview.Logs;

/// <summary>
/// Where the two kinds of log live. EVE writes them side by side:
///
///     Documents\EVE\logs\Gamelogs\   - one file per client session, combat and notify lines
///     Documents\EVE\logs\Chatlogs\   - one file per channel per session
///
/// The player points at one folder and this works out both. Any of the three
/// is accepted - the logs root, Gamelogs itself, or Chatlogs - because every
/// one of them has been pasted into the box by someone, and refusing two of
/// the three would be pedantry.
/// </summary>
public sealed record LogFolders(string Root, string Gamelogs, string Chatlogs)
{
    public const string GamelogsName = "Gamelogs";
    public const string ChatlogsName = "Chatlogs";

    /// <summary>
    /// The shell's Documents path rather than %USERPROFILE%\Documents built by
    /// hand, because Documents is very often redirected into OneDrive - and then
    /// the hand-built path simply does not exist.
    /// </summary>
    public static string DefaultRoot()
    {
        var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        return Path.Combine(docs, "EVE", "logs");
    }

    public static LogFolders Resolve(string? configured)
    {
        // Explorer's "Copy as path" hands the path over in quotes; with them it named no folder.
        var path = string.IsNullOrWhiteSpace(configured) ? DefaultRoot() : configured.Trim().Trim('"').Trim();
        if (path.Length == 0) path = DefaultRoot();
        path = Path.TrimEndingDirectorySeparator(path);

        var leaf = Path.GetFileName(path);
        if (leaf.Equals(GamelogsName, StringComparison.OrdinalIgnoreCase) ||
            leaf.Equals(ChatlogsName, StringComparison.OrdinalIgnoreCase))
        {
            path = Path.GetDirectoryName(path) ?? path;
        }

        return new LogFolders(path,
            Path.Combine(path, GamelogsName),
            Path.Combine(path, ChatlogsName));
    }

    public bool GamelogsExist => Directory.Exists(Gamelogs);
}
