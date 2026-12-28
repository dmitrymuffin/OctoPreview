using System;
using System.IO;

namespace OctoPreview.Diagnostics;

/// <summary>
/// The one place a swallowed exception is written down.
///
/// An overlay must not die on a stray IO error, so a great deal is caught and
/// carried on from. Caught silently, though, a failing config save looks like
/// a setting that "does not stick" - and there is nothing to send with the
/// report. Everything caught on purpose goes through here, into errors.log.
/// </summary>
public static class Fault
{
    public static string LogPath => Path.Combine(Storage.Folder, "errors.log");

    /// <summary>
    /// Where the file is rolled over. Big enough to hold a session's worth of
    /// a repeating fault, small enough to send by hand.
    /// </summary>
    private const long Cap = 512 * 1024;

    public static void Log(Exception ex, string? doing = null)
    {
        try
        {
            var dir = Path.GetDirectoryName(LogPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            // One writer at a time, as Note has it: two reports at once from two
            // threads, and the second found the file held and was lost.
            lock (Gate)
            {
                Roll();

                File.AppendAllText(LogPath,
                    $"=== {DateTime.Now:yyyy-MM-dd HH:mm:ss}{(doing is null ? "" : " while " + doing)} ===" +
                    Environment.NewLine + "code: " + ErrorCodes.Of(ex) +
                    Environment.NewLine + ex + Environment.NewLine + Environment.NewLine);
            }
        }
        catch
        {
            // Logging must never be the thing that crashes the crash handler.
        }
    }

    /// <summary>
    /// Something worth a line in the error log that is not an exception: the
    /// window freezing, the mouse hook found dropped. Written from any thread.
    /// </summary>
    public static void Note(string what, string detail)
    {
        try
        {
            var dir = Path.GetDirectoryName(LogPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            lock (Gate)
            {
                Roll();
                File.AppendAllText(LogPath,
                    $"=== {DateTime.Now:yyyy-MM-dd HH:mm:ss} {what} ===" + Environment.NewLine + detail + Environment.NewLine + Environment.NewLine);
            }
        }
        catch
        {
            // Logging must never be the thing that crashes anything.
        }
    }

    private static readonly object Gate = new();

    /// <summary>
    /// Moves a full log aside rather than deleting it. A fault that repeats a
    /// thousand times would otherwise push out the first occurrence, which is
    /// the one worth reading - and simply starting over would throw away the
    /// report somebody was about to send.
    /// </summary>
    private static void Roll()
    {
        try
        {
            var file = new FileInfo(LogPath);
            if (!file.Exists || file.Length < Cap) return;

            var previous = LogPath + ".old";
            LogArchive.Take(previous);
            if (File.Exists(previous)) File.Delete(previous);
            File.Move(LogPath, previous);
        }
        catch
        {
            // Held open by whoever is reading it. It grows a little longer.
        }
    }
}
