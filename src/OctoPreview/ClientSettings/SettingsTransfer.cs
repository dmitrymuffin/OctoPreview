using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace OctoPreview.ClientSettings;

/// <summary>One file laid over another: the reference pilot's over a target's.</summary>
/// <param name="KeepChat">A pilot's file only: the target's own chat windows stay as they are (see <see cref="ChatWindows"/>).</param>
public sealed record CopyStep(SettingsFile Source, SettingsFile Target, bool KeepChat = false);

public enum TransferError
{
    None,
    NothingToDo,
    ClientsRunning,
    SourceUnreadable,
    OutsideRoot,
    BackupFailed,
    CopyFailed,
    NoBackup,
    ChatNotKept,
}

/// <summary>One file held in a dated copy: whose it is and which profile it came from.</summary>
public sealed record BackupEntry(string Installation, string Profile, long Id, bool IsCharacter);

/// <summary>
/// A dated copy as the page shows it: when it was made, before what, and whose
/// files are in it. Enough to choose the right one without opening a zip.
/// </summary>
public sealed record BackupInfo(string Path, DateTime When, string Note, IReadOnlyList<BackupEntry> Entries, bool Automatic = false);

/// <param name="Backup">The zip holding what was there before, when one was written.</param>
/// <param name="Done">How many files were put in place.</param>
/// <param name="Detail">The file or the reason, for the message.</param>
public sealed record TransferResult(TransferError Error, string? Backup, int Done, string Detail)
{
    public bool Ok => Error == TransferError.None;

    /// <summary>The failure's code, or null for none - or for "nothing to do", which is no failure.</summary>
    public Diagnostics.Problem? Problem => Error switch
    {
        TransferError.ClientsRunning   => Diagnostics.Problems.TransferClients,
        TransferError.SourceUnreadable => Diagnostics.Problems.TransferSource,
        TransferError.OutsideRoot      => Diagnostics.Problems.TransferOutside,
        TransferError.BackupFailed     => Diagnostics.Problems.TransferBackup,
        TransferError.CopyFailed       => Diagnostics.Problems.TransferCopy,
        TransferError.NoBackup         => Diagnostics.Problems.TransferNoBackup,
        TransferError.ChatNotKept      => Diagnostics.Problems.TransferChat,
        _                              => null,
    };
}

/// <summary>
/// Lays one pilot's settings over others', the way players have always done it
/// by hand - copy the file, give it the other pilot's number - with the three
/// things the hand forgets.
///
/// It refuses while any client is running. The game writes its settings when a
/// client leaves, so a file changed under a live client is silently written
/// back over on exit, and the player is left believing the copy "did not take".
///
/// It keeps what was there. Every file about to be overwritten goes into a
/// dated zip first, and that zip can be put back with one button; putting it
/// back is itself backed up, so there is no step here that cannot be undone.
///
/// It checks what it spreads. The source has to read as a whole settings file
/// to the byte (see <see cref="BlueMarshal"/>), and every copy is read back and
/// compared, written beside its target and moved into place in one step so a
/// failure half-way leaves the old file, not half of a new one.
///
/// Whole files, as the client wrote them - with one exception the owner asked
/// for on 08.12: a pilot's file can keep the target's own chat windows, and
/// then it is composed (see <see cref="ChatWindows"/>) and read back whole
/// before anything is written. Nothing is touched outside the game's own
/// settings folder.
/// </summary>
public static class SettingsTransfer
{
    /// <summary>The client's process, whatever its window is called.</summary>
    public const string ClientProcess = "exefile";

    private const string BackupPrefix = "eve-settings-";

    /// <summary>The line inside a copy saying what it was made before. Never restored; only read.</summary>
    private const string NoteName = "octopreview-backup.txt";

    private static readonly Regex BackupStamp =
        new(@"^eve-settings-(auto-)?(\d{4}-\d{2}-\d{2}-\d{6})", RegexOptions.CultureInvariant);

