using System;
using System.Collections.Generic;
using System.Linq;
using OctoPreview.Interop;

namespace OctoPreview.Clients;

/// <summary>
/// "Is the player actually in EVE right now?"
///
/// Two very different features need this answer - previews decide whether to stand
/// down, and the hotkeys decide whether they are held or handed back - so it lives
/// in one place rather than being reasoned out twice.
/// </summary>
public static class ForegroundState
{
    /// <summary>The last answer given for a real window, kept for the moments there is none.</summary>
    private static volatile bool _last = true;

    /// <summary>
    /// True when the window in front belongs to EVE, or to us.
    ///
    /// Our own window counts on purpose: opening the settings to change something
    /// is not "leaving EVE", and treating it as such would make the previews
    /// disappear the instant you came to adjust them.
    ///
    /// No window in front at all is not an answer either way: it is the middle of
    /// a switch. Windows announces the new foreground before the window has taken
    /// it, so the handler of that announcement reads an empty front - and used to
    /// read it as "the player left EVE". The previews went dark until the next
    /// second's tick, and the keyboard hotkeys were handed back to the system with
    /// no second announcement coming to claim them again: a rotation on Tab went
    /// dead after one press, on a tester's desk, logged line by line. An empty
    /// front now repeats the last real answer.
    /// </summary>
    public static bool InEve(IReadOnlyList<EveClient> clients)
    {
        var raw = NativeMethods.GetForegroundWindow();
        var foreground = Unghost(raw, NativeMethods.HungWindowFromGhostWindow);
        if (foreground != raw && Diagnostics.DevLog.Enabled)
            Diagnostics.DevLog.Note("fg", $"front is a ghost ({Diagnostics.WindowFacts.Hex(raw)}) of frozen {Diagnostics.WindowFacts.Hex(foreground)} - read as that window");

        var ours = false;
        if (foreground != IntPtr.Zero)
        {
            NativeMethods.GetWindowThreadProcessId(foreground, out var pid);
            ours = pid == (uint)Environment.ProcessId;
        }

        var answer = Decide(foreground, ours, clients.Select(c => c.Handle), _last);
        _last = answer;
        return answer;
    }

    /// <summary>
    /// The window in front, as the player sees it.
    ///
    /// A client that has not answered for five seconds - a long session change,
    /// a heavy grid - is hidden by Windows behind a stand-in: a "Ghost" window
    /// of another process, in the same place, with the same frozen picture, and
    /// it is the stand-in that holds the front. Read raw, that was "the player
    /// left EVE" while they were still looking at their client: the keyboard
    /// hotkeys were handed back and the previews stood down, so there was no
    /// key and no tile left to switch away with; and a switch to a frozen
    /// client never counted as arrived. The ghost is read as the client it
    /// stands for. Nothing is sent to either window.
    /// </summary>
    public static IntPtr Front() =>
        Unghost(NativeMethods.GetForegroundWindow(), NativeMethods.HungWindowFromGhostWindow);

    /// <summary>The window a front stands for: itself, or the frozen one behind a ghost. Pure, for the test.</summary>
    internal static IntPtr Unghost(IntPtr front, Func<IntPtr, IntPtr> hungBehind)
    {
        if (front == IntPtr.Zero) return front;
        var hung = hungBehind(front);
        return hung != IntPtr.Zero ? hung : front;
    }

    /// <summary>The rule itself, with the shell's answers passed in so it can be pinned by a test.</summary>
    internal static bool Decide(IntPtr foreground, bool foregroundIsOurs, IEnumerable<IntPtr> clientHandles, bool last)
    {
        if (foreground == IntPtr.Zero) return last;
        if (foregroundIsOurs) return true;
        foreach (var handle in clientHandles)
            if (handle == foreground) return true;
        return false;
    }
}
