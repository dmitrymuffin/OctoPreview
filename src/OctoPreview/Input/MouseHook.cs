using System;
using System.Runtime.InteropServices;
using System.Windows.Input;

namespace OctoPreview.Input;

/// <summary>
/// A low-level mouse hook, used only to notice the side buttons.
///
/// RegisterHotKey covers the keyboard and nothing else, so a thumb-button hotkey
/// has no other route. Note what this deliberately is NOT: there is no keyboard
/// hook anywhere in this tool, nothing is recorded, and nothing is ever injected.
/// The hook reads which button went down, decides whether it matches a binding the
/// player configured, and that is the end of it.
///
/// A matched button is swallowed, exactly as RegisterHotKey swallows its
/// combination - otherwise the press would both switch clients and land in the
/// game. Unmatched buttons pass straight through untouched.
/// </summary>
public sealed class MouseHook : IDisposable
{
    private const int WH_MOUSE_LL = 14;

    private const int WM_MBUTTONDOWN = 0x0207;
    private const int WM_MBUTTONUP = 0x0208;
    private const int WM_XBUTTONDOWN = 0x020B;
    private const int WM_XBUTTONUP = 0x020C;

    private const int VK_SHIFT = 0x10;
    private const int VK_CONTROL = 0x11;
    private const int VK_MENU = 0x12;      // Alt
    private const int VK_LWIN = 0x5B;
    private const int VK_RWIN = 0x5C;

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public int X;
        public int Y;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookExW(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    private readonly HookProc _proc;
    private IntPtr _hook = IntPtr.Zero;
    private long _calls;

    /// <summary>
    /// How many times Windows has called the hook - every move, not only the
    /// buttons. A hook that Windows has dropped is never called again, and says
    /// nothing about it: this number standing still while the cursor moves is the
    /// only way to tell.
    /// </summary>
    public long Calls => System.Threading.Interlocked.Read(ref _calls);

    /// <summary>
    /// Called for every side/middle button press. Return true to swallow the press.
    /// Runs on the UI thread, and must return quickly - Windows drops a hook that
    /// takes too long.
    /// </summary>
    public Func<Gesture, bool>? Pressed { get; set; }

    public MouseHook()
    {
        // Field-held for the same reason as the WinEvent callback: the GC has no
        // idea unmanaged code is holding this delegate.
        _proc = OnMouse;
        _hook = SetWindowsHookExW(WH_MOUSE_LL, _proc, IntPtr.Zero, 0);
    }

    public bool IsActive => _hook != IntPtr.Zero;

    private static ModifierKeys CurrentModifiers()
    {
        var modifiers = ModifierKeys.None;
        if ((GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0) modifiers |= ModifierKeys.Control;
        if ((GetAsyncKeyState(VK_MENU)    & 0x8000) != 0) modifiers |= ModifierKeys.Alt;
        if ((GetAsyncKeyState(VK_SHIFT)   & 0x8000) != 0) modifiers |= ModifierKeys.Shift;
        if (((GetAsyncKeyState(VK_LWIN) | GetAsyncKeyState(VK_RWIN)) & 0x8000) != 0)
            modifiers |= ModifierKeys.Windows;
        return modifiers;
    }

    /// <summary>The button whose press was taken and whose release has not come yet.</summary>
    private MouseButton? _swallowed;

    private readonly ButtonBounce _bounce = new();

    /// <summary>
    /// A press taken this soon after the button's release is written down: it is
    /// what the bounce rule's limit is measured against (see <see cref="ButtonBounce"/>).
    /// </summary>
    private const int CloseAfterReleaseMs = 80;

    /// <summary>Our own clock, in milliseconds: the system's stamps on mouse events move in steps of 15.6.</summary>
    private static double Now() => System.Diagnostics.Stopwatch.GetTimestamp() * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

    private static MouseButton? Released(int message, IntPtr lParam, out uint time)
    {
        time = 0;
        if (message != WM_MBUTTONUP && message != WM_XBUTTONUP) return null;

        var data = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
        time = data.Time;
        if (message == WM_MBUTTONUP) return MouseButton.Middle;
        var which = (data.MouseData >> 16) & 0xFFFF;
        return which == 1 ? MouseButton.XButton1 : which == 2 ? MouseButton.XButton2 : null;
    }

    private IntPtr OnMouse(int nCode, IntPtr wParam, IntPtr lParam)
    {
        System.Threading.Interlocked.Increment(ref _calls);
        if (nCode < 0 || Pressed is null) return CallNextHookEx(_hook, nCode, wParam, lParam);

        MouseButton? button = null;
        var message = wParam.ToInt32();
        uint time = 0;

        if (message == WM_MBUTTONDOWN)
        {
            button = MouseButton.Middle;
            time = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam).Time;
        }
        else if (message == WM_XBUTTONDOWN)
        {
            var data = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
            time = data.Time;
            var which = (data.MouseData >> 16) & 0xFFFF;
            button = which == 1 ? MouseButton.XButton1
                   : which == 2 ? MouseButton.XButton2
                   : null;
        }

        if (button is { } pressed)
        {
            try
            {
                // The switch of a worn button closes twice: the second is the first again.
                var reading = _bounce.Of(pressed, time, Now());
                if (reading.Echo)
                {
                    if (Diagnostics.DevLog.Enabled)
                        Diagnostics.DevLog.Note("input", $"{pressed} ignored - {reading.Said}: the button bounced");
                    _swallowed = pressed;
                    return new IntPtr(1);
                }

                if (Pressed(Gesture.FromButton(CurrentModifiers(), pressed)))
                {
                    if (reading.SinceRelease < CloseAfterReleaseMs && Diagnostics.DevLog.Enabled)
                        Diagnostics.DevLog.Note("input", $"{pressed} taken close after its release - {reading.Said}");
                    _bounce.Took(pressed, time);
                    _swallowed = pressed;
                    return new IntPtr(1);   // handled - do not pass it on
                }
            }
            catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); /* never let an exception escape into the hook chain */ }
        }
        else if (_swallowed is { } taken && Released(message, lParam, out var releasedAt) == taken)
        {
            _bounce.Released(taken, releasedAt, Now());
            // The release of a press that was taken goes with it. Passed on alone,
            // a side button's release is "back" to the browser or folder under
            // the pointer: the switch happened and the page went back as well.
            _swallowed = null;
            return new IntPtr(1);
        }

        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    /// <summary>
    /// Takes the hook off and puts it back. Windows removes a low-level hook that
    /// once did not answer within its timeout - a freeze, a machine going to
    /// sleep with the hook mid-call - and the handle still looks valid
    /// afterwards. A fresh one costs nothing and fixes that whether or not it
    /// happened. Returns whether the new one is in place.
    /// </summary>
    public bool Renew()
    {
        if (_hook != IntPtr.Zero)
        {
            try { UnhookWindowsHookEx(_hook); } catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); }
            _hook = IntPtr.Zero;
        }

        _hook = SetWindowsHookExW(WH_MOUSE_LL, _proc, IntPtr.Zero, 0);
        return _hook != IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_hook == IntPtr.Zero) return;
        try { UnhookWindowsHookEx(_hook); } catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); }
        _hook = IntPtr.Zero;
    }
}
