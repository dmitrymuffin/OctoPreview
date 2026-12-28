using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace OctoPreview.Config;

/// <summary>
/// How the report tab was last set up. Saved so the next report starts from
/// the same period and the same kinds, not from the defaults every time.
/// </summary>
public sealed class ReportSettings
{
    /// <summary>
    /// Fields this build does not know - written by a newer one - kept as they
    /// came and written back unchanged, so running an older build does not wipe
    /// them (16.11: build 116 took every account with it). See UnknownFieldsTests.
    /// </summary>
    [System.Text.Json.Serialization.JsonExtensionData]
    public System.Collections.Generic.Dictionary<string, System.Text.Json.JsonElement>? Unknown { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public Logs.Report.ReportPeriod Period { get; set; } = Logs.Report.ReportPeriod.LastFight;

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public Logs.Report.ReportKinds Kinds { get; set; } = Logs.Report.ReportKinds.All;

    /// <summary>The pilots the report is about. Empty means everyone.</summary>
    public List<string> Pilots { get; set; } = new();

    /// <summary>
    /// Off by default. Chat is where a pilot's system comes from, and also
    /// where the private conversations are; reading it is the player's call.
    /// </summary>
    public bool IncludeChat { get; set; }

    /// <summary>
    /// Sessions and fights the player joined by hand (owner, 08.12): the
    /// break splits them, these make them one again on every reading.
    /// </summary>
    public List<Logs.Sessions.LogJoin> Joins { get; set; } = new();
}
