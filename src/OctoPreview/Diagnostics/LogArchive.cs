using System;
using System.IO;
using System.Linq;

namespace OctoPreview.Diagnostics;

/// <summary>
/// The logs of the last few days, not only the last two files.
///
/// Every log keeps its previous file as .old beside it, and the one before
/// that used to be deleted. With the tool started a few times a day, that
/// lost yesterday: a fight at half past two in the night was asked about the
/// next evening, and its dev log had been pushed out twice over. So the file
/// that would have been deleted comes here instead, named after its log and
/// the moment it was last written, and stays for <see cref="Keep"/> - or until
/// the folder passes <see cref="MaxBytes"/>, oldest first.
/// </summary>
public static class LogArchive
{
    public static string Folder => Path.Combine(Storage.Folder, "history");

    /// <summary>How long an archived log is kept.</summary>
    public static readonly TimeSpan Keep = TimeSpan.FromDays(3);

    /// <summary>The most the folder may hold, whatever the age: a runaway log must not fill a disk.</summary>
    public const long MaxBytes = 256L * 1024 * 1024;

    /// <summary>
    /// Moves a log file into the archive - "dev.log.old" written at 13:11 on the
    /// first becomes "dev 2026-11-01 13-11-59.log" - then lets go of what is
    /// too old or too much. Never throws: a file that cannot be moved stays
    /// where it is, and the caller deletes it as it always did.
    /// </summary>
    public static void Take(string path, string? folder = null, DateTime? now = null)
    {
        folder ??= Folder;
        try
        {
            if (!File.Exists(path)) return;
            Directory.CreateDirectory(folder);

            var name = Path.GetFileName(path);
            if (name.EndsWith(".old", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
            var stem = Path.GetFileNameWithoutExtension(name);
            var ext = Path.GetExtension(name);
            var written = File.GetLastWriteTime(path);

            var target = Path.Combine(folder, $"{stem} {written:yyyy-MM-dd HH-mm-ss}{ext}");
            for (var n = 2; File.Exists(target); n++)
                target = Path.Combine(folder, $"{stem} {written:yyyy-MM-dd HH-mm-ss} ({n}){ext}");
            File.Move(path, target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Held by a reader, or the folder refused: the caller deletes it as before.
        }
        Prune(folder, now ?? DateTime.Now);
    }

    /// <summary>Drops what is older than <see cref="Keep"/>, then the oldest until the folder fits <see cref="MaxBytes"/>.</summary>
    internal static void Prune(string folder, DateTime now, long maxBytes = MaxBytes)
    {
        try
        {
            if (!Directory.Exists(folder)) return;
            var total = 0L;
            foreach (var file in new DirectoryInfo(folder).GetFiles().OrderByDescending(f => f.LastWriteTime))
            {
                total += file.Length;
                if (now - file.LastWriteTime > Keep || total > maxBytes) file.Delete();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The next one tries again.
        }
    }
}
