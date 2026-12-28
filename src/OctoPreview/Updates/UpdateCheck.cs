using System;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OctoPreview.Diagnostics;

namespace OctoPreview.Updates;

/// <summary>Where the look for a newer build stands, for the settings row and the status line.</summary>
public enum UpdateStage
{
    /// <summary>The player turned the check off: nothing is asked.</summary>
    Off,
    /// <summary>On, and not asked yet.</summary>
    Waiting,
    Checking,
    /// <summary>Asked; this is the newest.</summary>
    Latest,
    /// <summary>Asked, and GitHub could not be read. Quiet: tried again later.</summary>
    CheckFailed,
    /// <summary>A newer build is out.</summary>
    Available,
    Downloading,
    /// <summary>The player asked for it and it did not download.</summary>
    DownloadFailed,
    /// <summary>Downloaded; the updater is starting and the program is about to close (and start again, unless <see cref="UpdateState.Restarts"/> is false).</summary>
    Restarting,
    /// <summary>Downloaded, and the updater would not start.</summary>
    ApplyFailed,
}

/// <param name="Stage">Where it stands.</param>
/// <param name="Found">The newer build, from <see cref="UpdateStage.Available"/> on.</param>
/// <param name="CanInstall">This copy can download it and restart; false for a zip copy, which opens the page.</param>
/// <param name="At">When the last look was made, for "checked at 14:05".</param>
/// <param name="Percent">How far the download is.</param>
/// <param name="Code">The error code of the last failure, to show beside it.</param>
/// <param name="Restarts">While downloading and restarting: the new build starts once it is in. False for the update chosen on the way out.</param>
public sealed record UpdateState(UpdateStage Stage, Found? Found = null, bool CanInstall = false, DateTime? At = null, int Percent = 0, string? Code = null, bool Restarts = true)
{
    public static readonly UpdateState Off = new(UpdateStage.Off);
}

/// <summary>
/// Looks for a newer build: once at the start (asked by <see cref="UpdateFlow"/>),
/// then every quarter of an hour while the program runs - and only while the player's
/// switch is on. Off, it makes no request at all: not one, not at the start,
/// not on a timer.
///
/// Finding one changes nothing on its own. The settings say so, and the status
/// line, and the program goes on as it was; the update screen is the flow's,
/// and only at the start and on the way out. Downloading it and putting it in
/// is the player's click (<see cref="Download"/>), never something that
/// happens in the middle of a session by itself.
///
/// A check that fails - no network, GitHub answering 404 because the repository
/// is not there yet, or 403 for too many requests from one address - is quiet:
/// a code in errors.log once a session, a line in the dev log every time, and a
/// grey line in the settings. No window.
///
/// The events come on whatever thread the check finished on; the window takes
/// them to its own.
/// </summary>
public sealed class UpdateCheck : IDisposable
{
    private readonly Func<bool> _wanted;
    private readonly IReleaseFeed _feed;
    private readonly ReleaseVersion? _current;
    private readonly Func<DateTime> _now;
    private readonly object _gate = new();

    private Timer? _timer;
    private CancellationTokenSource? _running;
    private CancellationTokenSource? _downloading;
    private int _checking;
    private volatile bool _disposed;

    /// <param name="wanted">The player's switch, read before every request.</param>
    /// <param name="feed">Where releases are looked for.</param>
    /// <param name="current">This build's version; null when it cannot be read, and then nothing is ever asked.</param>
    /// <param name="now">The clock, for a test.</param>
    public UpdateCheck(Func<bool> wanted, IReleaseFeed feed, ReleaseVersion? current, Func<DateTime>? now = null)
    {
        _wanted = wanted;
        _feed = feed;
        _current = current;
        _now = now ?? (() => DateTime.Now);
        State = wanted() ? new UpdateState(UpdateStage.Waiting, CanInstall: feed.CanInstall) : UpdateState.Off;
    }

    public UpdateState State { get; private set; }

    /// <summary>Raised on every change of <see cref="State"/>, on the thread that changed it.</summary>
    public event Action<UpdateState>? Changed;