    /// <summary>In the name of a copy the tool made on its own, after the clients closed.</summary>
    private const string AutoMark = "auto-";

    private static readonly Regex EntryFile =
        new(@"^core_(char|user)_(\d+)\.dat$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private const string TempSuffix = ".octopreview-tmp";

    /// <summary>Dated copies are small; this many covers months of changing one's mind.</summary>
    public const int BackupsKept = 30;

    /// <summary>
    /// One transfer at a time. The standing order runs on a worker ten seconds
    /// after the last client closes, which is exactly when a player may press
    /// the button by hand; two writers of one file would each take a copy and
    /// then trip over the other's temporary file.
    /// </summary>
    private static readonly object OneAtATime = new();

    /// <summary>
    /// Copies the tool made on its own are counted apart. One is made every
    /// evening the windows moved; in a month they would push out the copy made
    /// by hand before the transfer that mattered. Every set makes its own, so
    /// with three sets this is the fifteen evenings it was with one order.
    /// </summary>
    public const int AutoBackupsKept = 45;

    /// <summary>Where the dated copies go: with the tool's own files, not in the game's folder.</summary>
    public static string DefaultBackupFolder => Path.Combine(Storage.Folder, "eve-settings-backups");

    /// <summary>How many clients are up. Any number above zero and nothing is written.</summary>
    public static int ClientsRunning()
    {
        try
        {
            var found = Process.GetProcessesByName(ClientProcess);
            foreach (var process in found) process.Dispose();
            return found.Length;
        }
        catch (Exception caught)
        {
            Diagnostics.ExceptionWatch.Caught(caught);
            // Cannot tell is not "none": a transfer under a live client is the
            // one outcome this whole class exists to prevent.
            return 1;
        }
    }

    /// <summary>
    /// What would be copied where. A pilot is never copied onto themselves, and
    /// a target named twice is written once.
    /// </summary>
    public static IReadOnlyList<CopyStep> Plan(
        SettingsFile? sourceCharacter, IEnumerable<SettingsFile> targetCharacters,
        SettingsFile? sourceAccount, IEnumerable<SettingsFile> targetAccounts, bool keepChat = false)
    {
        var steps = new List<CopyStep>();

        void Add(SettingsFile? source, IEnumerable<SettingsFile> targets, bool keep)
        {
            if (source is null) return;
            foreach (var target in targets.DistinctBy(t => t.Path, StringComparer.OrdinalIgnoreCase))
                if (!target.Path.Equals(source.Path, StringComparison.OrdinalIgnoreCase))
                    steps.Add(new CopyStep(source, target, keep));
        }

        Add(sourceCharacter, targetCharacters, keepChat);
        Add(sourceAccount, targetAccounts, false);
        return steps;
    }

    /// <summary>
    /// One whole profile over another: every pilot's and every account's file,
    /// under the same name in the other folder. A file the target profile does
    /// not have yet is simply created there.
    /// </summary>
    public static IReadOnlyList<CopyStep> PlanProfile(SettingsProfile source, SettingsProfile target)
    {
        if (source.Path.Equals(target.Path, StringComparison.OrdinalIgnoreCase)) return Array.Empty<CopyStep>();

        return source.Characters.Concat(source.Accounts)
            .Select(file => new CopyStep(file, file with
            {
                Path = Path.Combine(target.Path, Path.GetFileName(file.Path)),
                Size = 0,
            }))
            .ToList();
    }

    /// <summary>
    /// Backs up every target, then puts the source over each. Stops at the first
    /// failure; the backup is already written by then and is named in the result.
    /// </summary>
    /// <param name="eveRoot">The game's settings root. Nothing outside it is written.</param>
    public static TransferResult Apply(
        IReadOnlyList<CopyStep> steps, string eveRoot, string? backupFolder = null,
        Func<int>? clientsRunning = null, DateTime? now = null, string? note = null, bool automatic = false)
    {
        Diagnostics.DevLog.Note("transfer", $"{(automatic ? "auto" : "by hand")}: {steps.Count} file(s) - " +
            string.Join(", ", steps.Select(s => $"{Path.GetFileName(s.Source.Path)} -> {Path.GetFileName(Path.GetDirectoryName(s.Target.Path))}/{Path.GetFileName(s.Target.Path)}")));
        TransferResult result;
        lock (OneAtATime) result = ApplyNow(steps, eveRoot, backupFolder, clientsRunning ?? ClientsRunning, now, note, automatic);
        Diagnostics.DevLog.Note("transfer", $"result {result.Error}, written {result.Done}, copy {Path.GetFileName(result.Backup ?? "-")}" +
                                            (result.Detail.Length > 0 ? $", {result.Detail}" : ""));
        result.Problem?.Report($"{(automatic ? "auto" : "by hand")}, {steps.Count} file(s), written {result.Done}" +
                               (result.Detail.Length > 0 ? $", {result.Detail}" : ""));
        return result;
    }

    private static TransferResult ApplyNow(
        IReadOnlyList<CopyStep> steps, string eveRoot, string? backupFolder,
        Func<int> clientsRunning, DateTime? now, string? note, bool automatic)
    {
        if (steps.Count == 0) return new(TransferError.NothingToDo, null, 0, "");
        if (clientsRunning() > 0) return new(TransferError.ClientsRunning, null, 0, "");

        foreach (var step in steps)
            if (!IsUnder(step.Target.Path, eveRoot) || !SettingsCatalog.IsSettingsFile(Path.GetFileName(step.Target.Path)))
                return new(TransferError.OutsideRoot, null, 0, step.Target.Path);

        // Each source is read once, checked once, and that exact content is what
        // every one of its targets receives.
        var content = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in steps.Select(s => s.Source).DistinctBy(s => s.Path, StringComparer.OrdinalIgnoreCase))
        {
            byte[] bytes;
            try { bytes = File.ReadAllBytes(source.Path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new(TransferError.SourceUnreadable, null, 0, Path.GetFileName(source.Path) + ": " + ex.Message);
            }

            if (BlueMarshal.Problem(bytes) is { } problem)
                return new(TransferError.SourceUnreadable, null, 0, Path.GetFileName(source.Path) + ": " + problem);

            content[source.Path] = bytes;
        }

        // What each target receives: its source, or its source with the
        // target's chat windows. Worked out before anything is written.
        var wanted = new List<byte[]>(steps.Count);
        foreach (var step in steps)
        {
            try { wanted.Add(Wanted(step, content[step.Source.Path])); }
            catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
            {
                Diagnostics.ExceptionWatch.Caught(ex);
                return new(TransferError.ChatNotKept, null, 0, Path.GetFileName(step.Target.Path) + ": " + ex.Message);
            }
        }

        string backup;
        try
        {
            backup = WriteBackup(steps.Select(s => s.Target.Path), eveRoot, backupFolder ?? DefaultBackupFolder, now ?? DateTime.Now, note, automatic);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return new(TransferError.BackupFailed, null, 0, ex.Message);
        }

        // Asked again after the copy: a client launched in the second the copy
        // took would have its settings overwritten under it.
        if (clientsRunning() > 0) return new(TransferError.ClientsRunning, backup, 0, "");

        var done = 0;
        for (var i = 0; i < steps.Count; i++)
        {
            var step = steps[i];
            try
            {
                Put(wanted[i], step.Target.Path, File.GetLastWriteTimeUtc(step.Source.Path));
                done++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new(TransferError.CopyFailed, backup, done, Path.GetFileName(step.Target.Path) + ": " + ex.Message);
            }
        }

        return new(TransferError.None, backup, done, "");
    }

    /// <summary>
    /// Puts a dated copy back. What is there now is backed up first, so putting
    /// back the wrong one is undone the same way.
    /// </summary>
    public static TransferResult Restore(
        string zipPath, string eveRoot, string? backupFolder = null,
        Func<int>? clientsRunning = null, DateTime? now = null, string? note = null)
    {
        Diagnostics.DevLog.Note("transfer", $"going back to {Path.GetFileName(zipPath)}");
        TransferResult result;
        lock (OneAtATime) result = RestoreNow(zipPath, eveRoot, backupFolder, clientsRunning ?? ClientsRunning, now, note);
        Diagnostics.DevLog.Note("transfer", $"going back: {result.Error}, written {result.Done}, copy {Path.GetFileName(result.Backup ?? "-")}" +
                                            (result.Detail.Length > 0 ? $", {result.Detail}" : ""));
        result.Problem?.Report($"going back to {Path.GetFileName(zipPath)}, written {result.Done}" +
                               (result.Detail.Length > 0 ? $", {result.Detail}" : ""));
        return result;
    }

    private static TransferResult RestoreNow(
        string zipPath, string eveRoot, string? backupFolder, Func<int> clientsRunning, DateTime? now, string? note)
    {
        if (!File.Exists(zipPath)) return new(TransferError.NoBackup, null, 0, zipPath);
        if (clientsRunning() > 0) return new(TransferError.ClientsRunning, null, 0, "");

        var entries = new List<(string Target, byte[] Bytes, DateTime Saved)>();
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            foreach (var entry in zip.Entries)
            {
                if (entry.FullName.EndsWith('/')) continue;
                if (entry.FullName == NoteName) continue;

                // A zip is somebody's file by the time it is restored: every entry
                // must land inside the game's settings and be a settings file.
                var target = Path.GetFullPath(Path.Combine(eveRoot, entry.FullName));
                if (!IsUnder(target, eveRoot) || !SettingsCatalog.IsSettingsFile(Path.GetFileName(target)))
                    return new(TransferError.OutsideRoot, null, 0, entry.FullName);

                using var stream = entry.Open();
                using var memory = new MemoryStream();
                stream.CopyTo(memory);
                entries.Add((target, memory.ToArray(), entry.LastWriteTime.UtcDateTime));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return new(TransferError.NoBackup, null, 0, ex.Message);
        }

        if (entries.Count == 0) return new(TransferError.NothingToDo, null, 0, "");

        string backup;
        try
        {
            backup = WriteBackup(entries.Select(e => e.Target), eveRoot, backupFolder ?? DefaultBackupFolder, now ?? DateTime.Now, note);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return new(TransferError.BackupFailed, null, 0, ex.Message);
        }

        if (clientsRunning() > 0) return new(TransferError.ClientsRunning, backup, 0, "");

        var done = 0;
        foreach (var (target, bytes, saved) in entries)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                Put(bytes, target, saved);
                done++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new(TransferError.CopyFailed, backup, done, Path.GetFileName(target) + ": " + ex.Message);
            }
        }

