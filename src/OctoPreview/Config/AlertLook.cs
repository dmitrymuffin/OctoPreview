using System.Text.Json.Serialization;

namespace OctoPreview.Config;

/// <summary>How a notification moves, if it moves.</summary>
public enum Blink
{
    /// <summary>Lit for the whole duration.</summary>
    Steady,

    /// <summary>On and off, hard, every period.</summary>
    Blink,

    /// <summary>Breathing: up and down through the period.</summary>
    Pulse,
}

/// <summary>
/// What a rule does to the preview when it fires. Channels, each its own
/// switch: a wash over the picture, a word on top of it, the name line under
/// it, and the pilot's line in a compact list. Plus how it moves and how long
/// it stays - a number of seconds, or for as long as the lines keep coming.
///
/// The ring around the tile is not one of them, and that is deliberate. It
/// used to be: a notification recoloured the ring, and with five clients
/// scrammed at once every tile wore the same red frame - the one mark that
/// says which client is in front was gone exactly when it mattered. The ring
/// belongs to the active client and nothing else draws on it.
/// </summary>
public sealed class AlertLook
{
    /// <summary>
    /// Fields this build does not know - written by a newer one - kept as they
    /// came and written back unchanged, so running an older build does not wipe
    /// them (16.11: build 116 took every account with it). See UnknownFieldsTests.
    /// </summary>
    [System.Text.Json.Serialization.JsonExtensionData]
    public System.Collections.Generic.Dictionary<string, System.Text.Json.JsonElement>? Unknown { get; set; }


    /// <summary>A wash over the picture, in the rule's colour, at <see cref="FillStrength"/>.</summary>
    public bool Fill { get; set; }

    /// <summary>How solid the wash is, in percent. Fifty already hides most of a grid.</summary>
    public int FillStrength { get; set; } = 40;

    /// <summary>Where the word sits on the picture.</summary>
    public enum WordPlace
    {
        /// <summary>Across the middle, over the ship. Loudest, and in the way.</summary>
        Centre,

        /// <summary>Along the top, over the sky. Out of the way of the grid.</summary>
        Top,

        /// <summary>Along the bottom, above the name strip.</summary>
        Bottom,
    }

    /// <summary>A word over the picture: "SCRAM", "PVP". Empty text means the rule's own word.</summary>
    public bool Overlay { get; set; }

    public string OverlayText { get; set; } = "";

    /// <summary>
    /// How big the word is, per cent of what fits the tile.
    ///
    /// Per cent rather than a point size: previews are anything from 160 to 600
    /// pixels wide and one number in points would be a title on the small ones
    /// and a footnote on the large. A hundred is the size the tool chose by
    /// itself before anybody could argue with it.
    /// </summary>
    public int WordScale { get; set; } = 100;

    /// <summary>
    /// Where it sits. The middle is loudest and covers the ship; the top sits
    /// over the sky, where nothing is usually happening.
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public WordPlace WordAt { get; set; } = WordPlace.Centre;

    /// <summary>
    /// The word's own colour, "#RRGGBB". Empty means white, as before.
    ///
    /// Its own rather than the rule's, because the rule's colour is behind it:
    /// a red word on a red wash is a rumour of a word. White on anything is
    /// the safe default, and somebody who wants a yellow SCRAM on a red tile
    /// can have one.
    /// </summary>
    public string WordColour { get; set; } = "";

    /// <summary>The rule's colour, "#RRGGBB". Empty means the built-in colour of its kind.</summary>
    public string Colour { get; set; } = "";

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public Blink Blink { get; set; } = Blink.Steady;

    /// <summary>
    /// The shortest blink anybody may ask for, in milliseconds.
    ///
    /// The field used to accept a hundred, which is ten flashes a second, on a
    /// window that can be the whole picture filled with colour and on a dozen
    /// tiles at once. That is inside the range that provokes photosensitive
    /// seizures, and the guidance everyone else follows - broadcast rules, the
    /// web accessibility ones - is not more than three flashes a second. Five
    /// hundred is two, and it is what the presets already used.
    /// </summary>
    public const int MinPeriodMs = 500;

    /// <summary>One on-and-off, or one breath, in milliseconds. Never faster than <see cref="MinPeriodMs"/>.</summary>
    public int PeriodMs { get; set; } = MinPeriodMs;

    /// <summary>
    /// How long it stays, in milliseconds. Zero means "while it lasts": the
    /// notification holds for as long as the lines keep arriving and goes out
    /// a few seconds after the last one - a scram that is still on you is
    /// still an alert, and a rat that stopped shooting is not.
    /// </summary>
    public int DurationMs { get; set; } = 3000;

    [JsonIgnore]
    public bool WhileItLasts => DurationMs <= 0;

    /// <summary>
    /// Which rules may hold "while it lasts": the ones whose event is a flow
    /// of lines rather than a moment - damage coming in, repair coming in.
    /// A decloak happens once; "while it lasts" on it would mean three
    /// seconds and a lie about what the switch does.
    ///
    /// And the window not shooting, which the fire watch raises every second
    /// for as long as it holds. It was left off this list, so every load of a
    /// file turned its "while it lasts" into five seconds, and the word stood
    /// on the tile after the guns were back.
    /// </summary>
    public static bool CanLast(string kind) =>
        string.Equals(kind, "DamageInPvp", System.StringComparison.OrdinalIgnoreCase)
        || string.Equals(kind, "DamageInPve", System.StringComparison.OrdinalIgnoreCase)
        || string.Equals(kind, "RemoteRepairReceived", System.StringComparison.OrdinalIgnoreCase)
        || string.Equals(kind, "CapTransferReceived", System.StringComparison.OrdinalIgnoreCase)
        || string.Equals(kind, "NotShooting", System.StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether the event is written into the name line while it is on. Off unless asked: the name strip flickered with it.</summary>
    public bool Caption { get; set; }

    /// <summary>
    /// Whether it lights the pilot's line in a compact list.
    ///
    /// The fifth place a notification can appear, and the one that did not
    /// exist when the other four were written. A group shown as a list has no
    /// picture to put a wash or a word on, so a rule that lives entirely on the
    /// tile - a quiet tint for incoming repairs, say - would have nowhere to go
    /// there, and the line would be the only place it could shout from. On by
    /// default: a list is instead of the previews, so anything that would have
    /// been seen on a tile should be seen on a line.
    /// </summary>
    public bool Row { get; set; } = true;
}
