using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OctoPreview.Config;

namespace OctoPreview.ClientSettings;

public enum SyncOutcome
{
    /// <summary>The rule is switched off.</summary>
    Off,

    /// <summary>No reference, or nobody to receive.</summary>
    NoRule,

    /// <summary>A client is up. Nothing is written under a live client.</summary>
    ClientsRunning,

    /// <summary>The reference's file, or its profile, is not there any more.</summary>
    ReferenceMissing,

    /// <summary>Every receiver already has the reference's file, byte for byte.</summary>
    NothingToDo,

    Done,
    Failed,
}

/// <param name="Pilots">How many pilots received the layout.</param>
/// <param name="Backup">The dated copy made first, when anything was written.</param>
public sealed record SyncResult(SyncOutcome Outcome, int Pilots, string Detail, string? Backup);

/// <summary>
/// Keeps a fleet's windows where the reference has them, without being asked.
///
/// A player sets a dozen clients up once - graphics, overview, shortcuts - and
/// then spends every session nudging windows, on every client, and they drift
/// apart. The rule says: when the last client has closed, the reference
/// pilot's window layout goes to these pilots. Next launch they all open the
/// way the reference was left.
///
/// It is the same act as the button on the page - the reference's whole
/// character file over each receiver's, a dated copy first, nothing while a
/// client runs - done at the one moment it can be done, which is the moment
/// nobody is at the keyboard to press anything. The account files, where the
/// overview and the shortcuts live, are not touched: they were set up once and
/// do not drift.
///
/// With <c>keepChat</c> each receiver keeps its own chat windows (see
/// <see cref="ChatWindows"/>); the file written is then the reference's with
/// them, and "differs" is measured against that.
///
/// Only receivers whose file differs from the reference are written. A pilot
/// who was not flown this session still has last time's copy, byte for byte,
/// and is left alone - so an evening with no changes writes nothing and keeps
/// no copy.
/// </summary>
public static class LayoutSync
{
    /// <summary>
    /// The receivers of the order whose windows a transfer by hand is about:
    /// the ones it writes, and the one it copies from. The order would put its
    /// own reference's layout over them the next time the clients close, and
    /// on 16.12 it did so five seconds after the transfer - over the pilot
    /// copied from as well. Empty when the order is off, or the transfer is
    /// from the order's own reference.
    /// </summary>
    public static IReadOnlyList<long> Contradicted(
        LayoutSyncRule rule, IReadOnlyList<CopyStep> steps, IReadOnlyList<SettingsProfile> profiles)
    {
        if (!rule.Enabled || rule.Receivers.Count == 0) return Array.Empty<long>();

        var source = profiles.FirstOrDefault(p => p.Key == rule.SourceProfile);
        var target = rule.TargetProfile.Length == 0 ? source : profiles.FirstOrDefault(p => p.Key == rule.TargetProfile);
        if (target is null) return Array.Empty<long>();

        var reference = source?.Characters.FirstOrDefault(c => c.Id.ToString() == rule.Reference)?.Path;
        bool Receives(SettingsFile file) =>
            rule.Receivers.Contains(file.Id.ToString()) && !rule.Own.Contains(file.Id.ToString())
            && string.Equals(Path.GetDirectoryName(file.Path), Path.TrimEndingDirectorySeparator(target.Path), StringComparison.OrdinalIgnoreCase);

        return steps
            .Where(s => s.Source.IsCharacter && !s.Source.Path.Equals(reference, StringComparison.OrdinalIgnoreCase))
            .SelectMany(s => new[] { s.Source, s.Target })
            .Where(Receives)
            .Select(f => f.Id)
            .Distinct()
            .ToList();
    }

    public static SyncResult Run(
        LayoutSyncRule rule, IReadOnlyList<SettingsProfile> profiles, string eveRoot,
        string? backupFolder = null, Func<int>? clientsRunning = null, DateTime? now = null, string? note = null,
        bool keepChat = false)
    {
        var result = RunNow(rule, profiles, eveRoot, backupFolder, clientsRunning, now, note, keepChat);
        Diagnostics.DevLog.Note("transfer", $"standing order '{rule.Name}': {result.Outcome}, pilots {result.Pilots}" +
                                            (result.Detail.Length > 0 ? $", {result.Detail}" : ""));
        return result;
    }

    private static SyncResult RunNow(
        LayoutSyncRule rule, IReadOnlyList<SettingsProfile> profiles, string eveRoot,
        string? backupFolder, Func<int>? clientsRunning, DateTime? now, string? note, bool keepChat)
    {
        if (!rule.Enabled) return new(SyncOutcome.Off, 0, "", null);
        if (!long.TryParse(rule.Reference, out var reference) || rule.Receivers.Count == 0)
            return new(SyncOutcome.NoRule, 0, "", null);

        if ((clientsRunning ?? SettingsTransfer.ClientsRunning)() > 0)
            return new(SyncOutcome.ClientsRunning, 0, "", null);

        var source = profiles.FirstOrDefault(p => p.Key == rule.SourceProfile);
        var target = rule.TargetProfile.Length == 0 ? source : profiles.FirstOrDefault(p => p.Key == rule.TargetProfile);
        var referenceFile = source?.Characters.FirstOrDefault(c => c.Id == reference);
        if (referenceFile is null || target is null) return new(SyncOutcome.ReferenceMissing, 0, "", null);

        if (!File.Exists(referenceFile.Path)) return new(SyncOutcome.ReferenceMissing, 0, "", null);

        var wanted = rule.Receivers.Except(rule.Own).ToHashSet(StringComparer.Ordinal);
        var drifted = SettingsTransfer.Plan(referenceFile,
                target.Characters.Where(c => wanted.Contains(c.Id.ToString())), null, Array.Empty<SettingsFile>(), keepChat)
            .Where(step => !SettingsTransfer.Holds(step))
            .ToList();

        if (drifted.Count == 0) return new(SyncOutcome.NothingToDo, 0, "", null);

        var steps = drifted;
        var result = SettingsTransfer.Apply(steps, eveRoot, backupFolder, clientsRunning, now, note, automatic: true);

        return result.Ok
            ? new(SyncOutcome.Done, result.Done, "", result.Backup)
            : new(result.Error == TransferError.ClientsRunning ? SyncOutcome.ClientsRunning : SyncOutcome.Failed,
                  result.Done, result.Detail, result.Backup);
    }
}
