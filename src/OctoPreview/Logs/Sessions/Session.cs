using System;
using System.Collections.Generic;

namespace OctoPreview.Logs.Sessions;

/// <summary>What a stretch of PvE was spent on, read off its lines.</summary>
public enum SessionWork
{
    /// <summary>Shooting rats: sites, anomalies, missions.</summary>
    Combat,

    /// <summary>Mining lines and next to no shooting.</summary>
    Mining,

    /// <summary>Both in earnest - a logi that mined between waves.</summary>
    Mixed,
}

/// <summary>
/// Two sessions the player said are one: every session that touches the span
/// becomes part of the same. Saved, so the next reading of the logs splits them
/// the same way and then joins them again (owner, 08.12: a fight can move
/// systems and sit through a long pause and still be one fight).
/// </summary>
/// <param name="Scope"><see cref="Session.PveScope"/> of a pilot, or <see cref="Session.PvpScope"/>.</param>
public sealed record LogJoin(string Scope, DateTime From, DateTime To)
{
    /// <summary>Fields a newer build wrote, kept as they came (see UnknownFieldsTests).</summary>
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? Unknown { get; set; }
}

/// <summary>
/// One stretch of work out of the logs: a pilot's PvE session, or a PvP fight
/// of every pilot on this machine. Ends where nothing happened for longer than
/// <see cref="SessionFinder.Break"/>, and only there - a jump is not an end.
/// </summary>
public sealed class Session
{
    public const string PvpScope = "pvp";

    /// <summary>The pilots' PvE sessions that ran at the same time, read as one (<see cref="SessionFinder.Together"/>).</summary>
    public const string FleetScope = "fleet";
    public static string PveScope(string pilot) => "pve:" + pilot;

    public required string Scope { get; init; }
    public required DateTime From { get; init; }
    public required DateTime To { get; init; }

    /// <summary>The pilot of a PvE session; everyone who fought, for a fight; everyone in it, for the sessions together.</summary>
    public required IReadOnlyList<string> Pilots { get; init; }

    /// <summary>Where it happened, in the order the pilots got there. Empty when Local was not read.</summary>
    public required IReadOnlyList<string> Systems { get; init; }

    /// <summary>How many sessions the break alone would have made of it: more than one when joined.</summary>
    public int Parts { get; init; } = 1;

    public bool Joined => Parts > 1;

    public SessionWork Work { get; init; }

    /// <summary>Somebody in it fought a capsuleer.</summary>
    public bool Pvp { get; init; }

    public long DamageOut { get; init; }
    public long DamageIn { get; init; }
    public long RepairOut { get; init; }
    public long MinedUnits { get; init; }
    public long Bounty { get; init; }

    /// <summary>The capsuleers fought, for a fight.</summary>
    public int Enemies { get; init; }

    public int Lines { get; init; }

    public TimeSpan Length => To - From;

    /// <summary>Stable as long as the logs are: the scope and the first second.</summary>
    public string Key => Scope + "|" + From.Ticks;

    /// <summary>The pilot of a PvE session.</summary>
    public string Pilot => Pilots.Count > 0 ? Pilots[0] : "";
}
