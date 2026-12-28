using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;

namespace OctoPreview.ClientSettings;

/// <summary>What came of taking a pack in.</summary>
/// <param name="Folder">Where it was unpacked, when it was.</param>
/// <param name="Problem">Why it was not, otherwise.</param>
public sealed record PackResult(string? Folder, string Problem, IReadOnlyDictionary<long, string> Names)
{
    public bool Ok => Folder is not null;
}

/// <summary>
/// A pilot's settings as one file that can be handed to somebody else, and
/// taken in from somebody else.
///
/// A pack is a zip of the game's own files exactly as the client wrote them -
/// a character's, an account's, or both - and a note of the names behind the
/// numbers. Taken in, it is unpacked into the tool's own folder, laid out like
/// a settings profile, and shows up in the "from" list beside the real ones;
/// from there it is carried over by the same road as any other reference, with
/// the same backup and the same checks.
///
/// Taking one in is the one place this tool reads a file a stranger made, so
/// it is strict: only files named like settings files, none of them large,
/// each of them whole to the byte, nothing unpacked anywhere but the pack's
/// own folder. A pack that fails any of it is refused entire.
/// </summary>
public static class SettingsPack
{
    public const string Extension = ".evesettings.zip";

    private const string NoteName = "octopreview-settings.json";
    private const string ProfileFolder = "settings_pack";

    /// <summary>Settings files run to a hundred and some kilobytes. Anything near this is not one.</summary>
    private const long MaxFile = 8 * 1024 * 1024;
    private const int MaxFiles = 64;

    /// <summary>Where packs that were taken in live: with the tool's files, never in the game's.</summary>
    public static string DefaultFolder => Path.Combine(Storage.Folder, "eve-settings-packs");

    private sealed class Note
    {
        public Dictionary<string, string> Names { get; set; } = new();
    }

    /// <summary>Writes the given files, and the names of their owners, into one zip.</summary>
    public static void Export(string path, IEnumerable<SettingsFile> files, IReadOnlyDictionary<long, string> names)
    {
        var list = files.DistinctBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToList();
        if (list.Count == 0) throw new InvalidOperationException("nothing to export");

        // Checked before anything is written: a pack is handed to other people,
        // and a damaged file should stop here rather than on their desk.
        var content = new List<(string Name, byte[] Bytes)>();
        foreach (var file in list)
        {
            var bytes = File.ReadAllBytes(file.Path);
            if (BlueMarshal.Problem(bytes) is { } problem)
                throw new InvalidDataException(Path.GetFileName(file.Path) + ": " + problem);
            content.Add((Path.GetFileName(file.Path), bytes));
        }

        var note = new Note();
        foreach (var file in list.Where(f => f.IsCharacter))
            if (names.TryGetValue(file.Id, out var name)) note.Names[file.Id.ToString()] = name;

        // Beside, then into place: the pack already there is not deleted for
        // one that may fail half written.
        var part = path + ".part";
        try
        {
            if (File.Exists(part)) File.Delete(part);
            using (var zip = ZipFile.Open(part, ZipArchiveMode.Create))
            {
                foreach (var (name, bytes) in content)
                {
                    using var entry = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
                    entry.Write(bytes);
                }

                using var noteEntry = zip.CreateEntry(NoteName, CompressionLevel.Optimal).Open();
                JsonSerializer.Serialize(noteEntry, note);
            }
            File.Move(part, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(part)) try { File.Delete(part); } catch (Exception caught) when (caught is IOException or UnauthorizedAccessException) { Diagnostics.ExceptionWatch.Caught(caught); }
        }
    }

    /// <summary>
    /// Takes a pack in: checks every file, then unpacks it under
    /// <paramref name="folder"/> laid out as a settings profile. Nothing is
    /// written unless the whole pack passes.
    /// </summary>
    public static PackResult Import(string zipPath, string? folder = null)
    {
        folder ??= DefaultFolder;
        var none = new Dictionary<long, string>();

        var files = new List<(string Name, byte[] Bytes)>();
        var names = new Dictionary<long, string>();

        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            if (zip.Entries.Count > MaxFiles) return new(null, "too many files to be a settings pack", none);

            foreach (var entry in zip.Entries)
            {
                // The name as written, with no folder: a pack is flat, and an
                // entry that wants to be somewhere else is not from this tool.
                if (entry.FullName != entry.Name) return new(null, "not a settings pack: " + entry.FullName, none);
                if (entry.Length > MaxFile) return new(null, entry.Name + " is too large to be a settings file", none);

                using var stream = entry.Open();
                using var memory = new MemoryStream();
                stream.CopyTo(memory);
                if (memory.Length > MaxFile) return new(null, entry.Name + " is too large to be a settings file", none);
                var bytes = memory.ToArray();

                if (entry.Name.Equals(NoteName, StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        var note = JsonSerializer.Deserialize<Note>(bytes);
                        foreach (var (id, name) in note?.Names ?? new())
                            if (long.TryParse(id, out var parsed) && name.Length is > 0 and <= 64) names[parsed] = name;
                    }
                    catch (JsonException caught) { Diagnostics.ExceptionWatch.Caught(caught); /* the names are a courtesy; the numbers still work */ }
                    continue;
                }

                if (!SettingsCatalog.IsSettingsFile(entry.Name)) return new(null, "not a settings pack: " + entry.Name, none);
                if (BlueMarshal.Problem(bytes) is { } problem) return new(null, entry.Name + ": " + problem, none);

                files.Add((entry.Name, bytes));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return new(null, ex.Message, none);
        }

        if (files.Count == 0) return new(null, "the pack holds no settings files", none);

        // Named after the zip, made safe: the name is somebody else's.
        var label = Path.GetFileName(zipPath);
        if (label.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)) label = label[..^Extension.Length];
        else label = Path.GetFileNameWithoutExtension(label);
        label = new string(label.Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.').ToArray()).Trim(' ', '.');
        if (label.Length == 0) label = "pack";
        if (label.Length > 60) label = label[..60];

        try
        {
            var target = Path.Combine(folder, label, ProfileFolder);
            if (Directory.Exists(target)) Directory.Delete(target, recursive: true);
            Directory.CreateDirectory(target);

            foreach (var (name, bytes) in files)
                File.WriteAllBytes(Path.Combine(target, name), bytes);

            return new(target, "", names);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new(null, ex.Message, none);
        }
    }

    /// <summary>The packs taken in so far, as profiles the page can offer as a source.</summary>
    public static IReadOnlyList<SettingsProfile> Taken(string? folder = null) =>
        SettingsCatalog.Find(folder ?? DefaultFolder);

    /// <summary>Forgets a pack that was taken in.</summary>
    public static void Remove(SettingsProfile pack, string? folder = null)
    {
        var root = Path.GetFullPath(folder ?? DefaultFolder);
        var home = Path.GetFullPath(Path.Combine(root, pack.Installation));
        if (!home.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return;

        try { if (Directory.Exists(home)) Directory.Delete(home, recursive: true); }
        catch (IOException caught) { Diagnostics.ExceptionWatch.Caught(caught); }
        catch (UnauthorizedAccessException caught) { Diagnostics.ExceptionWatch.Caught(caught); }
    }
}
