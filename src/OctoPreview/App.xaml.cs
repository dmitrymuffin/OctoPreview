using System;
using System.Linq;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace OctoPreview;

public partial class App : Application
{
    /// <summary>
    /// Re-entrancy guard. MessageBox.Show runs a nested message loop, which lets
    /// the dispatcher render again - and if the exception came from layout, that
    /// render throws straight back into this handler and opens another box. That
    /// is how one bad TextBlock turns into a wall of dialogs.
    /// </summary>
    private bool _showing;

    private bool _reported;
    private bool _restarting;

    /// <summary>
    /// True once the window is up. Before that, an exception is the start
    /// failing, and the answer is to say so and leave - not to carry on as a
    /// process with no window, no tray and the single-instance claim held,
    /// which every later launch would knock on and give up.
    /// </summary>
    private bool _started;

    /// <summary>
    /// Errors in the last minute, not in the whole life of the process. A fault
    /// in the render loop repeats fifty times in seconds and is the reason to
    /// stop; fifty stray exceptions over a week in the tray are not.
    /// </summary>
    private int _errorsInWindow;
    private DateTime _windowStartedAt;

    private const int RunawayLimit = 50;
    private static readonly TimeSpan RunawayWindow = TimeSpan.FromMinutes(1);

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        Diagnostics.Boot.Begin();

        // Before the config path is so much as asked for: the settings may still
        // be filed under the name this tool had before.
        Storage.Migrate();

        // Before anything is built, and before the config is even read: a second
        // copy must not reach the point of writing to the same files.
        if (!SingleInstance.Claim())
        {
            SayAnotherBuildIsRunning();
            Shutdown();
            return;
        }

        // The dev log from the very first moment, and every exception from then
        // on: the start is where "it will not come up" happens, and it used to
        // be the one part of a session no log described. The config is not read
        // yet; the window turns the log off when the player has.
        Diagnostics.DevLog.Enabled = true;
        if (Diagnostics.DevLog.Enabled) Diagnostics.DevLog.Begin();
        Diagnostics.ExceptionWatch.Start();
        Diagnostics.DevLog.Note("life", $"start: {Branding.Version}, pid {Environment.ProcessId}, args [{string.Join(" ", e.Args)}], " +
                                        $"windows {Environment.OSVersion.Version}, .NET {Environment.Version}, " +
                                        $"{Environment.ProcessorCount} cores, folder {Storage.Folder}");

        // A copy started by a predecessor whose render thread died draws in
        // software from its very first window; the setting it saved says the
        // same for every start after that, read where the settings are read.
        if (e.Args.Contains(Diagnostics.RenderFailure.SoftwareRenderArg))
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;

        // Do this before any window exists. Every preview is WS_EX_NOACTIVATE, so
        // this process rarely owns the foreground and Windows would otherwise run
        // it in the background slow lane - which an overlay cannot afford.
        Interop.ProcessTuning.Apply();
        Diagnostics.RenderProbe.StartIfRequested();
        Diagnostics.Boot.Mark("single-instance + tuning");

        // The desk this session ran on, beside the logs about what it did: a
        // tester sends the folder, and until now the folder never said how many
        // screens there were, at what scale, or which clients were up.
        Diagnostics.SystemReport.Write();
        Diagnostics.Boot.Mark("system report written");

        // An overlay tool that dies on a stray IO exception is worse than useless,
        // because the player only notices when the previews are already gone.
        DispatcherUnhandledException += OnUnhandledException;

        // Not OnMainWindowClose: with "close to tray" the window closing is not
        // the end of the session. MainWindow shuts the application down itself.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        // Shift held, or --safe: ask before anything reads the settings. See
        // Diagnostics.SafeStart.
        if (Diagnostics.SafeStart.Asked(e.Args) && !AskSafeStart())
        {
            Diagnostics.DevLog.Note("life", "safe start: the question was closed without an answer - leaving");
            Shutdown();
            return;
        }

        var main = new MainWindow();
        MainWindow = main;
        Diagnostics.Boot.Mark("main window built");

        if (main.StartHidden)
        {
            // Loaded is what starts the previews, the log watcher and the hotkeys,
            // and it only fires once a window has been shown. So the window has to
            // appear once even when nobody asked to see it.
            //
            // It used to be shown MINIMISED, which worked but left it with no
            // restore rectangle worth the name: brought back from the tray later it
            // came up as a title bar and nothing else. Showing it at its real size,
            // off the edge of every screen, gives Windows a sane rectangle to
            // remember - and nobody sees it either way.
            main.ShowInTaskbar = false;
            main.Left = -32000;
            main.Top = -32000;
            main.Show();
            main.Hide();
            main.ShowInTaskbar = true;
            main.CentreOnScreen();
        }
        else
        {
            main.Show();
        }

        Diagnostics.Boot.Mark("window shown");

        // Answer later launches by surfacing this window, and the uninstall by
        // closing. The listener runs on its own thread, so the work goes back
        // to the dispatcher.
        SingleInstance.Listen(() => main.Dispatcher.BeginInvoke(new Action(main.Surface)),
                              () => main.Dispatcher.BeginInvoke(new Action(main.LeaveForUninstall)));

