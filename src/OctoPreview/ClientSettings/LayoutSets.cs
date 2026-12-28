using System;
using System.Collections.Generic;
using System.Linq;
using OctoPreview.Config;

namespace OctoPreview.ClientSettings;

/// <summary>
/// The player's sets of pilots: a source and the pilots that hold its window
/// layout, apart from every other set.
///
/// There was one standing order for the whole machine, and the owner flies
/// three groups of characters on the same seven accounts (16.12): what one
/// group was given, the order for "everyone" took back. A set is that order
/// with a name, and there are as many as the player wants. A pilot is in one
/// set at most - in one settings profile - so no two sets ever write the same file.
///
/// Only the lists are here. Nothing in this class reads or writes a file.
/// </summary>
public static class LayoutSets
{
    /// <summary>The profile a set writes into.</summary>
    public static string TargetOf(LayoutSyncRule set) => set.TargetProfile.Length > 0 ? set.TargetProfile : set.SourceProfile;

    private static bool SameProfile(LayoutSyncRule set) => TargetOf(set) == set.SourceProfile;

    /// <summary>Whether there is somebody to copy from and somebody to copy to.</summary>
    public static bool Complete(LayoutSyncRule set) => long.TryParse(set.Reference, out _) && set.Receivers.Count > 0;

    /// <summary>The pilots of a set: those who receive, and the source when it is in the same profile.</summary>
    public static IReadOnlyList<long> Members(LayoutSyncRule set)
    {
        var ids = set.Receivers.AsEnumerable();
        if (SameProfile(set)) ids = ids.Prepend(set.Reference);
        return ids.Select(r => long.TryParse(r, out var id) ? id : 0).Where(id => id != 0).Distinct().ToList();
    }

    /// <summary>The set a pilot of this profile is in, or null.</summary>
    public static LayoutSyncRule? Of(ClientSettingsMemory memory, string profile, long pilot) =>
        memory.Sets.FirstOrDefault(s => TargetOf(s) == profile && Members(s).Contains(pilot));

    /// <summary>A new set, switched off. Its pilots leave the sets they were in; those sets are returned through <paramref name="left"/>.</summary>
    public static LayoutSyncRule Create(ClientSettingsMemory memory, string name, string source, string target,
                                        long reference, IEnumerable<long> receivers, out IReadOnlyList<LayoutSyncRule> left)
    {
        var made = new LayoutSyncRule { Name = name, SourceProfile = source, TargetProfile = target, Reference = reference.ToString() };
        var inside = receivers.Distinct().Where(id => !(source == target && id == reference)).ToList();

        var emptied = new List<LayoutSyncRule>();
        foreach (var pilot in source == target ? inside.Prepend(reference) : inside)
            if (Of(memory, target, pilot) is { } old)
            {
                Leave(old, pilot);
                if (!emptied.Contains(old)) emptied.Add(old);
            }

        made.Receivers = inside.Select(id => id.ToString()).ToList();
        memory.Sets.Add(made);
        left = emptied;
        Note(made, "made");
        return made;
    }

    /// <summary>Puts a pilot in a set, out of the one they were in; null puts them in none.</summary>
    public static void Assign(ClientSettingsMemory memory, string profile, long pilot, LayoutSyncRule? set)
    {
        if (Of(memory, profile, pilot) is { } old)
        {
            if (ReferenceEquals(old, set)) return;
            Leave(old, pilot);
            Note(old, $"{pilot} left");
        }
        if (set is null) return;
        set.Receivers.Add(pilot.ToString());
        Note(set, $"{pilot} joined");
    }

    /// <summary>A set whose source leaves has nothing to copy from, and is off until it is given another.</summary>
    private static void Leave(LayoutSyncRule set, long pilot)
    {
        var id = pilot.ToString();
        set.Receivers.Remove(id);
        set.Own.Remove(id);
        if (SameProfile(set) && set.Reference == id) set.Reference = "";
        if (!Complete(set)) set.Enabled = false;
    }

    /// <summary>Makes a pilot the set's source. The source before them stays in the set, as one who receives.</summary>
    public static void Lead(LayoutSyncRule set, long pilot)
    {
        var id = pilot.ToString();
        if (set.Reference == id) return;
        if (SameProfile(set) && set.Reference.Length > 0 && !set.Receivers.Contains(set.Reference)) set.Receivers.Add(set.Reference);
        if (SameProfile(set)) set.Receivers.Remove(id);
        set.Own.Remove(id);
        set.Reference = id;
        Note(set, $"source is now {id}");
    }

    /// <summary>
    /// These pilots were given another layout by hand: they stay in the set and
    /// keep what they have, until they are given the set's again.
    /// </summary>
    public static void KeepOwn(LayoutSyncRule set, IEnumerable<long> pilots)
    {
        foreach (var id in pilots.Select(p => p.ToString()))
            if (set.Receivers.Contains(id) && !set.Own.Contains(id)) set.Own.Add(id);
        Note(set, $"their own layout: {string.Join(", ", set.Own)}");
    }

    /// <summary>The one standing order of builds before 161 is the first set. Once: the old place is left empty.</summary>
    public static void TakeInTheOldOrder(ClientSettingsMemory memory)
    {
        var old = memory.Sync;
        if (old.Reference.Length == 0 && old.Receivers.Count == 0) return;
        if (memory.Sets.Count == 0)
        {
            memory.Sets.Add(old);
            Note(old, "taken in from the one standing order");
        }
        memory.Sync = new LayoutSyncRule();
    }

    /// <summary>Names the sets that have no name - the one taken in from an older build, before the language was known.</summary>
    public static void NameTheNameless(ClientSettingsMemory memory)
    {
        for (var i = 0; i < memory.Sets.Count; i++)
            if (memory.Sets[i].Name.Trim().Length == 0) memory.Sets[i].Name = Localization.L.T("ClientSettingsSetName", i + 1);
    }

    private static void Note(LayoutSyncRule set, string what)
    {
        if (Diagnostics.DevLog.Enabled)
            Diagnostics.DevLog.Note("transfer", $"set '{set.Name}': {what}; source {(set.Reference.Length > 0 ? set.Reference : "-")}, {set.Receivers.Count} receive, {(set.Enabled ? "automatic" : "by hand")}");
    }
}
