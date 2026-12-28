using System;

namespace OctoPreview.Logs;

/// <summary>
/// What happened, normalised away from EVE's markup and language.
/// Ordered roughly by how much it should interrupt the player.
/// </summary>
public enum EventKind
{
    Unknown = 0,

    // Someone is holding us down. The reason to build this tool at all.
    TackleOnUs,
    TackleByUs,
    TackleOther,

    DamageIn,
    DamageOut,
    MissIn,
    MissOut,

    CapDrainedFromUs,
    CapDrainedByUs,

    RemoteRepairReceived,
    RemoteRepairGiven,

    /// <summary>"311 remote capacitor transmitted by Basilisk": capacitor coming in, a capacitor chain.</summary>
    CapTransferReceived,
    CapTransferGiven,

    Jammed,
    TargetLocksBroken,

    /// <summary>Our own ECM landed: "Bustard jammed - Gravimetric ECM II". A miss writes nothing.</summary>
    JamByUs,

    Decloak,

    // The mining pair. Both are the moment a module stops on its own, which
    // on a client nobody is looking at is the moment the income stops too.
    HoldFull,
    Depleted,

    // Wormhole life. The hole you came through is gone; the way home is not
    // the way you came.
    WormholeCollapsed,

    Undock,
    Jump,
    Disconnect,

    /// <summary>
    /// Not a line of the log: a window that shot in this fight has gone quiet
    /// while the rest of its fleet keeps shooting. Raised by Alerts/FireWatch.
    /// Last in the list, so no number written anywhere moves.
    /// </summary>
    NotShooting,

    /// <summary>
    /// Not a line of the game log either: somebody named one of the player's
    /// systems in a chat channel the player chose - an intel channel. Raised
    /// by Alerts/IntelWatch off the channel's own chat log.
    /// </summary>
    Intel,
}

/// <summary>One parsed gamelog line, tagged with the character whose log it came from.</summary>
public sealed record LogEvent
{
    public required DateTime Timestamp { get; init; }
    public required string Character { get; init; }
    public required EventKind Kind { get; init; }

    /// <summary>Plain text with all markup removed - safe to show in a toast.</summary>
    public required string Text { get; init; }

    /// <summary>Damage / cap amount where the event carries one.</summary>
    public int Amount { get; init; }

    /// <summary>Who did it to us, or who we did it to.</summary>
    public string? Actor { get; init; }

    /// <summary>Weapon or module name. English even on a localised client.</summary>
    public string? Module { get; init; }

    /// <summary>Hits / Penetrates / Smashes / Grazes / Glances Off / Wrecks.</summary>
    public string? Quality { get; init; }

    /// <summary>
    /// The other side is a capsuleer, not a rat. Read off the name: the
    /// client writes a player as "Pilot[CORP](Ship)" on a damage line and as
    /// "Ship = Pilot [CORP] =" on a capacitor one, and an NPC as its bare
    /// name. Being shot by rats is what farming sounds like; being shot by a
    /// player is the alert.
    /// </summary>
    public bool FromPlayer { get; init; }

    /// <summary>An intel event only: the chat channel it was said in. Its <see cref="Actor"/> is who said it and its <see cref="Module"/> the system named.</summary>
    public string? Channel { get; init; }

    /// <summary>
    /// A copy of something already announced: every client with the channel
    /// open writes the same line to its own log. A copy may paint its own
    /// pilot's preview; it makes no sound and no line in the feed.
    /// </summary>
    public bool Echo { get; init; }

    public override string ToString() => $"[{Timestamp:HH:mm:ss}] {Character} {Kind} {Text}";
}
