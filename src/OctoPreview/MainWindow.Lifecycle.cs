using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using OctoPreview.Clients;
using OctoPreview.Config;
using OctoPreview.Controls;
using OctoPreview.Diagnostics;
using OctoPreview.Interop;
using OctoPreview.Localization;
using OctoPreview.Tray;

namespace OctoPreview;

/// <summary>
/// Starting, restarting and leaving: what is switched on once the window is
/// up, the tray icon, handing over to a fresh copy, and shutting down without
/// losing the last change.
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>True once the user really means to quit, not just close the window.</summary>
    private bool _quitting;

    /// <summary>True while a reset-and-restart is under way, so the old settings are not saved over the fresh file.</summary>
    private bool _resetting;

    /// <summary>Whether the first-run fair-play note is ready to be shown. Off until it is finished.</summary>
    private const bool FairPlayNoteReady = false;

    // ---- starting ----------------------------------------------------------------

    private void OnLoaded(object? sender, RoutedEventArgs e)
    {
        try
        {
            StartEverything();
        }
        catch (Exception ex)
        {
            // Half a start is worse than none: a window with no tray to come
            // back from, hotkeys never bound, watchers never started. Say what
            // happened and leave, the way a failed constructor does.
            Problems.StartFailed.Report("the window's start", ex);
            try
            {
                MessageBox.Show(
                    $"OctoPreview could not start.\n\n{ex.GetType().Name}: {ex.Message}\n\nError code: {Problems.StartFailed.Code}, {ErrorCodes.Of(ex)}\n\nFull details were written to:\n{Fault.LogPath}",
                    "OctoPreview - could not start", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); }

            _quitting = true;
            Close();
        }
    }

    private void StartEverything()
    {
        // Before anything looks for clients: a load test asks for twenty of
        // them, and they have to exist by the time the first refresh runs.
        if (FakeClients.Wanted)
        {
            var fleet = FakeClients.Build(FakeClients.Requested);
            _tracker.Source = () => fleet;
        }
        else if (FakeClients.NoneWanted)
        {
            _tracker.Source = () => { WindowEnumerator.Enumerate(); return new List<WindowInfo>(); };
        }

        Boot.Mark("loaded: begin");

        _meter.Clients = () => _tracker.Clients.Select(c => new ResourceMeter.Watched((int)c.ProcessId, c.Handle, c.EffectiveCharacter)).ToList();
        _meter.Start();
        StartLiveness();
        _previews.Start();
        Boot.Mark("previews started");

        RefreshWindows();
        Boot.Mark($"first windows refresh done ({_tracker.Clients.Count} clients)");

        _refresh.Start();

        // A safe start binds nothing: the hotkeys and the mouse hook are part of
        // what it is starting without.
        if (!SafeStart.Active) StartHotkeys();

        // Started whether or not the folder is there yet, when it is wanted at
        // all. On a fresh machine EVE creates it at the first login, which is
        // after this tool was started, and the watcher copes with an absent
        // folder by finding nothing in it.
        ApplyWatchPolicy();
        Boot.Mark("log watchers started");

        // No report is built. One is read when the player presses the button
        // on the report tab, and until then the folder is not touched.
        _reports.Progress += (done, total) => Dispatcher.BeginInvoke(() => _logTool?.SetProgress(done, total));
        _reports.Completed += _ => Dispatcher.BeginInvoke(() =>
        {
            _logTool?.IndexChanged();
            DescribeReport();
            RefreshWindows();
        });

        DropStaleIndexCache();
        StartTray();
        StartUpdates();

        // The clients may have been closed while the tool was not running; the
        // standing order on window layouts is looked at once now, and then each
        // time the last client goes.
        _afterClose.SyncLayoutsSoon();

        // Started by a predecessor whose render thread died: say so, once, where
        // the player will see it, or the restart reads as the tool blinking.
        if (Environment.GetCommandLineArgs().Contains(RenderFailure.AfterFailureArg))
            _tray?.Notify(L.T("RenderRestartTitle"), L.T("RenderRestartBody"));

        _previewsPanel?.Refresh();

        // Building the roster is what notices characters for the first time, and
        // that happens while the window is still being constructed - too early to
        // save. Write them down now that everything is up, or a session that never
        // sees a client come or go would forget everyone it met.
        Save();

        // The fair-play note, once. Last, so it sits over a window that is already
        // built, and only when it has never been dismissed - a fresh config, or one
        // from before the note existed. Dismissing it writes the flag for good. Not
        // in a load run, where a modal dialog would block the harness for ever.
        //
        // Parked until it is finished: for testers it adds nothing, and a half-done
        // modal on every fresh config is only in the way. Flip FairPlayNoteReady to
        // bring it back - the note, its strings and the FairPlayAccepted flag stay.
        if (FairPlayNoteReady && !_config.FairPlayAccepted && !FakeClients.Wanted)
        {
            FairPlayNote.Show(this);
            _config.FairPlayAccepted = true;
            Save();
        }

        // The starting state of the minimise mode, stamped into the system log so a
        // benchmark has a "from here it was on" to read the numbers against.
        _sweep.NoteState();

        // Settings from another computer: dropped on the window, or lying beside
        // the program on its first start here.
        StartSettingsMove();

        Boot.Mark("loaded: done");
    }

    /// <summary>
    /// Attaches the hotkeys to this window, binds them, and keeps them held
    /// against where the player really is.
    /// </summary>
    private void StartHotkeys()
    {
        _hotkeys.Attach(this);

        // Policy first, then bindings: SetScope decides whether Register actually
        // claims a combination or merely remembers it.
        _hotkeys.SetScope(_config.HotkeysOnlyInEve);
        _hotkeys.InEveNow = () => ForegroundState.InEve(_tracker.Clients);
        _hotkeys.SwitchOnItsWay = () => WindowSwitcher.OnItsWay(250);
        _hotkeys.NoteForeground(ForegroundState.InEve(_tracker.Clients));

        // Two safety nets under the foreground announcement, which can arrive
        // before the window it names has the front and is then not repeated:
        // a landed switch re-reads the front at once, and every second the
        // hotkeys are held against where the player really is.
        WindowSwitcher.Landed += _ => Dispatcher.BeginInvoke(() => _previews.RecheckForeground());
        _previews.Heartbeat += () => _hotkeys.NoteForeground(ForegroundState.InEve(_tracker.Clients));

        _previews.ForegroundChanged += () => Dispatcher.BeginInvoke(() =>
        {
            if (DevLog.Enabled)
            {
                var fg = NativeMethods.GetForegroundWindow();
                DevLog.Note("fg",
                    $"front={WindowFacts.Hex(fg)} inEve={ForegroundState.InEve(_tracker.Clients)} " +
                    $"who={_tracker.Clients.FirstOrDefault(c => c.Handle == fg)?.EffectiveCharacter ?? "-"}");
            }

            _hotkeys.NoteForeground(ForegroundState.InEve(_tracker.Clients));
            UpdateStatus();
            _sweep.Schedule();
        });

        _previews.SwitchesUnanswered += stuck => Dispatcher.BeginInvoke(() => NoteSwitchesStuck(stuck));

        BindHotkeys();
    }

    private void StartTray()
    {
        // The build in the tray's tooltip too: the tool usually lives there.
        _tray = new TrayIcon(Branding.IsRelease ? $"OctoPreview {Branding.Release}"
                             : Branding.Build.Length > 0 ? $"OctoPreview - {L.T("StatusBuild", Branding.Build)}" : "OctoPreview");
        _tray.OpenRequested += Surface;
        _tray.ProfilePicked += id => Dispatcher.BeginInvoke(() => SwitchProfile(id));
        UpdateTrayProfiles();
        _tray.ExitRequested += () =>
        {
            _playerQuits = true;
            _quitting = true;
            Close();
        };
        _tray.CloseClientsRequested += () => Dispatcher.BeginInvoke(() => CloseAllClients());
        _tray.CloseAndLayoutRequested += () => Dispatcher.BeginInvoke(() => CloseAllClients(layOut: true));
        _tray.CollectRequested += () => Dispatcher.BeginInvoke(() => CollectDiagnosticsFromTray());
    }

    /// <summary>
    /// The cache the log index used to keep on disk. Nothing reads it any more,
    /// and sixty megabytes nobody asked for is not something to leave behind.
    /// </summary>
    private static void DropStaleIndexCache()
    {
        try
        {
            var stale = Path.Combine(Storage.Folder, "index");
            if (Directory.Exists(stale)) Directory.Delete(stale, recursive: true);
        }
        catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); /* locked or gone - either way not ours to worry about */ }
    }

    // ---- from the tray -------------------------------------------------------------

    /// <summary>
    /// The diagnostics zip from the tray: written to the desktop and shown in
    /// Explorer, exactly as the button on the Diagnostics tab does, with no
    /// window to open first. A failure says so in a balloon; the reason is in
    /// errors.log like every other.
    /// </summary>
    private void CollectDiagnosticsFromTray()
    {
        try
        {
            Explorer.ShowFile(DiagnosticBundle.Write());
        }
        catch (Exception ex)
        {
            _tray?.Notify("OctoPreview", Problems.BundleFailed.ReportAndTell(L.T("DiagnosticsFailed"), "from the tray", ex));
        }
    }

    /// <summary>
    /// Closes every EVE client, the way each one's own X button would - a posted
    /// WM_CLOSE, so a client mid-load cannot make it hang, and EVE logs out
    /// cleanly rather than being killed. It ends the session for every account at
    /// once, so it asks first; a stray right-click must not clear the desk.
    /// </summary>
    /// <param name="layOut">
    /// And once they are all closed, lay the reference's window layout over the
    /// pilots of the standing order - once, whether or not the order is switched
    /// on. Refused, with what to do, when no order has been set.
    /// </param>
    private void CloseAllClients(bool layOut = false)
    {
        var sets = _config.ClientSettings.Sets.Where(ClientSettings.LayoutSets.Complete).ToList();
        if (layOut && sets.Count == 0)
        {
            DevLog.Note("transfer", "close and lay out: no set to lay out - refused");
            MessageBox.Show(L.T("CloseLayoutNoRule"), L.T("TrayCloseAndLayout"),
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var handles = _tracker.Clients
            .Select(c => c.Handle)
            .Where(h => h != IntPtr.Zero && NativeMethods.IsWindow(h))
            .ToList();

        if (handles.Count == 0)
        {
            MessageBox.Show(L.T("CloseClientsNone"), L.T("CloseClientsTitle"),
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (_config.AskBeforeCloseClients)
        {
            if (!CloseConfirm.Ask(this, out var dontAskAgain)) return;

            if (dontAskAgain)
            {
                _config.AskBeforeCloseClients = false;
                Save();
            }
        }

        // Asked for before the first window goes, so the first close already
        // finds the layout waiting for the last.
        if (layOut)
        {
            _afterClose.LayOutOnceAllClosed();
            _tray?.Tell(L.T("TrayCloseAndLayout"), L.T("CloseLayoutWaiting", string.Join(", ", sets.Select(s => s.Name))));
        }

        // All at once, always. It used to go one at a time - half a minute and
        // more - while any pilot's account was unknown, so each close would say
        // whose account was whose; players asked for the windows to just close.
        // Accounts are still learnt from every watched close and every look at
        // the files, only more slowly when many close together.
        DevLog.Note("life", $"closing {handles.Count} client(s){(layOut ? ", then laying out the windows" : "")}");
        foreach (var handle in handles) PostClose(handle);
    }

    private static void PostClose(IntPtr handle)
    {
        try { NativeMethods.PostMessageW(handle, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero); }
        catch (Exception ex) { Problems.ClientNotClosed.Report(WindowFacts.Hex(handle), ex); }
    }

    // ---- restarting ----------------------------------------------------------------

    /// <summary>
    /// Hand over to a fresh copy of ourselves. For the changes that cannot be
    /// made in place: every caption in the tree was read out of the table when
    /// its control was built, and the log watchers were given their folder once.
    /// </summary>
    private void Restart(string arguments = "")
    {
        DevLog.Note("life", $"restart [{arguments}]");
        _quitting = true;

        // Before anything else: the replacement reads the settings the moment
        // it starts, and the change that prompted the restart - the language,
        // the log folder - may still be sitting in the deferred write.
        AppConfig.FlushSaves();

        // RegisterHotKey is global per key combination, so the replacement would
        // fail to claim anything this process is still holding. Let go first, then
        // start it, then leave.
        _hotkeys.UnregisterAll();

        // Same story for the single-instance claim. The replacement checks it
        // the moment it starts, while this process is still closing windows and
        // saving the config - and finding it taken, it would knock on a copy
        // that is about to leave and exit. The restart then looked like a quit.
        SingleInstance.Release();

        try
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(path))
                Process.Start(new ProcessStartInfo(path, arguments) { UseShellExecute = true });
        }
        catch (Exception caught)
        {
            Diagnostics.ExceptionWatch.Caught(caught);
            // Nothing sensible to do: the setting is already saved, so the next
            // manual start picks it up anyway.
        }

        Close();
    }

    /// <summary>
    /// The render thread has died under this process (see Diagnostics.RenderFailure).
    /// Remember to draw in software from now on, hand over to a fresh copy that
    /// says why it is here, and make sure this process leaves even if its own
    /// windows can no longer close cleanly - a window that cannot render may not
    /// finish closing, and a copy lingering with dead windows helps nobody.
    /// </summary>
    internal void RestartAfterRenderFailure()
    {
        _config.SoftwareRender = true;
        Save();

        try
        {
            Restart(RenderFailure.SoftwareRenderArg + " " + RenderFailure.AfterFailureArg);
        }
        catch (Exception ex)
        {
            Problems.RestartFailed.Report(null, ex);
        }

        new Thread(() =>
        {
            Thread.Sleep(3000);
            Environment.Exit(2);
        })
        { IsBackground = true, Name = "OctoPreview leave after render failure" }.Start();
    }

    /// <summary>
    /// Puts the settings back to how they come out of the box, having first
    /// written the old ones down.
    ///
    /// Everything the player has arranged is in that one file: where every
    /// preview sits, the groups and their keys, the profiles, the colours, the
    /// alert rules and their sounds. So this asks, and the question names the
    /// numbers rather than saying "are you sure" - somebody with forty
    /// placements and six groups should see forty and six before they answer.
    ///
    /// And it is not the end of anything: the current settings are copied to
    /// a numbered file beside them first, so a reset pressed by mistake costs
    /// the time it takes to rename a file. The journal (docs/journal.md) remembers what a
    /// destructive action aimed at the wrong config cost once; this one is
    /// aimed deliberately and still leaves the way back.
    /// </summary>
    private void ResetEverything()
    {
        DevLog.Note("life", "reset everything: asked");
        var path = AppConfig.DefaultPath;

        var answer = MessageBox.Show(
            L.T(_config.DeveloperMode ? "ResetAllBodyCrops" : "ResetAllBody",
                _config.Placements.Count,
                _config.CharacterGroups.Count,
                _config.Profiles.Count,
                Path.GetFileName(AppConfig.NextBackupName(path))),
            L.T("ResetAllTitle"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);

        if (answer != MessageBoxResult.Yes) return;

        try
        {
            // Set before the write, and never cleared: from here to the restart
            // nothing may save the old settings in memory over the fresh file on
            // disk - the bug that made "reset" appear to do nothing.
            _resetting = true;
            AppConfig.ResetToDefaults(path);
        }
        catch (Exception ex)
        {
            MessageBox.Show(Problems.ResetFailed.ReportAndTell(L.T("ResetAllFailed"), path, ex), L.T("ResetAllTitle"),
                MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        // The whole window is built out of the settings - tabs, cards, previews
        // and hotkeys - so it is started again rather than rebuilt in place.
        Restart();
    }

    // ---- showing and hiding ----------------------------------------------------------

    /// <summary>
    /// How big the window comes up when it has no remembered size.
    ///
    /// It used to be 1100 by 700, which was chosen before the group editor
    /// existed and was too small for it: a group with three pilots in it, on a
    /// page that also carries the gestures and the stack settings, had to be
    /// scrolled and the window resized before anything could be arranged. The
    /// tab people spend the most time on decides the size.
    ///
    /// Four fifths of the working area, capped, so a 4K desk does not get a
    /// window the size of a wall and a laptop still gets one that fits. Nobody
    /// who has ever resized it sees this: their own rectangle wins.
    /// </summary>
    /// <summary>
    /// The smallest the window goes: 960 x 600. Chosen by looking at it - the
    /// "Previews and groups" page with a pilot picked still has its three
    /// columns, whole names, a row's caption beside its control and the foot's
    /// line unbroken; at the old 760 x 460 every one of those had given way.
    /// </summary>
    internal const double SmallestWidth = 960, SmallestHeight = 600;

    /// <summary>
    /// The smallest size on a screen with this working area: never more than
    /// the screen has, so a small or heavily scaled one (1366 x 768 at 125 %)
    /// still shows the whole window.
    /// </summary>
    internal static (double Width, double Height) SmallestFor(Size work) =>
        (work.Width > 0 ? Math.Min(SmallestWidth, work.Width) : SmallestWidth,
         work.Height > 0 ? Math.Min(SmallestHeight, work.Height) : SmallestHeight);

    private static (double Width, double Height) DefaultSize()
    {
        var work = SystemParameters.WorkArea;
        return (Math.Min(1420, work.Width * 0.8), Math.Min(940, work.Height * 0.85));
    }

    /// <summary>
    /// Puts the window in the middle of the working area at the size it was built
    /// with. Used when it has no sensible rectangle of its own to come back to.
    /// </summary>
    public void CentreOnScreen()
    {
        var (width, height) = DefaultSize();
        Width  = Math.Max(MinWidth, width);
        Height = Math.Max(MinHeight, height);

        var work = SystemParameters.WorkArea;
        Left = work.Left + (work.Width - Width) / 2;
        Top  = work.Top + (work.Height - Height) / 2;
    }

    /// <summary>
    /// Not a corner of the window on any screen. Asked of the whole desktop:
    /// a screen to the left of the main one has negative coordinates, and the
    /// old test - "further left than -1000" - took a window sitting there for
    /// a lost one and moved it to the main screen at every open.
    /// </summary>
    private bool OffEveryScreen()
    {
        var left = SystemParameters.VirtualScreenLeft;
        var top = SystemParameters.VirtualScreenTop;
        return Left + ActualWidth <= left || Top + ActualHeight <= top
            || Left >= left + SystemParameters.VirtualScreenWidth
            || Top >= top + SystemParameters.VirtualScreenHeight;
    }

    /// <summary>
    /// Brings the window back into view - from the tray, and from a second launch
    /// of the executable, which is refused a process of its own and asks this one
    /// to show itself instead.
    /// </summary>
    public void Surface()
    {
        Show();
        WindowState = WindowState.Normal;
        ShowInTaskbar = true;

        // Whatever went wrong earlier, a window that comes back from the tray as a
        // sliver is useless and there is no way for the player to fix it: it is too
        // small to grab an edge of. Put it back rather than hand them that.
        if (ActualWidth < MinWidth || ActualHeight < MinHeight || OffEveryScreen())
            CentreOnScreen();

        Activate();

        // Activate() is a polite request, and Windows refuses it from a process
        // that has no foreground right - which is the normal case when a second
        // launch asked for this: the click that started it was received by that
        // process, not by this one, and it is already gone. Measured with the EVE
        // launcher in front, the window appeared but stayed behind it. The
        // escalation the rotation uses on the game's own windows works here too.
        var handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero) WindowSwitcher.Focus(handle);
    }

    // ---- leaving -----------------------------------------------------------------------

    /// <summary>
    /// Closing means "get out of my way", not "stop watching my clients" - when the
    /// player asked for that. Quitting stays available from the tray menu.
    /// </summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);

        if (_quitting || !_config.CloseToTray)
        {
            // The player's own way out, and they asked at the start to be asked
            // about the update now: the screen first, and the close waits for it.
            if (AskBeforeLeaving())
            {
                DevLog.Note("life", "closing waits for the update screen");
                e.Cancel = true;
                return;
            }

            DevLog.Note("life", $"closing (quitting={_quitting})");
            return;
        }

        DevLog.Note("life", "window closed to the tray");
        e.Cancel = true;
        Hide();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        DevLog.Note("life", "closed - stopping everything");
        StopLiveness();
        _demo.Stop();
        _updateScreen?.Finish();
        _updates?.Dispose();
        _killStream?.Dispose();
        _meterFeeder.Stop();
        _tray?.Dispose();
        _meter.Dispose();
        _reports.Dispose();
        _refresh.Stop();
        _hotkeys.Dispose();
        _logs.Dispose();
        _chats.Dispose();
        _previews.Dispose();

        // Ask, then wait for it: a deferred write is the right thing while the
        // tool is running and the wrong thing on the way out of the door. Skipped
        // entirely after a reset: the fresh defaults are already on disk, and
        // saving the old in-memory settings here is exactly what used to clobber
        // them and make the reset look like it did nothing.
        if (!_resetting)
        {
            Save();
            AppConfig.FlushSaves();
        }

        // The last lines of the logs, too: the ones that say how the session ended.
        LogQueue.Flush(TimeSpan.FromSeconds(2));

        // ShutdownMode is explicit so that hiding to the tray does not quit; the
        // flip side is that a real close has to end the process itself.
        Application.Current?.Shutdown();
    }
}
