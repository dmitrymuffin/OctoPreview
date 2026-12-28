namespace OctoPreview.Config;

/// <summary>Saved position, size and appearance of a preview.</summary>
public sealed class PreviewPlacement
{
    /// <summary>
    /// Fields this build does not know - written by a newer one - kept as they
    /// came and written back unchanged, so running an older build does not wipe
    /// them (16.11: build 116 took every account with it). See UnknownFieldsTests.
    /// </summary>
    [System.Text.Json.Serialization.JsonExtensionData]
    public System.Collections.Generic.Dictionary<string, System.Text.Json.JsonElement>? Unknown { get; set; }

    public double Left { get; set; }
    public double Top { get; set; }

    /// <summary>
    /// Whether <see cref="Left"/> and <see cref="Top"/> mean anything.
    ///
    /// They used to be their own sentinel: a place of exactly 0,0 was read as
    /// "no place at all", because a record is created for a caption or a size
    /// long before anybody drags the window. The corner of the primary screen
    /// is a real place, though - it is where a tidy player puts the first
    /// preview - and putting one there meant it quietly stopped coming back.
    ///
    /// Configs written before this flag existed get it on load from the old
    /// rule, so nobody's layout moves because the rule improved.
    /// </summary>
    public bool Positioned { get; set; }

    public bool Visible { get; set; } = true;

    /// <summary>
    /// How wide, for the things whose width is not a function of the size dial.
    /// Only a compact list uses it: a preview's width comes from its scale, and
    /// a list is as wide as the names in it need.
    /// </summary>
    public double? Width { get; set; }

    /// <summary>Custom caption. An empty value inherits the next applicable caption.</summary>
    public string? Label { get; set; }

    public string? FrameColour { get; set; }
    public string? ActiveColour { get; set; }
    public bool OverrideAccountPosition { get; set; }
    public bool OverrideAccountScale { get; set; }

    /// <summary>Size dial for this client alone. Null follows the global scale.</summary>
    public int? Scale { get; set; }

    public PreviewPlacement Copy() => (PreviewPlacement)MemberwiseClone();
}
