using System;
using System.IO;
using System.Text;
using System.Threading;

namespace OctoPreview.Diagnostics;

/// <summary>
/// Everything, when asked for.
///
/// The ordinary logs each answer one question - which stage a switch used,
/// which events arrived, what the machine cost. A report like "the frame
/// vanished but the switch worked" falls between them: it needs the overlay's
/// own decisions, the tick's choice for the active tile, the moment the front
/// changed and what Windows answered, all on one clock. This is that clock.
///
/// Off unless the player turns it on (the Diagnostics tab, or
/// OCTOPREVIEW_DEVLOG=1 in the environment for a tester without the window),
/// because it writes a line for every one of those things and a normal session
/// wants none of it. Every call site is guarded on <see cref="Enabled"/> before
/// it formats a string, so a session with it off pays nothing.
///
/// A line is stamped where it is said and written by <see cref="LogQueue"/> a
/// moment later: the callers include the mouse hook and the tick, and neither
/// may wait on a disk.
/// </summary>
public static class DevLog
{
    public static string LogPath => PathOverride ?? Path.Combine(Storage.Folder, "dev.log");

    /// <summary>Where a test has the log written instead, so it can measure it without touching the real one.</summary>
    internal static string? PathOverride { get; set; }

    /// <summary>On when the config says so, or the environment does. Set at startup and from the switch.</summary>
    public static bool Enabled { get; set; }

    /// <summary>
    /// Bigger than the other logs: it is verbose on purpose, and the evening a
    /// report is about can be hours long. With the .old beside it, the last two
    /// files' worth is always there.
    /// </summary>
    private const long Cap = 16 * 1024 * 1024;

    private static int _begun;

    private static readonly UTF8Encoding Utf8 = new(false);

    /// <summary>Lines on their way, written in batches by the log thread; see <see cref="LineBatch"/>.</summary>
    private static readonly LineBatch Lines = new(text =>
    {
        Ensure();
        Roll();
        File.AppendAllText(LogPath, text, Utf8);
    });

    /// <summary>
    /// Starts the file over with a header, the moment logging goes on - once per
    /// process. It is begun as the process starts, before the settings are read,
    /// so the start itself is in the log; a later call is the switch being
    /// ticked again, and it must not wipe what the session has written so far.
    /// </summary>
    public static void Begin()
    {
        if (Interlocked.Exchange(ref _begun, 1) == 1) return;

        var header = $"=== OctoPreview dev log - {DateTime.Now:yyyy-MM-dd HH:mm:ss} - {Branding.Version} ===" + Environment.NewLine +
                     "time          area    what" + Environment.NewLine;
        LogQueue.Post(() =>
        {
            Ensure();
            KeepPrevious();
            File.WriteAllText(LogPath, header, Utf8);
        });
    }

    /// <summary>One line: the clock, the area (input, rotate, switch, frame, tick, vis, fg, alert, conn) and what happened.</summary>
    public static void Note(string area, string message)
    {
        if (!Enabled) return;

        var line = $"{DateTime.Now:HH:mm:ss.fff}  {area,-6}  {message}";
        Keep(line);
        Lines.Add(line);
    }

    /// <summary>How many of the last lines are kept in memory, for whoever needs to say what led up to a moment.</summary>
    private const int Kept = 25;

    private static readonly System.Collections.Generic.Queue<string> Last = new();

    private static void Keep(string line)
    {
        lock (Last)
        {
            Last.Enqueue(line);
            while (Last.Count > Kept) Last.Dequeue();
        }
    }

    /// <summary>The last lines written, oldest first - what the hang watch hands the error log when the window freezes.</summary>
    public static System.Collections.Generic.IReadOnlyList<string> Recent()
    {
        lock (Last) return Last.ToArray();
    }

    /// <summary>Writes one line now. Only the log thread calls this.</summary>
    internal static void Append(string line)
    {
        Ensure();
        Roll();
        File.AppendAllText(LogPath, line + Environment.NewLine, Utf8);
    }

    /// <summary>
    /// Moves the previous session's file aside before a new one starts. With the
    /// log always on, starting fresh used to wipe exactly the session a report
    /// is about: the tool falls over, the player starts it again, and the file
    /// that held the fall is gone. Now it is the .old beside the new one, and
    /// the diagnostics zip carries both; the .old before it goes to the
    /// history folder for three days (see <see cref="LogArchive"/>).
    /// </summary>
    private static void KeepPrevious()
    {
        try
        {
            if (!File.Exists(LogPath)) return;
            var previous = LogPath + ".old";
            LogArchive.Take(previous);
            if (File.Exists(previous)) File.Delete(previous);
            File.Move(LogPath, previous);
        }
        catch { /* held by a reader; the new session appends to the old one */ }
    }

    private static string? _ensured;

    /// <summary>The folder made sure of once per path, not once per line.</summary>
    private static void Ensure()
    {
        var path = LogPath;
        if (_ensured == path) return;

        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        _ensured = path;
    }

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
        catch { /* held open by a reader; it grows a little longer */ }
    }
}
