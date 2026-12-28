using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using OctoPreview.Diagnostics;
using OctoPreview.Interop;

namespace OctoPreview.Clients;

/// <summary>
/// Brings a window to the front, restoring it first if it is minimised.
///
/// Windows only lets a process change the foreground when it has earned the
/// right - it is the foreground process, or it received the last input event.
/// Neither is true when the switch came from a rotation on a mouse button: the
/// low-level hook swallows the press, so no window "received" it, and this tool
/// is behind the game. The plain call is then refused, and a refusal is not
/// free - Windows answers it by reddening the target's taskbar button, and the
/// colour does not go away on its own.
///
/// So nothing is asked without the right (owner, 10.12: no pink at all, as the
/// other previews have none). Stages one and two are made only when the front
/// is this tool's or nobody's, or is frozen; otherwise the press goes straight
/// to stage three, which borrows the right before it asks. All of them ask the
/// shell to change which window is in front; none sends input to anything,
/// which is the line that matters for the EULA.
///
/// The one lesson this file has to keep is that nothing may stand between a
/// press and the last stage except the window already being in front. The
/// build that switched well did all three stages, every press, with no
/// condition on the third beyond "not there yet". The builds that did not
/// switch at all differed from it in exactly one line: the third stage was
/// skipped when IsHungAppWindow said the client in front was not answering.
/// That test was meant to spare the tool a wait on a client loading a grid,
/// and it cost the whole rotation, because it was answering "yes" for a client
/// that was perfectly fine. "Not there yet" is the only condition.
///
/// What the dev logs then showed, when every press asked stage two: whether it
/// lands at once is not about the window, it is about this process. When the
/// player has just clicked one of this tool's own windows - a preview, the
/// list, the settings - the process holds the "last input" credit Windows
/// hands out, and SwitchToThisWindow puts the window in front synchronously,
/// 0 ms, every time. When the last click went to the game, the same call is
/// deferred, and the window came forward 100-150 ms later, after the third
/// stage had spent most of that on two system-setting broadcasts. So the
/// third stage no longer waits and no longer broadcasts: not in front the
/// moment its thread starts, it borrows the queue and asks, which lands at
/// once. The broadcasts remain as the fallback behind that, for the case
/// where even the borrowed queue is refused.
/// </summary>
public static class WindowSwitcher
{
    /// <summary>
    /// How many switches have been asked for. A verdict written a second later
    /// has to know whether the player asked for something else in the meantime,
    /// or a fast rotation reads as a wall of failures when it is only a wall of
    /// newer requests.
    /// </summary>
    private static int _asked;

    /// <summary>The window the newest press asked for: where a call that came back late has to leave the front.</summary>
    private static volatile IntPtr _latest;

    /// <summary>When the newest press asked, in <see cref="Environment.TickCount64"/>.</summary>
    private static long _latestAt;

    /// <summary>
    /// The newest switch is asked for, not there yet, and asked less than
    /// this long ago. A held rotation key waits on it before its next step
    /// (see HotkeyManager): a step overtaken before it landed is a window the
    /// player never saw - the roll "skipping" windows, as EVE-X Preview's
    /// waiting WinActivate never does (a tester, 02.12).
    ///
    /// "There" means on screen, not only in front. Windows makes a client the
    /// front in 10 ms, but the client puts itself over the others only when it
    /// gets round to it - 55-65 ms on the owner's desk (12.12, read off the
    /// window order every millisecond). A roll stepping on the front alone asked
    /// for the next window before the last was drawn: of 42 steps held down, 3 to
    /// 8 were ever seen. Stepping on the screen: all 42, 55 ms apart, give or take 8.
    /// </summary>
    public static bool OnItsWay(int withinMs)
    {
        var latest = _latest;
        return latest != IntPtr.Zero
            && Environment.TickCount64 - Interlocked.Read(ref _latestAt) < withinMs
            && (ForegroundState.Front() != latest || !OverOtherClients(latest));
    }

    /// <summary>
    /// Whether no other game window lies over this one: the window order walked
    /// from the top down to it, skipping everything that is not a game window -
    /// ours, the taskbar, anything else on top. Reading the order asks no window
    /// anything.
    /// </summary>
    internal static bool OverOtherClients(IntPtr window) => ClientOver(window) == IntPtr.Zero;

    /// <summary>The game window lying over this one, or zero when there is none (or it is not in the order at all).</summary>
    private static IntPtr ClientOver(IntPtr window)
    {
        var steps = 0;
        for (var w = GetTopWindow(IntPtr.Zero); w != IntPtr.Zero && steps < 2000; w = NativeMethods.GetWindow(w, GW_HWNDNEXT), steps++)
        {
            if (w == window) return IntPtr.Zero;
            if (IsGameWindow(w)) return w;
        }
        return IntPtr.Zero;
    }

    private const uint GW_HWNDNEXT = 2;

    [DllImport("user32.dll")]
    private static extern IntPtr GetTopWindow(IntPtr hWnd);

    /// <summary>Window classes, once read: a handle's class never changes, and the walk runs every few milliseconds of a held roll.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<IntPtr, bool> GameWindows = new();

    private static bool IsGameWindow(IntPtr w)
    {
        if (!NativeMethods.IsWindowVisible(w)) return false;
        if (GameWindows.TryGetValue(w, out var known)) return known;
        var sb = new System.Text.StringBuilder(64);
        var game = NativeMethods.GetClassNameW(w, sb, sb.Capacity) > 0 && sb.ToString() == "trinityWindow";
        if (GameWindows.Count > 4096) GameWindows.Clear();
        GameWindows[w] = game;
        return game;
    }

    /// <summary>
    /// Raised - on the verify thread - when a switch is seen to have landed.
    /// The foreground announcement is not enough on its own: Windows can make it
    /// before the window has the front, and then none follows once it does.
    /// </summary>
    public static event Action<IntPtr>? Landed;