    public bool CanInstall => _feed.CanInstall;

    /// <summary>The player's download is going on, or the program is on its way to the new build: a look changes nothing then.</summary>
    private bool Busy => State.Stage is UpdateStage.Downloading or UpdateStage.Restarting;

    private void Set(UpdateState state)
    {
        lock (_gate) State = state;
        Changed?.Invoke(state);
    }

    /// <summary>Checks after <paramref name="first"/>, then every <paramref name="every"/>.</summary>
    public void Start(TimeSpan first, TimeSpan every)
    {
        _timer?.Dispose();
        _timer = new Timer(_ => _ = CheckNow(), null, first, every);
    }

    /// <summary>
    /// The switch was flipped. Off stops a look under way and says so; on looks
    /// now rather than at the next turn of the timer, so the player sees the
    /// answer of what they just turned on.
    /// </summary>
    public void WantedChanged()
    {
        if (!_wanted())
        {
            DevLog.Note("update", "check turned off");
            lock (_gate) _running?.Cancel();
            if (State.Stage is not (UpdateStage.Downloading or UpdateStage.Restarting)) Set(UpdateState.Off);
            return;
        }

        DevLog.Note("update", "check turned on");
        _ = CheckNow();
    }

    /// <summary>A newer build was found and is still the player's to take: on offer, or tried and failed.</summary>
    private static bool OnOffer(UpdateState state) =>
        state.Stage is UpdateStage.Available or UpdateStage.DownloadFailed or UpdateStage.ApplyFailed;

    /// <summary>
    /// One look, unless one is already under way, the switch is off, or a
    /// download the player asked for is going on.
    /// </summary>
    public async Task CheckNow()
    {
        if (_disposed) return;   // the program is leaving: a look still waiting its turn asks nothing
        if (!_wanted())
        {
            if (State.Stage != UpdateStage.Off && State.Stage is not (UpdateStage.Downloading or UpdateStage.Restarting)) Set(UpdateState.Off);
            return;
        }
        if (_current is null)
        {
            DevLog.Note("update", $"not checking: this build's version does not read ({Branding.Version})");
            return;
        }
        if (State.Stage is UpdateStage.Downloading or UpdateStage.Restarting) return;
        if (Interlocked.Exchange(ref _checking, 1) == 1) return;

        var previous = State;
        CancellationTokenSource cancel;
        lock (_gate)
        {
            _running?.Dispose();
            _running = cancel = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        }

        try
        {
            // Asked once more, last thing before the request: a switch turned off
            // a moment ago must not let one through.
            if (!_wanted()) return;

            // A build already on offer stays on offer while the next look is made -
            // one that did not download or start as well: it is still out.
            if (!OnOffer(previous)) Set(previous with { Stage = UpdateStage.Checking, Code = null });
            var found = await _feed.Newer(_current, cancel.Token).ConfigureAwait(false);
            var at = _now();

            // The player pressed the button while this look was out: the
            // download is what the row shows now, not this answer.
            if (Busy) return;

            if (found is null)
            {
                DevLog.Note("update", $"checked: {_current} is the newest");
                Set(new UpdateState(UpdateStage.Latest, CanInstall: _feed.CanInstall, At: at));
            }
            else
            {
                DevLog.Note("update", $"checked: {found.Version} is out ({found.Page}); this is {_current}");
                Set(new UpdateState(UpdateStage.Available, found, _feed.CanInstall, at));
            }
        }
        catch (Exception ex) when (!_wanted())
        {
            DevLog.Note("update", $"check dropped, the switch is off: {ex.GetType().Name}");
            Set(UpdateState.Off);
        }
        catch (Exception ex)
        {
            var problem = Classify(ex);
            problem.ReportOnce(Detail(ex), ex);
            if (Busy) return;

            // A build found earlier is still out: a look that failed later does
            // not take the offer away.
            Set(OnOffer(previous)
                ? previous
                : new UpdateState(UpdateStage.CheckFailed, CanInstall: _feed.CanInstall, At: _now(), Code: problem.Code));
        }
        finally
        {
            Interlocked.Exchange(ref _checking, 0);
        }
    }

