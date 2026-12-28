using System;
using System.Collections.Generic;
using OctoPreview.Logs;

namespace OctoPreview.Alerts;

/// <summary>
/// What is happening to one pilot right now, per second, smoothed: what is
/// coming in on them, and what they are putting out - their own damage and the
/// reps they give. The name is older than the second half.
/// </summary>
public readonly record struct IncomingRates(int PvpDps, int PveDps, int HealPs, int DamageOut = 0, int RepsOut = 0,
                                            int NeutIn = 0, int CapIn = 0, int CapOut = 0)
{
    /// <summary>Nothing at all, in or out.</summary>
    public bool Quiet => InQuiet && DamageOut == 0 && RepsOut == 0 && NeutIn == 0 && CapIn == 0 && CapOut == 0;

    /// <summary>One reading out of the set.</summary>
    public int Of(Config.ReadingKind kind) => kind switch
    {
        Config.ReadingKind.Pvp => PvpDps,
        Config.ReadingKind.Pve => PveDps,
        Config.ReadingKind.Heal => HealPs,
        Config.ReadingKind.DamageOut => DamageOut,
        Config.ReadingKind.RepsOut => RepsOut,
        Config.ReadingKind.NeutIn => NeutIn,
        Config.ReadingKind.CapIn => CapIn,
        _ => CapOut,
    };

    /// <summary>The set with only the readings a test says yes to; the others zero.</summary>
    public IncomingRates Only(Func<Config.ReadingKind, bool> shown) => new(
        shown(Config.ReadingKind.Pvp) ? PvpDps : 0, shown(Config.ReadingKind.Pve) ? PveDps : 0,
        shown(Config.ReadingKind.Heal) ? HealPs : 0, shown(Config.ReadingKind.DamageOut) ? DamageOut : 0,
        shown(Config.ReadingKind.RepsOut) ? RepsOut : 0, shown(Config.ReadingKind.NeutIn) ? NeutIn : 0,
        shown(Config.ReadingKind.CapIn) ? CapIn : 0, shown(Config.ReadingKind.CapOut) ? CapOut : 0);

    /// <summary>
    /// Nothing coming in. What the wash and the meter's shape weigh: they are
    /// about whether the pilot is holding, and a pilot shooting is not being shot.
    /// </summary>
    public bool InQuiet => PvpDps == 0 && PveDps == 0 && HealPs == 0;

    /// <summary>All the damage landing, PvP and PvE together.</summary>
    public int Dps => PvpDps + PveDps;

    /// <summary>
    /// The balance the "scales" model reads: repair minus damage, per second.
    /// Positive means the reps are outpacing what is coming in - the pilot is
    /// being held - and negative means their hull is going down.
    /// </summary>
    public int Net => HealPs - Dps;
}

/// <summary>
/// Incoming damage and incoming repair, and the pilot's own damage and reps
/// given, per pilot, per second.
///
/// Not an alert - a reading. A tile that says "PvE 830/s" is telling the player
/// something a ring cannot: not that they are being shot, but how hard, and
/// whether the reps are keeping up.
///
/// The first version summed the last five seconds and divided by five: a
/// step that jumped when a volley landed and fell off a cliff five seconds
/// later. The second was a leaky integrator - every amount added to a figure
/// that decayed by itself. In a steady stream it settles on the true rate,
/// and the log is not a steady stream: a ship fires a volley every five,
/// ten, twenty seconds, and between two of them the figure had decayed to
/// nothing. Owner, 14.12: "the meter as a rule shows neither the damage
/// coming in nor the damage going out". Played back over five of his own
/// logs it was within a quarter of the real figure for one second in eight
/// going out and one in three coming in, and changed by half every second.
///
/// So the rate is now what it is by definition: what the volleys in the
/// window carried, over the time they took. Not over the window - a window
/// holds two volleys or three depending on where it happens to end, and the
/// figure swung by a third with it - but from the first volley in it to the
/// last, each volley paying for the gap that led up to it. Volleys of
/// 6 000 every seven seconds read as 857 a second, whichever second they are
/// read in. The window is the one dial, "reaction: smooth to sharp": how far
/// back the reading looks, and so how fast it follows a change. It stretches
/// back to hold a few volleys of a slow weapon, or there would be nothing to
/// take a gap from.
///
/// After the last volley the reading holds for as long as the next one
/// could still be on time, sinks while it is late, and goes out soon after:
/// a stream is over once it has been quiet for three times its own rhythm.
///
/// Pure, clock supplied, and reads never change anything: asking three
/// surfaces for the same pilot on one frame gives three equal answers. A
/// pilot's memory is the volleys of the last <see cref="Memory"/> - nothing
/// grows with the length of a fight.
/// </summary>
public sealed class LiveStats
{
    /// <summary>
    /// How far back a reading looks. Set from the reaction dial; shorter
    /// follows a change sooner and swings more.
    /// </summary>
    public TimeSpan Window { get; set; } = TimeSpan.FromSeconds(12);

    /// <summary>Volleys older than this are forgotten whatever the window: past it a stream is another fight.</summary>
    public static readonly TimeSpan Memory = TimeSpan.FromSeconds(45);

