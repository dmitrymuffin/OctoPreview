using System;
using System.Collections.Concurrent;
using System.Threading;

namespace OctoPreview.Diagnostics;

/// <summary>
/// One thread that writes the diagnostic logs, so nobody else has to.
///
/// The dev log and the event log used to append to their files on the thread
/// that had something to say - which was the low-level mouse hook, the tick
/// on the UI thread, the switch thread. A file append is nothing until it is
/// not: a scanner has the file, the disk is asleep, another thread holds the
/// lock. Inside a mouse hook that is a press Windows waits on and then quietly
/// takes the hook away for; on the UI thread it is a hitch. So a line is
/// handed here and written a moment later, in order, by a thread whose only
/// job is that.
///
/// The queue is bounded. A disk that has stopped answering must not turn a
/// verbose log into a growing heap of strings; past the cap, lines are
/// dropped and the drop is counted.
/// </summary>
internal static class LogQueue
{
    private const int Cap = 20_000;

    private static readonly ConcurrentQueue<Action> Work = new();
    private static readonly AutoResetEvent Wake = new(false);
    private static readonly object Gate = new();
    private static Thread? _thread;
    private static int _queued;

    /// <summary>Lines that were dropped for want of room. Said in the log once the queue drains.</summary>
    private static int _dropped;

    /// <summary>Hands a piece of writing to the log thread. Never blocks, never throws.</summary>
    public static void Post(Action write)
    {
        if (Volatile.Read(ref _queued) >= Cap)
        {
            Interlocked.Increment(ref _dropped);
            return;
        }

        Interlocked.Increment(ref _queued);
        Work.Enqueue(write);
        Start();
        Wake.Set();
    }

    /// <summary>
    /// Waits for everything posted so far to be on disk - on the way out, and
    /// before the diagnostics are zipped, so the zip holds the last lines.
    /// </summary>
    public static bool Flush(TimeSpan timeout)
    {
        if (_thread is null) return true;

        using var done = new ManualResetEventSlim(false);
        Post(done.Set);
        return done.Wait(timeout);
    }

    /// <summary>The writer thread's name: what the exception watch knows it by, so it does not write about its own writing.</summary>
    public const string ThreadName = "OctoPreview log writer";

    private static void Start()
    {
        if (_thread is not null) return;

        lock (Gate)
        {
            if (_thread is not null) return;

            _thread = new Thread(Run)
            {
                IsBackground = true,
                Name = ThreadName,
                Priority = ThreadPriority.BelowNormal,
            };
            _thread.Start();
        }
    }

    private static void Run()
    {
        while (true)
        {
            Wake.WaitOne();

            while (Work.TryDequeue(out var write))
            {
                Interlocked.Decrement(ref _queued);

                try { write(); }
                catch { /* a line that could not be written is not worth a crash */ }
            }

            var dropped = Interlocked.Exchange(ref _dropped, 0);
            if (dropped > 0)
            {
                try { DevLog.Append($"{DateTime.Now:HH:mm:ss.fff}  log     {dropped} line(s) dropped - the disk was not keeping up"); }
                catch { }
            }
        }
    }
}
