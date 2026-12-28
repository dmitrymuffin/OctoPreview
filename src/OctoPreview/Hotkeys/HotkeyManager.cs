using System;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using OctoPreview.Diagnostics;
using OctoPreview.Input;
using OctoPreview.Interop;

namespace OctoPreview.Hotkeys;

/// <summary>
/// Global hotkeys, keyboard and mouse.
///
/// Keyboard combinations go through RegisterHotKey - the OS tells us only that our
/// own registered combination fired, which is the smallest possible footprint and
/// deliberately not a keyboard hook.
///
/// Mouse side buttons cannot be registered that way, so those - and only those -
/// come from a low-level mouse hook. See <see cref="MouseHook"/> for what that
/// does and does not do.
///
/// Every binding maps to one action affecting one client. Nothing here can deliver
/// a keystroke to a client, let alone to several at once, which is the line
/// between a switcher and the input broadcasting CCP bans.
/// </summary>
public sealed class HotkeyManager : IDisposable
{
    private const int WM_HOTKEY = 0x0312;

    private const uint MOD_ALT      = 0x0001;
    private const uint MOD_CONTROL  = 0x0002;
    private const uint MOD_SHIFT    = 0x0004;
    private const uint MOD_WIN      = 0x0008;
    private const uint MOD_NOREPEAT = 0x4000;

    /// <summary>
    /// One combination, and everything bound to it, in the order it was bound.
    ///
    /// The same key can mean several things - Mouse4 steps through the login
    /// screens before anyone is in, and through a rotation of pilots after - so
    /// a press is offered to each in turn until one says it did something. An
    /// action that has nothing to do returns false and the next one gets its go.
    /// </summary>
    private sealed class KeyBinding
    {
        public required int Id { get; init; }
        public required Gesture Gesture { get; init; }
        public List<Func<bool>> Actions { get; } = new();

        /// <summary>The actions that work through a pause - only the key that ends it.</summary>
        public List<Func<bool>> Always { get; } = new();
        public bool Claimed { get; set; }

        /// <summary>
        /// How many of its meanings want a held key to act again on every
        /// auto-repeat. The combination repeats only when all of them do: a
        /// toggle sharing a key with a rotation must not flicker while it is held.
        /// </summary>
        public int Repeating { get; set; }
        public bool Repeats => Repeating == Actions.Count;

        /// <summary>What the combination was claimed with - whether Windows sends its repeats.</summary>
        public bool ClaimedRepeating { get; set; }

        /// <summary>A press of it is waiting for the window thread; repeats meanwhile are dropped.</summary>
        public bool Queued { get; set; }

        /// <summary>When Windows last sent it, acted on or not (<see cref="Environment.TickCount64"/>).</summary>
        public long LastSentAt { get; set; } = long.MinValue / 2;

        /// <summary>When it last acted (<see cref="Environment.TickCount64"/>) - the roll's pace is counted from here.</summary>
        public long LastActedAt { get; set; } = long.MinValue / 2;

        /// <summary>A paced step is waiting for its moment; repeats until then are let go.</summary>
        public bool PaceArmed { get; set; }
    }

    private readonly Dictionary<int, KeyBinding> _claimed = new();
    private readonly List<KeyBinding> _keyBindings = new();
    private readonly List<(Gesture Gesture, Func<bool> Action, bool Always)> _mouseActions = new();

    /// <summary>True while the player has paused the program's keys.</summary>
    private bool _paused;

    /// <summary>Whether the program's keys are paused - see <see cref="SetPaused"/>.</summary>
    public bool Paused => _paused;

    /// <summary>
    /// Pauses every binding but the ones registered as always on, or ends the
    /// pause. A paused keyboard combination is handed back to Windows, so the
    /// key reaches the game or the chat as if the program were not there; a
    /// paused mouse button is let through.
    /// </summary>
    public void SetPaused(bool paused)
    {
        if (_paused == paused) return;
        _paused = paused;
        DevLog.Note("input", paused ? "hotkeys paused by the player" : "hotkeys back on");
        SyncKeyboard();
    }

