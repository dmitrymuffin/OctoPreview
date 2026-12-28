namespace OctoPreview.Config;

/// <summary>
/// A cropped rectangle of one client, pinned on top of everything.
/// Source coordinates are in the source window's own pixels.
/// </summary>
public sealed class PinnedRegion
{
    /// <summary>
    /// Fields this build does not know - written by a newer one - kept as they
    /// came and written back unchanged, so running an older build does not wipe
    /// them (16.11: build 116 took every account with it). See UnknownFieldsTests.
    /// </summary>
    [System.Text.Json.Serialization.JsonExtensionData]
    public System.Collections.Generic.Dictionary<string, System.Text.Json.JsonElement>? Unknown { get; set; }

    public string Name { get; set; } = "Region";
    public string Character { get; set; } = "";

    /// <summary>
    /// Caption drawn under the crop. Empty means no strip at all - a crop of a
    /// capacitor gauge does not need a label, and one of four identical local
    /// windows needs nothing else.
    /// </summary>
    public string Label { get; set; } = "";

    public int SourceLeft { get; set; }
    public int SourceTop { get; set; }
    public int SourceWidth { get; set; } = 300;
    public int SourceHeight { get; set; } = 200;

    /// <summary>Destination in virtual-desktop coordinates, so any monitor works.</summary>
    public double Left { get; set; } = 100;
    public double Top { get; set; } = 100;
    public double Width { get; set; } = 300;
    public double Height { get; set; } = 200;

    public byte Opacity { get; set; } = 255;

    /// <summary>
    /// Whether the mouse passes straight through the crop to whatever is behind it.
    ///
    /// Off by default, and that is the fix for "it cannot be moved": a click-through
    /// window is WS_EX_TRANSPARENT and receives no mouse input at all, so there is
    /// nothing left to drag it by. Switch it on once the crop is where it belongs.
    /// </summary>
    public bool ClickThrough { get; set; }

    /// <summary>
    /// Whether a left click on the crop brings its client to the front, the way
    /// a click on a preview does - a crop as a small extra preview of the pilot.
    /// It only switches: the click is not passed on into the game. Cannot be on
    /// with <see cref="ClickThrough"/>, which gives the crop no mouse at all;
    /// the settings refuse the second while the first is on.
    /// </summary>
    public bool ClickToSwitch { get; set; }

    /// <summary>
    /// Whether the crop shows its pilot's notifications the way the pilot's
    /// preview does - the wash and the stack of words, by the same rules, on the
    /// same beat. For a crop of the overview on a second screen: the decloak is
    /// seen where the eye already is.
    /// </summary>
    public bool ShowAlerts { get; set; }

    public bool Enabled { get; set; } = true;

    public PinnedRegion Copy() => (PinnedRegion)MemberwiseClone();
}
