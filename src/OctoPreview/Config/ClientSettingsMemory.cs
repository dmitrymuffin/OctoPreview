using System.Collections.Generic;

namespace OctoPreview.Config;

/// <summary>
/// What the client-settings tab has learnt and must not have to learn again.
///
/// The game names its settings files by number. Who a character number is can
/// be read off the logs, but logs get cleaned out and the settings stay, so a
/// name seen once is kept. Which account a character is on cannot be read
/// anywhere at all - nothing in either file names the other - so it is the
/// player's own word, given once in a drop-down, and kept.
///
/// Numbers only, and names the game already wrote into its own log files:
/// nothing here is a credential, and none of it leaves the machine.
/// </summary>
public sealed class ClientSettingsMemory
{
    /// <summary>
    /// Fields this build does not know - written by a newer one - kept as they
    /// came and written back unchanged, so running an older build does not wipe
    /// them (16.11: build 116 took every account with it). See UnknownFieldsTests.
    /// </summary>
    [System.Text.Json.Serialization.JsonExtensionData]
    public System.Collections.Generic.Dictionary<string, System.Text.Json.JsonElement>? Unknown { get; set; }

    /// <summary>Character id to name.</summary>
    public Dictionary<string, string> Names { get; set; } = new();

    /// <summary>Character id to the account id the player said it is on.</summary>
    public Dictionary<string, string> AccountOf { get; set; } = new();

    /// <summary>
    /// Character id to the accounts it has been seen saved together with, and how
    /// many times. What the tool worked out for itself; <see cref="AccountOf"/>
    /// outranks it. See ClientSettings.AccountEvidence.
    /// </summary>
    public Dictionary<string, Dictionary<string, int>> Sightings { get; set; } = new();

    /// <summary>The saves already counted into <see cref="Sightings"/>, so looking twice counts once.</summary>
    public Dictionary<string, string> Seen { get; set; } = new();

    /// <summary>
    /// Pilots seen in the game at the same moment, as "smaller id|larger id".
    /// An account plays one pilot at a time, so each pair is two accounts.
    /// </summary>
    public HashSet<string> Apart { get; set; } = new();

    /// <summary>The settings profile the reference was last taken from, as installation/name.</summary>
    public string LastProfile { get; set; } = "";

    /// <summary>The settings profile last carried into.</summary>
    public string LastTarget { get; set; } = "";

    /// <summary>
    /// Whether a transfer carries the account half too - the overview, the
    /// shortcuts and the sound - to the accounts of the pilots ticked. On, as the
    /// page always did it: ticking a pilot used to tick their account.
    /// </summary>
    public bool WithAccount { get; set; } = true;

    /// <summary>Whether a transfer carries the pilot's own half - the windows and panels. The player's switch; on unless turned off.</summary>
    public bool WithWindows { get; set; } = true;

    /// <summary>
    /// Whether the windows leave each pilot's own chat windows as they are -
    /// by hand and in the standing order alike (owner, 08.12). Off: the
    /// reference's file goes whole, as it always did.
    /// </summary>
    public bool KeepChat { get; set; }

    /// <summary>The player's sets: each its own source, its own pilots, its own standing order. See ClientSettings.LayoutSets.</summary>
    public List<LayoutSyncRule> Sets { get; set; } = new();

    /// <summary>The one standing order of builds before 161. Read once, into the first of <see cref="Sets"/>, and empty since.</summary>
    public LayoutSyncRule Sync { get; set; } = new();
}

/// <summary>
/// "When the last client has closed, lay this pilot's window layout over these
/// pilots." Off until the player ticks it; see ClientSettings.LayoutSync. With
/// its name it is one of the player's sets; see ClientSettings.LayoutSets.
/// </summary>
public sealed class LayoutSyncRule
{
    /// <summary>
    /// Fields this build does not know - written by a newer one - kept as they
    /// came and written back unchanged, so running an older build does not wipe
    /// them (16.11: build 116 took every account with it). See UnknownFieldsTests.
    /// </summary>
    [System.Text.Json.Serialization.JsonExtensionData]
    public System.Collections.Generic.Dictionary<string, System.Text.Json.JsonElement>? Unknown { get; set; }

    public string Id { get; set; } = System.Guid.NewGuid().ToString("N");

    /// <summary>What the player calls the set.</summary>
    public string Name { get; set; } = "";

    public bool Enabled { get; set; }

    /// <summary>The profile the reference is in, as installation/name.</summary>
    public string SourceProfile { get; set; } = "";

    /// <summary>The profile the receivers are in; empty means the same one.</summary>
    public string TargetProfile { get; set; } = "";

    /// <summary>The reference pilot's character id.</summary>
    public string Reference { get; set; } = "";

    /// <summary>The receiving pilots' character ids.</summary>
    public List<string> Receivers { get; set; } = new();

    /// <summary>Those of the receivers who were given another layout by hand, and keep it: the standing order leaves them alone.</summary>
    public List<string> Own { get; set; } = new();

    /// <summary>What the last run did and when, in the player's language, for the page.</summary>
    public string LastRun { get; set; } = "";
}
