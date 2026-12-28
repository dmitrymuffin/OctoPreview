using System;

namespace OctoPreview.Config;

/// <summary>The last pilot seen in one client process.</summary>
public sealed class ClientMemory
{
    /// <summary>
    /// Fields this build does not know - written by a newer one - kept as they
    /// came and written back unchanged, so running an older build does not wipe
    /// them (16.11: build 116 took every account with it). See UnknownFieldsTests.
    /// </summary>
    [System.Text.Json.Serialization.JsonExtensionData]
    public System.Collections.Generic.Dictionary<string, System.Text.Json.JsonElement>? Unknown { get; set; }

    public uint ProcessId { get; set; }

    /// <summary>Guards against a recycled process id pointing at the wrong client.</summary>
    public DateTime StartedAt { get; set; }

    public string Character { get; set; } = "";
}
