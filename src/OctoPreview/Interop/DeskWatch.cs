using System;
using System.Collections.Generic;
using System.Windows.Threading;
using Microsoft.Win32;

namespace OctoPreview.Interop;

/// <summary>
/// Hears what Windows does to the desk under the tool: the machine waking up,
/// the session being unlocked or reconnected, a monitor coming or going, the
/// resolution or the scale changing.
///
/// Every one of those can leave an overlay tool quietly broken. Windows drops a
/// low-level hook that was slow to answer while the machine was going down; DWM
/// can come back from a sleep or a display change with the thumbnails of the
/// previews blank; a preview that sat on a monitor which is no longer there sits
/// off every screen. Until this, the tool heard none of it, and "sometimes it
/// just stops working" was the report.
///
/// The events arrive in bursts - a wake is a power event, an unlock and a
/// display change within a second - so they are gathered for a moment and
/// handed on as one, on the window's thread, with every reason that came in.
/// </summary>
public sealed class DeskWatch : IDisposable
{
    /// <summary>How long a burst is gathered before it is handed on.</summary>
    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(1.5);

    private readonly Dispatcher _ui;
    private readonly DispatcherTimer _settle;
    private readonly List<string> _reasons = new();
    private bool _listening;

    /// <summary>Raised on the window's thread once a burst has settled, with what it was: "resume, display".</summary>
    public event Action<string>? Changed;

    public DeskWatch(Dispatcher ui)
    {
        _ui = ui;
        _settle = new DispatcherTimer(DispatcherPriority.Background, ui) { Interval = Settle };
        _settle.Tick += (_, _) =>
        {
            _settle.Stop();
            if (_reasons.Count == 0) return;

            var why = string.Join(", ", _reasons);
            _reasons.Clear();
            Changed?.Invoke(why);
        };
    }

    public void Start()
    {
        if (_listening) return;
        _listening = true;

        SystemEvents.PowerModeChanged += OnPower;
        SystemEvents.SessionSwitch += OnSession;
        SystemEvents.DisplaySettingsChanged += OnDisplay;
    }

    /// <summary>One event, from wherever it was heard - SystemEvents' own thread, or a window's DPI change.</summary>
    public void Post(string reason)
    {
        _ui.BeginInvoke(() =>
        {
            if (!_reasons.Contains(reason)) _reasons.Add(reason);

            // Each new event of a burst starts the wait over: what is handed on
            // is the desk once it has stopped moving, not half way through.
            _settle.Stop();
            _settle.Start();
        });
    }

    private void OnPower(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume) Post("resume");
    }

    private void OnSession(object? sender, SessionSwitchEventArgs e)
    {
        switch (e.Reason)
        {
            case SessionSwitchReason.SessionUnlock:  Post("unlock"); break;
            case SessionSwitchReason.ConsoleConnect: Post("console"); break;
            case SessionSwitchReason.RemoteConnect:  Post("remote"); break;
        }
    }

    private void OnDisplay(object? sender, EventArgs e) => Post("display");

    public void Dispose()
    {
        // SystemEvents' events are static: a handler left on them keeps this
        // object, and whatever it reaches, alive for as long as the process.
        if (_listening)
        {
            SystemEvents.PowerModeChanged -= OnPower;
            SystemEvents.SessionSwitch -= OnSession;
            SystemEvents.DisplaySettingsChanged -= OnDisplay;
            _listening = false;
        }
        _settle.Stop();
    }
}