        _started = true;
    }

    /// <summary>The safe start's question, and what follows from the answer. False when the window was closed without one.</summary>
    private static bool AskSafeStart()
    {
        var path = Config.AppConfig.DefaultPath;
        Localization.L.Current = Localization.L.Parse(Diagnostics.SafeStart.LanguageIn(path));

        var ask = new Controls.SafeStartWindow(path);
        if (ask.ShowDialog() != true) return false;

        Diagnostics.DevLog.Note("life", $"safe start: {ask.Choice}");
        switch (ask.Choice)
        {
            case Diagnostics.SafeStart.Choice.NoOverlays:
                Diagnostics.SafeStart.Active = true;
                break;

            case Diagnostics.SafeStart.Choice.Fresh:
                try
                {
                    var aside = Diagnostics.SafeStart.PutAside(path, DateTime.Now);
                    if (aside is not null)
                        MessageBox.Show(Localization.L.T("SafeStartPutAside", aside), Localization.L.T("SafeStartTitle"),
                                        MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(Diagnostics.Problems.PutAsideFailed.ReportAndTell(Localization.L.T("SafeStartPutAsideFailed", ex.Message), path, ex),
                        Localization.L.T("SafeStartTitle"),
                                    MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                break;
        }

        return true;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Diagnostics.DevLog.Note("life", $"exit, code {e.ApplicationExitCode}");
        // Whatever the logs still have to say about how this ended.
        Diagnostics.LogQueue.Flush(TimeSpan.FromSeconds(2));
        base.OnExit(e);
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;

        var now = DateTime.UtcNow;
        if (now - _windowStartedAt > RunawayWindow)
        {
            _windowStartedAt = now;
            _errorsInWindow = 0;
        }
        _errorsInWindow++;

        if (_showing) return;

        // The start itself failed - a settings file the tool cannot make sense
        // of, a card that will not give a window. Nothing after this point
        // would have a window to run in, so the process says why and leaves.
        if (!_started)
        {
            Diagnostics.Problems.StartFailed.Report("before the window was up", e.Exception);
            _showing = true;
            try
            {
                MessageBox.Show(
                    $"OctoPreview could not start.\n\n{e.Exception.GetType().Name}: {e.Exception.Message}\n\n" +
                    $"Error code: {Diagnostics.Problems.StartFailed.Code}, {Diagnostics.ErrorCodes.Of(e.Exception)}\n\n" +
                    $"Full details were written to:\n{LogPath}\n\n" +
                    $"If it keeps happening, move or rename the settings file and start again:\n{Config.AppConfig.DefaultPath}",
                    "OctoPreview - could not start",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); }
            finally { _showing = false; }

            Shutdown(1);
            return;
        }

        // The render thread is gone. No dialog, no carrying on: nothing in this
        // process will draw again, so it hands over to a fresh copy that draws
        // in software, and leaves. Once - the same fault then repeats on every
        // window this process still touches on its way out.
        if (Diagnostics.RenderFailure.Is(e.Exception))
        {
            if (_restarting) return;
            _restarting = true;
            Diagnostics.Problems.RenderLost.Report("restarting with software rendering", e.Exception);
            if (MainWindow is MainWindow main) main.RestartAfterRenderFailure();
            else Shutdown(2);
            return;
        }

        Diagnostics.Problems.Unhandled.Report(null, e.Exception);

        // One dialog per session. Everything after it goes to the log only,
        // otherwise a repeating layout fault buries the desktop.
        if (!_reported)
        {
            _reported = true;
            _showing = true;
            try
            {
                MessageBox.Show(
                    $"{e.Exception.GetType().Name}: {e.Exception.Message}\n\n" +
                    $"Error code: {Diagnostics.Problems.Unhandled.Code}, {Diagnostics.ErrorCodes.Of(e.Exception)}\n\n" +
                    $"Full details were written to:\n{LogPath}\n\n" +
                    "Further errors this session will only be logged.",
                    "OctoPreview - unhandled error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally { _showing = false; }
        }

        // A fault inside the render loop repeats forever and no amount of
        // swallowing makes the app usable again. Bail out rather than spin.
        if (_errorsInWindow > RunawayLimit)
        {
            try
            {
                Diagnostics.Problems.Runaway.Report($"{_errorsInWindow} errors in a minute", e.Exception);
                MessageBox.Show(
                    $"Too many repeated errors ({_errorsInWindow} in a minute). Shutting down.\n\nError code: {Diagnostics.Problems.Runaway.Code}\n\nSee {LogPath}",
                    Storage.Folder,
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); }

            Shutdown(1);
        }
    }

    /// <summary>
    /// A second copy hands over to the first and quits - and when the first is
    /// another build, says so. Silently, the old window came to the front and
    /// the player went on testing it as the new one. The settings are not read
    /// yet, so the language is the machine's.
    /// </summary>
    private static void SayAnotherBuildIsRunning()
    {
        var running = SingleInstance.RunningVersion();
        if (running is null || running == Branding.Version) return;

        Localization.L.Current = Localization.L.Parse(Localization.L.SystemCode());

        MessageBox.Show(
            Localization.L.T("AnotherBuildRunning", running),
            "OctoPreview", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private static string LogPath => Diagnostics.Fault.LogPath;
}
