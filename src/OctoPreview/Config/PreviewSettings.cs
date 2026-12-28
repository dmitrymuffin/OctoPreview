using System;
using System.Text.Json.Serialization;

namespace OctoPreview.Config;

/// <summary>Which way previews that have no place of their own line up.</summary>
public enum PreviewFlow { Column, Row }

/// <summary>
/// Which part of the screen the block sits against - the way a phone lets you
/// pick where its notifications stack. Inside the block the order is always
/// reading order, left to right and top to bottom, whichever edge it hugs.
/// <see cref="Custom"/> is the middle cell: the player drags the windows where
/// they want them, each place is kept by the window's number, and any window
/// without a place of its own flows on from the first one.
/// </summary>
public enum PreviewAnchor
{
    TopLeft, TopCentre, TopRight,
    MiddleLeft, Custom, MiddleRight,
    BottomLeft, BottomCentre, BottomRight,
}

/// <summary>
/// How the frame of the client in front draws attention to itself. A still
/// frame is easy to lose in a busy fight, so the animated ones move, which the
/// eye finds on its own.
/// </summary>
public enum ActiveFrameStyle
{
    /// <summary>A plain solid frame. What the tool always did.</summary>
    Static,

    /// <summary>The frame breathes: its brightness rises and falls.</summary>
    Pulse,

    /// <summary>The frame blinks on and off.</summary>
    Blink,

    /// <summary>A dashed frame whose dashes run around the edge - the "selected" look.</summary>
    MarchingAnts,

    /// <summary>A coloured glow around the frame that pulses.</summary>
    Glow,

    /// <summary>The frame's colour flows through the spectrum, lava-lamp style. Its own colour, not the picker's.</summary>
    Rgb,
}

/// <summary>
/// When a tile shows its client's picture. Nothing is ever drawn over the
/// picture itself: the notifications, the readings and the system live on a
/// tile without one. See Preview/PictureGate.
/// </summary>
public enum PreviewPicture
{
    /// <summary>The picture, always, with nothing on it. Notifications are heard, listed and named in the name bar.</summary>
    Always,

    /// <summary>The picture, put away while a notification is on and brought back after a few quiet seconds.</summary>
    HideOnEvent,

    /// <summary>Never the picture: a tile with the name, the notifications and the readings.</summary>
    Never,
}

public sealed class PreviewSettings
{
    /// <summary>
    /// Fields this build does not know - written by a newer one - kept as they
    /// came and written back unchanged, so running an older build does not wipe
    /// them (16.11: build 116 took every account with it). See UnknownFieldsTests.
    /// </summary>
    [System.Text.Json.Serialization.JsonExtensionData]
    public System.Collections.Generic.Dictionary<string, System.Text.Json.JsonElement>? Unknown { get; set; }

    public const int MinScale = 1;
    public const int MaxScale = 100;

    private const double NarrowestPreview = 80;
    private const double WidestPreview = 960;

    /// <summary>
    /// Size of every preview on a 1-100 dial. Only the width is stored: height
    /// follows the client's real aspect ratio, so a preview is never stretched.
    /// </summary>
    public int Scale { get; set; } = 15;

    /// <summary>The dial that gives a preview this width, or the nearest it can: the inverse of <see cref="WidthForScale"/>.</summary>
    public static int ScaleForWidth(double width)
    {
        var t = (width - NarrowestPreview) / (WidestPreview - NarrowestPreview);
        return Math.Clamp((int)Math.Round(MinScale + t * (MaxScale - MinScale)), MinScale, MaxScale);
    }

    /// <summary>Maps the 1-100 dial onto an actual preview width in DIPs.</summary>
    public static double WidthForScale(int scale)
    {
        var clamped = Math.Clamp(scale, MinScale, MaxScale);
        var t = (clamped - MinScale) / (double)(MaxScale - MinScale);
        return NarrowestPreview + t * (WidestPreview - NarrowestPreview);
    }

    /// <summary>
    /// How big the mirror is that a line of a compact list opens under the
    /// pointer, on the same 1-100 dial as the previews.
    ///
    /// Its own number rather than the preview size: the whole point of the
    /// list is that the previews are away, and what you want to see for two
    /// seconds while your hand is on the line is usually larger than what you
    /// would keep on screen all evening.
    /// </summary>
    public int PeekScale { get; set; } = 70;

