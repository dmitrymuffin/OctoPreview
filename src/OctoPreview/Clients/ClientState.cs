using System;
using OctoPreview.Interop;

namespace OctoPreview.Clients;

/// <summary>
/// Who is in a window. The "who" axis of a client's state.
///
/// It is separate from <see cref="ClientHealth"/> on purpose: a pilot can be
/// minimised and a login screen can be wedged, so one enum with both in it
/// would need a row for every pair and would still be missing one.
/// </summary>
public enum ClientPresence
{
    /// <summary>A login screen nobody has ever logged into. Known only by its launch number.</summary>
    Blank,

    /// <summary>A login screen the tool knows the last pilot of. Keeps that pilot's place and keys.</summary>
    Remembered,

    /// <summary>Somebody is flying it.</summary>
    Piloted,
}

/// <summary>
/// Whether a window can be used. The other axis.
///
/// Only two of these take a window out of the rotation, and both for the same
/// reason: landing on it would do nothing a player asked for. The rest change
/// what the preview shows and what its caption says, and nothing else.
/// </summary>
public enum ClientHealth
{
    /// <summary>Normal. Mirrors, switches, rotates.</summary>
    Ok,

    /// <summary>Minimised. DWM mirrors nothing, but switching to it restores it, which is what was wanted.</summary>
    Minimised,

    /// <summary>Not answering messages: loading a grid, or wedged. Still switched to - see EveClient.Reachable.</summary>
    Hung,

    /// <summary>On another virtual desktop, so the shell is hiding it. Still switched to - see EveClient.Reachable.</summary>
    Cloaked,
}

/// <summary>Reads the health of a window out of the shell, in one place.</summary>
public static class WindowHealth
{
    /// <summary>
    /// The one state that matters most, when several are true at once.
    ///
    /// The order is not arbitrary. Hidden on another desktop beats everything:
    /// nothing else about a window you cannot see is interesting. Not answering
    /// beats minimised, because a wedged client is the thing worth saying and a
    /// minimised one is ordinary.
    ///
    /// There is deliberately no "full screen" here. It was tried, as "the window
    /// covers its monitor exactly", and on the machine it was tried on that was
    /// true of all three clients at once - EVE's borderless mode is a WS_POPUP
    /// window the size of the screen, which is how most people run it, and DWM
    /// mirrors it perfectly well. The state that actually breaks the mirror is
    /// exclusive full screen, and from outside the process it looks identical.
    /// A test that is right about a broken case and wrong about the common one
    /// is worse than no test: it painted every caption and every lamp as a
    /// problem while everything was fine.
    /// </summary>
    public static ClientHealth Of(IntPtr handle)
    {
        if (handle == IntPtr.Zero || !NativeMethods.IsWindow(handle)) return ClientHealth.Ok;

        if (Dwm.IsCloaked(handle)) return ClientHealth.Cloaked;
        if (NativeMethods.IsHungAppWindow(handle)) return ClientHealth.Hung;
        if (NativeMethods.IsIconic(handle)) return ClientHealth.Minimised;

        return ClientHealth.Ok;
    }
}