        return new(TransferError.None, backup, done, "");
    }

    /// <summary>The dated copies, newest first.</summary>
    public static IReadOnlyList<string> Backups(string? backupFolder = null)
    {
        var folder = backupFolder ?? DefaultBackupFolder;
        if (!Directory.Exists(folder)) return Array.Empty<string>();

        try
        {
            // By the moment in the name, whoever made the copy: the list the
            // player chooses from is one timeline.
            return Directory.GetFiles(folder, BackupPrefix + "*.zip")
                .OrderByDescending(f => Stamp(f), StringComparer.Ordinal)
                .ThenByDescending(f => Path.GetFileName(f), StringComparer.Ordinal)
                .ToList();
        }
        catch (IOException caught) { Diagnostics.ExceptionWatch.Caught(caught); return Array.Empty<string>(); }
        catch (UnauthorizedAccessException caught) { Diagnostics.ExceptionWatch.Caught(caught); return Array.Empty<string>(); }
    }

    /// <summary>The moment in a copy's name, as written; empty for a name that has none.</summary>
    private static string Stamp(string path)
    {
        var match = BackupStamp.Match(Path.GetFileName(path));
        return match.Success ? match.Groups[2].Value : "";
    }

    private static bool IsAutomatic(string path) => BackupStamp.Match(Path.GetFileName(path)).Groups[1].Success;

    /// <summary>
    /// What a dated copy is: when, before what, whose files. Null for a zip that
    /// cannot be read - it is then simply not offered.
    /// </summary>
    public static BackupInfo? Describe(string zipPath)
    {
        try
        {
            var stamp = BackupStamp.Match(Path.GetFileName(zipPath));
            var when = stamp.Success && DateTime.TryParseExact(stamp.Groups[2].Value, "yyyy-MM-dd-HHmmss",
                           System.Globalization.CultureInfo.InvariantCulture,
                           System.Globalization.DateTimeStyles.None, out var parsed)
                ? parsed
                : File.GetLastWriteTime(zipPath);

            var note = "";
            var entries = new List<BackupEntry>();

            using var zip = ZipFile.OpenRead(zipPath);
            foreach (var entry in zip.Entries)
            {
                if (entry.FullName == NoteName)
                {
                    using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
                    note = reader.ReadToEnd().Trim();
                    if (note.Length > 300) note = note[..300];
                    continue;
                }

                var parts = entry.FullName.Split('/');
                var file = EntryFile.Match(parts[^1]);
                if (parts.Length < 3 || !file.Success || !long.TryParse(file.Groups[2].Value, out var id)) continue;

                var profile = parts[^2];
                if (profile.StartsWith("settings_", StringComparison.OrdinalIgnoreCase)) profile = profile["settings_".Length..];

                entries.Add(new BackupEntry(parts[^3], profile, id,
                    file.Groups[1].Value.Equals("char", StringComparison.OrdinalIgnoreCase)));
            }

            return new BackupInfo(zipPath, when, note, entries, IsAutomatic(zipPath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>Writes the files that exist among <paramref name="targets"/> into a dated zip, by their path under the root.</summary>
    private static string WriteBackup(IEnumerable<string> targets, string eveRoot, string folder, DateTime now,
                                      string? note = null, bool automatic = false)
    {
        Directory.CreateDirectory(folder);

        // Two in the same second - a transfer and its undo - must not collide.
        var prefix = BackupPrefix + (automatic ? AutoMark : "");
        var path = Path.Combine(folder, $"{prefix}{now:yyyy-MM-dd-HHmmss}.zip");
        for (var n = 2; File.Exists(path); n++)
            path = Path.Combine(folder, $"{prefix}{now:yyyy-MM-dd-HHmmss}-{n}.zip");

        var root = Path.GetFullPath(eveRoot);
        var whole = false;
        try
        {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            foreach (var target in targets.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!File.Exists(target)) continue;
                var name = Path.GetRelativePath(root, Path.GetFullPath(target)).Replace('\\', '/');
                zip.CreateEntryFromFile(target, name, CompressionLevel.Optimal);
            }

            // What this copy was made before, in the player's own language: a
            // list of dates says nothing about which one to go back to.
            if (!string.IsNullOrWhiteSpace(note))
            {
                using var writer = new StreamWriter(zip.CreateEntry(NoteName).Open(), new UTF8Encoding(false));
                writer.Write(note.Trim());
            }
        }
        whole = true;
        }
        finally
        {
            // Half a copy is not a copy: left in the folder it was listed as one,
            // and counted against the ones kept.
            if (!whole) try { File.Delete(path); } catch (Exception caught) when (caught is IOException or UnauthorizedAccessException) { Diagnostics.ExceptionWatch.Caught(caught); }
        }

        Prune(folder);
        return path;
    }

    private static void Prune(string folder)
    {
        try
        {
            var all = Backups(folder);
            // Only copies named the way this makes them. One the player renamed
            // to keep - no date in it - sorted as the oldest and went first.
            foreach (var old in all.Where(f => Stamp(f).Length > 0 && !IsAutomatic(f)).Skip(BackupsKept)) File.Delete(old);
            foreach (var old in all.Where(IsAutomatic).Skip(AutoBackupsKept)) File.Delete(old);
        }
        catch (IOException caught) { Diagnostics.ExceptionWatch.Caught(caught); }
        catch (UnauthorizedAccessException caught) { Diagnostics.ExceptionWatch.Caught(caught); }
    }

    /// <summary>
    /// Whether two settings files hold the same bytes right now. Cannot tell is
    /// "differs": a file that will not open is not one to skip a write to.
    /// </summary>
    public static bool SameContent(string a, string b)
    {
        try
        {
            var left = new FileInfo(a);
            var right = new FileInfo(b);
            if (!left.Exists || !right.Exists || left.Length != right.Length) return false;
            return File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// The steps whose target does not hold its source's bytes now - read again
    /// from the disk after a transfer, so "done" is something seen, not assumed.
    /// Empty when every file is what it was meant to be.
    /// </summary>
    public static IReadOnlyList<CopyStep> Unlike(IEnumerable<CopyStep> steps) =>
        steps.Where(s => !Holds(s)).ToList();

    /// <summary>
    /// What the step puts in its target: the source, or - keeping the chat -
    /// the source with the chat windows the target has now. A target with no
    /// file yet has no chat windows of its own and takes the source whole.
    /// </summary>
    public static byte[] Wanted(CopyStep step, byte[] source)
    {
        if (!step.KeepChat || !step.Target.IsCharacter || !File.Exists(step.Target.Path)) return source;
        return ChatWindows.Keep(source, File.ReadAllBytes(step.Target.Path));
    }

    /// <summary>Whether the target already holds what the step would put there, so writing it would change nothing.</summary>
    public static bool Holds(CopyStep step)
    {
        if (step.Source.Path.Equals(step.Target.Path, StringComparison.OrdinalIgnoreCase)) return true;
        if (!step.KeepChat || !step.Target.IsCharacter) return SameContent(step.Source.Path, step.Target.Path);
        try
        {
            if (!File.Exists(step.Target.Path)) return false;
            var target = File.ReadAllBytes(step.Target.Path);
            return ChatWindows.Keep(File.ReadAllBytes(step.Source.Path), target).AsSpan().SequenceEqual(target);
        }
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
        {
            // Cannot tell is "differs": the transfer that follows says why.
            return false;
        }
    }

    /// <summary>
    /// Beside the target, then into place in one move, then read back.
    ///
    /// The file keeps the time the game last saved it. That time is what says
    /// which account a pilot is on (<see cref="AccountEvidence"/>) and when they
    /// were last in the game, and a write of ours says neither: on 16.12 six
    /// files written in one go were taken for a client leaving, and a pilot
    /// was given another pilot's account.
    /// </summary>
    /// <param name="saved">The time for a file that was not there before.</param>
    private static void Put(byte[] bytes, string target, DateTime saved)
    {
        var temp = target + TempSuffix;
        try
        {
            if (File.Exists(target)) saved = File.GetLastWriteTimeUtc(target);
            File.WriteAllBytes(temp, bytes);
            File.SetLastWriteTimeUtc(temp, saved);
            File.Move(temp, target, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch (IOException caught) { Diagnostics.ExceptionWatch.Caught(caught); } catch (UnauthorizedAccessException caught) { Diagnostics.ExceptionWatch.Caught(caught); }
        }

        var written = File.ReadAllBytes(target);
        if (!written.AsSpan().SequenceEqual(bytes))
            throw new IOException("the copy does not match what was written");
    }

    private static bool IsUnder(string path, string root)
    {
        var full = Path.GetFullPath(path);
        var bound = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
        return full.StartsWith(bound, StringComparison.OrdinalIgnoreCase);
    }
}
