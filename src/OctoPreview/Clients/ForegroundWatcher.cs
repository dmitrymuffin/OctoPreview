using System;
using OctoPreview.Interop;

namespace OctoPreview.Clients;

/// <summary>
/// Tells you the instant the foreground window changes, instead of finding out on
/// the next poll.
///
/// Polling for focus is why the active-client highlight arrived after the client
/// itself: the player had already seen the window come forward and the frame was
/// still a tick behind. Shortening the tick only makes the lag smaller and the
/// idle cost bigger. The shell offers the event directly, so take it.
///
/// The hook is OUT_OF_CONTEXT: nothing is injected into other processes, the
/// callback simply arrives on the message loop of the thread that installed it.
/// That also means it must be installed from the UI thread, which is where the
/// callback then runs.
/// </summary>
public sealed class ForegroundWatcher : IDisposable
{
    private readonly NativeMethods.WinEventProc _callback;
    private IntPtr _hook = IntPtr.Zero;

    /// <summary>Raised with the newly active window.</summary>
    public event Action<IntPtr>? Changed;

    public ForegroundWatcher()
    {
        // Held in a field on purpose. The delegate is passed to unmanaged code, and
        // if the only reference were the argument the GC would collect it and the
        // first foreground change would tear the process down.
        _callback = OnWinEvent;

        _hook = NativeMethods.SetWinEventHook(
            NativeMethods.EVENT_SYSTEM_FOREGROUND,
            NativeMethods.EVENT_SYSTEM_FOREGROUND,
            IntPtr.Zero,
            _callback,
            idProcess: 0,
            idThread: 0,
            NativeMethods.WINEVENT_OUTOFCONTEXT);
    }

    private void OnWinEvent(IntPtr hook, uint eventType, IntPtr hwnd,
        int idObject, int idChild, uint thread, uint time)
    {
        // idObject OBJID_WINDOW is 0; child objects are noise here.
        if (eventType != NativeMethods.EVENT_SYSTEM_FOREGROUND || idObject != 0) return;
        if (hwnd == IntPtr.Zero) return;

        try { Changed?.Invoke(hwnd); }
        catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); /* a handler must never throw back into the shell's callback */ }
    }

    public void Dispose()
    {
        if (_hook == IntPtr.Zero) return;
        try { NativeMethods.UnhookWinEvent(_hook); } catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); }
        _hook = IntPtr.Zero;
    }
}
