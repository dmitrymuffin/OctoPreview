using System;
using System.Collections.Generic;
using System.Text.Json;

namespace OctoPreview.Killmails;

/// <summary>
/// One side of a killmail: the victim, or one of those who shot. Numbers
/// only - who they are by name is asked of CCP once and kept beside
/// (<see cref="KillStore"/>). A rat or a structure has no character: zero.
/// </summary>
/// <param name="Damage">Taken, for the victim; done, for an attacker.</param>
public sealed record KillParty(long Character, long Corporation, long Alliance, long Ship, long Weapon, long Damage, bool FinalBlow);

/// <summary>
/// A killmail as zKillboard gives it, cut down to what the wall and the kill
/// page show: who, in what, where, when, for how much. The fit is not kept -
/// it is one press away on zKillboard itself.
/// </summary>
public sealed record Killmail
{
    public required long Id { get; init; }

    /// <summary>The moment of death, EVE time - the clock the logs are stamped by.</summary>
    public required DateTime Time { get; init; }

    public long SolarSystem { get; init; }
    public required KillParty Victim { get; init; }
    public IReadOnlyList<KillParty> Attackers { get; init; } = Array.Empty<KillParty>();

    /// <summary>ISK, by zKillboard's prices on the day.</summary>
    public double Value { get; init; }

    /// <summary>Only rats on the other side.</summary>
    public bool Npc { get; init; }

    /// <summary>The page of this killmail on zKillboard.</summary>
    public string Page => $"https://zkillboard.com/kill/{Id}/";

    /// <summary>
    /// Reads one element of zKillboard's answer, or null when it is not a
    /// killmail the tool can use - no id, no time, no victim. A field CCP adds
    /// tomorrow is skipped; a field it drops reads as zero.
    /// </summary>
    public static Killmail? Read(JsonElement one)
    {
        if (one.ValueKind != JsonValueKind.Object) return null;
        var id = Number(one, "killmail_id");
        if (id <= 0 || !one.TryGetProperty("victim", out var victim) || victim.ValueKind != JsonValueKind.Object) return null;
        if (!one.TryGetProperty("killmail_time", out var at) || at.ValueKind != JsonValueKind.String
            || !DateTime.TryParse(at.GetString(), System.Globalization.CultureInfo.InvariantCulture,
                                  System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var time))
            return null;

        var attackers = new List<KillParty>();
        if (one.TryGetProperty("attackers", out var list) && list.ValueKind == JsonValueKind.Array)
            foreach (var a in list.EnumerateArray())
                if (a.ValueKind == JsonValueKind.Object)
                    attackers.Add(new KillParty(Number(a, "character_id"), Number(a, "corporation_id"), Number(a, "alliance_id"),
                                                Number(a, "ship_type_id"), Number(a, "weapon_type_id"), Number(a, "damage_done"),
                                                a.TryGetProperty("final_blow", out var blow) && blow.ValueKind == JsonValueKind.True));

        double value = 0;
        var npc = false;
        if (one.TryGetProperty("zkb", out var zkb) && zkb.ValueKind == JsonValueKind.Object)
        {
            if (zkb.TryGetProperty("totalValue", out var total) && total.ValueKind == JsonValueKind.Number) value = total.GetDouble();
            npc = zkb.TryGetProperty("npc", out var rats) && rats.ValueKind == JsonValueKind.True;
        }

        return new Killmail
        {
            Id = id,
            Time = DateTime.SpecifyKind(time, DateTimeKind.Utc),
            SolarSystem = Number(one, "solar_system_id"),
            Victim = new KillParty(Number(victim, "character_id"), Number(victim, "corporation_id"), Number(victim, "alliance_id"),
                                   Number(victim, "ship_type_id"), 0, Number(victim, "damage_taken"), false),
            Attackers = attackers,
            Value = value,
            Npc = npc,
        };
    }

    /// <summary>
    /// Reads one file of zKillboard's live stream: the game's killmail under
    /// "esi", zKillboard's own block beside it, and when it was published.
    /// The killmail is null when the file is not one the tool can use.
    /// </summary>
    public static (Killmail? Kill, DateTime? Published) ReadPublished(JsonElement file)
    {
        if (file.ValueKind != JsonValueKind.Object) return (null, null);
        DateTime? published = file.TryGetProperty("uploaded_at", out var at) && at.ValueKind == JsonValueKind.Number && at.TryGetInt64(out var seconds)
                              && seconds > 0 && seconds < 253402300800
            ? DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime
            : null;
        if (!file.TryGetProperty("esi", out var esi) || Read(esi) is not { } kill) return (null, published);

        if (file.TryGetProperty("zkb", out var zkb) && zkb.ValueKind == JsonValueKind.Object)
            kill = kill with
            {
                Value = zkb.TryGetProperty("totalValue", out var total) && total.ValueKind == JsonValueKind.Number ? total.GetDouble() : 0,
                Npc = zkb.TryGetProperty("npc", out var rats) && rats.ValueKind == JsonValueKind.True,
            };
        return (kill, published);
    }

    private static long Number(JsonElement from, string name) =>
        from.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var n) ? n : 0;
}
