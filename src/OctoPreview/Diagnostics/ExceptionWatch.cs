using System;
using System.Collections.Concurrent;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace OctoPreview.Diagnostics;

/// <summary>
/// Every exception the process sees, written down - the ones it handles too.
///
/// The tool is full of "this must never be the thing that breaks it": a
/// catch that swallows, so an overlay survives a window that vanished under
/// it. That is right for the player and blind for whoever has to find out why
/// a preview went blank - the thing that went wrong left no trace. So:
///
///  * every exception thrown anywhere in the process is noted at the moment
///    it is thrown (the first-chance event), with its type, where it came
///    from and its message, before anything gets the chance to swallow it;
///  * every catch of this tool's own that swallows says so, with the file and
///    line of the catch (<see cref="Caught"/>);
///  * an exception nobody caught - on a pool thread, in a task nobody awaited -
///    goes to the error log rather than taking the process down unseen.
///
/// A loop that throws a thousand times a second must not drown the log, so each
/// place is written in full the first three times and then at the 10th, 100th,
/// 1000th time, with the count.
/// </summary>
public static class ExceptionWatch
{
    private static readonly ConcurrentDictionary<string, int> Seen = new();

    [ThreadStatic] private static bool _inside;

    private static int _started;

    public static void Start()
    {
        if (Interlocked.Exchange(ref _started, 1) == 1) return;

        AppDomain.CurrentDomain.FirstChanceException += (_, e) => Thrown(e.Exception);

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex) Fault.Log(ex, "an exception nobody caught" + (e.IsTerminating ? " - the process is ending" : ""));
            LogQueue.Flush(TimeSpan.FromSeconds(2));
        };

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Fault.Log(e.Exception, "a task's exception nobody looked at");
            e.SetObserved();
        };
    }

    /// <summary>Whether this occurrence of a place is one to write: the first three, then every power of ten.</summary>
    internal static bool Worth(int count) =>
        count <= 3 || count == 10 || count == 100 || count == 1000 || count == 10000 || count % 100000 == 0;

    private static void Thrown(Exception ex)
    {
        if (_inside || !DevLog.Enabled) return;

        // The log writer's own trouble is not written by the log writer.
        if (Thread.CurrentThread.Name == LogQueue.ThreadName) return;

        _inside = true;
        try
        {
            var where = ex.TargetSite is { } site ? $"{site.DeclaringType?.Name}.{site.Name}" : "?";
            var key = "throw:" + ex.GetType().FullName + "@" + where;
            var count = Seen.AddOrUpdate(key, 1, (_, n) => n + 1);
            if (!Worth(count)) return;

            DevLog.Note("throw", $"{ex.GetType().Name} [{ErrorCodes.Of(ex)}] in {where}: {Short(ex.Message)}{Times(count)}");
        }
        catch
        {
            // Nothing: a note about an exception must not raise another.
        }
        finally
        {
            _inside = false;
        }
    }

    /// <summary>
    /// A catch of this tool's own that swallowed: where it was and what it held.
    /// The place is filled in by the compiler, so a catch says only
    /// <c>catch (Exception caught) { ExceptionWatch.Caught(caught); ... }</c>.
    /// </summary>
    public static void Caught(Exception ex,
                              [CallerMemberName] string member = "",
                              [CallerFilePath] string file = "",
                              [CallerLineNumber] int line = 0)
    {
        if (!DevLog.Enabled) return;

        try
        {
            var where = $"{Path.GetFileNameWithoutExtension(file)}.{member}:{line}";
            var count = Seen.AddOrUpdate("caught:" + where, 1, (_, n) => n + 1);
            if (!Worth(count)) return;

            DevLog.Note("caught", $"{where} - {ex.GetType().Name} [{ErrorCodes.Of(ex)}]: {Short(ex.Message)}{Times(count)}");
        }
        catch
        {
            // As above.
        }
    }

    private static string Times(int count) => count > 1 ? $"  (x{count})" : "";

    private static string Short(string message)
    {
        var one = message.Replace('\r', ' ').Replace('\n', ' ');
        return one.Length <= 240 ? one : one[..240] + "...";
    }
}
