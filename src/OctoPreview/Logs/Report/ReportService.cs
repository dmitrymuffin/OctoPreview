using System;
using System.Threading;

namespace OctoPreview.Logs.Report;

/// <summary>
/// Builds one report at a time, on a thread of its own, and holds the latest.
///
/// Passive by design: nothing is read until asked, nothing is kept between
/// two reports but the last one, and a new report replaces it wholesale, so
/// the memory of a big one is gone the moment a small one is built. There is
/// no cache on disk and nothing that ticks. The one expense is the build, and
/// the player chose it by pressing the button.
/// </summary>
public sealed class ReportService : IDisposable
{
    private readonly ReportBuilder _builder;
    private Report _current = Report.None;
    private CancellationTokenSource? _running;
    private int _busy;

    /// <summary>A report finished, or was cut short, and is the current one now.</summary>
    public event Action<Report>? Completed;

    /// <summary>Files read so far, and how many there are. On the build thread.</summary>
    public event Action<int, int>? Progress;

    public ReportService(LogFolders folders)
    {
        _builder = new ReportBuilder(folders);
    }

    public Report Current => Volatile.Read(ref _current);

    public bool Busy => Volatile.Read(ref _busy) == 1;

    /// <summary>Starts a build. False when one is already running.</summary>
    public bool Build(ReportRequest request)
    {
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return false;

        var cts = new CancellationTokenSource();
        _running = cts;

        var thread = new Thread(() => Run(request, cts.Token))
        {
            IsBackground = true,
            Name = "OctoPreview report",
            Priority = ThreadPriority.BelowNormal,
        };
        thread.Start();
        return true;
    }

    /// <summary>Asks the running build to stop. It completes with what it has.</summary>
    public void Cancel() => _running?.Cancel();

    /// <summary>Drops the current report, so its memory can go.</summary>
    public void Release()
    {
        if (Busy) return;
        Volatile.Write(ref _current, Report.None);
    }

    private void Run(ReportRequest request, CancellationToken ct)
    {
        Diagnostics.DevLog.Note("report", "building");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Report built;
        try
        {
            built = _builder.Build(request, (done, total) => Progress?.Invoke(done, total), ct);
        }
        catch (Exception ex)
        {
            // A folder that vanished mid-scan, or a file the game locked harder
            // than usual. The next press tries again; nothing is left half-built.
            //
            // Written down, though: swallowed, this looks exactly like "the
            // period you asked about has nothing in it", and the player is left
            // with an empty list and no reason for it.
            Diagnostics.Problems.ReportFailed.Report(ex.GetType().Name, ex);
            built = Report.None;
        }

        // Replace, never merge: the old report's buffers are unreferenced from
        // here on and the collector takes them at its leisure.
        Diagnostics.DevLog.Note("report", $"built in {clock.ElapsedMilliseconds} ms{(ct.IsCancellationRequested ? ", cancelled" : "")}");
        Volatile.Write(ref _current, built);
        Volatile.Write(ref _busy, 0);
        Completed?.Invoke(built);
    }

    public void Dispose() => Cancel();
}
