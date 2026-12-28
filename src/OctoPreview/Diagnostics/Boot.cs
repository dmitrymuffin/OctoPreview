using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace OctoPreview.Diagnostics;

/// <summary>
/// A stopwatch across the first seconds of a session, written down.
///
/// "It takes a minute to start and hangs on a blank system layer" cannot be
/// chased from a resource graph - the tool is idle while it waits, and idle looks
/// the same whether it is blocked on a window call or the clients are simply still
/// loading their grids. So the startup marks where its own time goes: config read,
/// window built, previews up, first clients seen, first mirrors. The one long gap
/// in that list is the answer, and it is one line to read rather than a guess.
///
/// Cheap and swallowing - a diagnostic that slowed the start it measures would be
/// its own bug. Rewritten each session, so it always describes the last start.
/// </summary>
public static class Boot
{
    public static string LogPath => Path.Combine(Storage.Folder, "boot.log");

    private static readonly Stopwatch Clock = new();
    private static readonly UTF8Encoding Utf8 = new(false);
    private static readonly object Gate = new();
    private static long _last;

    /// <summary>Starts the clock and the file over. Called first thing at startup.</summary>
    public static void Begin()
    {
        try
        {
            lock (Gate)
            {
                Clock.Restart();
                _last = 0;

                var dir = Path.GetDirectoryName(LogPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                File.WriteAllText(LogPath,
                    $"=== OctoPreview startup {DateTime.Now:yyyy-MM-dd HH:mm:ss} - {Branding.Version} ===" + Environment.NewLine +
                    "  at    step (ms)   milestone" + Environment.NewLine,
                    Utf8);
            }
        }
        catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); /* never the thing that breaks the start */ }
    }

    /// <summary>
    /// Notes a milestone: the total time since Begin, and the gap since the last
    /// mark - the gap is what points at the slow step.
    /// </summary>
    public static void Mark(string milestone)
    {
        if (!Clock.IsRunning) return;

        try
        {
            lock (Gate)
            {
                var now = Clock.ElapsedMilliseconds;
                var step = now - _last;
                _last = now;

                File.AppendAllText(LogPath,
                    $"  {now,5} +{step,-6} {milestone}" + Environment.NewLine, Utf8);
            }
        }
        catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); /* a mark that could not be written is not worth a crash */ }
    }
}
