using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;
using System.Windows.Threading;
using OctoPreview.Alerts;
using OctoPreview.Config;

namespace OctoPreview.Preview;

/// <summary>
/// How a notification lights a tile: the pulse that runs while anything is
/// lit, and the ring, wash and word it paints at that moment's phase.
/// </summary>
public sealed partial class PreviewManager
{
    /// <summary>
    /// Briefly outlines the preview of whoever this alert is about. Looked up by
    /// pilot, because that is all a log line knows.
    /// </summary>
    public void Notify(string character, string key, AlertLook look, Color colour, string label, int rank)
    {
        var tile = _tiles.Values.FirstOrDefault(
            t => t.Character.Equals(character, StringComparison.OrdinalIgnoreCase));

        // Where it went: a tile, a line, the crops of that window - or nowhere,
        // which is the answer to "the notification did not show".
        var crops = tile is null ? 0 : _pinned.Count(p => p.Region.ShowAlerts && p.Window.Source == tile.Handle);
        if (Diagnostics.DevLog.Enabled)
            Diagnostics.DevLog.Note("alert", $"{character} {key} '{label}' -> " +
                (tile is not null ? $"tile {Diagnostics.WindowFacts.Hex(tile.Handle)} ({(tile.Thumb.IsVisible ? "shown" : "hidden")}), crops {crops}"
                 : InCompactList(character) ? "compact line"
                 : "nowhere: no tile and no line for this pilot"));

        if (tile is null)
        {
            // Nobody's tile - but they may be a line in a compact list, which
            // shows the same notification as a colour on the line.
            NoteForList(character, key, look, colour, label, rank);
            return;
        }

        tile.Effects.Note(key, look, colour, label, rank, DateTime.UtcNow);

        // The next frame paints it, at most fifty milliseconds away. Painting
        // here as well, on every line of a volley, was a second clock fighting
        // the first - the stutter under fire.
        if (!_pulse.IsEnabled) _pulse.Start();
    }

    /// <summary>
    /// Twenty times a second while anything is lit: the ring, the wash and the
    /// word on every tile with a live notification, at that moment's phase.
    /// Keeps beating while a picture waits to come back, then stops itself, so
    /// a quiet desk costs nothing.
    /// </summary>
    private readonly DispatcherTimer _pulse;

    private void Animate()
    {
        var now = DateTime.UtcNow;
        var anyLeft = false;

        // The lines first: they carry notifications for pilots who have no tile,
        // and they are painted on the same beat so a list and a preview of the
        // same rule blink together.
        foreach (var track in _listEffects.Values)
        {
            track.Prune(now);
            if (track.Any) anyLeft = true;
        }

        PaintCompactLists(now);

        foreach (var tile in _tiles.Values)
        {
            var effects = tile.Effects;
            if (!effects.Any)
            {
                // Out already, the picture still waiting out its quiet: it comes
                // back on this beat, not on the next second's tick - which made
                // the return up to a second later than the quiet asked for.
                // Painted as the tick paints it, so the readings' wash is not
                // wiped twenty times a second and put back once.
                if (tile.Gate.Returning)
                {
                    if (PlainNow(tile, now)) PaintReading(tile);
                    if (tile.Gate.Returning) anyLeft = true;
                }
                continue;
            }

            effects.Prune(now);
            if (!effects.Any)
            {
                if (Diagnostics.DevLog.Enabled) Diagnostics.DevLog.Note("alert", $"{tile.Character} tile quiet again");

                // Out: the alert's wash and word give way to what the tick last
                // read - the corner, the shape and the readings' own wash, the
                // same as the tick paints, so the two do not take turns. The
                // ring was never touched.
                // The picture may stay away a little longer (PictureGate): until
                // the quiet since the last line has lasted. The pulse keeps
                // beating till then, and brings it back on the beat.
                if (PlainNow(tile, now)) PaintReading(tile);
                if (tile.Gate.Returning) anyLeft = true;
                PaintCaptionAlert(tile, now);
                continue;
            }

            anyLeft = true;

            // The name bar is not the picture: its word is said either way. The
            // rest waits for the picture to be away - the pulse keeps running
            // through the fade, so it is painted on the frame the fade ends.
            if (!PlainNow(tile, now))
            {
                PaintCaptionAlert(tile, now);
                continue;
            }
            tile.Clean = false;
            var top = effects.Top(now)!;
            var phase = EffectTrack.Phase(top, now);

            var words = effects.OverlayWords(now);
            var strength = top.Look.Fill ? top.Look.FillStrength / 100.0 * phase : 0;
            var corner = tile.Readings;

            if (strength > 0 || words.Count > 0)
            {
                // The shape of the column first, then the words: on the frame
                // they appear, they are already the size the rule asked for
                // rather than the default for one tick.
                tile.Thumb.StyleWord(top.Look.WordScale, top.Look.WordAt);
                tile.Thumb.SetOverlay(top.Colour, strength, words, corner, tile.Meter);
            }
            else
                tile.Thumb.SetOverlay(null, 0, null, corner, tile.Meter);

            PaintCaptionAlert(tile, now);
        }

        PaintCrops(now);

        if (!anyLeft) _pulse.Stop();
    }

    /// <summary>The crops whose overlay is lit right now, so a crop is cleared once when it goes out and not every frame.</summary>
    private readonly HashSet<ThumbnailWindow> _litCrops = new();

    /// <summary>
    /// The crops that asked for their pilot's notifications: the same track the
    /// pilot's preview - or line - is lit from, painted the same way on the same
    /// beat. No readings and no meter: a crop is a piece of the game's screen,
    /// and numbers in its corner would sit on whatever it was cropped to show.
    /// </summary>
    private void PaintCrops(DateTime now)
    {
        foreach (var (region, window) in _pinned)
        {
            var effects = region.ShowAlerts ? Effects(window.Source) : null;
            var top = effects?.Top(now);

            if (top is null)
            {
                if (_litCrops.Remove(window))
                {
                    window.SetOverlay(null, 0, null);
                    Diagnostics.DevLog.Note("crop", $"'{region.Name}' quiet again");
                }
                continue;
            }

            var strength = top.Look.Fill ? top.Look.FillStrength / 100.0 * EffectTrack.Phase(top, now) : 0;
            window.StyleWord(top.Look.WordScale, top.Look.WordAt);
            window.SetOverlay(top.Colour, strength, effects!.OverlayWords(now));
            if (_litCrops.Add(window)) Diagnostics.DevLog.Note("crop", $"'{region.Name}' lit: {top.Key} '{top.Label}'");
        }
    }

    /// <summary>
    /// The notification's word on the name line: the top one that asked to be
    /// there, laid over the right end of the strip. The name under it is not
    /// rewritten, so it neither moves nor blinks.
    /// </summary>
    private static void PaintCaptionAlert(Tile tile, DateTime now)
    {
        var said = tile.Effects.CaptionEffect(now);
        tile.Thumb.SetCaptionAlert(said?.Label, said?.Colour ?? default);
    }
}
