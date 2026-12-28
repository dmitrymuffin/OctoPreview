using System;

namespace OctoPreview.Clients;

/// <summary>One running EVE client window.</summary>
public sealed class WindowInfo
{
    public required IntPtr Handle { get; init; }
    public required uint ProcessId { get; init; }

    /// <summary>When the client process started - this is its launch order.</summary>
    public DateTime StartedAt { get; init; } = DateTime.MaxValue;

    /// <summary>Raw window title, "EVE - Character Name".</summary>
    public string Title { get; set; } = "";

    /// <summary>Character name, empty while the client is on the character-select screen.</summary>
    public string Character { get; set; } = "";

    public override string ToString() => Character;
}
