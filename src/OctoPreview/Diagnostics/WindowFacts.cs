using System;
using System.Diagnostics;
using System.Text;
using OctoPreview.Interop;

namespace OctoPreview.Diagnostics;

/// <summary>
/// Everything the shell will say about a window, on one line, for the logs.
///
/// It exists because of a report nobody could act on: seven of a tester's ten
/// clients could not be brought to the front for eight minutes, and the trace
/// of the time held handles and nothing else. A handle answers "which window"
/// and none of "what was wrong with it" - and the states that stop a switch
/// (hidden, minimised, on another desktop, not answering, owned by a process
/// we are not allowed to touch) are all readable from outside, for free, at
/// the moment it fails.
///
/// Read-only, metadata only: window styles, rectangles, the monitor, and
/// whether the shell lets us open the owning process at all. Nothing is sent
/// to the client and nothing of its memory is read.
/// </summary>
public static class WindowFacts
{
    private const uint MonitorPrimary = 1;

    private const int WS_POPUP = unchecked((int)0x80000000);
    private const int WS_EX_TOPMOST = 0x00000008;

    /// <summary>One line: who the window is, where it is, and what state it is in.</summary>
    public static string Describe(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return "none";

        try
        {
            if (!NativeMethods.IsWindow(hwnd)) return $"{Hex(hwnd)} gone";

            var line = new StringBuilder(Hex(hwnd));

            NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
            line.Append(" pid=").Append(pid);

            var (name, access) = ProcessFacts(pid);
            if (name.Length > 0) line.Append(' ').Append(name);

            // The title, but only from a client. The window in front of a
            // failed switch can be anything the player had open, and the title
            // of a browser window is the name of a tab - that is their life,
            // not our diagnostics, and they would send it to us without
            // knowing. A client's title is the character name, which the config
            // in the same folder names anyway and which is the whole point of
            // the line.
            var title = IsClient(name) ? NativeMethods.GetWindowTitle(hwnd) : "";
            if (title.Length > 0) line.Append(" \"").Append(Clip(title, 48)).Append('"');

            var cls = ClassOf(hwnd);
            if (cls.Length > 0) line.Append(" cls=").Append(Clip(cls, 24));

            if (NativeMethods.GetWindowRect(hwnd, out var r))
                line.Append($" {r.Width}x{r.Height}@{r.Left},{r.Top}");

            line.Append(' ').Append(MonitorOf(hwnd));
            line.Append(' ').Append(StateOf(hwnd));

            // The likeliest reason a switch is refused without an error: the
            // window belongs to a process at a higher integrity level, and the
            // shell will not let a lower one take the foreground from it.
            line.Append(" access=").Append(access);
            line.Append(" integrity=").Append(IntegrityOf(pid));

            return line.ToString();
        }
        catch (Exception ex)
        {
            return $"{Hex(hwnd)} unreadable ({ex.GetType().Name})";
        }
    }

    /// <summary>The state flags that decide whether a switch can work at all.</summary>
    public static string StateOf(IntPtr hwnd)
    {
        var flags = new StringBuilder();

        void Flag(bool on, string word)
        {
            if (!on) return;
            if (flags.Length > 0) flags.Append(',');
            flags.Append(word);
        }

        var style = NativeMethods.GetWindowLongW(hwnd, NativeMethods.GWL_STYLE);
        var exStyle = NativeMethods.GetWindowLongW(hwnd, NativeMethods.GWL_EXSTYLE);

        Flag(!NativeMethods.IsWindowVisible(hwnd), "hidden");
        Flag(NativeMethods.IsIconic(hwnd), "minimised");
        Flag(Dwm.IsCloaked(hwnd), "cloaked");
        Flag(NativeMethods.IsHungAppWindow(hwnd), "hung");
        Flag((exStyle & WS_EX_TOPMOST) != 0, "topmost");
        Flag((exStyle & NativeMethods.WS_EX_NOACTIVATE) != 0, "noactivate");
        Flag((style & NativeMethods.WS_CHILD) != 0, "child");
        Flag((style & WS_POPUP) != 0, "popup");
        Flag(NativeMethods.GetWindow(hwnd, NativeMethods.GW_OWNER) != IntPtr.Zero, "owned");

        return flags.Length == 0 ? "plain" : flags.ToString();
    }

