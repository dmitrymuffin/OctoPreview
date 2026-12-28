using System;
using OctoPreview.Config;

namespace OctoPreview.Preview;

/// <summary>
/// Whether a tile shows its client's picture right now, or stands as a plain
/// tile with the name and the notifications on it.
///
/// No event is ever drawn over a client's picture: CCP allows a full, unchanged
/// preview, and a tile with no picture at all is the tool's own window. So a
/// notification either lives on a tile that never shows the picture, or puts the
/// picture away for as long as it lasts. The name and the system are not events
/// and stand over the picture as they are.
///
/// Putting it away must not turn into a strobe. A fight is a stream of lines,
/// and a picture that came back between every two of them would flash the whole
/// tile on and off. So it goes at the first event and comes back once the
/// notification is over and <c>returnAfter</c> has passed since the last line
/// that lit it - whichever is later.
///
/// The quiet is counted from the event, not from the moment the notification
/// went out. Counted from the end, the two added up: a ten-second decloak kept
/// the picture away for fourteen, and the owner's own log measured a median of
/// 14.7 s. Counted from the event, a long notification costs its own length and
/// nothing more, and a stream of lines still keeps the picture away throughout.
///
/// Unless the stream is thinner than the quiet. Rats shoot in volleys, often
/// more than four seconds apart, and the picture came back between every two
/// of them: the meter and the numbers on the tile went with it and came back on
/// the next volley - "the DPS meters flicker like crazy" (owner, 06.12). So an
/// absence that has begun is also held while the readings on the tile still
/// have something to show (<see cref="ReadingHolds"/>): the picture returns
/// when the meter has wound down, not between two volleys. The readings never
/// put the picture away by themselves - only a notification does - and they
/// hold it no longer than <see cref="LongestReturn"/> past the last line.
/// </summary>
public sealed class PictureGate
{
    /// <summary>Less quiet than this and the picture would come and go with every volley.</summary>
    public static readonly TimeSpan ShortestReturn = TimeSpan.FromSeconds(2);

    public static readonly TimeSpan LongestReturn = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Below this share of the full-scale figure the meter is an empty bar: the
    /// readings stop holding the picture there rather than at the last stray
    /// "1/s" of a reading that is winding down.
    /// </summary>
    public const double HoldShare = 0.01;

    /// <summary>
    /// Whether what is coming in - damage and repair per second, as the tile
    /// shows them - still has something to show on a meter whose full bar is
    /// <paramref name="fullScale"/>. Pure.
    /// </summary>
    public static bool ReadingHolds(int incomingPerSecond, int fullScale) =>
        incomingPerSecond > 0 && incomingPerSecond >= Math.Max(1.0, fullScale * HoldShare);

    private bool _hidden;
    private DateTime _lastEvent;

    /// <summary>The last answer was "away" only because the readings were still holding it - for the log.</summary>
    public bool Held { get; private set; }

    /// <summary>
    /// Nothing is lit any more, but the picture is still away, waiting out its
    /// quiet: whoever keeps time should keep asking, so it comes back when the
    /// quiet is over rather than at the next slow tick.
    /// </summary>
    public bool Returning { get; private set; }

    /// <param name="lit">Something that wants the tile is lit this moment.</param>
    /// <param name="lastEvent">
    /// When the newest line behind what is lit arrived. Null counts this moment,
    /// as if a line had just come in.
    /// </param>
    /// <param name="held">
    /// The readings on the tile still have something to show. Keeps an absence
    /// that has begun going, up to <see cref="LongestReturn"/> past the last
    /// line; never begins one.
    /// </param>
    /// <returns>True while the picture is to be away.</returns>
    public bool Hidden(PreviewPicture mode, bool lit, DateTime now, TimeSpan returnAfter, DateTime? lastEvent = null,
                       bool held = false)
    {
        Returning = false;
        Held = false;
        switch (mode)
        {
            case PreviewPicture.Always: _hidden = false; return false;
            case PreviewPicture.Never: _hidden = true; return true;
        }

        if (lit)
        {
            var at = lastEvent ?? now;
            if (!_hidden || at > _lastEvent) _lastEvent = at;
            _hidden = true;
            return true;
        }

        var wait = returnAfter < ShortestReturn ? ShortestReturn : returnAfter > LongestReturn ? LongestReturn : returnAfter;
        if (_hidden && now - _lastEvent < wait)
        {
            Returning = true;
            return true;
        }

        if (_hidden && held && now - _lastEvent < LongestReturn)
        {
            Returning = true;
            Held = true;
            return true;
        }

        _hidden = false;
        return false;
    }
}
