using System;
using System.Collections.Generic;
using System.Linq;

namespace OctoPreview.Config;

/// <summary>
/// A named setup: where the previews sit, how big and how solid they are, which
/// crops are up, and which rotations answer to their hotkeys.
///
/// Groups are deliberately NOT owned by a profile. They stay in one list for the
/// whole tool and a profile only says which of them it uses, so fixing the DPS
/// rotation once fixes it everywhere it is used - rather than in every profile
/// that happens to keep a copy of it.
/// </summary>
public sealed class Profile
{
    /// <summary>
    /// Fields this build does not know - written by a newer one - kept as they
    /// came and written back unchanged, so running an older build does not wipe
    /// them (16.11: build 116 took every account with it). See UnknownFieldsTests.
    /// </summary>
    [System.Text.Json.Serialization.JsonExtensionData]
    public System.Collections.Generic.Dictionary<string, System.Text.Json.JsonElement>? Unknown { get; set; }

    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = "Profile";

    /// <summary>Where each pilot's preview sits, and how big and how labelled.</summary>
    public Dictionary<string, PreviewPlacement> Placements { get; set; } = new();

    /// <summary>Shared preview positions and sizes, keyed by account.</summary>
    public Dictionary<string, PreviewPlacement> AccountPlacements { get; set; } = new();

    /// <summary>
    /// Where the nameless windows sit when the stack is in its custom position,
    /// keyed by the window's number in launch order - the only identity a login
    /// screen has. "1" doubles as the base the rest flow on from.
    /// </summary>
    public Dictionary<string, PreviewPlacement> BlankPlacements { get; set; } = new();

    /// <summary>Where each group's compact list sits, by group id. Layout, so it belongs to the profile.</summary>
    public Dictionary<string, PreviewPlacement> CompactPlacements { get; set; } = new();

    public List<PinnedRegion> PinnedRegions { get; set; } = new();

    /// <summary>Backdrop colour per pilot, overriding the group and the global one.</summary>
    public Dictionary<string, string> ClientFrameColours { get; set; } = new();

    /// <summary>Active-frame colour per pilot, overriding the group and the global one.</summary>
    public Dictionary<string, string> ClientActiveColours { get; set; } = new();

    /// <summary>The global backdrop and active frame, preview size and opacity of this setup.</summary>
    public string FrameColour { get; set; } = PreviewSettings.DefaultBackground;
    public string ActiveColour { get; set; } = PreviewSettings.DefaultActive;
    public int Scale { get; set; } = 15;
    public byte Opacity { get; set; } = 204;

    /// <summary>
    /// Where the previews with no place of their own go in this setup: the
    /// direction of the stack and its corner. Null in a profile written before
    /// these were the profile's - it takes the one in force when first used.
    /// </summary>
    [System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter))]
    public PreviewFlow? NewPreviewFlow { get; set; }

    [System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter))]
    public PreviewAnchor? NewPreviewAnchor { get; set; }

    /// <summary>Ids of the rotation groups this profile uses.</summary>
    public List<string> Groups { get; set; } = new();

    /// <summary>
    /// This profile's own look for a group, by group id. A group's members and
    /// keys are shared across profiles - editing the DPS roster once fixes it
    /// everywhere - but its colours and whether it shows as a compact list are the
    /// profile's, so the same DPS group can be red-and-tiled in one setup and
    /// blue-and-listed in another. An entry, or a field on it, that is unset falls
    /// back to the group's own value, which is the seed a new profile starts from.
    /// </summary>
    public Dictionary<string, GroupView> GroupViews { get; set; } = new();

    /// <summary>
    /// Pilots exempt from "minimise inactive clients": their window stays up when
    /// they are not the active one, so their preview keeps mirroring live. The
    /// ones you want to watch while flying another - a scout, the logi, a hauler.
    /// Everyone not listed here is minimised while inactive when the mode is on.
    /// </summary>
    public List<string> KeepMirror { get; set; } = new();

    /// <summary>
    /// The one profile that is always there. It cannot be deleted - a layout has to
    /// live somewhere, and "I deleted the only thing I had" is not a state worth
    /// being able to reach. It can be emptied, which is a different question and is
    /// asked as one.
    /// </summary>
    public bool Protected { get; set; }

    public bool Uses(HotkeyGroup group) => Groups.Contains(group.Id, StringComparer.Ordinal);

    /// <summary>Every collection a list or a dictionary, whatever a hand-edited file left as null.</summary>
    internal void Normalise()
    {
        Placements ??= new();
        AccountPlacements ??= new();
        BlankPlacements ??= new();
        CompactPlacements ??= new();
        PinnedRegions ??= new();
        ClientFrameColours ??= new();
        ClientActiveColours ??= new();
        Groups ??= new();
        KeepMirror ??= new();
        GroupViews ??= new();
        if (string.IsNullOrEmpty(Id)) Id = Guid.NewGuid().ToString("N");
        Name ??= "";
        FrameColour ??= "";
        ActiveColour ??= "";
    }
}

/// <summary>
/// One profile's look for one group. Empty strings and null booleans mean "take
/// the group's own value", so a profile only stores what it actually changed.
/// </summary>
public sealed class GroupView
{
    /// <summary>
    /// Fields this build does not know - written by a newer one - kept as they
    /// came and written back unchanged, so running an older build does not wipe
    /// them (16.11: build 116 took every account with it). See UnknownFieldsTests.
    /// </summary>
    [System.Text.Json.Serialization.JsonExtensionData]
    public System.Collections.Generic.Dictionary<string, System.Text.Json.JsonElement>? Unknown { get; set; }

    public string FrameColour { get; set; } = "";
    public string ActiveColour { get; set; } = "";
    public bool? Compact { get; set; }
    public bool? CompactShared { get; set; }

    /// <summary>The group's compact list folded into its header.</summary>
    public bool? CompactFolded { get; set; }

    public GroupView Copy() => (GroupView)MemberwiseClone();
}
