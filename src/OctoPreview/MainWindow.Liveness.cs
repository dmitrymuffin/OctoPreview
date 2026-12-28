using System;
using System.Linq;
using System.Windows.Threading;
using OctoPreview.Diagnostics;
using OctoPreview.Interop;

namespace OctoPreview;

/// <summary>
/// Living through what Windows does: the machine sleeping and waking, the
/// session locked and unlocked, monitors coming and going, the scale changing;
/// the window's thread freezing; the mouse hook dropped without a word.
/// </summary>
public sealed partial class MainWindow
{
    private DeskWatch? _desk;
    private HangWatch? _hang;
    private DispatcherTimer? _hookCheck;
    private DispatcherTimer? _pulse;

    /// <summary>How often the dev log is given a line about the state of everything.</summary>
    private static readonly TimeSpan PulseEvery = TimeSpan.FromMinutes(1);

    /// <summary>How often the mouse hook is asked whether it is still alive.</summary>
    private static readonly TimeSpan HookCheckEvery = TimeSpan.FromSeconds(5);

    private void StartLiveness()
    {
        _desk = new DeskWatch(Dispatcher);
        _desk.Changed += Recover;
        _desk.Start();

        // A scale change on the monitor this window is on comes to the window,
        // not to SystemEvents.
        DpiChanged += (_, _) => _desk?.Post("dpi");

        _hang = new HangWatch(Dispatcher);
        _hang.Froze += doing =>
        {
            var recent = DevLog.Recent();
            DevLog.Note("hang", $"the window has not answered for {HangWatch.Threshold.TotalSeconds:0} s - doing: {doing}");
            Problems.Frozen.Report(
                $"Not answering for {HangWatch.Threshold.TotalSeconds:0} s. Last said it was: {doing}." + Environment.NewLine +
                "The dev log just before:" + Environment.NewLine + string.Join(Environment.NewLine, recent));
        };
        _hang.Thawed += took =>
        {
            if (took == TimeSpan.Zero)
            {
                DevLog.Note("hang", "the machine stood still (sleep or a debugger) - not counted as a freeze");
                return;
            }
            DevLog.Note("hang", $"the window answers again after {took.TotalSeconds:0.0} s");
            Fault.Note("the window answers again", $"After {took.TotalSeconds:0.0} s.");
        };
        _hang.Late += (late, doing) =>
        {
            if (DevLog.Enabled) DevLog.Note("hang", $"the window answered {late.TotalMilliseconds:0} ms late - doing: {doing}");
        };
        _hang.Start();

        // Not only that the thread was late, but what made it late.
        if (DevLog.Enabled) UiTiming.Watch(Dispatcher);

        // A line a minute about the state of everything: a log read an hour
        // after the fact has a "what was it like then" every sixty seconds
        // instead of having to be rebuilt from the events around it.
        _pulse = new DispatcherTimer(DispatcherPriority.Background) { Interval = PulseEvery };
        _pulse.Tick += (_, _) => Pulse();
        _pulse.Start();

        if (!SafeStart.Active)
        {
            _hookCheck = new DispatcherTimer(DispatcherPriority.Background) { Interval = HookCheckEvery };
            _hookCheck.Tick += (_, _) =>
            {
                HangWatch.Doing("checking the mouse hook");
                _hotkeys.CheckMouseHook();
            };
            _hookCheck.Start();
        }
    }

    /// <summary>
    /// After the desk has changed under the tool: the mouse hook installed
    /// again, every mirror registered again, every window brought back onto a
    /// screen that exists. All of it is cheap and does nothing visible when
    /// nothing was wrong, so it is done every time rather than guessed at.
    /// </summary>
    private void Recover(string why)
    {
        HangWatch.Doing("putting things back after " + why);
        DevLog.Note("desk", $"{why} - putting things back");

        try
        {
            if (!SafeStart.Active) _hotkeys.RenewMouseHook(why);
            _previews.Recover();
            RefreshWindows();

            // The desk as it is now: screens, scale, clients - beside the logs
            // that say what happened on it.
            SystemReport.Note("after " + why);
        }
        catch (Exception ex)
        {
            Problems.DeskRestore.Report(why, ex);
        }
    }

    private void Pulse()
    {
        try
        {
            var clients = _tracker.Clients;
            var front = NativeMethods.GetForegroundWindow();
            var who = clients.FirstOrDefault(c => c.Handle == front)?.EffectiveCharacter;
            using var self = System.Diagnostics.Process.GetCurrentProcess();

            DevLog.Note("pulse",
                $"clients {clients.Count} [{string.Join(", ", clients.Select(c => c.EffectiveCharacter.Length > 0 ? c.EffectiveCharacter : "login"))}], " +
                $"{_previews.Census()}, front {WindowFacts.Hex(front)} ({who ?? "not a client"}), " +
                $"{_hotkeys.HookState()}, private {self.PrivateMemorySize64 / (1024 * 1024)} MB, " +
                $"threads {self.Threads.Count}, handles {self.HandleCount}, gen2 {GC.CollectionCount(2)}");
        }
        catch (Exception caught) { ExceptionWatch.Caught(caught); }
    }

    private void StopLiveness()
    {
        _pulse?.Stop();
        _hookCheck?.Stop();
        _hang?.Dispose();
        _desk?.Dispose();
    }
}
