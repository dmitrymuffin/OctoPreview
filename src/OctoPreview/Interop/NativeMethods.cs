using System;
using System.Runtime.InteropServices;
using System.Text;

namespace OctoPreview.Interop;

[StructLayout(LayoutKind.Sequential)]
public struct RECT
{
    public int Left, Top, Right, Bottom;
    public int Width => Right - Left;
    public int Height => Bottom - Top;
}

[StructLayout(LayoutKind.Sequential)]
public struct POINT
{
    public int X, Y;
}

/// <summary>
/// User32 surface used for client discovery, focus switching and overlay styling.
/// Nothing here touches the EVE process itself: we only ask the window manager
/// about windows it already publishes, which keeps us inside CCP's third party policy.
/// </summary>
internal static class NativeMethods
{
    /// <summary>
    /// MessageBox that answers itself after a time: returns 32000 then. Not in
    /// the headers, exported by user32 since Windows XP. For the one question
    /// asked where nobody may be left waiting - see Updates/Uninstall.
    /// </summary>
    [DllImport("user32.dll", EntryPoint = "MessageBoxTimeoutW", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern int MessageBoxTimeout(IntPtr owner, string text, string caption, uint type, ushort language, uint milliseconds);

    public const int GWL_EXSTYLE = -20;

    public const int WS_EX_TRANSPARENT = 0x00000020;
    public const int WS_EX_NOACTIVATE  = 0x08000000;
    public const int WS_EX_TOOLWINDOW  = 0x00000080;

    public const int SW_RESTORE = 9;
    public const int SW_SHOWMAXIMIZED = 3;

    /// <summary>Minimise a window without activating whatever is behind it - so minimising an inactive client does not steal the foreground.</summary>
    public const int SW_SHOWMINNOACTIVE = 7;

    public const int GWL_STYLE = -16;
    public const int WS_CHILD = 0x40000000;

    public const uint GW_OWNER = 4;

    [DllImport("user32.dll")]
    public static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

    [DllImport("user32.dll")]
    public static extern IntPtr GetShellWindow();

    public const uint SPI_GETFOREGROUNDLOCKTIMEOUT = 0x2000;
    public const uint SPI_SETFOREGROUNDLOCKTIMEOUT = 0x2001;
    public const uint SPIF_SENDCHANGE = 0x02;

    public const uint SWP_NOSIZE     = 0x0001;
    public const uint SWP_NOMOVE     = 0x0002;
    public const uint SWP_NOZORDER   = 0x0004;
    public const uint SWP_NOACTIVATE = 0x0010;
    public const uint SWP_SHOWWINDOW = 0x0040;

    public static readonly IntPtr HWND_TOPMOST = new(-1);
    public const int WS_EX_TOPMOST = 0x00000008;

    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetWindowTextW(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    public static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetClassNameW(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    public static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool IsZoomed(IntPtr hWnd);

    /// <summary>
    /// Restores a window without waiting for it to finish.
    ///
    /// The plain ShowWindow posts the message and blocks until the target
    /// thread has processed it, which on a client busy loading a grid is a
    /// second or two of this tool doing nothing at all.
    /// </summary>
    [DllImport("user32.dll")]
    public static extern bool ShowWindowAsync(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    /// <summary>
    /// Hands this process's right to take the foreground to another one. Used by a
    /// second launch so the copy that is already running may raise its window;
    /// without it Windows flashes the taskbar button instead of showing anything.
    /// </summary>
    [DllImport("user32.dll")]
    public static extern bool AllowSetForegroundWindow(int dwProcessId);

    [DllImport("user32.dll", EntryPoint = "BringWindowToTop")]
    private static extern bool BringWindowToTopNative(IntPtr hWnd);

    /// <summary>
    /// The window to the top of the stack - unless it is frozen. BringWindowToTop
    /// sends the window its position messages and waits for the answer: a
    /// hundred and fifty milliseconds for a busy client, the whole hang for a
    /// frozen one, and the switch waited with it, attached to the front's queue
    /// (in the full form with the system's lock timeout at zero and every other
    /// switch queued behind it). A frozen window is not raised here: the
    /// SetForegroundWindow that follows brings it up anyway. Not posted instead
    /// (SWP_ASYNCWINDOWPOS): a raise the client carries out when it gets round
    /// to it lands after a fast roll has moved on, and puts an old window over
    /// the new one.
    /// </summary>
    /// <returns>False when the window was frozen and left where it was.</returns>
    public static bool BringWindowToTopUnlessHung(IntPtr hWnd)
    {
        if (IsHungAppWindow(hWnd)) return false;
        BringWindowToTopNative(hWnd);
        return true;
    }

    private const uint SWP_ASYNCWINDOWPOS = 0x4000;

    /// <summary>
    /// Asks a window to put itself at the top of the stack when it next reads
    /// its messages, without waiting for it and without touching the front.
    /// For a window already in front only: it puts itself on top anyway, but
    /// through the shell's whole activation, 55-100 ms on the owner's desk;
    /// asked directly it is there in 26-35 (13.12). Not for a window on its way
    /// - see BringWindowToTopUnlessHung - and the switcher watches the order
    /// after it in case a busy client acts on an old one late.
    /// </summary>
    public static void RaiseSoon(IntPtr hWnd) =>
        SetWindowPos(hWnd, IntPtr.Zero, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE | SWP_ASYNCWINDOWPOS);

    [DllImport("user32.dll", EntryPoint = "HungWindowFromGhostWindow")]
    private static extern IntPtr HungWindowFromGhostWindowNative(IntPtr hwndGhost);

    /// <summary>
    /// The frozen window a "Ghost" stand-in covers, or zero when the window is
    /// not a ghost. Reads the shell's record; sends nothing to either window.
    /// </summary>
    public static IntPtr HungWindowFromGhostWindow(IntPtr hwnd)
    {
        try { return HungWindowFromGhostWindowNative(hwnd); }
        catch (EntryPointNotFoundException) { return IntPtr.Zero; }
    }


    /// <summary>
    /// What the Alt-Tab switcher itself calls. Undocumented but stable since XP,
    /// and the only reliable way in when a foreground lock is in force.
    /// </summary>
    [DllImport("user32.dll", SetLastError = true)]
    public static extern void SwitchToThisWindow(IntPtr hWnd, bool altTab);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    [DllImport("kernel32.dll")]
    public static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    public static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    public static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern int GetWindowLongW(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern int SetWindowLongW(IntPtr hWnd, int nIndex, int dwNewLong);

    public const int WM_NCHITTEST = 0x0084;

    /// <summary>"this point is not mine" - the hit test continues into the window below.</summary>
    public const int HTTRANSPARENT = -1;

    [DllImport("user32.dll")]
    public static extern bool SystemParametersInfoW(uint uiAction, uint uiParam, IntPtr pvParam, uint fWinIni);

    [StructLayout(LayoutKind.Sequential)]
    public struct FLASHWINFO
    {
        public uint cbSize;
        public IntPtr hwnd;
        public uint dwFlags;
        public uint uCount;
        public uint dwTimeout;
    }

    /// <summary>Stop flashing. The taskbar button returns to its original state.</summary>
    public const uint FLASHW_STOP = 0;

    [DllImport("user32.dll")]
    public static extern bool FlashWindowEx(ref FLASHWINFO pwfi);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter,
        int X, int Y, int cx, int cy, uint uFlags);

    public const uint MONITOR_DEFAULTTONEAREST = 2;

    [StructLayout(LayoutKind.Sequential)]
    public struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    public static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint dwFlags);

    [DllImport("user32.dll")]
    public static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFO lpmi);

    /// <summary>
    /// Moves a window in one call. WPF's Left and Top are separate dependency
    /// properties, so assigning both issues two SetWindowPos calls and the window
    /// visibly steps sideways then down during a drag.
    /// </summary>
    public static void MoveTo(IntPtr hWnd, int x, int y) =>
        SetWindowPos(hWnd, IntPtr.Zero, x, y, 0, 0,
            SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);

    /// <summary>
    /// Whether the window's thread has stopped answering messages. True while a
    /// client loads a grid, and while one has genuinely wedged; there is no way
    /// to tell those apart from outside, and for our purposes there is no need.
    ///
    /// It asks the shell what it already knows and returns at once - unlike
    /// SendMessageTimeout, which is the other way to ask and blocks.
    /// </summary>
    [DllImport("user32.dll")]
    public static extern bool IsHungAppWindow(IntPtr hWnd);

    /// <summary>Ask a window to close, the way its X button does. Posted, so a busy client cannot make it block.</summary>
    public const uint WM_CLOSE = 0x0010;

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    /// <summary>
    /// Work area (screen minus taskbar) of the monitor a window is on, in physical
    /// pixels. SystemParameters.WorkArea only ever describes the primary monitor,
    /// which is the wrong answer on every multi-monitor desk.
    /// </summary>
    public static bool TryGetWorkArea(IntPtr hWnd, out RECT workArea)
    {
        workArea = default;

        var monitor = MonitorFromWindow(hWnd, MONITOR_DEFAULTTONEAREST);
        if (monitor == IntPtr.Zero) return false;

        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfoW(monitor, ref info)) return false;

        workArea = info.rcWork;
        return workArea.Width > 0 && workArea.Height > 0;
    }

    public const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    public const uint WINEVENT_OUTOFCONTEXT   = 0x0000;

    public delegate void WinEventProc(IntPtr hWinEventHook, uint eventType, IntPtr hwnd,
        int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

    [DllImport("user32.dll")]
    public static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmodWinEventProc,
        WinEventProc lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);

    [DllImport("user32.dll")]
    public static extern bool UnhookWinEvent(IntPtr hWinEventHook);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetCursorPos(out POINT point);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    public static string GetWindowTitle(IntPtr hWnd)
    {
        int len = GetWindowTextLength(hWnd);
        if (len <= 0) return string.Empty;
        var sb = new StringBuilder(len + 1);
        GetWindowTextW(hWnd, sb, sb.Capacity);
        return sb.ToString();
    }

    /// <summary>
    /// Screen rectangle of a window's client area, in physical pixels.
    ///
    /// Deliberately the client area and not the window rectangle: the region
    /// picker and the DWM crop must agree on one origin, and the client area is
    /// the stable one - it does not move when a title bar appears or disappears
    /// between windowed and borderless mode.
    /// </summary>
    public static bool TryGetClientAreaScreenRect(IntPtr hWnd, out RECT rect)
    {
        rect = default;
        if (!GetClientRect(hWnd, out var client)) return false;

        var origin = new POINT { X = 0, Y = 0 };
        if (!ClientToScreen(hWnd, ref origin)) return false;

        rect = new RECT
        {
            Left   = origin.X,
            Top    = origin.Y,
            Right  = origin.X + client.Width,
            Bottom = origin.Y + client.Height,
        };
        return rect.Width > 0 && rect.Height > 0;
    }

    [DllImport("user32.dll")]
    public static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    /// <summary>MDT_EFFECTIVE_DPI: the scale the user chose, which is what a screenshot is drawn at.</summary>
    public const int MDT_EFFECTIVE_DPI = 0;

    /// <summary>
    /// The DPI of one monitor. Needed because a bug report saying "it is tiny"
    /// or "it hangs off the edge" is a different bug at 100% and at 175%, and a
    /// desk with one of each is the common case among the testers.
    /// </summary>
    [DllImport("shcore.dll")]
    public static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    [StructLayout(LayoutKind.Sequential)]
    public struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    // --- integrity level, to tell an elevated client from an ordinary one ----
    //
    // The one thing the switch trace could not say: whether a window we cannot
    // bring forward belongs to a process running higher than us. Windows blocks
    // a medium-integrity process from taking the foreground of a high-integrity
    // one (UIPI), silently, and that is one of the two suspects for the ISBoxer
    // clients - the other being Inner Space intercepting the switch itself.

    public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags, System.Text.StringBuilder name, ref uint size);

    /// <summary>
    /// The exe a process was started from, or null. The limited query right is
    /// enough, and it is granted even for a copy running elevated - the case a
    /// full open would be refused on.
    /// </summary>
    public static string? ImagePathOf(uint pid)
    {
        var process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (process == IntPtr.Zero) return null;
        try
        {
            var name = new System.Text.StringBuilder(1024);
            var size = (uint)name.Capacity;
            return QueryFullProcessImageNameW(process, 0, name, ref size) ? name.ToString() : null;
        }
        finally { CloseHandle(process); }
    }
    public const uint TOKEN_QUERY = 0x0008;

    /// <summary>TOKEN_MANDATORY_LABEL, the token's integrity SID.</summary>
    public const int TokenIntegrityLevel = 25;

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern IntPtr OpenProcess(uint access, bool inheritHandle, uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool CloseHandle(IntPtr handle);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetTokenInformation(IntPtr token, int infoClass, IntPtr info, int length, out int returnLength);

    [DllImport("advapi32.dll")]
    public static extern IntPtr GetSidSubAuthorityCount(IntPtr sid);

    [DllImport("advapi32.dll")]
    public static extern IntPtr GetSidSubAuthority(IntPtr sid, uint index);

    /// <summary>
    /// The foreground-lock timeout, in milliseconds.
    ///
    /// Windows refuses SetForegroundWindow when another app was recently in
    /// front, to stop windows stealing focus - and refuses it silently, which
    /// is exactly what a switch that "does nothing" looks like. Setting the
    /// timeout to zero for the moment of the switch is the documented way to
    /// ask for the change to be honoured, and it is put back straight after.
    /// A system setting, not input sent to any game, so it stays on the right
    /// side of the line.
    /// </summary>
    public static uint GetForegroundLockTimeout()
    {
        var buffer = Marshal.AllocHGlobal(4);
        try
        {
            return SystemParametersInfoW(SPI_GETFOREGROUNDLOCKTIMEOUT, 0, buffer, 0)
                ? (uint)Marshal.ReadInt32(buffer)
                : 0;
        }
        catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); return 0; }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    public static void SetForegroundLockTimeout(uint milliseconds)
    {
        try { SystemParametersInfoW(SPI_SETFOREGROUNDLOCKTIMEOUT, 0, (IntPtr)milliseconds, SPIF_SENDCHANGE); }
        catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); /* a locked-down machine; the switch still tries */ }
    }
}
