using System;
using System.Diagnostics;
using System.Threading;
using System.Windows.Threading;

namespace OctoPreview.Diagnostics;

/// <summary>
/// Notices the window's thread not answering, and writes down what it was doing.
///
/// A freeze leaves nothing behind: no exception, no line, and by the time the
/// tool answers again whatever held it is gone. The 39-second start on 23.09
/// was one of those, and the only evidence was a stopwatch. So a thread of its
/// own knocks on the window's thread four times a second, at the highest
/// priority there is, and when the knock is not answered for two seconds it
/// writes what the thread said it was doing last and the last lines of the dev
/// log; when the answer comes, how long it took.
///
/// The machine sleeping is not a freeze. The watcher measures its own sleeps
/// too, and a gap far longer than it asked for means the whole machine stood
/// still - after a resume, or under a debugger - and the count starts over.
/// </summary>
public sealed class HangWatch : IDisposable
{
    /// <summary>How long the window's thread may be silent before it is a freeze.</summary>
    public static readonly TimeSpan Threshold = TimeSpan.FromSeconds(2);

    /// <summary>
    /// A knock answered this late is written down, though it is no freeze. A
    /// click lands on the same thread, so a stall this long is a click acted on
    /// this late - and two clicks held behind it are acted on together, the
    /// first overtaken by the second (02.12, the "skipped" windows).
    /// </summary>
    public static readonly TimeSpan LateFrom = TimeSpan.FromMilliseconds(150);

    private static readonly TimeSpan Knock = TimeSpan.FromMilliseconds(250);

    /// <summary>With no client running, a knock a second: still well inside <see cref="Threshold"/>, a quarter of the wake-ups.</summary>
    private static readonly TimeSpan IdleKnock = TimeSpan.FromSeconds(1);

    /// <summary>No client is running. Set by the window.</summary>
    public static bool Idle { get; set; }

    /// <summary>A sleep this much longer than asked for means the machine itself stood still.</summary>
    private static readonly TimeSpan Paused = TimeSpan.FromMilliseconds(1500);

    private static string _doing = "starting";
    private static long _doingAt;

    /// <summary>
    /// What the window's thread is about to do, in a few words. Cheap - one
    /// write - and only ever read when the thread stops answering, so it can sit
    /// at the top of anything that might take long.
    /// </summary>
    public static void Doing(string what)
    {
        Volatile.Write(ref _doing, what);
        Volatile.Write(ref _doingAt, Stopwatch.GetTimestamp());
    }

    private readonly Dispatcher _ui;
    private readonly Thread _thread;
    private volatile bool _stop;

    /// <summary>Raised on the watcher's thread: a freeze began, and one ended (with how long it was).</summary>
    public event Action<string>? Froze;
    public event Action<TimeSpan>? Thawed;

    /// <summary>Raised on the watcher's thread: a knock answered late but inside the freeze threshold - how late, and what the thread said it was doing.</summary>
    public event Action<TimeSpan, string>? Late;

    public HangWatch(Dispatcher ui)
    {
        _ui = ui;
        _thread = new Thread(Watch) { IsBackground = true, Name = "OctoPreview hang watch", Priority = ThreadPriority.AboveNormal };
    }

    public void Start() => _thread.Start();

    private void Watch()
    {
        var clock = Stopwatch.StartNew();
        var lastLoop = clock.Elapsed;
        long answered = 0;          // knocks answered, written by the window's thread
        long answeredAt = 0;        // when the last one was, in the clock's ticks - also the window's thread
        long sent = 0;
        var sentAt = TimeSpan.Zero;
        var frozen = false;

        while (!_stop)
        {
            var knock = Idle ? IdleKnock : Knock;
            Thread.Sleep(knock);
            var now = clock.Elapsed;
            var gap = now - lastLoop;
            lastLoop = now;

            try
            {
                // The machine stood still - this thread with it. Whatever was
                // pending is not a freeze of the tool; start again.
                if (gap > knock + Paused)
                {
                    if (frozen) { frozen = false; Thawed?.Invoke(TimeSpan.Zero); }
                    sent = Interlocked.Read(ref answered);
                    sentAt = now;
                    continue;
                }

                var got = Interlocked.Read(ref answered);
                if (got >= sent)
                {
                    if (frozen)
                    {
                        frozen = false;
                        Thawed?.Invoke(now - sentAt);
                    }
                    else if (got > 0)
                    {
                        var late = TimeSpan.FromTicks(Interlocked.Read(ref answeredAt)) - sentAt;
                        if (late >= LateFrom) Late?.Invoke(late, DoingNow());
                    }

                    sent = got + 1;
                    sentAt = clock.Elapsed;
                    var number = sent;
                    _ui.BeginInvoke(DispatcherPriority.Send, () =>
                    {
                        Interlocked.Exchange(ref answeredAt, clock.Elapsed.Ticks);
                        Interlocked.Exchange(ref answered, number);
                    });
                    continue;
                }

                if (!frozen && now - sentAt > Threshold)
                {
                    frozen = true;
                    Froze?.Invoke(DoingNow());
                }
            }
            catch (Exception caught)
            {
                Diagnostics.ExceptionWatch.Caught(caught);
                // The watcher must never be the thing that takes the process down.
            }
        }
    }

    private static string DoingNow()
    {
        var doing = Volatile.Read(ref _doing);
        var since = Stopwatch.GetElapsedTime(Volatile.Read(ref _doingAt));
        return $"{doing} (said {since.TotalSeconds:0.0} s ago)";
    }

    public void Dispose() => _stop = true;
}