    /// <param name="why">
    /// Who asked, in a few words - "click on Tradmax (12 ms late)", "Tab: Roll next".
    /// Written beside the verdict, so a switch the player did not expect can be
    /// traced to the press, click or list line that asked for it.
    /// </param>
    public static bool Focus(IntPtr handle, string? why = null)
    {
        if (handle == IntPtr.Zero || !NativeMethods.IsWindow(handle))
        {
            if (DevLog.Enabled) DevLog.Note("switch", $"{WindowFacts.Hex(handle)} is not a window any more - press dropped");
            return false;
        }

        var asked = Interlocked.Increment(ref _asked);
        _latest = handle;
        _heldAtPress = HandNow();
        Remember(handle);
        Interlocked.Exchange(ref _latestAt, Environment.TickCount64);
        if (DevLog.Enabled && why is not null) DevLog.Note("switch", $"#{asked} {WindowFacts.Hex(handle)} asked by {why}");
        var foreground = NativeMethods.GetForegroundWindow();

        // A client frozen long enough for Windows to cover it with a ghost has
        // the ghost in front, not itself: that is this client in front, and
        // the press has nothing to do (see ForegroundState.Front).
        var front = ForegroundState.Unghost(foreground, NativeMethods.HungWindowFromGhostWindow);
        if (front == handle)
        {
            // Nothing to switch; the press reads as one that did nothing. Said
            // so, because from the desk it is indistinguishable from a press
            // that was lost.
            if (DevLog.Enabled) DevLog.Note("switch", $"#{asked} {WindowFacts.Hex(handle)} already in front - nothing to do");
            Restore(handle);
            return true;
        }

        // Without the right, stages one and two are only a red taskbar button:
        // on the owner's desk stage one was refused 25 times of 25, and stage
        // two did the work in 4 switches of 225 - clicks on a preview included,
        // 3 of 9. Stage three landed the rest. A frozen front is the exception:
        // borrowing its queue may wait on it, so the shell is asked as well.
        NativeMethods.GetWindowThreadProcessId(foreground, out var owner);
        var ours = MayGrabForeground(foreground, owner);
        var asksShell = AsksShell(ours, !ours && NativeMethods.IsHungAppWindow(foreground));

        // 1. Straight call: the front is ours to hand on, or there is no front
        //    at all - the state a fast rotation under load falls into, which
        //    used to need a mouse click to leave. The answer is read from the
        //    shell, not from the return value, which says "yes" for a window
        //    that was merely queued.
        if (ours)
        {
            if (NativeMethods.SetForegroundWindow(handle) && ForegroundState.Front() == handle)
            {
                if (DevLog.Enabled)
                    DevLog.Note("switch", $"#{asked} stage1 SetForegroundWindow honoured (front was {WindowFacts.Hex(foreground)})");
                Trace(handle, front, "SetForegroundWindow", asked, why);
                Restore(handle);
                return true;
            }
            if (DevLog.Enabled) DevLog.Note("switch", $"#{asked} stage1 refused err={Marshal.GetLastWin32Error()}");
        }

        // 2. The switcher the Alt-Tab UI itself uses. Undocumented but stable
        //    since XP. The shell answers it in its own time, so there is no
        //    point asking on the next line whether it worked.
        if (asksShell)
        {
            AskShell(handle);
            StopFlashSoon(handle);
        }
        else if (DevLog.Enabled) DevLog.Note("switch", $"#{asked} stages 1-2 not asked - the front is another program's");

        // 3. Borrow the foreground thread's input queue: attached, this process
        //    holds the foreground right for real, and the call inside is
        //    answered rather than refused. This is the stage that does the
        //    work, so it is not cancelled by the next
        //    press and has no condition beyond the window not being in front
        //    when its thread starts. It runs off the UI thread, because
        //    attaching waits for the thread it attaches to, and a client
        //    mid-grid-load does not answer for a second or two - that wait was
        //    the freeze at the sixth window.
        var escalated = Escalate(handle, foreground, asked);

        Trace(handle, front, (asksShell, escalated) switch
        {
            (true, true) => "SwitchToThisWindow + AttachThreadInput",
            (false, true) => "AttachThreadInput",
            (true, false) => "SwitchToThisWindow",
            _ => "nothing - earlier calls to it are still out",
        }, asked, why);
        Restore(handle);
        return true;
    }