    /// <summary>The window reaches back for this many volleys of a slow weapon, as far as <see cref="Memory"/>.</summary>
    private const int FewVolleys = 4;

    /// <summary>Lines closer than this are one volley: a rack of guns writes a line each within the same second.</summary>
    private const double VolleySeconds = 1.0;

    /// <summary>What one volley alone is spread over, until a second one says what the rhythm is.</summary>
    private const double FirstGuessSeconds = 5.0;

    /// <summary>
    /// A stream is over once it has been quiet for this many of its own gaps,
    /// and for no less than this many seconds. Two gaps and three seconds were
    /// tried first: on the owner's logs the reading then went out between two
    /// bursts of one fight a tenth of the time.
    /// </summary>
    private const double LateGaps = 3.0;
    private const double LateSeconds = 6.0;

    /// <summary>How fast a reading goes out once its stream is over, as a time constant.</summary>
    private const double FadeSeconds = 2.0;

    /// <summary>One figure's volleys, oldest first.</summary>
    private sealed class Flow
    {
        public readonly List<(DateTime At, double Amount)> Volleys = new();

        public void Add(DateTime now, double amount)
        {
            if (Volleys.Count > 0 && (now - Volleys[^1].At).TotalSeconds < VolleySeconds)
                Volleys[^1] = (Volleys[^1].At, Volleys[^1].Amount + amount);
            else
                Volleys.Add((now, amount));

            var from = now - Memory;
            var stale = 0;
            while (stale < Volleys.Count && Volleys[stale].At < from) stale++;
            if (stale > 0) Volleys.RemoveRange(0, stale);
        }

        public double Rate(DateTime now, double windowSeconds)
        {
            // What is remembered and not from the future of this reading.
            var last = Volleys.Count - 1;
            while (last >= 0 && Volleys[last].At > now) last--;
            var first = 0;
            while (first <= last && (now - Volleys[first].At) > Memory) first++;
            if (first > last) return 0;

            // The window, stretched back to a few volleys when it holds fewer.
            var from = first;
            while (from < last && (now - Volleys[from].At).TotalSeconds > windowSeconds) from++;
            if (last - from + 1 < FewVolleys) from = Math.Max(first, last - FewVolleys + 1);

            var count = last - from + 1;
            double sum = 0;
            for (var i = from; i <= last; i++) sum += Volleys[i].Amount;
            var quiet = (now - Volleys[last].At).TotalSeconds;

            double rate, onTime;
            if (count == 1)
            {
                // One volley says how much and not how often.
                rate = sum / Math.Max(FirstGuessSeconds, quiet + VolleySeconds);
                onTime = 2 * FirstGuessSeconds;
            }
            else
            {
                // Each volley pays for the gap before it: the mean volley over the mean gap.
                var gap = (Volleys[last].At - Volleys[from].At).TotalSeconds / (count - 1);
                rate = sum / count / Math.Max(gap, quiet);
                onTime = Math.Max(LateGaps * gap, LateSeconds);
            }

            // Late by more than its own rhythm several times over: the stream has stopped.
            return quiet > onTime ? rate * Math.Exp(-(quiet - onTime) / FadeSeconds) : rate;
        }
    }

    private sealed class Track
    {
        public readonly Flow Pvp = new(), Pve = new(), Heal = new(), Out = new(), RepsOut = new(),
                             Neut = new(), CapIn = new(), CapOut = new();
    }

    private readonly Dictionary<string, Track> _tracks = new(StringComparer.OrdinalIgnoreCase);

    public void Note(LogEvent ev, DateTime now)
    {
        switch (ev.Kind)
        {
            case EventKind.DamageIn:
            case EventKind.RemoteRepairReceived:
            case EventKind.DamageOut:
            case EventKind.RemoteRepairGiven:
            case EventKind.CapDrainedFromUs:
            case EventKind.CapTransferReceived:
            case EventKind.CapTransferGiven:
                break;
            default: return;
        }

        if (ev.Amount <= 0) return;

        if (!_tracks.TryGetValue(ev.Character, out var track))
            _tracks[ev.Character] = track = new Track();

        var flow = ev.Kind switch
        {
            EventKind.RemoteRepairReceived => track.Heal,
            EventKind.DamageOut => track.Out,
            EventKind.RemoteRepairGiven => track.RepsOut,
            EventKind.CapDrainedFromUs => track.Neut,
            EventKind.CapTransferReceived => track.CapIn,
            EventKind.CapTransferGiven => track.CapOut,
            _ => ev.FromPlayer ? track.Pvp : track.Pve,
        };
        flow.Add(now, ev.Amount);
    }

    /// <summary>The rates for a pilot at this moment. Zero across the board for a pilot nothing is happening to.</summary>
    public IncomingRates Rates(string character, DateTime now)
    {
        if (!_tracks.TryGetValue(character, out var track)) return default;

        var window = Math.Max(2, Window.TotalSeconds);
        int Of(Flow flow) => (int)Math.Round(flow.Rate(now, window));
        return new IncomingRates(Of(track.Pvp), Of(track.Pve), Of(track.Heal), Of(track.Out), Of(track.RepsOut),
                                 Of(track.Neut), Of(track.CapIn), Of(track.CapOut));
    }
}