    public byte Opacity { get; set; } = 204;   // 80% on the 0-100 dial

    /// <summary>What a preview's backdrop is before anyone chose: none at all. #00000000 is no backdrop.</summary>
    public const string DefaultBackground = "#00000000";

    /// <summary>What the frame of the client in front is before anyone chose: bright white.</summary>
    public const string DefaultActive = "#FFFFFFFF";

    /// <summary>
    /// The backdrop of every preview, as #AARRGGBB: the band around the picture
    /// and whatever shows under it. Always set - a config that arrives without
    /// one gets <see cref="DefaultBackground"/> on load, so there is no hidden
    /// constant behind "default". #00000000 means no backdrop at all.
    /// </summary>
    public string FrameColour { get; set; } = DefaultBackground;

    /// <summary>
    /// The frame of the client in front, as #AARRGGBB. Same rules as
    /// <see cref="FrameColour"/>: always set, transparent means none.
    /// </summary>
    public string ActiveColour { get; set; } = DefaultActive;

    /// <summary>
    /// How the active frame draws attention. A plain still frame by default
    /// (owner, 28.12, for the first release: nothing moves until the player
    /// asks for it). It was Pulse before; the moving styles are a pick away.
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public ActiveFrameStyle ActiveStyle { get; set; } = ActiveFrameStyle.Static;

    /// <summary>How fast the active frame animates, on a 1-100 dial. Ignored by the still style.</summary>
    public int ActiveSpeed { get; set; } = 50;

    /// <summary>How thick the active frame is, in pixels. Drawn on its own layer, so it can be as thick as the player likes without disturbing the mirror.</summary>
    public int ActiveThickness { get; set; } = 3;

    /// <summary>
    /// The detached always-on-top preview windows - the previews used in game.
    /// On by default, so they are up the moment the tool starts and the global
    /// button reads "hide"; turning it off falls back to the in-app grid.
    /// </summary>
    public bool FloatingPreviews { get; set; } = true;

    /// <summary>
    /// Whether the crop overlays are on screen.
    ///
    /// Separate from <see cref="FloatingPreviews"/> because the two answer
    /// different questions: a preview is for a window you are not looking at,
    /// and a crop is a piece of one window kept in the corner of your eye.
    /// Wanting one without the other is the ordinary case, and until there was
    /// a switch the only way to put the crops away was to untick them one at a
    /// time and tick them all back afterwards.
    /// </summary>
    public bool CropsVisible { get; set; } = true;

    /// <summary>
    /// Hide a client's own preview while that client is the active window.
    /// Off means every preview stays put, so switching does not make one vanish
    /// and shuffle the rest.
    /// </summary>
    public bool HideActiveClientThumbnail { get; set; }

    /// <summary>
    /// Hide every preview while the player is not in EVE at all - another app in
    /// front, or all clients minimised. This tool's own windows do not count as
    /// leaving EVE, otherwise the previews would disappear the moment you came
    /// here to configure them.
    /// </summary>
    public bool HideWhenEveInactive { get; set; } = true;

    /// <summary>
    /// The same two questions, asked separately for the crops. They used to
    /// follow the previews' answer to the second one, silently, which is how a
    /// minimised game made every crop vanish with nothing in the settings to
    /// say why. Both off by default: a crop stays where it was put until the
    /// player says otherwise.
    /// </summary>
    public bool HideCropsOfActiveClient { get; set; }

    public bool HideCropsWhenEveInactive { get; set; }

    /// <summary>Read once from a config of build 10-14 and folded into <see cref="AppConfig.Readings"/>.</summary>
    public bool TintByDamage { get; set; }

    public bool TintByHeal { get; set; }

    /// <summary>Mirror only the client area, dropping the title bar and borders.</summary>
    public bool ClientAreaOnly { get; set; } = true;

    /// <summary>Click a thumbnail to switch to that client.</summary>
    public bool ClickToSwitch { get; set; } = true;

