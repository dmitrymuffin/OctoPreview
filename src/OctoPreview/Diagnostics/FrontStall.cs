using System;
using System.Collections.Generic;
using System.Linq;

namespace OctoPreview.Diagnostics;

/// <summary>
/// Notices a client that is in front and draws as if it were not.
///
/// A client out of focus holds its own frames back: 0.5-0.6 % of the card and
/// 0.57 of a core on a tester's desk (16.12), against 7 % and 1.4 cores for
/// the one being played. The same tester reported one window whose frames had
/// dropped, and the readings showed that client in front with exactly the
/// numbers of one that is not: brought forward, and not aware of it. The
/// program cannot see a client's frames, but it can say that this happened,
/// to whom and when, so it can be laid beside the switch before it.
///
/// Measured against the client itself: what it usually takes in front. A
/// loading screen draws little too, but keeps the processor busy, so both
/// have to be down. Pure: the readings come in from the resource meter, two
/// seconds apart.
/// </summary>
public sealed class FrontStall
{
    /// <summary>Readings in front a client needs before it has a "usual".</summary>
    public const int Known = 5;

    /// <summary>Whole readings in a row that have to be low: two are four seconds.</summary>
    public const int Hold = 2;

    private const double GpuShare = 0.25, CoresShare = 0.6;

    private sealed class Usual
    {
        public readonly Queue<(double Gpu, double Cores)> Readings = new();
        public double Gpu => Median(Readings.Select(r => r.Gpu));
        public double Cores => Median(Readings.Select(r => r.Cores));

        private static double Median(IEnumerable<double> values)
        {
            var sorted = values.OrderBy(v => v).ToList();
            return sorted[sorted.Count / 2];
        }
    }

    private readonly Dictionary<int, Usual> _usual = new();
    private int _front;
    private int _low;
    private bool _said;

    /// <summary>
    /// One reading of every client. Returns a line for the logs when a client
    /// in front has started or stopped drawing like one that is not, and null
    /// otherwise.
    /// </summary>
    public string? Note(IReadOnlyList<(int Pid, string Name, double Gpu, double Cores, bool Front)> clients)
    {
        foreach (var gone in _usual.Keys.Where(pid => clients.All(c => c.Pid != pid)).ToList()) _usual.Remove(gone);

        var at = clients.FirstOrDefault(c => c.Front);

        // A reading covers the two seconds before it: the first one in front
        // is partly somebody else's.
        if (at.Pid == 0 || at.Pid != _front)
        {
            _front = at.Pid;
            _low = 0;
            _said = false;
            return null;
        }

        if (!_usual.TryGetValue(at.Pid, out var usual)) _usual[at.Pid] = usual = new Usual();

        var known = usual.Readings.Count >= Known;
        if (known && at.Gpu < usual.Gpu * GpuShare && at.Cores < usual.Cores * CoresShare)
        {
            if (++_low < Hold || _said) return null;
            _said = true;
            return $"{at.Name} is in front and draws as if it were not: gpu {at.Gpu:F1}% (usually {usual.Gpu:F1}), cores {at.Cores:F2} (usually {usual.Cores:F2})";
        }

        usual.Readings.Enqueue((at.Gpu, at.Cores));
        if (usual.Readings.Count > 30) usual.Readings.Dequeue();

        var back = _said;
        _low = 0;
        _said = false;
        return back ? $"{at.Name} draws as usual again: gpu {at.Gpu:F1}%, cores {at.Cores:F2}" : null;
    }
}
