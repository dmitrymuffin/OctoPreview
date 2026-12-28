using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;
using OctoPreview.Config;

namespace OctoPreview.Alerts;

/// <summary>One line of the column of words on a tile: what it says, the rule's colour beside it, and the ink it is written in.</summary>
public readonly record struct AlertWord(string Text, Color Bar, Color Ink);

/// <summary>One notification, alive on one tile.</summary>
public sealed class Effect
{
    /// <summary>The rule it came from. A second event of the same rule extends this one rather than starting another.</summary>
    public required string Key { get; init; }
    public required AlertLook Look { get; init; }
    public required Color Colour { get; init; }

    /// <summary>The word on the picture, when the look asks for one.</summary>
    public required string Label { get; init; }

    /// <summary>When it began, for the fixed durations: every new event moves this to now, so five seconds is five seconds since the last line.</summary>
    public DateTime StartedAt { get; set; }

    /// <summary>When the last event of this rule arrived. "While it lasts" counts from here.</summary>
    public DateTime LastSeen { get; set; }

    /// <summary>How much this outranks the others on the tile. The ring and the wash belong to the highest.</summary>
    public required int Rank { get; init; }
}

/// <summary>
/// The notifications alive on one tile, and what they add up to at a given
/// moment. Pure: it holds no window and touches no clock of its own, so the
/// arithmetic of blinking and expiry can be tested with a stopwatch of
/// numbers rather than by watching a screen.
/// </summary>
public sealed class EffectTrack
{
    /// <summary>How long a "while it lasts" notification survives its last event.</summary>
    public static readonly TimeSpan Grace = TimeSpan.FromSeconds(3);

    private readonly List<Effect> _effects = new();

    public IReadOnlyList<Effect> Effects => _effects;

    public bool Any => _effects.Count > 0;

    /// <summary>
    /// A new event of a rule: starts its notification, or keeps it going. A
    /// live one is moved forward - its clock now runs from this line, so a
    /// scram re-logged every cycle stays a scram for five seconds past the
    /// last cycle rather than going dark between two. The beat does not
    /// jump: the blink is timed by the wall clock, not by when this began.
    /// </summary>
    public void Note(string key, AlertLook look, Color colour, string label, int rank, DateTime now)
    {
        var existing = _effects.FirstOrDefault(e => e.Key == key);
        if (existing is not null && !Expired(existing, now))
        {
            existing.StartedAt = now;
            existing.LastSeen = now;
            return;
        }

        _effects.RemoveAll(e => e.Key == key);
        _effects.Add(new Effect
        {
            Key = key, Look = look, Colour = colour, Label = label, Rank = rank,
            StartedAt = now, LastSeen = now,
        });
    }

    /// <summary>Drops what has run out. Returns true when something did.</summary>
    public bool Prune(DateTime now) => _effects.RemoveAll(e => Expired(e, now)) > 0;

    public static bool Expired(Effect e, DateTime now) =>
        e.Look.WhileItLasts
            ? now >= e.LastSeen + Grace
            : now >= e.StartedAt + TimeSpan.FromMilliseconds(e.Look.DurationMs);

    /// <summary>
    /// The notification that owns the wash and the word right now: the one
    /// that outranks the rest, and among equals the newest. Not simply the
    /// newest line - under fire with a scram on, that flipped between the
    /// two on every line, and the colour and the words flickered with it.
    /// </summary>
    public Effect? Top(DateTime now) => Live(now).FirstOrDefault();

    /// <summary>Everything still on, highest rank first, newest first among equals.</summary>
    public IEnumerable<Effect> Live(DateTime now) =>
        _effects.Where(e => !Expired(e, now)).OrderByDescending(e => e.Rank).ThenByDescending(e => e.LastSeen);

    /// <summary>
    /// How lit a notification is at this moment, 0..1. Steady is always 1.
    /// Blink is on for the first half of every period and off for the second,
    /// with the edges eased over a tenth of the period each - a hard edge
    /// sampled twenty times a second lands on a different frame every cycle
    /// and reads as a stutter. Pulse is a cosine: up through the first half,
    /// down through the second, and smooth at both ends.
    /// </summary>
    public static double Phase(Effect e, DateTime now) => Phase(e.Look, now);

    /// <summary>The same, for a look alone: the rule's preview in the window beats in step with the previews.</summary>
    public static double Phase(AlertLook look, DateTime now)
    {
        // Timed by the clock on the wall, not by when the notification began:
        // every tile and every rule of the same period blinks in step, and
        // the ring changing hands between two rules does not jump the beat.
        // In integers until the last step: sixty-four trillion milliseconds do
        // not fit a double to the millisecond, and a modulo taken in doubles
        // drifted by a hundredth of a period.
        // Floored rather than trusted: an old config, or a hand-edited one,
        // can still hold the hundred milliseconds the field used to accept.
        var period = Math.Max(AlertLook.MinPeriodMs, look.PeriodMs);
        var ms = now.Ticks / TimeSpan.TicksPerMillisecond;
        var into = (ms % period) / (double)period;

        return look.Blink switch
        {
            Blink.Blink => Square(into),
            Blink.Pulse => 0.5 - 0.5 * Math.Cos(2 * Math.PI * into),
            _ => 1,
        };
    }

    /// <summary>On, off, and a short slope between: 1 on [0.05, 0.45], 0 on [0.55, 0.95].</summary>
    private static double Square(double into)
    {
        const double edge = 0.05;
        return into switch
        {
            < edge         => Smooth((into + edge) / (2 * edge)),          // coming up to on
            < 0.5 - edge   => 1,
            < 0.5 + edge   => 1 - Smooth((into - (0.5 - edge)) / (2 * edge)),
            < 1 - edge     => 0,
            _              => Smooth((into - (1 - edge)) / (2 * edge)),
        };
    }

    private static double Smooth(double x) => x <= 0 ? 0 : x >= 1 ? 1 : x * x * (3 - 2 * x);

    /// <summary>
    /// The words to put on the picture, one line each: every live notification
    /// that asked for one and has something to say, highest rank first. A flow -
    /// damage, repair - comes with no word of its own: the numbers in the corner
    /// already say it, and "PVP" under "PVP 820" is the same thing twice.
    /// </summary>
    public IReadOnlyList<AlertWord> OverlayWords(DateTime now)
    {
        var words = new List<AlertWord>();
        foreach (var e in Live(now))
        {
            if (!e.Look.Overlay) continue;

            var text = e.Look.OverlayText.Length > 0 ? e.Look.OverlayText : e.Label;
            if (text.Length == 0 || words.Any(w => w.Text == text)) continue;

            // White unless the rule chose otherwise: the rule's colour is behind
            // it - the wash - and a red word on a red wash is a rumour of a word.
            var ink = e.Look.WordColour.Length > 0 && ColourText.Parse(e.Look.WordColour) is { } chosen
                ? chosen
                : Colors.White;
            words.Add(new AlertWord(text, e.Colour, ink));
        }
        return words;
    }

    /// <summary>The same words in one line, for whoever wants them as text.</summary>
    public string OverlayText(DateTime now) => string.Join("  ", OverlayWords(now).Select(w => w.Text));

    /// <summary>
    /// The notification for the name line: the highest-ranked live one that
    /// asked to be there and has a word, and only that one. The line is
    /// eighteen pixels tall and the name on it does not move for anybody.
    /// </summary>
    public Effect? CaptionEffect(DateTime now) =>
        Live(now).FirstOrDefault(e => e.Look.Caption && e.Label.Length > 0);

    public string CaptionText(DateTime now) => CaptionEffect(now)?.Label ?? "";
}