    /// <summary>
    /// The Alt-Tab switcher's own call. Every caller takes the flash off after
    /// it: refused, it starts one, and "deferred" in the log is mostly that.
    ///
    /// It was believed to redden nothing, so a switch that landed was never
    /// cleaned up. Measured 10.12 on a window of our own: refused, it flashes
    /// the button at once and blinks it on, and a stop right after ends it. The
    /// owner's taskbar the same day: four clients of seven pink, every switch
    /// LANDED, one of them with stage one skipped. A window that answers at
    /// once loses the flash on coming forward; the clients, which take up to
    /// 170 ms to be raised, evidently keep it. So it is taken off twice: after
    /// the asking, and after the stage that lands.
    /// </summary>
    private static void AskShell(IntPtr handle)
    {
        try { NativeMethods.SwitchToThisWindow(handle, true); }
        catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); /* something stronger follows, or the next round does */ }
    }

    /// <summary>
    /// <see cref="StopFlash"/> off the caller's thread. It waits on the window
    /// it clears - a tenth of a second for one that is not answering - and
    /// neither the press nor the stage that does the work may wait on that.
    /// </summary>
    private static void StopFlashSoon(IntPtr handle) =>
        ThreadPool.UnsafeQueueUserWorkItem(static h => StopFlash(h), handle, preferLocal: false);

    /// <summary>
    /// Takes the red off a window's taskbar button.
    ///
    /// A SetForegroundWindow the shell refuses is not free: Windows flashes the
    /// target's taskbar button to tell the user "this window wanted the front and
    /// did not get it", and the colour stays until something clears it. During a
    /// gate roll the client we switch to is loading its new grid and cannot come
    /// forward yet, so the call is refused and the button - and its taskbar
    /// thumbnail - is left red for no reason the player did anything about. Asking
    /// to stop a flash that was never started is harmless, so this runs after every
    /// call that can be refused, landed or not. It notifies the shell; it sends nothing to the game.
    /// </summary>
    private static void StopFlash(IntPtr handle)
    {
        try
        {
            var info = new NativeMethods.FLASHWINFO
            {
                cbSize = (uint)Marshal.SizeOf<NativeMethods.FLASHWINFO>(),
                hwnd = handle,
                dwFlags = NativeMethods.FLASHW_STOP,
                uCount = 0,
                dwTimeout = 0,
            };
            NativeMethods.FlashWindowEx(ref info);
        }
        catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); /* a cosmetic fix must never be the thing that throws */ }
    }

    /// <summary>
    /// Restores a minimised window, asynchronously and after the foreground
    /// call. The synchronous ShowWindow waits for the target thread, which is
    /// the one thing none of this may do.
    /// </summary>
    private static void Restore(IntPtr handle)
    {
        // Asked to go down a moment ago and not down yet: the client has the
        // asking in its queue and will act on it after coming forward. The
        // asking to come back goes in behind it.
        var goingDown = false;
        lock (GoingDown)
            if (GoingDown.Remove(handle, out var at)) goingDown = Environment.TickCount64 - at < GoesDownWithinMs;

        if (RestoreWith(NativeMethods.IsIconic(handle), goingDown, NativeMethods.IsZoomed(handle)) is { } command)
            NativeMethods.ShowWindowAsync(handle, command);
    }

    /// <summary>What to ask a window for so that it stands open, or null when it does and nothing is on its way. Pure, for a test.</summary>
    internal static int? RestoreWith(bool minimised, bool goingDown, bool maximised) =>
        minimised ? NativeMethods.SW_RESTORE
        : !goingDown ? null
        : maximised ? NativeMethods.SW_SHOWMAXIMIZED
        : NativeMethods.SW_RESTORE;

    /// <summary>The windows asked to minimise, and when: the asking waits in the client's queue until the client gets to it.</summary>
    private static readonly System.Collections.Generic.Dictionary<IntPtr, long> GoingDown = new();

    private const int GoesDownWithinMs = 3000;

    /// <summary>Minimises a client without waiting for it, and remembers the asking for a switch that comes back to it at once.</summary>
    internal static void Minimise(IntPtr handle)
    {
        lock (GoingDown) GoingDown[handle] = Environment.TickCount64;
        NativeMethods.ShowWindowAsync(handle, NativeMethods.SW_SHOWMINNOACTIVE);
    }

    /// <summary>Whether a client is still answering a switch to it: it must not be minimised in the middle of coming forward.</summary>
    internal static bool StillAnswering(IntPtr handle) => CallPending(handle);

    /// <summary>
    /// Whether SetForegroundWindow will be honoured without borrowing another
    /// thread's input queue: either the window in front belongs to this process,
    /// or there is no window in front at all. The empty-foreground case is the one
    /// that heals the freeze a fast rotation under load can fall into - the shell
    /// loses its foreground and, with no owner to refuse the call, the next press
    /// is allowed to set it. Pure, so that one rule is pinned by a test.
    /// </summary>
    internal static bool MayGrabForeground(IntPtr foreground, uint owner) =>
        foreground == IntPtr.Zero || owner == Environment.ProcessId;

    /// <summary>
    /// Whether the press itself asks the shell's switcher. Not over another
    /// program's live window: that is refused, and the refusal is the pink
    /// button. The pursuit still asks if the window has not come in 150 ms.
    /// </summary>
    internal static bool AsksShell(bool ours, bool frontHung) => ours || frontHung;

    /// <summary>
    /// How many escalations are still waiting on a client to answer: for one
    /// window, and in all. A player hammering the key over a client that really
    /// is wedged would otherwise start a thread per press for as long as the
    /// client stays quiet; past this many for that window, the ones in flight
    /// will do what this one would have as soon as it comes back.
    ///
    /// It was one count for every window, eight. A held roll has three to six
    /// calls out at any moment - each lives until its client has answered, and
    /// an overtaken one does nothing more - so one loading client could fill
    /// the eight, and the press dropped was the newest, the only one that still
    /// meant anything, with no word in the log (found reading the code, 13.12).
    /// </summary>
    private static readonly System.Collections.Generic.Dictionary<IntPtr, int> InFlightTo = new();
    private static int _inFlight;
    private const int MaxInFlightTo = 3;
    private const int MaxInFlight = 32;

    private static bool TakeFlight(IntPtr handle)
    {
        lock (InFlightTo)
        {
            InFlightTo.TryGetValue(handle, out var there);
            if (there >= MaxInFlightTo || _inFlight >= MaxInFlight) return false;
            InFlightTo[handle] = there + 1;
            _inFlight++;
            return true;
        }
    }

    private static void EndFlight(IntPtr handle)
    {
        lock (InFlightTo)
        {
            _inFlight--;
            if (InFlightTo.TryGetValue(handle, out var there) && there > 1) InFlightTo[handle] = there - 1;
            else InFlightTo.Remove(handle);
        }
    }

    /// <summary>
    /// How long the lean escalation is given to show in front before the full
    /// one - broadcasts and all - is run behind it, and how often it looks.
    /// </summary>
    private const int LeanWaitMs = 40;
    private const int LeanStepMs = 5;

    /// <returns>False when nothing was started: too many calls to this window are still out.</returns>
    private static bool Escalate(IntPtr handle, IntPtr foreground, int asked)
    {
        // foreground == 0 is allowed through on purpose now: AttachAndSet reads a
        // zero foreground thread and takes the direct SetForegroundWindow path with
        // the lock-timeout dropped, which is exactly what recovers an empty
        // foreground. Bailing here was half of why the freeze needed a mouse click.
        if (!TakeFlight(handle))
        {
            if (DevLog.Enabled)
                DevLog.Note("switch", $"#{asked} not escalated - {MaxInFlightTo} calls to {WindowFacts.Hex(handle)} are still out, or {MaxInFlight} in all");
            return false;
        }

        var thread = new Thread(() =>
        {
            try
            {
                if (!NativeMethods.IsWindow(handle)) return;

                // Where stage two was asked it either landed synchronously or
                // will not for a hundred milliseconds or more. One read tells
                // the two apart; a wait here was a wait on the slow case only.
                if (ForegroundState.Front() == handle)
                {
                    if (DevLog.Enabled) DevLog.Note("switch", $"#{asked} already landed - no escalation");
                    return;
                }

                if (Superseded(asked))
                {
                    if (DevLog.Enabled) DevLog.Note("switch", $"#{asked} superseded before escalating - left alone");
                    return;
                }

                if (DevLog.Enabled)
                    DevLog.Note("switch", $"#{asked} front={WindowFacts.Hex(ForegroundState.Front())} - borrowing its queue");

                // The right is lent by whoever is in front now. In a fast roll
                // that is no longer who was there at the press: the switch
                // before this one has landed since. Nobody in front is the
                // middle of that switch, and then the press's own front stands.
                WaitForLastCall(handle, asked);
                if (Superseded(asked) || ForegroundState.Front() == handle) return;
                var lender = NativeMethods.GetForegroundWindow();
                AttachAndSet(handle, lender != IntPtr.Zero ? lender : foreground, asked);
            }
            finally
            {
                EndFlight(handle);

                // The raise can be refused and flash too, and it comes back
                // late on a busy client - after the press was cleaned up.
                StopFlash(handle);
            }
        })
        {
            IsBackground = true,
            Name = "OctoPreview switch",
        };

        thread.Start();
        return true;
    }

    /// <summary>
    /// Whether the player has asked for another client since this request. A
    /// request that has been overtaken is history: nothing may bring its client
    /// forward any more, or the switcher fights the hand it is serving.
    /// </summary>
    private static bool Superseded(int asked) => Volatile.Read(ref _asked) - asked > 0;

    /// <summary>
    /// What SetForegroundWindow reported on the last escalation, kept for the
    /// trace to read by request number. A single record swapped atomically, so
    /// the trace either finds this request's result or reports none - never a
    /// torn half of one.
    /// </summary>
    private sealed record SwitchOutcome(int Asked, bool Ok, int Error);

    private static SwitchOutcome? _lastOutcome;

    private static void AttachAndSet(IntPtr handle, IntPtr foreground, int asked)
    {
        var foregroundThread = NativeMethods.GetWindowThreadProcessId(foreground, out _);
        var thisThread = NativeMethods.GetCurrentThreadId();

        // The lean form first: the borrowed queue alone, no system setting
        // touched. Attached, this thread and the front share one input queue,
        // and Windows answers the call as it would answer the front itself -
        // synchronously. The two broadcasts the full form makes cost 80-90 ms
        // of every escalated press on the owner's desk and were what a
        // behavioural scanner once took for defence evasion; they are now the
        // fallback, not the path.
        if (foregroundThread != 0 && foregroundThread != thisThread)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var attached = NativeMethods.AttachThreadInput(thisThread, foregroundThread, true);
            var targetThread = 0u;
            bool ok;
            long toTopMs = 0;
            var overtaken = false;
            var raised = 0u;
            LetGo? letGo = null;
            try
            {
                // The target's queue is borrowed too. With the front's alone the
                // call was refused on EVE clients - 18 of 21 on the owner's
                // desk, each a pink taskbar button - and only the raise before
                // it brought the window, at the pace the background client
                // answers: 109 ms. With both queues the call is answered at
                // once: 63 of 63, 13 ms, no flash (11.12).
                targetThread = AttachTarget(handle, thisThread, foregroundThread);
                if (targetThread != 0) letGo = SettleOnLanding(handle, thisThread, attached ? foregroundThread : 0, targetThread);
                if (targetThread == 0)
                {
                    raised = MarkOut(handle);
                    // The raise waits on the client it raises: a hundred and fifty
                    // milliseconds for a busy one on the owner's desk - a fast hand
                    // has pressed again by then, so the press is checked again
                    // between the two calls. A frozen client is not raised at all:
                    // waiting on it was the whole hang, attached to the front's
                    // queue, before the front was even asked for - the switch to a
                    // hanging client arriving late or not at all.
                    NativeMethods.BringWindowToTopUnlessHung(handle);
                    toTopMs = clock.ElapsedMilliseconds;
                }

                overtaken = Superseded(asked);
                ok = !overtaken && NativeMethods.SetForegroundWindow(handle);
                if (!overtaken) _lastOutcome = new SwitchOutcome(asked, ok, Marshal.GetLastWin32Error());
            }
            finally
            {
                if (letGo is null || !letGo.Finish())
                {
                    if (targetThread != 0) NativeMethods.AttachThreadInput(thisThread, targetThread, false);
                    if (attached) NativeMethods.AttachThreadInput(thisThread, foregroundThread, false);
                }
                if (targetThread != 0) Release(targetThread);
                if (raised != 0) Release(raised);
            }

            if (overtaken)
            {
                if (DevLog.Enabled)
                    DevLog.Note("switch", $"#{asked} overtaken while raising (toTop={toTopMs}ms) - front not asked for");
                return;
            }

            // Read the shell, not the return value, either way. It says yes for
            // a change it has merely queued, and no for one it made: with both
            // queues borrowed the call comes back "refused" 200 ms after the
            // window landed in 15 (11.12). Taken at its word, the "no" ran the
            // full form on a window already in front - a second asking that the
            // client answered late, over the next one in the roll.
            bool landed;
            while (true)
            {
                landed = ForegroundState.Front() == handle;
                if (landed || clock.ElapsedMilliseconds >= LeanWaitMs) break;
                Thread.Sleep(LeanStepMs);
            }

            if (DevLog.Enabled)
                DevLog.Note("switch", $"#{asked} SetForegroundWindow(lean attached={attached} target={targetThread != 0}) ok={ok} err={_lastOutcome?.Error} " +
                                      $"landed={landed} at {clock.ElapsedMilliseconds}ms toTop={toTopMs}ms");

            // Came back after a newer press: whatever it says about its own
            // window, the front belongs to the newer one, and the newer one's
            // pursuit keeps it there (see Keep).
            if (Superseded(asked)) return;

            if (landed) return;
            if (!NativeMethods.IsWindow(handle)) return;

            // Not in front - but if the player has pressed again since, that is
            // because they moved on, not because the switch failed. The lean call
            // takes a hundred and fifty milliseconds to come back on a busy client
            // and a fast hand presses again inside that; going on to the full form
            // here pulled the previous client back over the one just asked for.
            // Measured on the owner's desk rolling five clients by hand: seventeen
            // of eighteen full-form calls were for a press already overtaken, and
            // each one was the frame jumping back and forth.
            if (Superseded(asked))
            {
                if (DevLog.Enabled) DevLog.Note("switch", $"#{asked} superseded - full form not run");
                return;
            }

            // Refused or not shown in front: the full form, exactly as it always ran.
        }
        else if (Superseded(asked))
        {
            return;
        }

        // Ask Windows to honour the coming foreground change rather than refuse
        // it for having been recently in another app - the silent refusal that
        // a switch which "does nothing" looks like. Put back straight after, so
        // nobody's system setting is left changed.
        //
        // One thread at a time in here. Up to eight escalations can be in
        // flight, and two of them reading, dropping and restoring the setting
        // at once would have the second read the first one's zero as the
        // original and put that back - leaving focus stealing enabled machine
        // wide until logoff.
        lock (LockTimeoutGate)
        {
            // Checked again in here: the gate can be held by a call waiting on a
            // busy client, and a press that waited 180 ms for it was overtaken
            // in the meantime - run anyway, it pulled its client back over the
            // newer one (#865, 11.12).
            if (Superseded(asked) || ForegroundState.Front() == handle)
            {
                if (DevLog.Enabled) DevLog.Note("switch", $"#{asked} superseded or in front by the full form's turn - not run");
                return;
            }
            FullForm(handle, foregroundThread, thisThread, asked);
        }
    }

    /// <summary>
    /// What a switch does the moment its window is in front, on a thread of its
    /// own - the call itself comes back only 150-300 ms later, when the client
    /// has answered everything the shell sent it.
    ///
    /// Held to the end, the joined queues did two things (12-13.12, the owner's
    /// clients read every millisecond). The next switch borrowed the front's
    /// queue and joined the chain, and the old client, answering late, drew
    /// itself over the new one: the window before, for a frame or three, on one
    /// switch in four. And the keyboard reached the new window only when the call
    /// was back: 290 ms after the press.
    ///
    /// Let go at once and nothing more (build 155), the flicker was gone and so
    /// was the keyboard: the client came forward with no window holding it, and
    /// typing went nowhere until a click. So, in order: both queues let go; the
    /// window asked to put itself on top; the keyboard given to it through its
    /// own queue alone, joined for that one call. The client does both in one
    /// frame of its own. Measured: no window before in several hundred switches,
    /// the keyboard there in 10-35 ms, the window on screen in 26-35.
    /// </summary>
    private sealed class LetGo
    {
        private readonly object _gate = new();
        private readonly uint _self, _front, _target;
        private bool _done, _let;

        public LetGo(uint self, uint front, uint target) { _self = self; _front = front; _target = target; }

        public void Let()
        {
            lock (_gate)
            {
                if (_done || _let) return;
                if (_target != 0) NativeMethods.AttachThreadInput(_self, _target, false);
                if (_front != 0) NativeMethods.AttachThreadInput(_self, _front, false);
                _let = true;
            }
        }

        /// <summary>The call is back. True when the queues were let go already.</summary>
        public bool Finish()
        {
            lock (_gate)
            {
                _done = true;
                return _let;
            }
        }

        public bool Done { get { lock (_gate) return _done; } }
    }

    /// <summary>How long the landing is waited for before the queues are left to the call.</summary>
    private const int SettleWithinMs = 250;

    /// <summary>How long the raise is checked, and how often it is asked again.</summary>
    private const int RaiseCheckMs = 250;
    private const int RaiseAgainMs = 30;

    private static LetGo SettleOnLanding(IntPtr handle, uint self, uint front, uint target)
    {
        var letGo = new LetGo(self, front, target);
        var thread = new Thread(() =>
        {
            try
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                while (ForegroundState.Front() != handle)
                {
                    if (letGo.Done || clock.ElapsedMilliseconds >= SettleWithinMs) return;
                    Thread.Sleep(1);
                }

                letGo.Let();
                if (_latest != handle) return;

                // Asked before the keyboard call, so the client finds both at its
                // next look at its messages.
                NativeMethods.RaiseSoon(handle);
                GiveKeyboard(handle, target);

                // The raise is checked: a window in front and not on top is one the
                // player types into without seeing.
                var asked = clock.ElapsedMilliseconds;
                var until = asked + RaiseCheckMs;
                while (clock.ElapsedMilliseconds < until && _latest == handle && ForegroundState.Front() == handle && !OverOtherClients(handle))
                {
                    if (clock.ElapsedMilliseconds - asked >= RaiseAgainMs)
                    {
                        asked = clock.ElapsedMilliseconds;
                        NativeMethods.RaiseSoon(handle);
                    }
                    Thread.Sleep(1);
                }
            }
            catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); }
        })
        { IsBackground = true, Name = "OctoPreview switch settle" };
        thread.Start();
        return letGo;
    }

    /// <summary>
    /// Gives the keyboard to a window that is in front, through its own queue
    /// alone. Not a frozen one: the call waits on the window it is made for.
    /// It asks the window to take the focus Windows would have given it; nothing
    /// is typed or pressed.
    /// </summary>
    private static void GiveKeyboard(IntPtr handle, uint targetThread)
    {
        if (targetThread == 0 || NativeMethods.IsHungAppWindow(handle)) return;
        var me = NativeMethods.GetCurrentThreadId();
        if (!NativeMethods.AttachThreadInput(me, targetThread, true)) return;
        try { if (ForegroundState.Front() == handle) SetFocus(handle); }
        finally { NativeMethods.AttachThreadInput(me, targetThread, false); }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr SetFocus(IntPtr hWnd);

    /// <summary>
    /// Attaches this thread to the target's input queue as well, and returns
    /// the target's thread, or 0 when it is not attached: the same thread as
    /// the front or this one, a frozen client - attaching waits on the thread
    /// it attaches to - or a refusal.
    /// </summary>
    private static uint AttachTarget(IntPtr handle, uint thisThread, uint foregroundThread)
    {
        var targetThread = NativeMethods.GetWindowThreadProcessId(handle, out _);
        if (targetThread == 0 || targetThread == thisThread || targetThread == foregroundThread) return 0;
        if (NativeMethods.IsHungAppWindow(handle)) return 0;
        if (!NativeMethods.AttachThreadInput(thisThread, targetThread, true)) return 0;
        lock (CallsOut) CallsOut[targetThread] = (CallsOut.TryGetValue(targetThread, out var count) ? count : 0) + 1;
        return targetThread;
    }

    /// <summary>
    /// Waits, off the UI thread, for the last call to the same client to come back.
    /// </summary>
    private static void WaitForLastCall(IntPtr handle, int asked)
    {
        var targetThread = NativeMethods.GetWindowThreadProcessId(handle, out _);
        if (targetThread == 0) return;

        // The call comes back 200-300 ms after the window is in front - long
        // after it landed - and a roll of seven comes round to the same client
        // sooner. Asked again while the last call to it is still out, the call
        // is refused at once and the window does not come: every eighth switch
        // on the owner's desk (11.12), each one left to the full form, 70 ms
        // late. Waiting for the last call first: 84 of 84 came, none refused.
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (Busy(targetThread) && clock.ElapsedMilliseconds < BusyWaitMs && !Superseded(asked))
            Thread.Sleep(1);
        if (DevLog.Enabled && clock.ElapsedMilliseconds > 2)
            DevLog.Note("switch", $"#{asked} waited {clock.ElapsedMilliseconds}ms for the last call to the same client");
    }

    /// <summary>Calls still out per client thread, borrowed queue and all.</summary>
    private static readonly System.Collections.Generic.Dictionary<uint, int> CallsOut = new();

    /// <summary>How long a switch waits for the last call to the same client before asking anyway.</summary>
    private const int BusyWaitMs = 300;

    private static bool Busy(uint thread)
    {
        lock (CallsOut) return (CallsOut.TryGetValue(thread, out var count) ? count : 0) > 0;
    }

    private static void Release(uint thread)
    {
        lock (CallsOut)
        {
            var left = (CallsOut.TryGetValue(thread, out var count) ? count : 0) - 1;
            if (left > 0) CallsOut[thread] = left; else CallsOut.Remove(thread);
            CameBack[thread] = Environment.TickCount64;
        }
    }

    /// <summary>A call to this window's client counted as out until <see cref="Release"/>; its thread, or 0.</summary>
    private static uint MarkOut(IntPtr window)
    {
        var thread = NativeMethods.GetWindowThreadProcessId(window, out _);
        if (thread == 0) return 0;
        lock (CallsOut) CallsOut[thread] = (CallsOut.TryGetValue(thread, out var count) ? count : 0) + 1;
        return thread;
    }

    /// <summary>When the last call to each client thread came back.</summary>
    private static readonly System.Collections.Generic.Dictionary<uint, long> CameBack = new();

    /// <summary>How long after its call came back a client can still act on it.</summary>
    private const int ActsLateMs = 300;

    /// <summary>Whether a call of ours to this window's client is out, or came back a moment ago.</summary>
    private static bool CallPending(IntPtr window)
    {
        var thread = NativeMethods.GetWindowThreadProcessId(window, out _);
        if (thread == 0) return false;
        lock (CallsOut)
            return CallsOut.ContainsKey(thread)
                || (CameBack.TryGetValue(thread, out var at) && Environment.TickCount64 - at < ActsLateMs);
    }

    /// <summary>
    /// A mouse button or Alt gone down since the press: the player is moving
    /// the front by hand. One held AT the press is the press itself - the
    /// default keys are Alt with something, and a click on a preview is a
    /// button - and with those counted the keeper never acted for either
    /// (found reading the code, 13.12). Let go and pressed again, it counts.
    /// </summary>
    private static bool HandOnIt()
    {
        var now = HandNow();
        var press = _heldAtPress & now;
        _heldAtPress = press;
        return (now & ~press) != 0;
    }

    /// <summary>Which of the four are down: left, right and middle button, Alt.</summary>
    private static int HandNow()
    {
        var held = 0;
        if ((GetAsyncKeyState(0x01) & 0x8000) != 0) held |= 1;
        if ((GetAsyncKeyState(0x02) & 0x8000) != 0) held |= 2;
        if ((GetAsyncKeyState(0x04) & 0x8000) != 0) held |= 4;
        if ((GetAsyncKeyState(0x12) & 0x8000) != 0) held |= 8;
        return held;
    }

    /// <summary>Those of the four that were down at the latest press and have not been let go since.</summary>
    private static volatile int _heldAtPress;

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    /// <summary>
    /// The windows the last presses asked for. A client among them that turns
    /// up in front after a newer one landed was brought there by an old call
    /// answered late, not by the player.
    /// </summary>
    private static readonly IntPtr[] Recent = new IntPtr[16];
    private static int _recentNext;

    private static void Remember(IntPtr handle)
    {
        lock (Recent)
        {
            if (Array.IndexOf(Recent, handle) >= 0) return;
            Recent[_recentNext] = handle;
            _recentNext = (_recentNext + 1) % Recent.Length;
        }
    }

    private static bool AskedLately(IntPtr handle)
    {
        if (handle == IntPtr.Zero) return false;
        lock (Recent) return Array.IndexOf(Recent, handle) >= 0;
    }

    private static bool AnyCallOut()
    {
        lock (CallsOut) return CallsOut.Count > 0;
    }

    /// <summary>How long a landed switch is kept at least, and at most while calls to other clients are still out.</summary>
    private const int KeepMs = 300;
    private const int KeepLimitMs = 2000;

    /// <summary>How many times one press hands the front back before it leaves the rest to the next press.</summary>
    private const int MaxHandBacks = 3;

    /// <summary>
    /// The net under every call answered late. A busy client acts on a call
    /// in its own time - up to 1.7 s on the owner's desk while one was loading
    /// (11.12) - and if a newer switch has landed by then, the old client comes
    /// back over it: the roll "1, 2, 3, 7, 4, 7, 5". So a landed switch watches
    /// the front while calls are out, and hands it back from a client asked for
    /// earlier. Anything else in front is the player's own move and ends the
    /// watch - a switch must never take a window off the player.
    ///
    /// It replaces the per-call watch that ran when an overtaken call came back:
    /// that one acted before the newer switch had landed, and so asked for it a
    /// second time on every fast press - a second call out to answer late.
    /// </summary>
    private static void Keep(IntPtr target, int asked)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var handed = 0;

        while (!Superseded(asked))
        {
            var ms = clock.ElapsedMilliseconds;
            if (ms >= KeepLimitMs || (ms >= KeepMs && !AnyCallOut())) return;

            Thread.Sleep(LeanStepMs);
            _heldAtPress &= HandNow();
            var now = ForegroundState.Front();
            if (now == target)
            {
                // In front but under an old client: a raise the old one carried out
                // late. Raised again, at once.
                var over = ClientOver(target);
                if (over != IntPtr.Zero && AskedLately(over) && !HandOnIt() && handed < MaxHandBacks && !Superseded(asked) && _latest == target)
                {
                    handed++;
                    if (DevLog.Enabled)
                        DevLog.Note("switch", $"#{asked} kept: {WindowFacts.Hex(over)} drew itself over it {clock.ElapsedMilliseconds}ms after landing - raised again");
                    NativeMethods.RaiseSoon(target);
                }
                continue;
            }
            if (now == IntPtr.Zero || IsOurs(now)) continue;

            // Read again after the front: the next press lands in 5 ms, and its
            // window in front was taken here for an old one come back (11.12,
            // build 154 - the hand-back itself declined, but only just).
            if (Superseded(asked) || now == _latest) return;
            // Only a client we asked for, with a call of ours to it out or just
            // back, and no hand on the mouse or Alt: a client the player
            // clicked or Alt-Tabbed to is theirs, and ends the watch.
            if (!AskedLately(now) || !CallPending(now) || HandOnIt() || handed >= MaxHandBacks) return;

            handed++;
            if (DevLog.Enabled)
                DevLog.Note("switch", $"#{asked} kept: {WindowFacts.Hex(now)} came back {clock.ElapsedMilliseconds}ms after landing - handed back to {WindowFacts.Hex(target)}");
            HandBack(now, target, asked);
        }
    }

    /// <summary>
    /// The front back from the client that took it late, with its queue and the
    /// target's borrowed for the call. Asked plainly it was refused and reddened
    /// the button of the very window being switched to.
    /// </summary>
    private static void HandBack(IntPtr stale, IntPtr target, int asked)
    {
        var frontThread = NativeMethods.GetWindowThreadProcessId(stale, out _);
        var thisThread = NativeMethods.GetCurrentThreadId();
        var attached = frontThread != 0 && NativeMethods.AttachThreadInput(thisThread, frontThread, true);
        var targetThread = attached ? AttachTarget(target, thisThread, frontThread) : 0;
        try { if (attached && !Superseded(asked)) NativeMethods.SetForegroundWindow(target); }
        finally
        {
            if (targetThread != 0)
            {
                NativeMethods.AttachThreadInput(thisThread, targetThread, false);
                Release(targetThread);
            }
            if (attached) NativeMethods.AttachThreadInput(thisThread, frontThread, false);
        }
        StopFlash(target);
    }

    private static readonly object LockTimeoutGate = new();

    /// <summary>The full form: the lock timeout dropped for the call and put back after.</summary>
    private static void FullForm(IntPtr handle, uint foregroundThread, uint thisThread, int asked)
    {
        var tracked = MarkOut(handle);
        var lockTimeout = NativeMethods.GetForegroundLockTimeout();
        NativeMethods.SetForegroundLockTimeout(0);

        try
        {
            if (foregroundThread == 0 || foregroundThread == thisThread)
            {
                var okDirect = NativeMethods.SetForegroundWindow(handle);
                _lastOutcome = new SwitchOutcome(asked, okDirect, Marshal.GetLastWin32Error());
                if (DevLog.Enabled) DevLog.Note("switch", $"#{asked} SetForegroundWindow(direct) ok={okDirect} err={_lastOutcome.Error}");
                return;
            }

            var attached = NativeMethods.AttachThreadInput(thisThread, foregroundThread, true);
            try
            {
                NativeMethods.BringWindowToTopUnlessHung(handle);
                var ok = NativeMethods.SetForegroundWindow(handle);
                _lastOutcome = new SwitchOutcome(asked, ok, Marshal.GetLastWin32Error());
                if (DevLog.Enabled) DevLog.Note("switch", $"#{asked} SetForegroundWindow(full attached={attached}) ok={ok} err={_lastOutcome.Error}");
            }
            finally
            {
                if (attached) NativeMethods.AttachThreadInput(thisThread, foregroundThread, false);
            }
        }
        catch (Exception caught)
        {
            Diagnostics.ExceptionWatch.Caught(caught);
            // A window that closed underneath us, or a shell that said no. The
            // next press tries again, and it is one press away.
        }
        finally
        {
            // Always, on every path - the early return and the normal one too,
            // not only the exception - or the system setting is left at zero.
            NativeMethods.SetForegroundLockTimeout(lockTimeout);
            if (tracked != 0) Release(tracked);
        }
    }

    // ---- tracing -----------------------------------------------------------

    /// <summary>
    /// Every switch, written down, on by default.
    ///
    /// "I press the key and it only moves the frame" cannot be chased from a
    /// test bench: from a console program every stage lands, because a program
    /// somebody just started holds the foreground right, and the whole
    /// difficulty is what happens without it. So the tool says what happened
    /// - which stage it used, what was in front, what was in front a moment
    /// later, and what IsHungAppWindow thought of both - rather than being
    /// guessed at again.
    ///
    /// OCTOPREVIEW_SWITCHLOG=0 turns it off. The file is capped and started
    /// over rather than grown for ever.
    /// </summary>
    private static readonly bool Tracing =
        Environment.GetEnvironmentVariable("OCTOPREVIEW_SWITCHLOG") != "0";

    private static readonly object TraceGate = new();

    public static string TracePath => Path.Combine(Storage.Folder, "switches.log");

    /// <summary>
    /// How often the follow-through looks again, and for how long it keeps asking.
    ///
    /// The shell acts in its own time - measured on the owner's desk most switches
    /// land later than a quarter of a second - and a client loading a grid is not
    /// ready to come forward for a second or two after that. Two looks and a
    /// verdict left those as misses the player had to press again for. So a
    /// switch is pursued instead: asked again every step until the target is in
    /// front, and given up only past the limit, which is longer than any grid
    /// load seen. What keeps this from ever taking a window off the player is
    /// not the timing but the two conditions in the loop: a newer press, or a
    /// foreign window in front that is not where we started, ends the pursuit
    /// at once.
    /// </summary>
    private static readonly TimeSpan PursuitStep  = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan PursuitLimit = TimeSpan.FromSeconds(4);

    /// <summary>A full description of both windows costs a few dozen calls, so it is written at most this often.</summary>
    private static readonly TimeSpan DetailEvery = TimeSpan.FromSeconds(5);

    private static DateTime _lastDetail = DateTime.MinValue;

    private static void Trace(IntPtr target, IntPtr was, string how, int asked, string? why)
    {
        try
        {
            // The states are read in the press, because the question the log
            // has to answer is what the shell thought when it was asked - a
            // window minimised at the moment of the press is the explanation,
            // even if somebody restores it a second later.
            var targetState = Tracing ? WindowFacts.StateOf(target) : "";
            var wasState    = !Tracing ? "" : was == IntPtr.Zero ? "none" : WindowFacts.StateOf(was);

            var thread = new Thread(() =>
            {
                // The whole body: an exception on a thread of its own is the end
                // of the process, and this one writes a file that a scanner or a
                // second copy of the tool may be holding.
                try { Pursue(target, was, how, asked, why, targetState, wasState); }
                catch (Exception ex) { Problems.SwitchTrace.ReportOnce(ex.GetType().Name, ex); }
            })
            { IsBackground = true, Name = "OctoPreview switch trace" };

            thread.Start();
        }
        catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); /* a diagnostic must never be the thing that breaks it */ }
    }

    /// <summary>The pursuit and the trace line, on the trace thread.</summary>
    private static void Pursue(IntPtr target, IntPtr was, string how, int asked, string? why, string targetState, string wasState)
    {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var attempts = 0;
            string verdict;
            IntPtr now;

            // With the dev log on, the first step is walked in five-millisecond
            // reads so the verdict carries the real landing time; "150ms" was
            // only ever the size of the first step. Landing is the one thing
            // read this finely - the other verdicts keep the coarse cadence.
            var fine = DevLog.Enabled;

            while (true)
            {
                if (fine && clock.Elapsed < PursuitStep)
                {
                    Thread.Sleep(5);
                    now = ForegroundState.Front();
                    if (now != target) continue;
                }
                else
                {
                    Thread.Sleep(PursuitStep);
                    now = ForegroundState.Front();
                }

                if (now == target)
                {
                    verdict = attempts == 0 ? "LANDED" : $"LANDED +{attempts}";
                    break;
                }

                // The player asked for something else: that press is the
                // intent now, and this one is history.
                if (Superseded(asked)) { verdict = "superseded"; break; }

                // The player moved on by hand - a foreign window in front that
                // is neither where we started nor ours. It is theirs; a switch
                // must never take a window off the player.
                if (now != IntPtr.Zero && now != was && !IsOurs(now)) { verdict = "yielded"; break; }

                if (clock.Elapsed > PursuitLimit) { verdict = "no"; break; }

                // Closed underneath us: nothing left to bring forward.
                if (!NativeMethods.IsWindow(target)) { verdict = "gone"; break; }

                // Nothing has changed - the front is still where it was, or is
                // our own window, or is empty - and the target simply has not
                // come yet. Ask again. This is what turns a client that was
                // mid-load a moment ago into a landed switch rather than a
                // press the player has to repeat.
                attempts++;
                if (DevLog.Enabled)
                    DevLog.Note("switch", $"#{asked} pursue try={attempts} front={WindowFacts.Hex(now)} ours={IsOurs(now)}");
                Reassert(target, now);

                // Access denied is not "not yet", it is "never": a client that
                // outranks the tool. Asking again for four seconds would only
                // redden its taskbar button four seconds longer.
                if (_lastOutcome is { Ok: false, Error: 5 } denied && denied.Asked == asked)
                {
                    verdict = "no (access)";
                    break;
                }
            }

            // A target that did not come forward is a target the shell may
            // have reddened for asking. Take the colour back off it. This is
            // why the thread runs even when tracing is off: neither the
            // pursuit nor the flash is a diagnostic.
            if (now != target) StopFlash(target);
            else
            {
                try { Landed?.Invoke(target); }
                catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); /* a listener must never take the verify thread down */ }
            }

            if (DevLog.Enabled)
                DevLog.Note("switch", $"#{asked} {verdict} tries={attempts} {clock.ElapsedMilliseconds}ms " +
                                      $"target={WindowFacts.Hex(target)} front={WindowFacts.Hex(now)}");

            // Requests that arrived while we waited. Zero means nothing else
            // was going on and a "no" is the switch's own failure.
            var newer = Volatile.Read(ref _asked) - asked;
            var took = (int)clock.ElapsedMilliseconds;

            if (now == target) Keep(target, asked);

            if (!Tracing) return;

            lock (TraceGate)
            {
                Directory.CreateDirectory(Storage.Folder);

                // Start over rather than grow for ever: this is a window on
                // the last few minutes, not a history.
                if (File.Exists(TracePath) && new FileInfo(TracePath).Length > 512 * 1024)
                    File.WriteAllText(TracePath, "");

                // What SetForegroundWindow said, when this request is the one
                // the escalation last recorded. "ok=true err=0" with a "no"
                // verdict means the shell agreed and something put the old
                // window back - the fingerprint of a broadcaster's window
                // management. "err=5" is access-denied: a higher-integrity
                // client we are not allowed to touch.
                var outcome = _lastOutcome;
                var sfw = outcome is { } o && o.Asked == asked
                    ? $"  sfw=ok:{o.Ok} err={o.Error}{ErrorName(o.Error)}"
                    : "";

                var line =
                    $"{DateTime.Now:HH:mm:ss.fff}  #{asked,-6} {how,-38} " +
                    $"target={WindowFacts.Hex(target)}[{targetState}]  " +
                    $"was={WindowFacts.Hex(was)}[{wasState}]  " +
                    $"after={WindowFacts.Hex(now)}  {verdict,-11} newer={newer} tries={attempts} {took}ms{sfw}" +
                    (why is null ? "" : $"  by={why}") + Environment.NewLine;

                // A refusal with nothing else in flight is the interesting
                // case, and a handle does not explain it. Everything the
                // shell knows about both windows goes in - throttled,
                // because a stuck client produces one of these per press.
                if (verdict == "no" && DateTime.UtcNow - _lastDetail > DetailEvery)
                {
                    _lastDetail = DateTime.UtcNow;
                    line += $"        wanted   {WindowFacts.Describe(target)}" + Environment.NewLine +
                            $"        in front {WindowFacts.Describe(now)}" + Environment.NewLine;
                }

                File.AppendAllText(TracePath, line);
            }
    }
    /// <summary>
    /// One more asking, from the pursuit thread. The same two stages the press
    /// itself ends on - the shell's own switcher, then the foreground right
    /// borrowed for a real SetForegroundWindow - called here directly rather
    /// than through Escalate, because this thread is already off the UI thread
    /// and is the one thing meant to wait on a client that is slow to answer.
    /// </summary>
    private static void Reassert(IntPtr target, IntPtr foreground)
    {
        if (!NativeMethods.IsWindow(target)) return;

        // Counted as a call out, so a landed switch knows this client may yet
        // come forward late (see Keep).
        var tracked = MarkOut(target);
        try
        {
            // The shell's own switcher: what brings a client forward the moment it
            // is done loading. In the common case this is the whole of the nudge.
            AskShell(target);

            // A plain SetForegroundWindow only when the shell will honour it anyway:
            // the front is empty, or it is one of our own windows - the case where
            // our window got there first, so we hold the right and can hand it on.
            // Never the borrowed input queue, and never a system setting touched,
            // in this loop: those are once-per-press things and stay in the press.
            // Done every 150ms they read, to a behaviour monitor, exactly like a
            // program fighting to steal the front - which is what got a build
            // quarantined as Behavior:Win32/DefenseEvasion.
            if (foreground == IntPtr.Zero || IsOurs(foreground))
                NativeMethods.SetForegroundWindow(target);

            StopFlash(target);
        }
        finally { if (tracked != 0) Release(tracked); }

        Restore(target);
    }

    /// <summary>Whether a window belongs to this process - a preview, an overlay, the main window.</summary>
    private static bool IsOurs(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
        return pid == (uint)Environment.ProcessId;
    }

    /// <summary>The few Win32 errors this path actually meets, in a word.</summary>
    private static string ErrorName(int code) => code switch
    {
        0 => "",
        5 => "(access-denied)",
        1400 => "(invalid-window)",
        _ => "",
    };
}
