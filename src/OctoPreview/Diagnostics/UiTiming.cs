using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Windows.Threading;

namespace OctoPreview.Diagnostics;

/// <summary>
/// Where the window thread's time goes, when it goes somewhere slowly.
///
/// 02.12, a tester's build 142: the window thread answered 300-500 ms late about
/// forty times a minute, for the whole evening - every tick of the previews,
/// a second apart. A click or a key that arrives inside one of those waits
/// for it, and two that arrive inside the same one are acted on together,
/// the first overtaken: the "jerky roll that skips windows". On the owner's
/// desk the same work costs nothing, and the hang watch can only say what the
/// thread said it was doing last, which is a label, not a measurement.
///
/// Two measurements, both written only when they find something slow:
/// the time of each part of the tick and of the client refresh (see
/// <see cref="Laps"/>), and every dispatcher operation past
/// <see cref="SlowMs"/> by its name - which catches what neither of those
/// owns, a render pass of the previews among them.
/// </summary>
public static class UiTiming
{
    /// <summary>Anything shorter is not written down.</summary>
    public const int SlowMs = 100;

    /// <summary>How often a sample below <see cref="SlowMs"/> may be written for one area.</summary>
    public const int SampleEveryMs = 5000;

    private static readonly Dictionary<string, long> LastSampled = new();

    /// <summary>Starts a set of laps for one piece of work.</summary>
    public static Laps Start() => new();

    /// <summary>
    /// The parts of one piece of work, timed. <see cref="Mark"/> closes the part
    /// since the previous mark under a name; the same name again adds to it, so
    /// a loop over the tiles sums each part across the tiles.
    /// </summary>
    public sealed class Laps
    {
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly List<(string Name, double Ms)> _parts = new();
        private double _last;

        public void Mark(string name)
        {
            var now = _clock.Elapsed.TotalMilliseconds;
            var took = now - _last;
            _last = now;

            for (var i = 0; i < _parts.Count; i++)
            {
                if (_parts[i].Name != name) continue;
                _parts[i] = (name, _parts[i].Ms + took);
                return;
            }
            _parts.Add((name, took));
        }

        public double TotalMs => _clock.Elapsed.TotalMilliseconds;

        /// <summary>One line in the dev log when the whole took <see cref="SlowMs"/> or more: the total, then every part.</summary>
        public void Report(string area, string what)
        {
            var total = TotalMs;
            if (total < SlowMs || !DevLog.Enabled) return;
            DevLog.Note("slow", $"{area} {total:0} ms ({what}): {Describe()}");
        }

        /// <summary>
        /// As <see cref="Report"/>, and below <see cref="SlowMs"/> too from
        /// <paramref name="fromMs"/>, but then at most once every
        /// <see cref="SampleEveryMs"/> for this area: work that runs twenty
        /// times a second at 30-90 ms is the whole thread, and never once slow.
        /// </summary>
        public void Sample(string area, string what, int fromMs)
        {
            var total = TotalMs;
            if (!DevLog.Enabled || total < fromMs) return;
            if (total < SlowMs)
            {
                var now = Environment.TickCount64;
                lock (LastSampled)
                {
                    if (LastSampled.TryGetValue(area, out var last) && now - last < SampleEveryMs) return;
                    LastSampled[area] = now;
                }
            }
            DevLog.Note("slow", $"{area} {total:0} ms ({what}): {Describe()}");
        }

        internal string Describe()
        {
            var text = new StringBuilder();
            foreach (var (name, ms) in _parts)
            {
                if (text.Length > 0) text.Append(", ");
                text.Append(name).Append(' ').Append(ms.ToString("0"));
            }
            return text.ToString();
        }
    }

    private static readonly PropertyInfo? NameOf =
        typeof(DispatcherOperation).GetProperty("Name", BindingFlags.Instance | BindingFlags.NonPublic);

    /// <summary>
    /// Writes every operation of this dispatcher that runs <see cref="SlowMs"/>
    /// or longer, by name and priority. Kept by the operation itself: they can
    /// run inside one another (a nested pump), and one can be aborted without
    /// ever having started.
    /// </summary>
    public static void Watch(Dispatcher dispatcher)
    {
        var started = new Dictionary<DispatcherOperation, long>();

        dispatcher.Hooks.OperationStarted += (_, e) => started[e.Operation] = Stopwatch.GetTimestamp();

        void Finished(DispatcherOperation operation)
        {
            if (!started.Remove(operation, out var at)) return;
            var took = Stopwatch.GetElapsedTime(at).TotalMilliseconds;
            if (took < SlowMs || !DevLog.Enabled) return;

            string name;
            try { name = NameOf?.GetValue(operation) as string ?? "?"; }
            catch (Exception caught) { ExceptionWatch.Caught(caught); name = "?"; }

            DevLog.Note("slow", $"operation {took:0} ms at {operation.Priority}: {name}");
        }

        dispatcher.Hooks.OperationCompleted += (_, e) => Finished(e.Operation);
        dispatcher.Hooks.OperationAborted += (_, e) => Finished(e.Operation);
    }
}