    private MouseHook? _mouse;
    private HwndSource? _source;
    private Dispatcher? _dispatcher;
    private IntPtr _hwnd = IntPtr.Zero;
    private int _nextId = 1;

    /// <summary>Whether bindings only apply while EVE, or this tool, is in front.</summary>
    private bool _onlyInEve;

    /// <summary>Last known answer to "is the player in EVE right now".</summary>
    private bool _inEve = true;

    /// <summary>Gestures that could not be claimed, usually because another app owns them.</summary>
    public List<string> Failed { get; } = new();

    /// <summary>
    /// Chooses where bindings apply. False is "over everything"; true limits them
    /// to the moments EVE or one of this tool's own windows is in front.
    ///
    /// The two input paths need opposite mechanisms for this. A mouse press is
    /// intercepted live, so it is enough to decline it and let it through. A
    /// keyboard combination is owned the whole time it is registered - declining to
    /// act on Alt+1 would still keep Alt+1 away from the browser - so the only way
    /// to really give it back is to unregister it and claim it again on return.
    /// </summary>
    public void SetScope(bool onlyInEve)
    {
        if (_onlyInEve == onlyInEve) return;
        _onlyInEve = onlyInEve;
        SyncKeyboard();
    }

    /// <summary>
    /// How long the foreground has to stay out of EVE before the keyboard hotkeys
    /// are handed back. Entering EVE is instant; leaving is on a delay.
    ///
    /// This is the fix for a switch storm. A rotation flips the foreground through
    /// nothing (foreground == 0) and back onto a client in tens of milliseconds,
    /// and re-registering the hotkeys on every such blip re-arms MOD_NOREPEAT - so
    /// a HELD rotation key, which should fire once, fires again on its next
    /// auto-repeat, switches again, blinks the foreground again, and the loop runs
    /// at the key's repeat rate until the hand lets go. Debouncing the "left EVE"
    /// edge means the blink is not a leave at all, MOD_NOREPEAT stays armed, and
    /// the held key fires once. A real departure still hands the keys back, a
    /// quarter-second later, which nobody feels.
    /// </summary>
    private static readonly TimeSpan LeaveGrace = TimeSpan.FromMilliseconds(250);

    private DispatcherTimer? _leaving;

    /// <summary>Told by the foreground watcher, not polled.</summary>
    public void NoteForeground(bool inEve)
    {
        if (inEve)
        {
            // Back in EVE - or never really left. Cancel any pending hand-back and,
            // if we had already handed the keys over, claim them again at once so a
            // hotkey works the instant the client is in front.
            _leaving?.Stop();
            if (!_inEve)
            {
                _inEve = true;
                SyncKeyboard();
            }
            return;
        }

        if (!_inEve) return;   // already handed back

        // Left EVE - but maybe only for the blink of a switch. Hand the keys back
        // only if it lasts; a rotation's flicker cancels this before it fires.
        _leaving ??= NewLeaveTimer();
        _leaving.Stop();
        _leaving.Start();
    }

    private DispatcherTimer NewLeaveTimer()
    {
        var timer = new DispatcherTimer(DispatcherPriority.Normal,
            _dispatcher ?? Dispatcher.CurrentDispatcher) { Interval = LeaveGrace };

        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (!_inEve) return;
            _inEve = false;
            SyncKeyboard();
        };

