using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace OctoPreview.ClientSettings;

/// <summary>One settings file of the game: a character's, or an account's.</summary>
public sealed record SettingsFile(long Id, string Path, long Size, DateTime Modified, bool IsCharacter);

/// <summary>
/// One settings profile of one installation - a settings_Name folder. The game
/// keeps a file per character and a file per account in it, and everything
/// here happens inside one such folder.
/// </summary>
public sealed record SettingsProfile(
    string Installation,
    string Name,
    string Path,
    IReadOnlyList<SettingsFile> Characters,
    IReadOnlyList<SettingsFile> Accounts)
{
    /// <summary>When the game last wrote anything here. The profile in use is the one written last.</summary>
    public DateTime LastWrite =>
        Characters.Concat(Accounts).Select(f => f.Modified).DefaultIfEmpty(DateTime.MinValue).Max();

    /// <summary>Unique among the profiles found, and stable between runs.</summary>
    public string Key => Installation + "/" + Name;
}

/// <summary>
/// Finds the game's settings on this machine.
///
///     %LOCALAPPDATA%\CCP\EVE\&lt;installation&gt;\settings_&lt;Profile&gt;\
///         core_char_&lt;character id&gt;.dat    windows, panels, the layout of the interface
///         core_user_&lt;account id&gt;.dat      overview, shortcuts, sound, "do not ask again"
///         core_public__.yaml, prefs.ini    the machine's: resolution, graphics, volume
///
/// The first two are what differ between pilots and are what this tool moves.
/// The last two already belong to every pilot in the profile, so there is
/// nothing to share. Nothing here writes, and nothing opens a file - names,
/// sizes and times only.
/// </summary>
public static class SettingsCatalog
{
    private static readonly Regex FileName =
        new(@"^core_(char|user)_(\d+)\.dat$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private const string ProfilePrefix = "settings_";

    /// <summary>Where the game keeps its per-user data.</summary>
    public static string DefaultRoot() =>
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CCP", "EVE");

    /// <summary>Whether a file name is a character's or an account's settings file.</summary>
    public static bool IsSettingsFile(string fileName) => FileName.IsMatch(fileName);

    /// <summary>Every profile that holds at least one settings file, the one written last first.</summary>
    public static IReadOnlyList<SettingsProfile> Find(string? root = null)
    {
        root ??= DefaultRoot();
        var found = new List<SettingsProfile>();
        if (!Directory.Exists(root)) return found;

        foreach (var installation in SafeDirectories(root))
        foreach (var folder in SafeDirectories(installation))
        {
            var leaf = System.IO.Path.GetFileName(folder);
            if (!leaf.StartsWith(ProfilePrefix, StringComparison.OrdinalIgnoreCase)) continue;

            var characters = new List<SettingsFile>();
            var accounts = new List<SettingsFile>();

            foreach (var file in SafeFiles(folder))
            {
                var match = FileName.Match(System.IO.Path.GetFileName(file));
                if (!match.Success || !long.TryParse(match.Groups[2].Value, out var id)) continue;

                try
                {
                    var info = new FileInfo(file);
                    var isCharacter = match.Groups[1].Value.Equals("char", StringComparison.OrdinalIgnoreCase);
                    var entry = new SettingsFile(id, file, info.Length, info.LastWriteTime, isCharacter);
                    (isCharacter ? characters : accounts).Add(entry);
                }
                catch (IOException caught) { Diagnostics.ExceptionWatch.Caught(caught); /* gone between the listing and the look */ }
                catch (UnauthorizedAccessException caught) { Diagnostics.ExceptionWatch.Caught(caught); }
            }

            if (characters.Count == 0 && accounts.Count == 0) continue;

            found.Add(new SettingsProfile(
                System.IO.Path.GetFileName(installation),
                leaf[ProfilePrefix.Length..],
                folder,
                characters.OrderByDescending(f => f.Modified).ToList(),
                accounts.OrderByDescending(f => f.Modified).ToList()));
        }

        return found.OrderByDescending(p => p.LastWrite).ToList();
    }

    private static IEnumerable<string> SafeDirectories(string path)
    {
        try { return Directory.GetDirectories(path); }
        catch (IOException caught) { Diagnostics.ExceptionWatch.Caught(caught); return Array.Empty<string>(); }
        catch (UnauthorizedAccessException caught) { Diagnostics.ExceptionWatch.Caught(caught); return Array.Empty<string>(); }
    }

    private static IEnumerable<string> SafeFiles(string path)
    {
        try { return Directory.GetFiles(path, "core_*.dat"); }
        catch (IOException caught) { Diagnostics.ExceptionWatch.Caught(caught); return Array.Empty<string>(); }
        catch (UnauthorizedAccessException caught) { Diagnostics.ExceptionWatch.Caught(caught); return Array.Empty<string>(); }
    }
}
