using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using OctoPreview.Clients;
using OctoPreview.Interop;

namespace OctoPreview.Diagnostics;

/// <summary>
/// The machine, its screens and its clients, written down once at startup.
///
/// A tester sends a folder, not a description. Until now that folder said what
/// the tool did (errors.log, switches.log, resources.log) and nothing about the
/// desk it did it on - so every report needed a round of questions about
/// screens, scaling and how many clients were up, and the answers arrived a day
/// later, remembered rather than measured.
///
/// This is the missing half: written beside the other logs, so zipping the
/// folder carries it, and rewritten from scratch on every start so it always
/// describes the session the other logs are about.
///
/// Metadata only, and nothing that identifies a person: window titles name
/// characters, which the config in the same folder names anyway, and nothing
/// here leaves the machine unless the player sends it.
/// </summary>
public static class SystemReport
{
    public static string LogPath => Path.Combine(Storage.Folder, "system.log");

    /// <summary>Writes the report, replacing the previous session's.</summary>
    public static void Write()
    {
        try
        {
            Directory.CreateDirectory(Storage.Folder);
            File.WriteAllText(LogPath, Compose(), new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            Fault.Log(ex, "writing the system report");
        }
    }

    /// <summary>
    /// Appends a fresh look at the clients, under a reason. Called when the set
    /// of clients changes, because "ten clients" at startup is not the answer
    /// to "what was up when it broke" twenty minutes later.
    /// </summary>
    public static void Note(string reason)
    {
        // Off the window thread: looking at every client's process and writing
        // the file took 160-440 ms on a tester's desk, and it was asked for in the
        // middle of a roll (02.12). One at a time, in the order asked.
        var at = DateTime.Now;
        lock (NoteGate) _noting = _noting.ContinueWith(_ => NoteNow(reason, at), TaskScheduler.Default);
    }

    /// <summary>The same, and waits for it and for the notes before it to be in the file.</summary>
    public static void NoteAndWait(string reason)
    {
        var at = DateTime.Now;
        Task noted;
        lock (NoteGate) noted = _noting = _noting.ContinueWith(_ => NoteNow(reason, at), TaskScheduler.Default);
        noted.Wait(TimeSpan.FromSeconds(5));
    }

    private static readonly object NoteGate = new();
    private static Task _noting = Task.CompletedTask;

    private static void NoteNow(string reason, DateTime at)
    {
        try
        {
            if (!File.Exists(LogPath)) { Write(); return; }

            var block = new StringBuilder()
                .AppendLine()
                .AppendLine($"--- {at:HH:mm:ss} {reason} ---");

            AppendClients(block);
            File.AppendAllText(LogPath, block.ToString(), new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            Fault.Log(ex, "noting the clients");
        }
    }

    /// <summary>The report as text, without touching the disk. Public so a test can read it.</summary>
    public static string Compose()
    {
        var text = new StringBuilder();

        text.AppendLine($"=== OctoPreview {Branding.Version} - {DateTime.Now:yyyy-MM-dd HH:mm:ss} ===");
        text.AppendLine();

        AppendTool(text);
        AppendMachine(text);
        AppendScreens(text);
        AppendBroadcasters(text);
        AppendClients(text);
        AppendElevationGap(text);

        return text.ToString();
    }

    private static void AppendTool(StringBuilder text)
    {
        using var self = Process.GetCurrentProcess();

        text.AppendLine("tool");
        text.AppendLine($"  process    : {(Environment.Is64BitProcess ? "x64" : "x86")}, pid {self.Id}, session {self.SessionId}");
        text.AppendLine($"  elevated   : {(Elevation.ToolElevated ? "yes" : "no")}");
        text.AppendLine($"  runtime    : .NET {Environment.Version}");
        text.AppendLine($"  folder     : {Storage.Folder}");
        text.AppendLine($"  config     : {Config.AppConfig.DefaultPath}");
        text.AppendLine();
    }

    private static void AppendMachine(StringBuilder text)
    {
        text.AppendLine("machine");
        text.AppendLine($"  windows    : {Environment.OSVersion.VersionString}");
        text.AppendLine($"  cores      : {Environment.ProcessorCount}");

        var memory = new NativeMethods.MEMORYSTATUSEX
        {
            dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MEMORYSTATUSEX>(),
        };

        if (NativeMethods.GlobalMemoryStatusEx(ref memory))
        {
            text.AppendLine(
                $"  memory     : {Gb(memory.ullTotalPhys)} GB total, {Gb(memory.ullAvailPhys)} GB free, {memory.dwMemoryLoad}% in use");

            // What can be handed out, beside what is in RAM: the clients hold
            // far more than Task Manager's memory column shows, and running out
            // of this is what closes them.
            var files = MemoryLimit.ReadPagingFiles();
            var ceiling = files is null ? memory.ullTotalPageFile
                : MemoryLimit.Ceiling(files, memory.ullTotalPhys / 1048576.0, memory.ullTotalPageFile / 1048576.0) * 1048576.0;
            text.AppendLine(
                $"  commit     : {Gb(memory.ullTotalPageFile - memory.ullAvailPageFile)} GB of {Gb(memory.ullTotalPageFile)} GB, " +
                $"can grow to {Gb((ulong)ceiling)} GB; page files: {(files is null ? "unknown" : files.Length == 0 ? "none" : string.Join(", ", files))}");
        }

        text.AppendLine($"  composition: {(Dwm.IsCompositionEnabled() ? "on" : "OFF - previews cannot mirror")}");
        text.AppendLine();
    }

    /// <summary>
    /// Every screen with its own scale. The scale is asked per monitor rather
    /// than once for the desktop because "it is tiny on my second screen" is a
    /// different bug from "it is tiny", and only this tells them apart.
    /// </summary>
    private static void AppendScreens(StringBuilder text)
    {
        var screens = System.Windows.Forms.Screen.AllScreens;
        text.AppendLine($"screens ({screens.Length})");

        foreach (var screen in screens)
        {
            var b = screen.Bounds;
            var w = screen.WorkingArea;

            text.AppendLine(
                $"  {b.Width}x{b.Height}@{b.X},{b.Y}  {ScaleOf(b.X + 1, b.Y + 1)}" +
                $"  work {w.Width}x{w.Height}@{w.X},{w.Y}{(screen.Primary ? "  primary" : "")}");
        }

        text.AppendLine();
    }

    /// <summary>
    /// Any input broadcaster running alongside. Worth a line in the report even
    /// when nobody complained: a "why is my account flagged" question is easier
    /// to answer when the folder already shows Inner Space was up.
    /// </summary>
    private static void AppendBroadcasters(StringBuilder text)
    {
        var found = BroadcasterWatch.Current();
        if (found.Count == 0) return;

        text.AppendLine("broadcasters");
        foreach (var name in found) text.AppendLine("  " + name + " - running alongside (ban risk)");
        text.AppendLine();
    }

    private static void AppendClients(StringBuilder text)
    {
        var clients = WindowEnumerator.Enumerate();
        text.AppendLine($"clients ({clients.Count})");

        foreach (var client in clients)
            text.AppendLine("  " + WindowFacts.Describe(client.Handle));

        if (clients.Count == 0) text.AppendLine("  none running");
    }

    /// <summary>
    /// The one line that turns "hotkeys do nothing on some clients" from a
    /// week of guessing into a fact. A tester's clients that ISBoxer launched
    /// ran at high integrity while the tool ran at medium; Windows will not let
    /// a medium process take the foreground from a high one, and it refuses in
    /// silence - no error, the frame just does not move. Running the tool
    /// elevated made both sides equal and every switch landed. So when the folder
    /// shows a client above this tool, it says so here, next to the "elevated: no"
    /// above, rather than leaving the reader to spot the integrity= column.
    /// </summary>
    private static void AppendElevationGap(StringBuilder text)
    {
        if (Elevation.ToolElevated) return;

        var above = Elevation.ClientsAbove(
            WindowEnumerator.Enumerate().Select(c => c.Handle));

        if (above == 0) return;

        text.AppendLine();
        text.AppendLine("switching");
        text.AppendLine(
            $"  {above} client(s) run above this tool's integrity (it is medium, not elevated).");
        text.AppendLine(
            "  Windows refuses a hotkey switch to a higher-integrity window in silence -");
        text.AppendLine(
            "  the frame does not move and no error is raised. Mouse clicks still work.");
        text.AppendLine(
            "  Run OctoPreview as administrator to switch them, or launch the clients");
        text.AppendLine(
            "  without elevation (a broadcaster like ISBoxer is the usual cause).");
    }

    private static string ScaleOf(int x, int y)
    {
        try
        {
            var monitor = NativeMethods.MonitorFromPoint(
                new POINT { X = x, Y = y }, NativeMethods.MONITOR_DEFAULTTONEAREST);

            if (monitor != IntPtr.Zero &&
                NativeMethods.GetDpiForMonitor(monitor, NativeMethods.MDT_EFFECTIVE_DPI, out var dpi, out _) == 0)
                return $"{dpi * 100 / 96}%";
        }
        catch (Exception caught)
        {
            Diagnostics.ExceptionWatch.Caught(caught);
            // Windows older than 8.1 has no per-monitor DPI to ask for.
        }

        return "scale ?";
    }

    private static string Gb(ulong bytes) => (bytes / 1024d / 1024 / 1024).ToString("0.0");
}
