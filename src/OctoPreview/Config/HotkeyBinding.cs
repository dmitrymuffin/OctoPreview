namespace OctoPreview.Config;

/// <summary>One of the tool's own actions and the gesture that fires it.</summary>
public sealed class HotkeyBinding
{
    /// <summary>
    /// Fields this build does not know - written by a newer one - kept as they
    /// came and written back unchanged, so running an older build does not wipe
    /// them (16.11: build 116 took every account with it). See UnknownFieldsTests.
    /// </summary>
    [System.Text.Json.Serialization.JsonExtensionData]
    public System.Collections.Generic.Dictionary<string, System.Text.Json.JsonElement>? Unknown { get; set; }

    public string Action { get; set; } = "";
    public string Gesture { get; set; } = "";
}