        return timer;
    }

    /// <summary>True while a gesture field is waiting for a press.</summary>
    private bool _suspended;

    /// <summary>
    /// Lets every binding go while a field is armed, and takes them back after.
    /// A press meant for the field has to reach the field: a registered
    /// combination never arrives as a key, and a hooked button never arrives as
    /// a click, so the second rotation could never be given the same Mouse4.
    /// </summary>
    public void Suspend(bool suspended)
    {
        if (_suspended == suspended) return;
        _suspended = suspended;
        SyncKeyboard();
    }

    private bool ShouldClaim => !_suspended && (!_onlyInEve || _inEve);

    /// <summary>Whether this one combination is held: the scope, and the pause unless it ends the pause.</summary>
    private bool Wanted(KeyBinding binding) => ShouldClaim && (!_paused || binding.Always.Count > 0);

    /// <summary>What a press of a combination runs right now: during a pause, only what ends it.</summary>
    private IReadOnlyList<Func<bool>> Live(KeyBinding binding) => _paused ? binding.Always : binding.Actions;

    private void SyncKeyboard()
    {
        var changed = 0;
        foreach (var binding in _keyBindings)
        {
            var claim = Wanted(binding);
            if (binding.Claimed == claim) continue;
            if (claim) ClaimKey(binding);
            else ReleaseKey(binding);
            changed++;
        }

        // The moment the keys change hands is the moment "the rotation stopped
        // answering" starts or ends; it has to be on the same clock as the rest.
        if (changed > 0 && DevLog.Enabled)
            DevLog.Note("input", $"keyboard keys changed hands ({changed}): claimed {_claimed.Count}/{_keyBindings.Count} inEve={_inEve} suspended={_suspended} paused={_paused}");
    }

    public void Attach(Window window)
    {
        _hwnd = new WindowInteropHelper(window).EnsureHandle();
        _source = HwndSource.FromHwnd(_hwnd);
        _source?.AddHook(WndProc);
        _dispatcher = window.Dispatcher;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WM_HOTKEY) return IntPtr.Zero;

        if (_claimed.TryGetValue(wParam.ToInt32(), out var binding))
        {
            handled = true;

            // A repeat of a held rotation key is let go or made to wait - see Fate.
            var now = Environment.TickCount64;
            var repeat = binding.Repeats && now - binding.LastSentAt < RepeatGapMs;
            var fate = Fate(binding.Queued, binding.Repeats, now - binding.LastSentAt, SwitchOnItsWay);
            binding.LastSentAt = now;
            if (fate == PressFate.Dropped)
            {
                if (DevLog.Enabled) DevLog.Note("input", $"{binding.Gesture} (hotkey) - repeat dropped, the last press still waits");
                return IntPtr.Zero;
            }
            if (fate == PressFate.Held)
            {
                if (DevLog.Enabled && !binding.PaceArmed) DevLog.Note("input", $"{binding.Gesture} (hotkey) - repeat held, the last window is still on its way");
                ArmPace(binding);
                return IntPtr.Zero;
            }

            // The roll goes at its own pace, not the keyboard's - see RollStepMs.
            if (TooSoon(repeat, now - binding.LastActedAt))
            {
                ArmPace(binding);
                return IntPtr.Zero;
            }

            Act(binding, now, "hotkey");
        }
        else if (DevLog.Enabled)
            DevLog.Note("input", $"WM_HOTKEY id={wParam.ToInt32()} - not ours");
        return IntPtr.Zero;
    }

    private void Act(KeyBinding binding, long now, string how)
    {
        binding.LastActedAt = now;
        var live = Live(binding);
        if (DevLog.Enabled) DevLog.Note("input", $"{binding.Gesture} ({how}) - {live.Count} action(s) queued{(_paused ? " (paused)" : "")}");
        binding.Queued = true;
        Run(live, () => binding.Queued = false);
    }

    /// <summary>
    /// The pace of a held rotation key: the next window as soon as the last one
    /// is on screen, and never sooner than this after the last step.
    ///
    /// The keyboard repeats every 31 ms or so, faster than the clients answer.
    /// Stepped on the repeats, the roll ran 22-77 ms apart (11.12); stepped every
    /// 47 ms on the front alone, it looked even in the log but most windows never
    /// reached the screen - the front changes in 10 ms, the picture in 55-65.
    /// Stepped when the window is drawn, at once rather than at the next repeat:
    /// every window seen, 55 ms apart give or take 8, 18 a second (12.12).
    /// </summary>
    internal const long RollStepMs = 47;

    /// <summary>Whether a repeat comes before the roll's next step is due.</summary>
    internal static bool TooSoon(bool repeat, long sinceActedMs) => repeat && sinceActedMs < RollStepMs;

    /// <summary>How long the next step waits for the last window to be drawn before rolling past it.</summary>
    private const long StepWaitMs = 400;

    /// <summary>
    /// Takes the next step the moment it is due - the last window on screen and
    /// the step's time up - rather than at the next repeat, as long as the key
    /// is still down then. Watched off the UI thread; reading the window order
    /// and the key's state sends nothing anywhere.
    /// </summary>
    private void ArmPace(KeyBinding binding)
    {
        if (binding.PaceArmed || _dispatcher is null) return;
        binding.PaceArmed = true;
        var onItsWay = SwitchOnItsWay;
        var since = Environment.TickCount64;
        _ = System.Threading.Tasks.Task.Run(() =>
        {
            // Millisecond steps: the timer resolution is raised for the whole
            // process (ProcessTuning), and a 15 ms tick here is the jitter the
            // roll is meant to lose.
            while (Environment.TickCount64 - since < StepWaitMs &&
                   (Environment.TickCount64 - binding.LastActedAt < RollStepMs || onItsWay?.Invoke() == true))
                System.Threading.Thread.Sleep(1);

            _ = _dispatcher.BeginInvoke(() =>
            {
                binding.PaceArmed = false;
                if (!binding.Claimed) return;
                var vk = KeyInterop.VirtualKeyFromKey(binding.Gesture.Key);
                if ((GetAsyncKeyState(vk) & 0x8000) == 0)
                {
                    if (DevLog.Enabled) DevLog.Note("input", $"{binding.Gesture} (paced) - let go before the step");
                    return;
                }
                if (binding.Queued)
                {
                    if (DevLog.Enabled) DevLog.Note("input", $"{binding.Gesture} (paced) - the last press still waits, left to the next repeat");
                    return;
                }
                Act(binding, Environment.TickCount64, "paced");
            });
        });
    }

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    internal enum PressFate { Acted, Dropped, Held }

    /// <summary>
    /// What becomes of one send of a combination. A held rotation key repeats
    /// some thirty times a second, and a step can take longer than that on a
    /// busy desk: a repeat that comes while the last press still waits for the
    /// window thread is dropped, so the roll stops when the hand lets go. And,
    /// as EVE-X Preview's WinActivate does, a repeat waits for the window it
    /// last asked for to come forward - a step overtaken on its way was a
    /// window the player never saw (a tester, build 145: half of them). Only a
    /// repeat waits, never a fresh press, and never for long: the caller's
    /// "on its way" lapses, so a client that does not come is rolled past.
    /// </summary>
    /// <param name="sinceLastMs">Since Windows last sent the same combination, acted on or not.</param>
    internal static PressFate Fate(bool queued, bool repeats, long sinceLastMs, Func<bool>? onItsWay)
    {
        if (queued) return PressFate.Dropped;
        var repeat = repeats && sinceLastMs < RepeatGapMs;
        return repeat && onItsWay?.Invoke() == true ? PressFate.Held : PressFate.Acted;
    }

    /// <summary>
    /// Queues the action rather than running it where the key was noticed.
    ///
    /// A mouse press arrives inside the low-level hook, and a switch takes as
    /// long as the game takes to answer: a client stalled on a grid load holds
    /// the attached input queue for seconds. Windows drops a hook that overruns
    /// its timeout - silently, for good, with IsActive still saying yes - and
    /// every mouse binding dies with it, which is what "Mouse4 stopped working
    /// after a while" was. The keyboard path takes the same route so a stall
    /// there cannot wedge the message pump either.
    /// </summary>
    private void Run(IReadOnlyList<Func<bool>> actions, Action? done = null)
    {
        var snapshot = actions.ToArray();

        void Go()
        {
            try
            {
                foreach (var action in snapshot)
                {
                    try { if (action()) return; }
                    catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); /* an action must never take the message pump down */ }
                }
            }
            finally { done?.Invoke(); }
        }

        if (_dispatcher is null) Go();
        else _dispatcher.BeginInvoke(() => Go());
    }

    /// <summary>Binds an action that always counts as having handled the press.</summary>
    public bool Register(Gesture gesture, Action action) =>
        Register(gesture, () => { action(); return true; });

    /// <param name="repeats">A held key acts again on every auto-repeat (rotations); otherwise once per press.</param>
    public bool Register(Gesture gesture, Func<bool> action, bool always = false, bool repeats = false)
    {
        if (gesture.IsEmpty) return false;

        return gesture.IsMouse
            ? RegisterMouse(gesture, action, always)
            : RegisterKeyboard(gesture, action, always, repeats);
    }

    /// <summary>No client is running, so the mouse hook is down. See <see cref="SetIdle"/>.</summary>
    private bool _idle;

    /// <summary>
    /// With no client running the mouse hook goes: Windows calls it on every
    /// move of the mouse anywhere, for a press nothing could be switched to.
    /// The bindings stay, and the hook is put back when a client appears.
    /// </summary>
    public void SetIdle(bool idle)
    {
        if (_idle == idle) return;
        _idle = idle;

        if (idle)
        {
            if (_mouse is null) return;
            _mouse.Dispose();
            _mouse = null;
            _hookCallsSeen = -1;
            DevLog.Note("input", "no client - mouse hook down");
            return;
        }

        if (_mouseActions.Count == 0) return;
        _mouse = new MouseHook { Pressed = OnMousePressed };
        DevLog.Note("input", $"a client - mouse hook back (on={_mouse.IsActive}) for {_mouseActions.Count} action(s)");
    }

    private bool RegisterMouse(Gesture gesture, Func<bool> action, bool always)
    {
        // Idle: bound now, hooked when a client appears.
        if (_idle)
        {
            _mouseActions.Add((gesture, action, always));
            DevLog.Note("hotkey", $"{gesture} bound, hooked when a client appears");
            return true;
        }

        // The hook is only installed once something actually needs it.
        _mouse ??= new MouseHook { Pressed = OnMousePressed };

        if (!_mouse.IsActive)
        {
            DevLog.Note("hotkey", $"{gesture} not bound: the mouse hook could not be installed (error {System.Runtime.InteropServices.Marshal.GetLastWin32Error()})");
            Failed.Add(gesture.ToString());
            return false;
        }

        _mouseActions.Add((gesture, action, always));
        DevLog.Note("hotkey", $"{gesture} bound on the mouse hook");
        return true;
    }

    /// <summary>
    /// Asked inside the hook, per press, when the scope is limited. Live rather
    /// than cached: the hook runs before the foreground event is delivered, and a
    /// press half a frame after alt-tab must already be the browser's.
    /// </summary>
    public Func<bool>? InEveNow { get; set; }

    /// <summary>
    /// Whether the last switch asked for is still on its way to the front - see
    /// <see cref="RepeatGapMs"/>. Null: repeats never wait.
    /// </summary>
    public Func<bool>? SwitchOnItsWay { get; set; }

    /// <summary>
    /// Two sends of the same combination closer than this are the keyboard's
    /// auto-repeat, not two presses: a hand does not tap one key twice in 90 ms,
    /// and the repeat comes every 33-50.
    /// </summary>
    private const long RepeatGapMs = 90;

    private bool OnMousePressed(Gesture pressed)
    {
        // Every way out of here is written down when the dev log is on. A side
        // button that "did nothing" used to leave no line anywhere - not here,
        // not in the rotation, not in the switcher - and a report of one could
        // only be answered with a list of guesses.

        // A field is waiting for exactly this press.
        if (_suspended)
        {
            if (DevLog.Enabled) DevLog.Note("input", $"{pressed} passed on - a field is capturing");
            return false;
        }

        // A swallowed press is gone for good, and the side buttons already mean
        // Back and Forward everywhere else on the machine. Ask first.
        if (_onlyInEve && InEveNow is not null)
        {
            bool inEve;
            try { inEve = InEveNow(); }
            catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); inEve = false; }
            if (!inEve)
            {
                if (DevLog.Enabled)
                    DevLog.Note("input", $"{pressed} passed on - EVE not in front (front={WindowFacts.Hex(NativeMethods.GetForegroundWindow())})");
                return false;
            }
        }

        var matching = _mouseActions
            .Where(b => b.Gesture.Button == pressed.Button && b.Gesture.Modifiers == pressed.Modifiers)
            .Where(b => !_paused || b.Always)
            .Select(b => b.Action)
            .ToList();

        // Paused: the button belongs to the game again.
        if (matching.Count == 0 && _paused)
        {
            if (DevLog.Enabled) DevLog.Note("input", $"{pressed} passed on - hotkeys paused");
            return false;
        }

        if (matching.Count == 0)
        {
            // The usual reason: a modifier held at the moment of the press. Ctrl
            // for a target lock, Alt for the overview - the binding is "Mouse4",
            // the press is "Ctrl+Mouse4", and they are not the same gesture.
            if (DevLog.Enabled)
                DevLog.Note("input", $"{pressed} passed on - no binding for it " +
                                     $"(bound: {string.Join(", ", _mouseActions.Select(b => b.Gesture.ToString()).Distinct())})");
            return false;
        }

        if (DevLog.Enabled) DevLog.Note("input", $"{pressed} matched - {matching.Count} action(s) queued");
        Run(matching);
        return true;   // swallow it, or the press also reaches the game
    }

    private bool RegisterKeyboard(Gesture gesture, Func<bool> action, bool always, bool repeats)
    {
        if (_hwnd == IntPtr.Zero) return false;

        var vk = (uint)KeyInterop.VirtualKeyFromKey(gesture.Key);
        if (vk == 0) { Failed.Add(gesture.ToString()); return false; }

        // Windows registers a combination once per window. A second meaning for
        // the same keys joins the first rather than fighting it for the claim.
        if (_keyBindings.FirstOrDefault(b => b.Gesture == gesture) is { } existing)
        {
            existing.Actions.Add(action);
            if (always) existing.Always.Add(action);
            if (repeats) existing.Repeating++;
            // Claimed one way and now wanting the other: Windows only takes the
            // repeat flag with the claim, so it is claimed again.
            if (existing.Claimed && existing.ClaimedRepeating != existing.Repeats) ReleaseKey(existing);
            if (!existing.Claimed && Wanted(existing)) ClaimKey(existing);
            return true;
        }

        var binding = new KeyBinding { Id = _nextId++, Gesture = gesture };
        binding.Actions.Add(action);
        if (always) binding.Always.Add(action);
        if (repeats) binding.Repeating++;
        _keyBindings.Add(binding);

        if (!Wanted(binding)) return true;      // bound, just not held right now
        return ClaimKey(binding);
    }

    private bool ClaimKey(KeyBinding binding)
    {
        if (_hwnd == IntPtr.Zero) return false;

        var vk = (uint)KeyInterop.VirtualKeyFromKey(binding.Gesture.Key);
        if (vk == 0) return false;

        // NOREPEAT: a held key acts once - except a rotation's, which steps on
        // every repeat (owner, 02.12: as in EVE-X Preview). Before, a held
        // rotation key still stepped, but only when the foreground change
        // happened to re-arm NOREPEAT - at whatever pace the switches set,
        // the "speed that floats" - and the repeats in between went to the game.
        var repeats = binding.Repeats;
        if (!NativeMethods.RegisterHotKey(_hwnd, binding.Id,
                ToWin32(binding.Gesture.Modifiers) | (repeats ? 0 : MOD_NOREPEAT), vk))
        {
            // Someone else owns it. Worth saying out loud, because the binding will
            // look configured and simply do nothing.
            var name = binding.Gesture.ToString();
            var error = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
            DevLog.Note("hotkey", $"{name} refused by Windows (error {error}{(error == 1409 ? ", another program holds it" : "")})");
            Problems.KeyTaken.ReportOnce($"{name}: {ErrorCodes.OfWin32(error)}");
            if (!Failed.Contains(name)) Failed.Add(name);
            return false;
        }

        DevLog.Note("hotkey", $"{binding.Gesture} claimed (id {binding.Id}, {binding.Actions.Count} action(s){(repeats ? ", repeats while held" : "")})");
        Failed.Remove(binding.Gesture.ToString());
        _claimed[binding.Id] = binding;
        binding.Claimed = true;
        binding.ClaimedRepeating = repeats;
        return true;
    }

    private void ReleaseKey(KeyBinding binding)
    {
        try { NativeMethods.UnregisterHotKey(_hwnd, binding.Id); } catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); }
        _claimed.Remove(binding.Id);
        binding.Claimed = false;
    }

    private static uint ToWin32(ModifierKeys modifiers)
    {
        uint result = 0;
        if (modifiers.HasFlag(ModifierKeys.Control)) result |= MOD_CONTROL;
        if (modifiers.HasFlag(ModifierKeys.Alt))     result |= MOD_ALT;
        if (modifiers.HasFlag(ModifierKeys.Shift))   result |= MOD_SHIFT;
        if (modifiers.HasFlag(ModifierKeys.Windows)) result |= MOD_WIN;
        return result;
    }

    public void UnregisterAll()
    {
        DevLog.Note("hotkey", $"letting go of everything: {_keyBindings.Count} key binding(s), {_mouseActions.Count} mouse");
        foreach (var binding in _keyBindings)
            if (binding.Claimed) ReleaseKey(binding);

        _keyBindings.Clear();
        _claimed.Clear();
        _mouseActions.Clear();
        Failed.Clear();

        // The hook goes with its last binding: Windows calls it on every move of
        // the mouse anywhere. The next mouse binding puts it back (RegisterMouse).
        if (_mouse is not null)
        {
            _mouse.Dispose();
            _mouse = null;
            _hookCallsSeen = -1;
        }
    }

    // ---- is the mouse hook still there ------------------------------------------------

    private long _hookCallsSeen = -1;
    private POINT _cursorSeen;
    private DateTime _lastRenewNote = DateTime.MinValue;

    /// <summary>
    /// Asks whether the mouse hook is alive: the cursor has moved since the last
    /// look and the hook has not been called once. Then it has been dropped, and
    /// it is put back. A cursor moved over a window that outranks this tool is
    /// not counted - Windows does not show the hook that input at all.
    /// </summary>
    public void CheckMouseHook()
    {
        if (_mouse is null || _mouseActions.Count == 0) return;

        if (!NativeMethods.GetCursorPos(out var cursor)) return;
        var calls = _mouse.Calls;

        var moved = _hookCallsSeen >= 0 && (cursor.X != _cursorSeen.X || cursor.Y != _cursorSeen.Y);
        var quiet = calls == _hookCallsSeen;
        var outranked = Diagnostics.Elevation.Outranks(NativeMethods.GetForegroundWindow());

        if (moved && quiet && !outranked)
        {
            var ok = _mouse.Renew();
            DevLog.Note("input", $"mouse hook went quiet while the cursor moved - put back (ok={ok})");

            // In the errors too, once in a while: it is the "side buttons
            // stopped working" report, answered before anyone sends it.
            if (DateTime.UtcNow - _lastRenewNote > TimeSpan.FromMinutes(10))
            {
                _lastRenewNote = DateTime.UtcNow;
                Diagnostics.Problems.MouseHookDropped.Report($"Windows stopped calling it; it was put back (ok={ok}).");
            }

            calls = _mouse.Calls;
        }

        _hookCallsSeen = calls;
        _cursorSeen = cursor;
    }

    /// <summary>The hooks and the keys, in a few words, for the minute pulse.</summary>
    public string HookState() =>
        $"keys claimed {_claimed.Count}/{_keyBindings.Count}, mouse {(_mouse is null ? "no hook" : _mouse.IsActive ? $"hook on, {_mouse.Calls} calls" : "hook OFF")} " +
        $"for {_mouseActions.Count} action(s), in EVE {_inEve}, suspended {_suspended}, paused {_paused}";

    /// <summary>Puts the mouse hook back after the desk changed - a wake, an unlock, a display change.</summary>
    public void RenewMouseHook(string why)
    {
        if (_mouse is null) return;
        var ok = _mouse.Renew();
        _hookCallsSeen = -1;
        DevLog.Note("input", $"mouse hook put back after {why} (ok={ok})");
    }

    public void Dispose()
    {
        UnregisterAll();
        _mouse?.Dispose();
        _mouse = null;
        _source?.RemoveHook(WndProc);
        _source = null;
    }
}