    /// <summary>When false the thumbnails cannot be dragged and ignore the mouse entirely.</summary>
    public bool Unlocked { get; set; } = true;

    /// <summary>
    /// How a pilot out of the rotation is marked: fainter, crossed, the name
    /// struck through - any of the three, all of them, or none (testers, 16.12).
    /// As it always was until somebody chooses: fainter by half, and crossed.
    /// The same in the previews and in the compact lists.
    /// </summary>
    public bool SkipFade { get; set; } = true;

    /// <summary>What is left of a faded one, in percent of how solid it would be.</summary>
    public int SkipOpacity { get; set; } = 50;

    public const int SkipOpacityMin = 10, SkipOpacityMax = 90;

    public bool SkipCross { get; set; } = true;

    public bool SkipStrike { get; set; }

    /// <summary>Whether a gesture can drop a pilot out of the rotation.</summary>
    public bool SkipGestureEnabled { get; set; } = true;

    /// <summary>
    /// The gesture that does it, as gesture text.
    ///
    /// A mouse gesture works only on the preview under the pointer and is never
    /// hooked globally - swallowing Shift+LMB across the whole desktop is not a
    /// trade worth making. A keyboard gesture is global and drops whoever is in
    /// front, which is the case where there is no preview to aim at anyway.
    /// </summary>
    public string SkipGesture { get; set; } = "Mouse3";

    /// <summary>
    /// The gesture that puts the pilot under the pointer into the hot group, or
    /// takes them out again.
    ///
    /// Shift and the left button by default: the left button alone already means
    /// "switch to this client", so the hot group borrows the same aim with a
    /// modifier rather than asking for a button not every mouse has.
    /// </summary>
    public bool HotGestureEnabled { get; set; } = true;

    public string HotGesture { get; set; } = "Shift+Mouse1";

    /// <summary>
    /// A key that pauses every other hotkey of the program and brings them back
    /// on the next press - for typing in chat, or for a game that wants the
    /// same keys for a while (owner 20.11). Off until switched on: a key that
    /// silently turns the rest off is not something to find by accident. The
    /// pause itself is not saved; the program always starts with its keys on.
    /// </summary>
    public bool PauseKeysEnabled { get; set; }

    /// <summary>Pause / Break by default: nothing in EVE uses it, and its name says what it does.</summary>
    public string PauseKeysGesture { get; set; } = "Pause";

    /// <summary>
    /// Rotation over the clients nobody has logged into yet. They have no name to
    /// file a group under, so the login screens get a pair of keys of their own -
    /// which is how a row of accounts gets logged in without aiming a mouse.
    /// </summary>
    public string? BlankNext { get; set; }
    public string? BlankPrevious { get; set; }

    /// <summary>
    /// Where a preview goes before it has a place of its own: a login screen, or a
    /// pilot nobody has arranged yet. Direction and corner, like a phone's
    /// notification stack. Dragging a preview takes it out of the stack for good.
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public PreviewFlow NewPreviewFlow { get; set; } = PreviewFlow.Row;

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public PreviewAnchor NewPreviewAnchor { get; set; } = PreviewAnchor.TopCentre;

    /// <summary>
    /// How solid the preview of a pilot sitting out stays, in percent. Fading is
    /// the whole point: the rotation should be readable at a glance.
    /// </summary>


    public bool ShowLabels { get; set; } = true;

    /// <summary>
    /// Previews with rounded corners, the way Windows 11 rounds its own windows
    /// and the program rounds its blocks. Windows 10 keeps them square whatever
    /// this says. On by default: the owner chose it on 20.11.
    /// </summary>
    public bool RoundCorners { get; set; } = true;

    /// <summary>When the client's picture is on the tile; see <see cref="PreviewPicture"/>.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public PreviewPicture Picture { get; set; } = PreviewPicture.HideOnEvent;

    /// <summary>
    /// How many seconds after the last line of a notification the picture may
    /// come back - and it waits for the notification itself to be over too.
    /// Never under two (see PictureGate): a picture that came back between
    /// volleys would flash the tile on and off all fight.
    /// </summary>
    public int PictureReturnSeconds { get; set; } = 4;
}
