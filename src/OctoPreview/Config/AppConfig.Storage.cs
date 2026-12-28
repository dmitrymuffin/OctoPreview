using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OctoPreview.Config;

/// <summary>
/// Kept only to read an older config. The Log tool is a report now, and how
/// far back it reads is a question asked per report, not a setting.
/// </summary>
public enum LogHistory { None, Day, Week, Month, TwoMonths, Quarter }

public sealed partial class AppConfig
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private string? _loadedPath;

    /// <summary>
    /// Where the settings live. OCTOPREVIEW_CONFIG moves them, which is how a load
    /// test runs a second copy of the tool without touching the real setup.
    /// </summary>
    public static string DefaultPath =>
        Environment.GetEnvironmentVariable("OCTOPREVIEW_CONFIG") is { Length: > 0 } custom
            ? custom
            : Path.Combine(Storage.Folder, "config.json");

    /// <summary>True when there were no settings on disk at the start: a new computer, or a first run.</summary>
    public static bool FirstRun { get; private set; }

    /// <summary>
    /// Settings from text, the way a file is read, for a file of settings
    /// brought from another computer (see SettingsMove). Throws when the
    /// text is not settings this program can work with; nothing is rescued.
    /// </summary>
    public static AppConfig FromJson(string json)
    {
        var config = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions)
                     ?? throw new InvalidDataException("the settings are empty");
        config.Normalise();
        return config;
    }

    /// <summary>The settings as the next save would write them, without saving.</summary>
    public string Snapshot()
    {
        ConfigWriter.Flush();
        Capture();
        SavedBy = Branding.Version;
        return JsonSerializer.Serialize(this, JsonOptions);
    }

    public static AppConfig Load(string? path = null)
    {
        path ??= DefaultPath;
        FirstRun = !File.Exists(path);
        AppConfig config;
        try
        {
            if (File.Exists(path)) KeepBeforeAnotherBuild(path);
            config = File.Exists(path)
                ? JsonSerializer.Deserialize<AppConfig>(RepairedFromSignedCopy(path, ReadPatiently(path)), JsonOptions) ?? new AppConfig()
                : new AppConfig { Language = Localization.L.SystemCode() };   // the first start speaks the system's language
        }
        catch (Exception caught)
        {
            Diagnostics.ExceptionWatch.Caught(caught);

            // A file that could not be OPENED is not a broken one: a scanner, a
            // sync agent, the instance before this one still replacing it. It
            // used to be taken for broken all the same, and the first change
            // after that saved defaults over the real settings.
            var held = caught is IOException or UnauthorizedAccessException;

            // A config that will not parse must not stop the tool from starting - but
            // it must not vanish either. Starting on defaults and saving over it would
            // destroy a layout that took an evening to arrange, and leave nothing to
            // work out why. So the unreadable file is kept beside the new one.
            if (!held) Rescue(path);

            if (FromSignedCopy(path) is { } copy)
            {
                // The same settings, as this build last saved them.
                Diagnostics.Problems.ConfigFromCopy.Report(path + (held ? " could not be opened" : " does not parse"), caught);
                Diagnostics.DevLog.Note("config", $"{path} {(held ? "could not be opened" : "does not read as settings - kept aside")}; started on {Path.GetFileName(ConfigRepair.SignedCopyOf(path))}");
                config = copy;
            }
            else
            {
                Diagnostics.Problems.ConfigUnreadable.Report(path + (held ? " could not be opened" : " does not parse"), caught);
                Diagnostics.DevLog.Note("config", $"{path} {(held ? "could not be opened" : "does not read as settings - kept aside")}, starting on defaults");
                config = new AppConfig { Language = Localization.L.SystemCode() };

                // Defaults must not be saved over settings that are whole: the file
                // nobody could open, or one a newer build wrote with a word this
                // build does not know. Nothing is written in this session.
                if (held || WrittenByNewer(path))
                {
                    ConfigWriter.Close();
                    Diagnostics.Problems.ConfigLeftAlone.Report(path + (held ? " is held by another program" : " was written by a newer build"));
                }
            }
        }

        try
        {
            config.Normalise();
        }
        catch (Exception ex)
        {
            // Parsed, but not a settings file the tool can work with - a hand
            // edit that left a list as null, say. The same answer as a file that
            // will not parse: kept beside, started fresh, and said in errors.log.
            Diagnostics.Problems.ConfigUnreadable.Report(path + " parses but does not hold together", ex);
            Rescue(path);
            config = new AppConfig();
            config.Normalise();
        }

        config._loadedPath = path;

        // What was on the disk, as the tool reads it, for the first save of the
        // session to be compared with.
        try
        {
            var json = JsonSerializer.Serialize(config, JsonOptions);
            ConfigWriter.Loaded(path, json);
            Diagnostics.DevLog.Note("config", $"loaded {path}: {(File.Exists(path) ? new FileInfo(path).Length + " bytes" : "no file - defaults")}");
        }
        catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); }

        return config;
    }

    /// <summary>
    /// The file's text, tried five times over about a second: whatever holds a
    /// settings file - a scanner, a sync agent, the previous instance on its way
    /// out - is done well inside that. ConfigWriter waits the same way to write.
    /// </summary>
    private static string ReadPatiently(string path)
    {
        for (var attempt = 0; ; attempt++)
        {
            try { return File.ReadAllText(path); }
            catch (Exception caught) when (attempt < 4 && caught is IOException or UnauthorizedAccessException)
            {
                Diagnostics.ExceptionWatch.Caught(caught);
                System.Threading.Thread.Sleep(100 * (attempt + 1));
            }
        }
    }

    /// <summary>The settings from config.signed.json - every save writes them there too - or null when there are none to be had.</summary>
    private static AppConfig? FromSignedCopy(string path)
    {
        try
        {
            var copy = ConfigRepair.SignedCopyOf(path);
            return File.Exists(copy) ? JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(copy), JsonOptions) : null;
        }
        catch (Exception caught) when (caught is IOException or UnauthorizedAccessException or JsonException)
        {
            Diagnostics.ExceptionWatch.Caught(caught);
            return null;
        }
    }

    /// <summary>Whether the file names a newer build as its writer; read as text, since it did not parse as settings.</summary>
    private static bool WrittenByNewer(string path)
    {
        try
        {
            var by = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(path), "\"SavedBy\"\\s*:\\s*\"([^\"]*)\"");
            return by.Success && BuildOf(by.Groups[1].Value) is { } theirs
                && int.TryParse(Branding.Build, out var ours) && theirs > ours;
        }
        catch (Exception caught) when (caught is IOException or UnauthorizedAccessException)
        {
            Diagnostics.ExceptionWatch.Caught(caught);
            return false;
        }
    }

    /// <summary>How many copies made for another build are kept, the newest ones.</summary>
    private const int BuildCopies = 5;

    /// <summary>
    /// When the settings on disk were written by another build - or by one from
    /// before builds signed them - copies them to config.before-build136.json
    /// before this build reads or saves anything; a second meeting with other
    /// settings gets a copy of its own, with the time in its name. (It was one
    /// copy per build, made once: going back to a build a second time copied
    /// nothing, and said in the log that it had.) Settings from a newer
    /// build than this one are said in errors.log too (CFG-06): an older build
    /// keeps what it does not know, but it cannot use it. The five newest copies
    /// stay. 16.11: build 116, left running, saved over the accounts of 135, and
    /// the only copy that was left was a tester's.
    /// </summary>
    private static void KeepBeforeAnotherBuild(string path)
    {
        try
        {
            string? savedBy = null;
            using (var doc = JsonDocument.Parse(File.ReadAllText(path)))
                if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                    doc.RootElement.TryGetProperty(nameof(SavedBy), out var by) && by.ValueKind == JsonValueKind.String)
                    savedBy = by.GetString();
            if (savedBy == Branding.Version) return;

            var folder = Path.GetDirectoryName(path) ?? ".";
            var name = Path.GetFileNameWithoutExtension(path);
            var stem = $"{name}.before-build{(Branding.Build.Length > 0 ? Branding.Build : "dev")}";
            var copy = Path.Combine(folder, stem + ".json");
            var bytes = File.ReadAllBytes(path);
            var kept = Directory.GetFiles(folder, stem + "*.json").FirstOrDefault(f => SameBytes(f, bytes));
            if (kept is not null) copy = kept;
            else
            {
                if (File.Exists(copy)) copy = Path.Combine(folder, $"{stem}-{DateTime.Now:yyyyMMdd-HHmmss}.json");
                File.WriteAllBytes(copy, bytes);
            }
            Diagnostics.DevLog.Note("config", $"written by {savedBy ?? "a build that did not sign it"}, read by {Branding.Version}: {(kept is null ? "copied to" : "already kept as")} {Path.GetFileName(copy)}");

            if (BuildOf(savedBy) is { } theirs && int.TryParse(Branding.Build, out var ours) && theirs > ours)
                Diagnostics.Problems.ConfigFromNewer.ReportOnce($"{savedBy} -> {Branding.Version}");

            foreach (var old in Directory.GetFiles(folder, name + ".before-build*.json")
                         .OrderByDescending(File.GetLastWriteTimeUtc).Skip(BuildCopies))
                File.Delete(old);
        }
        catch (Exception caught) when (caught is IOException or UnauthorizedAccessException or JsonException)
        {
            // A file that does not parse is Load's to rescue; a copy that cannot be made is no reason not to start.
            Diagnostics.ExceptionWatch.Caught(caught);
        }
    }

    /// <summary>
    /// The settings as read, or - when a build from before the signed settings
    /// saved them and dropped what it did not know - with that put back from
    /// the signed copy. See <see cref="ConfigRepair"/>. Said in the dev log
    /// field by field and in errors.log (CFG-07); the file as the old build
    /// left it is kept beside.
    /// </summary>
    private static string RepairedFromSignedCopy(string path, string json)
    {
        try
        {
            var signedCopy = ConfigRepair.SignedCopyOf(path);
            if (!File.Exists(signedCopy)) return json;
            if (ConfigRepair.Repair(json, File.ReadAllText(signedCopy)) is not { } repaired) return json;

            File.Copy(path, ConfigRepair.BeforeRepairOf(path), overwrite: true);
            Diagnostics.Problems.ConfigRepaired.Report(
                $"{repaired.Restored.Count} field(s) back from {Path.GetFileName(signedCopy)}, " +
                $"the file as it was kept as {Path.GetFileName(ConfigRepair.BeforeRepairOf(path))}");
            foreach (var field in repaired.Restored.Take(40)) Diagnostics.DevLog.Note("config", "  back: " + field);
            if (repaired.Restored.Count > 40) Diagnostics.DevLog.Note("config", $"  ... and {repaired.Restored.Count - 40} more");
            return repaired.Json;
        }
        catch (Exception caught) when (caught is IOException or UnauthorizedAccessException)
        {
            // A copy that cannot be read is no reason not to start on what there is.
            Diagnostics.ExceptionWatch.Caught(caught);
            return json;
        }
    }

    private static bool SameBytes(string file, byte[] bytes)
    {
        try { return new FileInfo(file).Length == bytes.Length && File.ReadAllBytes(file).AsSpan().SequenceEqual(bytes); }
        catch (Exception caught) when (caught is IOException or UnauthorizedAccessException) { Diagnostics.ExceptionWatch.Caught(caught); return false; }
    }

    private static int? BuildOf(string? version) =>
        version is not null && System.Text.RegularExpressions.Regex.Match(version, @"build (\d+)") is { Success: true } m &&
        int.TryParse(m.Groups[1].Value, out var n) ? n : null;

    /// <summary>
    /// Puts an unreadable config out of harm's way instead of letting the next save
    /// overwrite it. Only ever keeps the newest one: a folder of dated wreckage is
    /// not more useful than a single file called "broken".
    /// </summary>
    private static void Rescue(string path)
    {
        try
        {
            if (!File.Exists(path)) return;

            var beside = Path.Combine(
                Path.GetDirectoryName(path) ?? ".",
                Path.GetFileNameWithoutExtension(path) + ".broken.json");

            File.Copy(path, beside, overwrite: true);
        }
        catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); }
    }

    /// <summary>
    /// Brings a freshly read config up to date: every group gets an identity, and
    /// a config written before profiles existed becomes one profile holding what
    /// it already had. Safe to run twice.
    /// </summary>
    private void Normalise()
    {
        // A hand-edited file can leave any of these as null; the code below
        // and the rest of the tool take every one of them as a list or an object.
        Preview ??= new();
        Profiles ??= new();
        Alerts ??= new();
        Hotkeys ??= new();
        ClientGroups ??= new();
        CharacterGroups ??= new();
        KnownCharacters ??= new();
        CharacterIds = new Dictionary<string, long>(CharacterIds ?? new(), StringComparer.OrdinalIgnoreCase);
        PilotAccounts = new Dictionary<string, string>(PilotAccounts ?? new(), StringComparer.OrdinalIgnoreCase);
        AccountNames ??= new();
        UnlinkedAccountPilots = new HashSet<string>(UnlinkedAccountPilots ?? new(), StringComparer.OrdinalIgnoreCase);
        DeletedAccounts ??= new();
        KnownCharacters.RemoveAll(Clients.WindowEnumerator.IsHelperName);   // remembered from a game helper window, not a pilot
        ClientMemories ??= new();
        Report ??= new();
        Report.Joins ??= new();
        Readings ??= new();
        Readings.Normalise();
        SystemLabel ??= new();
        ClientSettings ??= new();
        ClientSettings.Sets ??= new();
        ClientSettings.Sets.RemoveAll(s => s is null);
        ClientSettings.Sync ??= new();
        OctoPreview.ClientSettings.LayoutSets.TakeInTheOldOrder(ClientSettings);
        foreach (var profile in Profiles) profile.Normalise();
        foreach (var group in CharacterGroups.Concat(ClientGroups)) group.Normalise();
        foreach (var rule in Alerts) rule.Look ??= new();

        foreach (var group in CharacterGroups.Concat(ClientGroups))
            if (string.IsNullOrEmpty(group.Id)) group.Id = Guid.NewGuid().ToString("N");

        // The one incoming-damage rule became two. The old one keeps its
        // settings as the PvE rule - that is what it was answering to most
        // of the time - and the PvP rule arrives with its defaults below.
        foreach (var rule in Alerts)
            if (string.Equals(rule.Kind, "DamageIn", StringComparison.OrdinalIgnoreCase))
                rule.Kind = "DamageInPve";

        // And the one tackle rule became two. The old one keeps its settings
        // as the scram rule; the point rule arrives with its defaults below.
        foreach (var rule in Alerts)
            if (string.Equals(rule.Kind, "TackleOnUs", StringComparison.OrdinalIgnoreCase))
                rule.Kind = "TackleScram";

        // A rule the file does not know about yet is added with its defaults.
        // Rules the player already has are theirs: only the missing kinds come.
        foreach (var rule in DefaultAlerts())
            if (!Alerts.Any(r => string.Equals(r.Kind, rule.Kind, StringComparison.OrdinalIgnoreCase)))
                Alerts.Add(rule);

        // "While it lasts" belongs to the flows - damage and repair coming in.
        // A file that has it on a moment (a scram, a decloak) came from a
        // build that offered it everywhere; those get a plain five seconds.
        foreach (var rule in Alerts)
            if (rule.Look.WhileItLasts && !AlertLook.CanLast(rule.Kind))
                rule.Look.DurationMs = 5000;

        // "Do not read logs" from before the report: the one thing it still
        // means is that the notifications' tail stays off. Read once, dropped.
        if (LegacyLogHistory == LogHistory.None) WatchGameLogs = false;
        LegacyLogHistory = null;

        // The logs were forced on and locked until build 99, so the "off" a file
        // from then holds was never chosen. They start on, once; after that the
        // switches are the player's.
        if (!LogsOnByDefault)
        {
            LogEvents = true;
            DevLog = true;
            LogsOnByDefault = true;
        }

        // Nothing on the name strip, once: no notification word, no figure. It
        // flickered; a player who wants it back ticks it per rule and per figure.
        if (!NameBarQuiet)
        {
            foreach (var rule in Alerts) rule.Look.Caption = false;
            foreach (var row in Readings.Rows.Values) row.Caption = false;
            NameBarQuiet = true;
        }

        // The blinking defaults, once: a rule nobody touched gets the calm look
        // its kind starts with today. A look the player sets afterwards stays.
        if (!CalmLooks)
        {
            CalmTheOldLooks();
            CalmLooks = true;
        }

        // The two trial tint switches of builds 10-14 became one, under the readings.
        if (Preview.TintByDamage || Preview.TintByHeal) Readings.Tint = true;
        Preview.TintByDamage = false;
        Preview.TintByHeal = false;

        // An empty id in a profile is wreckage from when groups could be made
        // without one: it matched every such group at once, which is not a choice
        // anybody made. Dropping it un-ticks those groups rather than leaving a
        // tick that means something nobody asked for.
        foreach (var profile in Profiles)
            profile.Groups.RemoveAll(string.IsNullOrEmpty);

        // And an id no group answers to. A profile ticks the rotations it uses,
        // and one pointing at a group that is not there is a tick nobody can see
        // or clear - the state left behind by deleting a group the profile used,
        // which is how the hot group in particular used to be lost. The card no
        // longer offers to delete that one; this clears up after the builds that
        // did.
        foreach (var profile in Profiles)
            profile.Groups.RemoveAll(id => CharacterGroups.All(g => g.Id != id));

        if (Profiles.Count == 0)
        {
            Profiles.Add(new Profile
            {
                Name = "Default",
                Placements = LegacyPlacements ?? new(),
                PinnedRegions = LegacyPinnedRegions ?? new(),
                ClientFrameColours = LegacyClientFrameColours ?? new(),
                FrameColour = Preview.FrameColour,
                Scale = Preview.Scale,
                Opacity = Preview.Opacity,
                Groups = CharacterGroups.Select(g => g.Id).ToList(),
                Protected = true,
            });
        }

        // A group's own on/off is gone: whether a group works is whether the
        // profile in force uses it, said by the switch beside the group. A group
        // that was switched off is taken out of every profile instead - it
        // answered no keys anywhere, and it still answers none - and is on again
        // as a group, ready for the profile that takes it back.
        foreach (var group in CharacterGroups.Where(g => !g.Enabled))
        {
            foreach (var profile in Profiles) profile.Groups.RemoveAll(id => id == group.Id);
            group.Enabled = true;
        }

        // A config written before profiles could be protected has none. The first
        // one is the one that came out of the migration, so that is the base.
        if (Profiles.Count > 0 && !Profiles.Any(p => p.Protected))
            Profiles[0].Protected = true;

        // Older configs left the global colours empty to mean "the built-in one".
        // There is no built-in one any more: the two colours are always written
        // down, so what the player sees in the palette is what is in force.
        foreach (var profile in Profiles)
        {
            if (profile.FrameColour.Length == 0) profile.FrameColour = PreviewSettings.DefaultBackground;
            if (profile.ActiveColour.Length == 0) profile.ActiveColour = PreviewSettings.DefaultActive;
        }

        LegacyPlacements = null;
        LegacyPinnedRegions = null;
        LegacyClientFrameColours = null;

        Active = Profiles.FirstOrDefault(p => p.Id == ActiveProfileId) ?? Profiles[0];
        ActiveProfileId = Active.Id;
        Adopt();

        // Before Positioned existed, a place of 0,0 was how "unplaced" was
        // written down. Reading it that way once, on load, keeps every existing
        // layout exactly where it is - and from here on the flag says it.
        foreach (var profile in Profiles)
        foreach (var placement in profile.Placements.Values.Concat(profile.BlankPlacements.Values))
            if (!placement.Positioned && (placement.Left != 0 || placement.Top != 0))
                placement.Positioned = true;

        // A config edited by hand, or written by a build before the rule existed,
        // is brought in line the same way an edit in the window would be.
        ReconcileHotGroup();
    }

    /// <summary>
    /// Says "these settings should be on disk", and returns.
    ///
    /// Called from everywhere something changes, which is every notch of a
    /// slider being dragged. The text is produced here, on the caller's thread,
    /// because these lists belong to the UI thread and serialising them from
    /// anywhere else is a crash waiting for a slider; the disk work is
    /// <see cref="ConfigWriter"/>'s, and a burst of these collapses into one.
    ///
    /// Failing silently is not an option: a save that does not happen is
    /// indistinguishable from a setting that does not stick, and that is a bug
    /// nobody can report. Both halves say so in errors.log.
    /// </summary>
    public void TrySave()
    {
        string json;

        try
        {
            Capture();
            SavedBy = Branding.Version;
            json = JsonSerializer.Serialize(this, JsonOptions);
        }
        catch (Exception ex)
        {
            Diagnostics.Problems.ConfigNotPrepared.ReportOnce(ex.GetType().Name, ex);
            return;
        }

        ConfigWriter.Queue(_loadedPath ?? DefaultPath, json);
    }

    /// <summary>
    /// Puts anything still waiting on disk before the process ends. Without
    /// this the last change of a session lives for four hundred milliseconds
    /// and then the window closes on it.
    /// </summary>
    public static void FlushSaves() => ConfigWriter.Flush();

    /// <summary>
    /// The name the current settings are copied to before a reset throws them
    /// away: config.old1.json, then config.old2.json, and so on. Numbered rather
    /// than one overwritten backup, so a player who resets twice does not lose the
    /// first setup to the second reset - every "before" is kept until they clear
    /// them out by hand.
    /// </summary>
    public static string NextBackupName(string? path = null)
    {
        path ??= DefaultPath;
        var dir  = Path.GetDirectoryName(path) ?? "";
        var stem = Path.GetFileNameWithoutExtension(path);   // config
        var ext  = Path.GetExtension(path);                  // .json

        for (var n = 1; ; n++)
        {
            var candidate = Path.Combine(dir, $"{stem}.old{n}{ext}");
            if (!File.Exists(candidate)) return candidate;
        }
    }

    /// <summary>
    /// Puts the settings back to how they come out of the box, having first
    /// written the old ones down beside them.
    ///
    /// The copy is the whole point. Everything a player has arranged lives in
    /// this one file - every preview's place, the groups and their keys, the
    /// profiles, the colours, the alert rules - and a button that throws all of
    /// that away without a way back is a button that will eventually be pressed
    /// by mistake. With the copy, the mistake costs a rename.
    ///
    /// Anything still waiting to be written goes down first, or the copy would
    /// be one change behind and the deferred write would land on the new file.
    /// </summary>
    public static void ResetToDefaults(string? path = null)
    {
        path ??= DefaultPath;

        FlushSaves();

        if (File.Exists(path)) File.Copy(path, NextBackupName(path), overwrite: false);

        new AppConfig().Save(path);
        FlushSaves();
    }

    /// <summary>Saves now, on this thread. Used where the caller means "before the next line".</summary>
    public void Save(string? path = null)
    {
        // Anything already waiting goes first, or queueing over it would drop
        // a write somebody else asked for.
        ConfigWriter.Flush();

        Capture();
        SavedBy = Branding.Version;
        ConfigWriter.Queue(path ?? _loadedPath ?? DefaultPath, JsonSerializer.Serialize(this, JsonOptions));
        ConfigWriter.Flush();
    }
}
