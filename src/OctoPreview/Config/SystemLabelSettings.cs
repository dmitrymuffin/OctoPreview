using System.Text.Json.Serialization;

namespace OctoPreview.Config;

/// <summary>When the system label is on screen.</summary>
public enum SystemLabelWhen
{
    /// <summary>Always, while the pilot's system is known.</summary>
    Always,

    /// <summary>Only for a while after they change system, then it fades out.</summary>
    AfterJump,
}

/// <summary>
/// The solar system a pilot is in, shown on the preview and the compact line.
/// Which surfaces it appears on is the player's to pick, the same way the
/// readings are; it can be shown always or only for a beat after a jump, and
/// stood down while an alert is lighting the same spot.
/// </summary>
public sealed class SystemLabelSettings
{
    /// <summary>
    /// Fields this build does not know - written by a newer one - kept as they
    /// came and written back unchanged, so running an older build does not wipe
    /// them (16.11: build 116 took every account with it). See UnknownFieldsTests.
    /// </summary>
    [System.Text.Json.Serialization.JsonExtensionData]
    public System.Collections.Generic.Dictionary<string, System.Text.Json.JsonElement>? Unknown { get; set; }

    public bool Show { get; set; } = true;

    // --- where ---
    // Three surfaces, all wired: the label on the picture, the name line under it,
    // and the compact line. The picture and the compact line are on by default -
    // the two places a system reads at a glance - and the name line is left off so
    // it does not double up with the picture; the player turns on whichever they want.
    public bool OnTile { get; set; } = true;
    public bool InCaption { get; set; }
    public bool OnCompact { get; set; } = true;

    // --- when ---
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public SystemLabelWhen When { get; set; } = SystemLabelWhen.Always;

    /// <summary>For the after-a-jump mode: how long the system stays up before it fades.</summary>
    public int Seconds { get; set; } = 8;

    /// <summary>Hide the system while an alert is on the same tile or line, so the two do not fight.</summary>
    public bool HideOnAlert { get; set; } = true;
}