    /// <summary>
    /// The player's click on "download and restart": downloads the build found,
    /// then <paramref name="prepare"/> writes down what is unsaved, the updater
    /// is started (it waits for this process to leave), and <paramref name="close"/>
    /// closes the program. True when it got that far; when the updater would not
    /// start, the program stays as it is and says so.
    /// </summary>
    /// <param name="restart">Start the new build once it is in. False for the update chosen on the way out.</param>
    public async Task<bool> Download(Action<Found> prepare, Action<Found> close, bool restart = true)
    {
        var state = State;
        if (!_feed.CanInstall || state.Found is not { } found ||
            state.Stage is not (UpdateStage.Available or UpdateStage.DownloadFailed or UpdateStage.ApplyFailed))
            return false;

        DevLog.Note("update", $"download of {found.Version} asked for, then {(restart ? "a restart" : "close")}");
        Set(state with { Stage = UpdateStage.Downloading, Percent = 0, Code = null, Restarts = restart });
        CancellationTokenSource cancel;
        lock (_gate)
        {
            _downloading?.Dispose();
            _downloading = cancel = new CancellationTokenSource();
        }
        try
        {
            var last = -1;
            await _feed.Download(found, percent =>
            {
                if (percent == last) return;
                last = percent;
                Set(State with { Percent = percent });
            }, cancel.Token).ConfigureAwait(false);
            cancel.Token.ThrowIfCancellationRequested();
            DevLog.Note("update", $"{found.Version} downloaded");
        }
        catch (Exception) when (cancel.IsCancellationRequested)
        {
            // The player's own stop, not a failure: the build is on offer as it was.
            DevLog.Note("update", $"download of {found.Version} stopped by the player");
            Set(state with { Stage = UpdateStage.Available, Percent = 0, Code = null });
            return false;
        }
        catch (Exception ex)
        {
            var code = Problems.UpdateDownload.Report(Detail(ex), ex);
            Set(state with { Stage = UpdateStage.DownloadFailed, Code = code });
            return false;
        }

        try
        {
            Set(State with { Stage = UpdateStage.Restarting, Percent = 100 });
            prepare(found);
            _feed.ApplyOnExit(found, restart);
            DevLog.Note("update", $"updater started for {found.Version}; closing{(restart ? ", to start again" : "")}");
        }
        catch (Exception ex)
        {
            var code = Problems.UpdateApply.Report(Detail(ex), ex);
            Set(state with { Stage = UpdateStage.ApplyFailed, Code = code });
            return false;
        }

        close(found);
        return true;
    }

    /// <summary>
    /// Stops a download under way: the X of the update screen. A connection
    /// that stalled left the screen with no button and no way to close it, and
    /// the program with no way out but Task Manager. Nothing when no download
    /// is going on, or when the build is already going in.
    /// </summary>
    public void CancelDownload()
    {
        if (State.Stage != UpdateStage.Downloading) return;
        lock (_gate)
        {
            try { _downloading?.Cancel(); }
            catch (ObjectDisposedException) { }
        }
    }

    /// <summary>Which code a failed look gets: no network, GitHub said no, or the answer did not read.</summary>
    internal static Problem Classify(Exception ex) => ex switch
    {
        HttpRequestException { StatusCode: not null } => Problems.UpdateServer,
        HttpRequestException or TaskCanceledException or OperationCanceledException or TimeoutException or SocketException or System.IO.IOException
            => Problems.UpdateNetwork,
        _ => Problems.UpdateUnreadable,
    };

    private static string Detail(Exception ex) => ex switch
    {
        HttpRequestException { StatusCode: { } status } => $"HTTP {(int)status}",
        JsonException => "not the list of releases",
        _ => ex.GetType().Name,
    };

    public void Dispose()
    {
        _disposed = true;
        _timer?.Dispose();
        _timer = null;
        lock (_gate)
        {
            _running?.Cancel();
            _running?.Dispose();
            _running = null;
            _downloading?.Cancel();
        }
    }
}
