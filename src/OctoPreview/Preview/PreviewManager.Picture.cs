using System;
using System.Linq;
using OctoPreview.Config;

namespace OctoPreview.Preview;

/// <summary>
/// The picture on a tile, there or away. No notification is drawn over a
/// client's picture: the notifications and the readings are painted only on a
/// plain tile - one that never shows the picture, or one whose picture a
/// notification has put away for a while. See <see cref="PictureGate"/>. The
/// system is not one of them: like the name, it says who and where, not what
/// happened, and stands over the picture too.
/// </summary>
public sealed partial class PreviewManager
{
    /// <summary>
    /// Whether this tile is plain right now - its picture away, so whatever it
    /// says can be drawn. Decides the picture as it goes: puts it away when a
    /// notification wants the tile, and brings it back once the notification is
    /// over and the quiet since its last line has lasted, having first cleared
    /// everything that was drawn.
    /// </summary>
    private bool PlainNow(Tile tile, DateTime now)
    {
        var settings = _config.Preview;

        // Only what draws on the tile asks for it: a word or a wash. A rule that
        // only names itself in the name bar or on a list line leaves the picture be.
        var drawing = tile.Effects.Live(now).Where(e => e.Look.Fill || e.Look.Overlay).ToList();
        var lit = drawing.Count > 0;
        // The quiet runs from the newest line behind what is lit, not from when
        // it goes out: see PictureGate.
        DateTime? lastEvent = lit ? drawing.Max(e => e.LastSeen) : null;

        // Between two volleys the readings still have something to say: they
        // hold an absence that has begun, so the meter is not cut off and put
        // back with every volley. See PictureGate.
        var held = !lit && settings.Picture == PreviewPicture.HideOnEvent && ReadingHolds(tile, now);
        var wasHeld = tile.Gate.Held;
        var away = tile.Gate.Hidden(settings.Picture, lit, now, TimeSpan.FromSeconds(settings.PictureReturnSeconds), lastEvent, held);
        if (tile.Gate.Held != wasHeld && Diagnostics.DevLog.Enabled)
            Diagnostics.DevLog.Note("tile", $"{tile.Character}: picture {(tile.Gate.Held ? "held away by the readings" : "no longer held by the readings")}");

        if (away)
        {
            tile.Thumb.SetPicture(false, instantly: settings.Picture == PreviewPicture.Never);
            return tile.Thumb.PictureGone;
        }

        Clear(tile);
        tile.Thumb.SetPicture(true);
        return false;
    }

    /// <summary>A pilot's tile window - for a test to look at what the player would see.</summary>
    internal ThumbnailWindow? TileOf(string character) =>
        _tiles.Values.FirstOrDefault(t => t.Character.Equals(character, StringComparison.OrdinalIgnoreCase))?.Thumb;

    /// <summary>Takes the notifications and the readings off the tile, once, before its picture comes back; the system stays.</summary>
    private static void Clear(Tile tile)
    {
        if (tile.Clean) return;
        tile.Thumb.SetOverlay(null, 0, null);
        tile.Clean = true;
    }
}
