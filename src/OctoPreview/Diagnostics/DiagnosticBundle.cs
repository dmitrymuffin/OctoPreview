using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace OctoPreview.Diagnostics;

/// <summary>
/// Everything a bug report needs, in one zip on the desktop.
///
/// The files were always there, in %APPDATA%\OctoPreview, and every report so
/// far has cost a round of "open Explorer, type this path, zip these five".
/// Testers who got that far sent good reports; the ones who did not sent a
/// sentence, and a sentence cannot say which of ten windows would not come
/// forward.
///
/// Read with FileShare.ReadWrite on purpose: the tool is still writing to most
/// of these, and a diagnostic that fails because the thing it diagnoses is
/// running would be a poor joke.
///
/// Nothing is sent anywhere. The zip lands where the player can see it, and
/// they decide whether it goes to anyone.
/// </summary>
public static class DiagnosticBundle
{
    /// <summary>What goes in, in the order somebody reading it would want.</summary>
    private static IEnumerable<string> Files()
    {
        yield return SystemReport.LogPath;
        yield return Boot.LogPath;
        yield return DevLog.LogPath;
        yield return DevLog.LogPath + ".old";
        yield return EventLog.LogPath;
        yield return EventLog.LogPath + ".old";
        yield return Fault.LogPath;
        yield return Fault.LogPath + ".old";
        yield return Clients.WindowSwitcher.TracePath;
        yield return ResourceMeter.LogPath;
        yield return ResourceMeter.LogPath + ".old";
        yield return RenderProbe.LogPath;
        yield return Config.AppConfig.DefaultPath;
    }

    /// <summary>
    /// Writes the zip and returns its path. The desktop rather than the log
    /// folder: the point of the button is that nobody has to find the folder.
    /// </summary>
    /// <param name="folder">Where to put it. The desktop when nothing is given.</param>
    public static string Write(string? folder = null)
    {
        // A fresh look at the clients goes under the session's own notes - not
        // over them: rewritten from scratch here, the file lost every "clients
        // now N" and "after resume" of the session the zip is about. (It is this
        // session's file: the start writes it anew.) And the lines still on
        // their way to the dev and event logs go first.
        SystemReport.NoteAndWait("diagnostics zip");
        LogQueue.Flush(TimeSpan.FromSeconds(3));

        folder ??= Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        Directory.CreateDirectory(folder);

        var path = Path.Combine(folder, $"OctoPreview-diagnostics-{DateTime.Now:yyyy-MM-dd-HHmm}.zip");

        using var zip = new ZipArchive(
            new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None),
            ZipArchiveMode.Create);

        DevLog.Note("life", "diagnostics zip: " + path);
        LogQueue.Flush(TimeSpan.FromSeconds(3));

        // What is in the tool's folder, by name, size and time - copies of the
        // game's settings, a settings file put aside, a log that stopped
        // growing - without carrying any of it. Where to look next, at a glance.
        try
        {
            using var list = new StreamWriter(zip.CreateEntry("files.txt").Open());
            foreach (var file in new DirectoryInfo(Storage.Folder).EnumerateFiles("*", SearchOption.AllDirectories))
                list.WriteLine($"{file.LastWriteTime:yyyy-MM-dd HH:mm:ss}  {file.Length,12:N0}  {Path.GetRelativePath(Storage.Folder, file.FullName)}");
        }
        catch (Exception ex)
        {
            Fault.Log(ex, "listing the tool's folder for the diagnostics zip");
        }

        foreach (var file in Files())
        {
            if (!File.Exists(file)) continue;

            try
            {
                using var source = new FileStream(
                    file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

                using var entry = zip.CreateEntry(Path.GetFileName(file)).Open();
                source.CopyTo(entry);
            }
            catch (Exception ex)
            {
                // One unreadable file must not cost the player the other six.
                Fault.Log(ex, "putting " + Path.GetFileName(file) + " in the diagnostics zip");
            }
        }

        return path;
    }
}