    /// <summary>The monitor the window sits on, by size and corner, starred when primary.</summary>
    public static string MonitorOf(IntPtr hwnd)
    {
        var monitor = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
        if (monitor == IntPtr.Zero) return "mon=?";

        var info = new NativeMethods.MONITORINFO
        {
            cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MONITORINFO>(),
        };

        if (!NativeMethods.GetMonitorInfoW(monitor, ref info)) return "mon=?";

        var m = info.rcMonitor;
        return $"mon={m.Width}x{m.Height}@{m.Left},{m.Top}{((info.dwFlags & MonitorPrimary) != 0 ? "*" : "")}";
    }

    /// <summary>
    /// The process name, and whether we are allowed to ask it anything. Reading
    /// a start time needs no more right than the window enumerator already
    /// takes; being refused it is the signal, because a process we cannot open
    /// is a process whose foreground we cannot take.
    /// </summary>
    public static (string Name, string Access) ProcessFacts(uint pid)
    {
        if (pid == 0) return ("", "none");

        try
        {
            using var process = Process.GetProcessById((int)pid);
            var name = process.ProcessName;

            try
            {
                _ = process.StartTime;
                return (name, "ok");
            }
            catch (Exception caught)
            {
                Diagnostics.ExceptionWatch.Caught(caught);
                // Denied. Either elevated, or another user's session - both of
                // which stop a foreground change without reporting an error.
                return (name, "denied");
            }
        }
        catch (Exception caught)
        {
            Diagnostics.ExceptionWatch.Caught(caught);
            return ("", "gone");
        }
    }

    /// <summary>Whether this is one of the game's own windows, which is what we may quote.</summary>
    private static bool IsClient(string processName) =>
        processName.Equals(Clients.WindowEnumerator.EveProcessName, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The integrity level of a process, in a word: low, medium, high, system.
    ///
    /// This is the answer to "why did the switch do nothing". Our tool runs at
    /// medium; a client launched elevated runs at high, and Windows will not let
    /// medium take the foreground from high, silently. "denied" here means we
    /// could not even open the process to ask - itself a sign it is above us.
    /// </summary>
    public static string IntegrityOf(uint pid)
    {
        if (pid == 0) return "?";

        var process = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (process == IntPtr.Zero) return "denied";

        var token = IntPtr.Zero;
        var buffer = IntPtr.Zero;
        try
        {
            if (!NativeMethods.OpenProcessToken(process, NativeMethods.TOKEN_QUERY, out token))
                return "denied";

            NativeMethods.GetTokenInformation(token, NativeMethods.TokenIntegrityLevel, IntPtr.Zero, 0, out var size);
            if (size <= 0) return "?";

            buffer = System.Runtime.InteropServices.Marshal.AllocHGlobal(size);
            if (!NativeMethods.GetTokenInformation(token, NativeMethods.TokenIntegrityLevel, buffer, size, out _))
                return "?";

            // TOKEN_MANDATORY_LABEL begins with the SID pointer. The last
            // sub-authority of that SID is the integrity RID.
            var sid = System.Runtime.InteropServices.Marshal.ReadIntPtr(buffer);
            var countPtr = NativeMethods.GetSidSubAuthorityCount(sid);
            if (countPtr == IntPtr.Zero) return "?";

            var count = System.Runtime.InteropServices.Marshal.ReadByte(countPtr);
            if (count == 0) return "?";

            var ridPtr = NativeMethods.GetSidSubAuthority(sid, (uint)(count - 1));
            var rid = System.Runtime.InteropServices.Marshal.ReadInt32(ridPtr);

            return rid switch
            {
                < 0x1000 => "untrusted",
                < 0x2000 => "low",
                < 0x3000 => "medium",
                < 0x4000 => "high",
                _        => "system",
            };
        }
        catch (Exception caught)
        {
            Diagnostics.ExceptionWatch.Caught(caught);
            return "?";
        }
        finally
        {
            if (buffer != IntPtr.Zero) System.Runtime.InteropServices.Marshal.FreeHGlobal(buffer);
            if (token != IntPtr.Zero) NativeMethods.CloseHandle(token);
            NativeMethods.CloseHandle(process);
        }
    }

    private static string ClassOf(IntPtr hwnd)
    {
        var sb = new StringBuilder(256);
        return NativeMethods.GetClassNameW(hwnd, sb, sb.Capacity) > 0 ? sb.ToString() : "";
    }

    public static string Hex(IntPtr handle) => handle.ToInt64().ToString("X");

    private static string Clip(string text, int max) =>
        text.Length <= max ? text : text[..max] + "…";
}
