using System;
using System.Collections.Generic;

namespace OctoPreview.Diagnostics;

/// <summary>
/// Notices the graphics card running at its limit. Then every client gets a
/// share of it and the one in front drops to thirty frames with the rest -
/// what the owner saw on 26.11 with seven clients at 3440x1440, each drawing
/// in the background as hard as in front. The program cannot fix that, but it
/// can say when it happened and whose drawing filled the card, so a drop of
/// frames can be laid beside a moment in the log.
///
/// The card counts as at its limit when its busiest engine stays at
/// <see cref="Limit"/> percent or over for <see cref="Hold"/>: one hot
/// reading is a loading screen, not a limit. It is back when it falls under
/// <see cref="Back"/>, so a card hovering at the line is one episode, not ten.
///
/// Pure: the readings come in from the resource meter, two seconds apart, so
/// a test can play an evening out in numbers.
/// </summary>
public sealed class GpuLimit
{
    public const double Limit = 95;
    public const double Back = 90;

    public static readonly TimeSpan Hold = TimeSpan.FromSeconds(6);

    /// <summary>How long the status line keeps saying it after it ended.</summary>
    public static readonly TimeSpan Remember = TimeSpan.FromMinutes(10);

    /// <summary>One stretch at the limit: when, how high, and which client used the card most in it.</summary>
    public sealed record Episode(DateTime From, DateTime To, double Peak, string? Busiest, double BusiestShare)
    {
        public TimeSpan Length => To - From;
    }

    private DateTime? _since;
    private double _peak;
    private string? _busiest;
    private double _busiestShare;
    private volatile Episode? _now;
    private volatile Episode? _last;

    /// <summary>The stretch going on, once it has lasted <see cref="Hold"/>; null otherwise.</summary>
    public Episode? Now => _now;

    /// <summary>The last stretch that ended.</summary>
    public Episode? Last => _last;

    /// <summary>
    /// One reading of the card, with each client's share. Returns a line for
    /// the logs when a stretch starts or ends, and null when nothing changed.
    /// </summary>
    public string? Note(DateTime at, double card, IEnumerable<(string Name, double Gpu)> clients)
    {
        var over = _since is null ? card >= Limit : card >= Back;
        if (!over)
        {
            var ended = _now;
            Reset();
            if (ended is null) return null;

            var done = ended with { To = at };
            _last = done;
            return $"the graphics card is back under its limit after {done.Length.TotalSeconds:F0} s " +
                   $"(peak {done.Peak:F0}%{Whose(done)}), now {card:F0}%";
        }

        _since ??= at;
        _peak = Math.Max(_peak, card);
        foreach (var (name, gpu) in clients)
            if (gpu > _busiestShare) { _busiestShare = gpu; _busiest = name; }

        var started = _now is null && at - _since.Value >= Hold;
        _now = at - _since.Value >= Hold ? new Episode(_since.Value, at, _peak, _busiest, _busiestShare) : null;

        return started
            ? $"the graphics card is at its limit: {card:F0}% for {(at - _since.Value).TotalSeconds:F0} s{Whose(_now!)} - the clients share it and lose frames"
            : null;
    }

    private static string Whose(Episode e) =>
        e.Busiest is null ? "" : $", most of it {e.Busiest} at {e.BusiestShare:F0}%";

    private void Reset()
    {
        _since = null;
        _peak = 0;
        _busiest = null;
        _busiestShare = 0;
        _now = null;
    }
}
