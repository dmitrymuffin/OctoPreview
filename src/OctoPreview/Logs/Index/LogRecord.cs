using System.Runtime.InteropServices;

namespace OctoPreview.Logs.Index;

/// <summary>Which family of log a record came from.</summary>
public enum LogSource : byte
{
    Gamelog = 0,
    Chat    = 1,
}

/// <summary>
/// What a line is, once the markup and the language are gone.
///
/// This is deliberately wider than <see cref="EventKind"/>: the alert engine only
/// cares about things worth interrupting a player for, while the index has to be
/// able to show and filter every line in the folder, including the boring ones.
/// </summary>
public enum RecordKind : byte
{
    Other = 0,

    DamageIn,
    DamageOut,
    MissIn,
    MissOut,

    TackleOnUs,
    TackleByUs,
    TackleOther,

    CapDrainedFromUs,
    CapDrainedByUs,
    RemoteRepairReceived,
    RemoteRepairGiven,
    CapTransferReceived,
    CapTransferGiven,

    Jammed,
    TargetLocksBroken,
    JamByUs,
    Decloak,

    Jump,
    Undock,
    Disconnect,

    Mining,
    Bounty,
    Salvage,

    /// <summary>"Following X in warp" - dragged along by a fleet warp.</summary>
    FleetWarp,

    /// <summary>A command burst landing on the fleet.</summary>
    CommandBurst,

    /// <summary>Ore compressed, either by us or for someone else.</summary>
    Compression,

    Trade,
    CloneJump,
    Autopilot,

    /// <summary>
    /// A module switching itself off because what it was pointed at is gone.
    /// The closest the gamelog ever comes to saying something died.
    /// </summary>
    TargetLost,

    /// <summary>Charges going into a module, or running out of them.</summary>
    Reload,

    /// <summary>The hole closed behind you. Worth its own name for one line a month.</summary>
    WormholeCollapse,

    /// <summary>A message somebody typed in a channel.</summary>
    Chat,

    /// <summary>A line the client itself put in a channel, sender "EVE System".</summary>
    ChatSystem,

    /// <summary>
    /// "Channel changed to Local : Jita" - the only authoritative statement of where
    /// a character actually is. The gamelog never says it.
    /// </summary>
    SystemChange,

    /// <summary>A mining module stopped because the hold is full. Last, so no number moves.</summary>
    HoldFull,

    /// <summary>A mining module stopped because the rock or the cloud is gone.</summary>
    Depleted,
}

/// <summary>
/// One indexed line, 48 bytes flat.
///
/// Everything that would be a string is an id into <see cref="NameTable"/>, and the
/// display text lives in one shared UTF-8 blob rather than in 750 000 separate
/// String objects. That is the whole trick: a year of logs is 113 MB of text on
/// disk, and holding it as .NET strings would cost a quarter of a gigabyte for a
/// tool whose entire job is to stay out of the way of a game.
///
/// The struct is blittable on purpose - the cache file is the array, byte for byte,
/// so loading it is one read and one <c>MemoryMarshal.Cast</c>.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct LogRecord
{
    /// <summary>Local time the client stamped on the line.</summary>
    public long Ticks;

    /// <summary>Byte offset into the text blob.</summary>
    public int TextOffset;

    /// <summary>Byte length in the text blob, not character count.</summary>
    public int TextLength;

    /// <summary>Whose client wrote the line - the Listener of the file.</summary>
    public int CharacterId;

    /// <summary>Who did it, who it was done to, or who spoke.</summary>
    public int ActorId;

    /// <summary>Weapon, module, ore, or the system a SystemChange names.</summary>
    public int SubjectId;

    /// <summary>Where the character was when this happened, if known.</summary>
    public int SystemId;

    /// <summary>Damage, capacitor, repair or mined units. Zero when meaningless.</summary>
    public int Amount;

    /// <summary>Gamelog channel (combat, notify, ...) or chat channel name.</summary>
    public int ChannelId;

    /// <summary>
    /// Hits / Penetrates / Grazes / Smashes / Glances Off / Wrecks, 0 when the line
    /// has none. An id into the same shared table as everything else rather than a
    /// byte of its own: six values would fit in a byte today, and the one time CCP
    /// adds a seventh the byte becomes a silent truncation instead of a compile error.
    /// </summary>
    public int QualityId;

    public RecordKind Kind;
    public LogSource Source;

    private short _pad;
}
