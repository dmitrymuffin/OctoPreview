using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using OctoPreview.Localization;

namespace OctoPreview.Config;

/// <summary>
/// Every setting of the program in one file, to carry to another computer
/// (owner 29.11): profiles, groups, previews and their places, colours,
/// notifications, keys, accounts - and the sound files the notifications
/// play, which live outside the settings.
///
/// The file is a zip: <c>manifest.json</c> says what it is and what it holds,
/// <c>settings.json</c> is the settings as the program saves them, and
/// <c>sounds/</c> the notifications' own sounds. What belongs to this
/// computer alone stays behind: the running clients it remembers, the
/// developer key (sealed for this Windows user, unreadable anywhere else) and
/// software drawing, which was this machine's answer to its own card. The
/// computer taking a file in keeps its own of those.
///
/// Taking a file in replaces the settings whole. The ones there were are
/// copied aside first - config.before-import-....json - so a wrong file costs
/// a rename, and the program starts again on the new ones.
/// </summary>
public static class SettingsMove
{
    public const string Format = "octopreview-settings";
    public const int FormatVersion = 1;

    /// <summary>How a file of settings is named, so the first start can find one lying about.</summary>
    public const string FilePrefix = "OctoPreview-settings";

    private const string ManifestEntry = "manifest.json";
    private const string SettingsEntry = "settings.json";
    private const string SoundsFolder = "sounds/";

    /// <summary>What a file holds, read before anything is written.</summary>
    public sealed record Package(
        string Path, string SettingsJson, DateTime ExportedAt, string ExportedBy,
        int Profiles, int Groups, int Pilots, int Accounts, int Rules, int Sounds,
        IReadOnlyDictionary<string, byte[]> SoundFiles);

    public static string SuggestedName(DateTime now) =>
        $"{FilePrefix}-{now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.zip";

    // ---- out ------------------------------------------------------------------------

