using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Threading;
using OctoPreview.Config;
using OctoPreview.Interop;

namespace OctoPreview.Clients;

/// <summary>
/// The "minimise inactive clients" mode at work: a short beat after the
/// foreground settles, every client that is not being flown and is not on the
/// keep list goes down to the taskbar. Which ones is <see cref="InactiveMinimizer"/>'s
/// decision; this is the timing around it.
///
/// The beat is what keeps a fast rotation from flapping windows down and up:
/// every change of the front restarts it, so only the client the player stops
/// on has the others swept from behind it.
///
/// And it never comes down on a switch under way (a tester, 16.12). The beat
/// after one switch ended 14 ms into the next: the client was already asked
/// for and restored, not yet in front, and was minimised with the rest - two
/// seconds in front with no window to see. A client also goes on answering
/// the call that brought it forward after the player has left it, over a
/// second when busy, and it is left alone until it has.
/// </summary>
public sealed class InactiveSweep
{
    private static readonly TimeSpan Beat = TimeSpan.FromMilliseconds(450);

    private readonly AppConfig _config;
    private readonly ClientTracker _tracker;

    /// <summary>How long a switch may take before the sweep stops waiting for it.</summary>
    private const int SwitchWithinMs = 1000;

    /// <summary>How many beats it waits for a client still answering, before leaving it to the next change of the front: nine seconds.</summary>
    internal const int MaxWaits = 20;

    private int _waits;

    // The shell, behind seams for a test.
    internal Func<IntPtr> Front { get; set; } = ForegroundState.Front;
    internal Func<bool> SwitchUnderWay { get; set; } = () => WindowSwitcher.OnItsWay(SwitchWithinMs);
    internal Func<IntPtr, bool> StillAnswering { get; set; } = WindowSwitcher.StillAnswering;
    internal Action<IntPtr> Minimise { get; set; } = WindowSwitcher.Minimise;

    /// <summary>A sweep is waiting for its beat.</summary>
    internal bool Waiting => _debounce?.IsEnabled == true;

    /// <summary>Built on first use and kept.</summary>
    private DispatcherTimer? _debounce;

    public InactiveSweep(AppConfig config, ClientTracker tracker)
    {
        _config = config;
        _tracker = tracker;
    }

    /// <summary>The front has changed, or the mode has: sweep once things settle.</summary>
    public void Schedule()
    {
        if (!_config.MinimizeInactive) return;

        // Only when an EVE client is the one in front. Alt-tabbing to a browser
        // must not sweep every client to the taskbar; the mode is about which
        // client is flown, not about leaving EVE.
        if (!ClientInFront(out _)) return;

        _waits = 0;
        Restart();
    }

    private void Restart()
    {
        if (_debounce is null)
        {
            _debounce = new DispatcherTimer(DispatcherPriority.Background) { Interval = Beat };
            _debounce.Tick += (_, _) => SweepNow();
        }

        _debounce.Stop();
        _debounce.Start();
    }

    /// <summary>
    /// Writes the state of the mode into the system log, stamped with the time -
    /// at startup and on every toggle - so a benchmark can line the numbers in
    /// resources.log up against when the mode was on.
    /// </summary>
    public void NoteState() =>
        Diagnostics.SystemReport.Note(_config.MinimizeInactive
            ? $"minimise inactive: on, {_config.KeepMirror.Count} kept"
            : "minimise inactive: off");

    /// <summary>Not now: the same sweep a beat later, a bounded number of times.</summary>
    private void Later(string why)
    {
        if (_waits == 0 && Diagnostics.DevLog.Enabled) Diagnostics.DevLog.Note("sweep", $"held back: {why}");
        if (++_waits <= MaxWaits) Restart();
    }

    internal void SweepNow()
    {
        _debounce?.Stop();
        if (!_config.MinimizeInactive) return;

        // Recomputed from live state at fire time, not captured when scheduled:
        // the front may have moved on during the beat, and the one now in front
        // is the one to keep up.
        if (!ClientInFront(out var active)) return;

        if (SwitchUnderWay()) { Later("a switch is under way"); return; }

        var keep = new HashSet<string>(_config.KeepMirror, StringComparer.OrdinalIgnoreCase);
        var windows = _tracker.Clients.Select(c =>
            new InactiveMinimizer.Window(c.Handle, c.EffectiveCharacter, c.IsMinimised));

        var down = InactiveMinimizer.ToMinimize(active, windows, keep);
        var busy = down.Where(StillAnswering).ToList();
        foreach (var handle in down.Except(busy)) Minimise(handle);

        if (Diagnostics.DevLog.Enabled && down.Count > busy.Count)
            Diagnostics.DevLog.Note("sweep", "minimised " + string.Join(", ", down.Except(busy).Select(Diagnostics.WindowFacts.Hex)));
        if (busy.Count > 0) Later(string.Join(", ", busy.Select(Diagnostics.WindowFacts.Hex)) + " still answering a switch");
    }

    private bool ClientInFront(out IntPtr front)
    {
        var handle = Front();
        front = handle;
        return _tracker.Clients.Any(c => c.Handle == handle);
    }
}
