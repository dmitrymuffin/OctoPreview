using System;
using System.Collections.Generic;
using OctoPreview.Logs.Index;

namespace OctoPreview.Logs.Report;

/// <summary>
/// What a report is about. Everything the reader needs to decide, before it
/// opens a single file, which files to open and which lines to keep.
/// </summary>
/// <param name="From">First moment included. EVE stamps its logs in UTC, so this is UTC too.</param>
/// <param name="To">First moment excluded.</param>
/// <param name="Pilots">Only these characters, or null for everyone.</param>
/// <param name="Kinds">Which gamelog lines to keep.</param>
/// <param name="IncludeChat">Whether the chat logs are read at all. They are where a pilot's system comes from, and also where the private conversations are.</param>
/// <param name="MaxRecords">Where the reader stops and says so, rather than eating a gigabyte quietly.</param>
public sealed record ReportRequest(
    DateTime From,
    DateTime To,
    IReadOnlySet<string>? Pilots,
    ReportKinds Kinds,
    bool IncludeChat,
    int MaxRecords = ReportRequest.DefaultMaxRecords)
{
    public const int DefaultMaxRecords = 500_000;

    /// <summary>
    /// Read Local for where each pilot was, and nothing else of the chat: the
    /// system changes are kept, the conversations are not even held. Lets the
    /// fight lists name their systems without the chat switch.
    /// </summary>
    public bool Places { get; init; }

    /// <summary>
    /// Whether the words of each line are held beside its numbers. The search
    /// and the table read them; the section's lists of sessions and fights do
    /// not, and a month without them is half the memory.
    /// </summary>
    public bool KeepText { get; init; } = true;

    /// <summary>
    /// Read the newest files first, so that a period too long for
    /// <see cref="MaxRecords"/> loses its oldest days and not the last ones.
    /// </summary>
    public bool NewestFirst { get; init; }

    /// <summary>True when the request keeps a line of this kind.</summary>
    public bool Wants(RecordKind kind)
    {
        var category = ReportKindsExtensions.CategoryOf(kind);
        return category == ReportKinds.Chat ? IncludeChat : (Kinds & category) != 0;
    }

    public bool Wants(string character) => Pilots is null || Pilots.Contains(character);

    /// <summary>
    /// Whether a file named for this UTC day can hold lines of the period. A
    /// file spans midnight, so the day before counts. Open ends - MinValue,
    /// MaxValue - are the edges of the calendar and are not moved.
    /// </summary>
    public bool CoversDay(DateTime fileDay)
    {
        var day = fileDay.Date;
        var earliest = From <= DateTime.MinValue.AddDays(1) ? DateTime.MinValue : From.Date.AddDays(-1);
        return day >= earliest && day < To;
    }

    public bool Covers(long ticks) => ticks >= From.Ticks && ticks < To.Ticks;
}

/// <summary>
/// The four things a gamelog line can be about, as the player thinks of them.
/// Chat is not among them: it is a different folder and a different switch.
/// </summary>
[Flags]
public enum ReportKinds
{
    None       = 0,
    Combat     = 1,
    Mining     = 2,
    Navigation = 4,
    Other      = 8,

    /// <summary>Not a choice on this enum - the chat switch is separate - but the category chat lines fall into.</summary>
    Chat       = 16,

    All        = Combat | Mining | Navigation | Other,
}

public static class ReportKindsExtensions
{
    public static ReportKinds CategoryOf(RecordKind kind) => kind switch
    {
        RecordKind.DamageIn or RecordKind.DamageOut or RecordKind.MissIn or RecordKind.MissOut
            or RecordKind.TackleOnUs or RecordKind.TackleByUs or RecordKind.TackleOther
            or RecordKind.CapDrainedFromUs or RecordKind.CapDrainedByUs
            or RecordKind.RemoteRepairReceived or RecordKind.RemoteRepairGiven
            or RecordKind.CapTransferReceived or RecordKind.CapTransferGiven
            or RecordKind.Jammed or RecordKind.TargetLocksBroken or RecordKind.JamByUs or RecordKind.Decloak
            or RecordKind.TargetLost or RecordKind.Reload
            => ReportKinds.Combat,

        RecordKind.Mining or RecordKind.Bounty or RecordKind.Salvage or RecordKind.Compression
            or RecordKind.HoldFull or RecordKind.Depleted
            => ReportKinds.Mining,

        RecordKind.Jump or RecordKind.Undock or RecordKind.FleetWarp or RecordKind.Autopilot
            or RecordKind.CloneJump or RecordKind.WormholeCollapse
            => ReportKinds.Navigation,

        RecordKind.Chat or RecordKind.ChatSystem or RecordKind.SystemChange
            => ReportKinds.Chat,

        _ => ReportKinds.Other,
    };
}

/// <summary>The periods offered by name, and the one that is typed in.</summary>
public enum ReportPeriod
{
    Today,
    Yesterday,
    Week,
    Month,
    Quarter,
    Custom,

    /// <summary>
    /// The past day, read so the last fight in it can be found: the quick
    /// reports narrow it to that fight, the full report lists the whole day.
    /// Last in the list so the numbers saved for the others do not move.
    /// </summary>
    LastFight,
}

public static class ReportPeriodExtensions
{
    /// <summary>
    /// The period as two moments, from a "now" in UTC - the clock the logs
    /// are stamped by. Custom is the caller's own two moments and returns null.
    /// </summary>
    public static (DateTime From, DateTime To)? Range(this ReportPeriod period, DateTime utcNow)
    {
        var today = utcNow.Date;
        return period switch
        {
            ReportPeriod.Today     => (today, today.AddDays(1)),
            ReportPeriod.Yesterday => (today.AddDays(-1), today),
            ReportPeriod.Week      => (today.AddDays(-6), today.AddDays(1)),
            ReportPeriod.Month     => (today.AddDays(-29), today.AddDays(1)),
            ReportPeriod.Quarter   => (today.AddDays(-89), today.AddDays(1)),
            ReportPeriod.LastFight => (utcNow.AddDays(-1), utcNow.AddMinutes(1)),
            _ => null,
        };
    }
}