    /// <summary>Writes the settings, as the program holds them now, to a file. Returns how many sound files went with them.</summary>
    public static int Export(AppConfig config, string zipPath)
    {
        var node = JsonNode.Parse(config.Snapshot())!.AsObject();
        Strip(node);

        var sounds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // entry -> source file
        if (node["Alerts"] is JsonArray rules)
        {
            foreach (var rule in rules.OfType<JsonObject>())
            {
                var file = rule["SoundFile"]?.GetValue<string>();
                if (string.IsNullOrWhiteSpace(file) || !File.Exists(file)) continue;

                var entry = sounds.FirstOrDefault(s => string.Equals(s.Value, file, StringComparison.OrdinalIgnoreCase)).Key
                            ?? UniqueEntry(sounds, System.IO.Path.GetFileName(file));
                sounds[entry] = file;
                rule["SoundFile"] = entry;
            }
        }

        var manifest = new JsonObject
        {
            ["Format"] = Format,
            ["Version"] = FormatVersion,
            ["ExportedAt"] = DateTime.Now.ToString("o", CultureInfo.InvariantCulture),
            ["ExportedBy"] = Branding.Version,
        };

        var temp = zipPath + ".part";
        if (File.Exists(temp)) File.Delete(temp);
        try
        {
            using (var zip = ZipFile.Open(temp, ZipArchiveMode.Create))
            {
                Write(zip, ManifestEntry, manifest.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
                Write(zip, SettingsEntry, node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
                foreach (var (entry, file) in sounds)
                    zip.CreateEntryFromFile(file, entry);
            }
            File.Move(temp, zipPath, overwrite: true);
        }
        finally
        {
            // A sound file that could not be read must not leave "name.zip.part" in the folder the player chose.
            if (File.Exists(temp)) try { File.Delete(temp); } catch (Exception caught) when (caught is IOException or UnauthorizedAccessException) { Diagnostics.ExceptionWatch.Caught(caught); }
        }
        return sounds.Count;
    }

    /// <summary>
    /// What belongs to a computer and not to the player's setup: the clients
    /// running on it, the developer key sealed for its Windows user, software
    /// drawing chosen for its card, and how fast its backdrop was measured to draw.
    /// </summary>
    private static readonly string[] MachineOnly = { "ClientMemories", "DeveloperKey", "SoftwareRender", "BackdropAwake" };

    private static void Strip(JsonObject node)
    {
        foreach (var name in MachineOnly) node.Remove(name);
    }

    /// <summary>
    /// The computer's own values out of the settings it has now, put into the
    /// ones arriving. A file brings none of them, and replacing the settings
    /// whole used to take them away: a computer on software drawing lost it,
    /// and the developer key had to be entered again.
    /// </summary>
    private static void KeepMachine(JsonObject arriving, string configPath)
    {
        Strip(arriving);
        if (!File.Exists(configPath)) return;

        JsonObject? here;
        try { here = JsonNode.Parse(File.ReadAllText(configPath)) as JsonObject; }
        catch (JsonException caught)
        {
            // Settings that do not read have nothing to keep; the copy aside still holds them.
            Diagnostics.ExceptionWatch.Caught(caught);
            return;
        }
        if (here is null) return;

        foreach (var name in MachineOnly)
            if (here[name] is { } value) arriving[name] = value.DeepClone();
    }

    private static string UniqueEntry(Dictionary<string, string> taken, string name)
    {
        var entry = SoundsFolder + name;
        for (var n = 2; taken.ContainsKey(entry); n++)
            entry = SoundsFolder + System.IO.Path.GetFileNameWithoutExtension(name) + $" ({n})" + System.IO.Path.GetExtension(name);
        return entry;
    }

    private static void Write(ZipArchive zip, string entry, string text)
    {
        using var stream = zip.CreateEntry(entry).Open();
        var bytes = new UTF8Encoding(false).GetBytes(text);
        stream.Write(bytes, 0, bytes.Length);
    }

    // ---- in -------------------------------------------------------------------------

    /// <summary>
    /// Reads a file of settings and says what is in it. Throws
    /// <see cref="InvalidDataException"/> for a file that is not one, and the
    /// usual IO exceptions for one that cannot be read.
    /// </summary>
    public static Package Read(string zipPath)
    {
        using var zip = ZipFile.OpenRead(zipPath);

        var manifestEntry = zip.GetEntry(ManifestEntry) ?? throw new InvalidDataException("no manifest - not a settings file of OctoPreview");
        // A manifest that is JSON but not what this program writes - a list, a
        // number where a word belongs - is "not a settings file" as well, and
        // not an error of ours: it used to come out as the unhandled-error box,
        // at the first start too, where a file lying in Downloads is looked at.
        if (JsonNode.Parse(ReadText(manifestEntry)) is not JsonObject manifest)
            throw new InvalidDataException("the manifest is not what this program writes");
        if (Word(manifest, "Format") != Format)
            throw new InvalidDataException("the manifest names another format");

        var settingsEntry = zip.GetEntry(SettingsEntry) ?? throw new InvalidDataException("no settings in the file");
        var json = ReadText(settingsEntry);

        // It has to be settings this program can read, before anything is replaced.
        var config = AppConfig.FromJson(json);

        var sounds = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in zip.Entries.Where(e => e.FullName.StartsWith(SoundsFolder, StringComparison.OrdinalIgnoreCase) && e.Length > 0))
        {
            using var stream = entry.Open();
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            sounds[entry.FullName] = copy.ToArray();
        }

        DateTime.TryParse(Word(manifest, "ExportedAt"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at);
        var pilots = config.KnownCharacters.Count;
        return new Package(zipPath, json, at, Word(manifest, "ExportedBy") ?? "",
            config.Profiles.Count, config.CharacterGroups.Count(g => !g.Hot), pilots, config.Accounts().Count(),
            config.Alerts.Count(r => r.Enabled), sounds.Count, sounds);
    }

    // ---- the settings file itself ---------------------------------------------------

    /// <summary>
    /// A file of OctoPreview's settings in either shape (owner 28.12, "импорт из
    /// нашего собственного превью"): the zip "Save to a file" writes, or the
    /// settings file as it lies in the program's folder - config.json or one of
    /// its copies - which is what is left when the program is removed and its
    /// settings kept, and what a player copies by hand from another computer.
    /// Throws as <see cref="Read"/> does.
    /// </summary>
    public static Package ReadAny(string path) => LooksZipped(path) ? Read(path) : ReadBare(path);

    /// <summary>
    /// True for a file the import should read as OctoPreview's own and not as
    /// another tool's: any zip, and a JSON file with the two lists every
    /// settings file of ours has and neither EVE-O's nor EVE-X's does. A file
    /// that does not open or parse is not ours to say - the other reader names
    /// what is wrong with it.
    /// </summary>
    public static bool LooksOurs(string path)
    {
        try { return LooksZipped(path) || IsSettings(JsonNode.Parse(File.ReadAllText(path, Encoding.UTF8))); }
        catch (Exception caught) when (caught is IOException or UnauthorizedAccessException or JsonException)
        {
            Diagnostics.ExceptionWatch.Caught(caught);
            return false;
        }
    }

    private static bool LooksZipped(string path)
    {
        if (path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return true;
        try
        {
            using var file = File.OpenRead(path);
            return file.ReadByte() == 'P' && file.ReadByte() == 'K';
        }
        catch (Exception caught) when (caught is IOException or UnauthorizedAccessException)
        {
            Diagnostics.ExceptionWatch.Caught(caught);
            return false;
        }
    }

    private static bool IsSettings(JsonNode? node) =>
        node is JsonObject settings && settings[nameof(AppConfig.Profiles)] is JsonArray && settings[nameof(AppConfig.CharacterGroups)] is JsonArray;

    /// <summary>The settings file as it is: no manifest, no sounds of its own - the rules keep the paths they had.</summary>
    private static Package ReadBare(string path)
    {
        var json = File.ReadAllText(path, Encoding.UTF8);
        if (JsonNode.Parse(json) is not JsonObject node || !IsSettings(node))
            throw new InvalidDataException("not a settings file of OctoPreview");

        var config = AppConfig.FromJson(json);
        return new Package(path, json, File.GetLastWriteTime(path), Word(node, nameof(AppConfig.SavedBy)) ?? "",
            config.Profiles.Count, config.CharacterGroups.Count(g => !g.Hot), config.KnownCharacters.Count, config.Accounts().Count(),
            config.Alerts.Count(r => r.Enabled), 0, new Dictionary<string, byte[]>());
    }

    /// <summary>
    /// What a file of our own settings holds and what a yes does, for the
    /// import's window: a line set in by two spaces is an item of the one above.
    /// </summary>
    public static string Describe(Package package) => string.Join("\n",
        L.T("MoveWillReplace"),
        "  " + L.T("MoveHoldsProfiles", package.Profiles),
        "  " + L.T("MoveHoldsGroups", package.Groups),
        "  " + L.T("MoveHoldsPilots", package.Pilots),
        "  " + L.T("MoveHoldsAccounts", package.Accounts),
        "  " + L.T("MoveHoldsRules", package.Rules),
        "",
        L.T("MoveKeepsCurrent"));

    /// <summary>A word of the manifest, or null when it is missing or is not a word.</summary>
    private static string? Word(JsonObject from, string name) =>
        from[name] is JsonValue value && value.TryGetValue<string>(out var word) ? word : null;

    private static string ReadText(ZipArchiveEntry entry)
    {
        using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
        return reader.ReadToEnd();
    }

    /// <summary>
    /// Puts the file's settings in place of these: the current file copied
    /// aside, the sounds unpacked beside the settings, the paths made this
    /// computer's. Returns the name of the copy. The caller must not save
    /// the settings it holds after this - see <see cref="ConfigWriter.Close"/>.
    /// </summary>
    public static string Apply(Package package, string configPath)
    {
        var folder = System.IO.Path.GetDirectoryName(configPath) ?? ".";
        Directory.CreateDirectory(folder);

        var backup = System.IO.Path.Combine(folder,
            $"{System.IO.Path.GetFileNameWithoutExtension(configPath)}.before-import-{DateTime.Now:yyyyMMdd-HHmmss}.json");
        if (File.Exists(configPath)) File.Copy(configPath, backup, overwrite: false);

        var node = JsonNode.Parse(package.SettingsJson)!.AsObject();
        KeepMachine(node, configPath);

        // The sounds, next to the settings, and the rules pointed at them.
        var soundDir = System.IO.Path.Combine(folder, "sounds");
        if (package.SoundFiles.Count > 0) Directory.CreateDirectory(soundDir);
        var placed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (entry, bytes) in package.SoundFiles)
        {
            var target = System.IO.Path.Combine(soundDir, System.IO.Path.GetFileName(entry));
            File.WriteAllBytes(target, bytes);
            placed[entry] = target;
        }
        if (node["Alerts"] is JsonArray rules)
            foreach (var rule in rules.OfType<JsonObject>())
                if (rule["SoundFile"]?.GetValue<string>() is { Length: > 0 } file && file.StartsWith(SoundsFolder, StringComparison.OrdinalIgnoreCase))
                    rule["SoundFile"] = placed.TryGetValue(file, out var path) ? path : "";

        // A log folder that is not on this computer: found the usual way instead.
        if (node["GameLogDirectory"]?.GetValue<string>() is { Length: > 0 } logs && !Directory.Exists(logs))
            node.Remove("GameLogDirectory");

        // Nothing to welcome a player to who brought their setup along.
        node["Welcomed"] = true;

        // Written by this build, and signed so. A file from before the signed
        // settings - an old copy, a zip of an old build - would otherwise be
        // "repaired" at the next start from the signed copy of the settings it
        // has just replaced: the two setups mixed, field by field.
        node[nameof(AppConfig.SavedBy)] = Branding.Version;

        var temp = configPath + ".import";
        File.WriteAllText(temp, node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
        File.Move(temp, configPath, overwrite: true);
        return System.IO.Path.GetFileName(backup);
    }

    // ---- lying about ----------------------------------------------------------------

    /// <summary>
    /// A settings file left where a player moving to a new computer would put
    /// it: beside the program, or in Downloads. The newest one that reads, or null.
    /// </summary>
    public static Package? FindNearby(IEnumerable<string> folders)
    {
        var candidates = new List<FileInfo>();
        foreach (var folder in folders.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try { candidates.AddRange(new DirectoryInfo(folder).GetFiles(FilePrefix + "*.zip")); }
            catch (Exception caught) when (caught is IOException or UnauthorizedAccessException) { Diagnostics.ExceptionWatch.Caught(caught); }
        }

        foreach (var file in candidates.OrderByDescending(f => f.LastWriteTimeUtc))
        {
            try { return Read(file.FullName); }
            catch (Exception caught) when (caught is InvalidDataException or IOException or UnauthorizedAccessException or JsonException)
            {
                Diagnostics.DevLog.Note("move", $"{file.Name} beside the program is not a settings file that reads: {caught.Message}");
            }
        }
        return null;
    }
}
