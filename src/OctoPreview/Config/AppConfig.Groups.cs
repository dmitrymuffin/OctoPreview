using System;
using System.Collections.Generic;
using System.Linq;

namespace OctoPreview.Config;

public sealed partial class AppConfig
{
    // ---- a group's look in the active profile --------------------------------
    //
    // The colour and the compact flag are the profile's, seeded from the group's
    // own value. Reads fall back to the seed; writes land on the active profile,
    // so editing a group's colour changes only the setup in force.

    private GroupView? ViewOf(string groupId) =>
        Active.GroupViews.TryGetValue(groupId, out var v) ? v : null;

    private GroupView ViewFor(string groupId)
    {
        if (!Active.GroupViews.TryGetValue(groupId, out var v))
            Active.GroupViews[groupId] = v = new GroupView();
        return v;
    }

    public string GroupFrameColour(HotkeyGroup g) =>
        ViewOf(g.Id) is { FrameColour.Length: > 0 } v ? v.FrameColour : g.Colour;

    public string GroupActiveColour(HotkeyGroup g) =>
        ViewOf(g.Id) is { ActiveColour.Length: > 0 } v ? v.ActiveColour : g.ActiveColour;

    public bool GroupCompact(HotkeyGroup g) => ViewOf(g.Id)?.Compact ?? g.Compact;

    public bool GroupCompactShared(HotkeyGroup g) => ViewOf(g.Id)?.CompactShared ?? g.CompactShared;

    /// <summary>Folded into its header in the compact list. Only the profile's: it is where the hand left it, like a place.</summary>
    public bool GroupCompactFolded(HotkeyGroup g) => ViewOf(g.Id)?.CompactFolded ?? false;

    /// <summary>
    /// The group's backdrop in this profile; empty gives it back to everybody's.
    /// Giving back clears the colour the group was made with as well - the one
    /// the profile's falls back to - or "as everyone" would leave it coloured.
    /// </summary>
    public void SetGroupFrameColour(HotkeyGroup g, string colour)
    {
        ViewFor(g.Id).FrameColour = colour;
        if (colour.Length == 0) g.Colour = "";
    }

    /// <summary>The group's active frame in this profile; empty gives it back, as with the backdrop.</summary>
    public void SetGroupActiveColour(HotkeyGroup g, string colour)
    {
        ViewFor(g.Id).ActiveColour = colour;
        if (colour.Length == 0) g.ActiveColour = "";
    }
    public void SetGroupCompact(HotkeyGroup g, bool on) => ViewFor(g.Id).Compact = on;
    public void SetGroupCompactShared(HotkeyGroup g, bool on) => ViewFor(g.Id).CompactShared = on;
    public void SetGroupCompactFolded(HotkeyGroup g, bool on) => ViewFor(g.Id).CompactFolded = on;

    // ---- rotations ------------------------------------------------------------

    /// <summary>
    /// A new rotation, in the global list and in the profile in force.
    ///
    /// Both, always, for the same reason the hot group below does it: a group
    /// no profile claims gets no hotkeys. Adding it to the list alone made a
    /// rotation the player could fill with pilots and bind a key to, which then
    /// did nothing at all, with nothing on screen saying that the profiles tab
    /// was where the answer was.
    /// </summary>
    /// <summary>A new rotation, used by the given profile rather than by the one in force - for an import into a profile of its own.</summary>
    public HotkeyGroup AddGroupTo(Profile profile, string name)
    {
        var group = new HotkeyGroup { Name = name };

        CharacterGroups.Add(group);
        profile.Groups.Add(group.Id);
        KeepHotGroupLast();
        return group;
    }

    public HotkeyGroup AddCharacterGroup(string name)
    {
        var group = new HotkeyGroup { Name = name };

        CharacterGroups.Add(group);
        Active.Groups.Add(group.Id);
        KeepHotGroupLast();
        return group;
    }

    /// <summary>Copies a rotation in the active profile with its own identity and unassigned hotkeys.</summary>
    internal HotkeyGroup CopyCharacterGroup(HotkeyGroup source, string name)
    {
        var copy = AddCharacterGroup(name);
        if (!Active.Uses(source)) SetGroupInProfile(Active, copy, false);

        copy.Members.AddRange(source.Members);
        copy.Skipped.AddRange(source.Skipped.Except(source.AutoSkipped, StringComparer.OrdinalIgnoreCase));
        copy.ResumeWhereLeft = source.ResumeWhereLeft;
        copy.ColourOverridesMembers = source.ColourOverridesMembers;
        copy.Colour = source.Colour;
        copy.ActiveColour = source.ActiveColour;
        copy.Compact = source.Compact;
        copy.CompactShared = source.CompactShared;
        if (ViewOf(source.Id) is { } view)
            Active.GroupViews[copy.Id] = view.Copy();

        ApplyHotGroupBench(copy, copy.Members);
        return copy;
    }

    /// <summary>Applies the current hot-group bench to pilots joining another group.</summary>
    internal void ApplyHotGroupBench(HotkeyGroup group, IEnumerable<string> members)
    {
        if (group.Hot) return;
        var hot = CharacterGroups.FirstOrDefault(g => g.Hot && g.Enabled && Active.Uses(g));
        if (hot is null) return;

        var benched = hot.Members.Select(pilot => MemberKey(group, pilot)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var member in members.Where(benched.Contains))
        {
            if (group.IsSkipped(member)) continue;
            group.SetSkipped(member, true);
            if (!group.AutoSkipped.Contains(member, StringComparer.OrdinalIgnoreCase)) group.AutoSkipped.Add(member);
        }
    }

    /// <summary>The backdrop a new hot group wears: bright red.</summary>
    public const string HotGroupColour = "#FFFF2020";

    /// <summary>
    /// The hot group, made on first use.
    ///
    /// It is put into the profile in force as well as the global list, because a
    /// group no profile claims gets no hotkeys - and a hot group nobody can cycle
    /// is only half of the feature.
    ///
    /// <paramref name="adopt"/> false only makes sure it exists - what the start
    /// of a session asks: a profile whose switch beside the hot group was turned
    /// off keeps it off, and only the gesture itself brings it back.
    /// </summary>
    public HotkeyGroup EnsureHotGroup(string name, bool adopt = true)
    {
        if (CharacterGroups.FirstOrDefault(g => g.Hot) is { } existing)
        {
            if (adopt && !Active.Groups.Contains(existing.Id, StringComparer.Ordinal))
                Active.Groups.Add(existing.Id);

            KeepHotGroupLast();
            return existing;
        }

        var group = new HotkeyGroup
        {
            Name = name,
            Hot = true,

            // Previews, like every other group: a compact list is the player's
            // choice on the group's card, not something a new setup starts in.

            // Its own colour from the start. The point of the group is to be able
            // to see, on the screen and without reading anything, who is in it.
            // Bright red (owner, 28.12); it was amber before, and a group made
            // then keeps the colour it has.
            Colour = HotGroupColour,
        };

        CharacterGroups.Add(group);
        Active.Groups.Add(group.Id);
        KeepHotGroupLast();
        return group;
    }

    /// <summary>
    /// Keeps the hot group at the end of the list and of the active profile, so it
    /// always sits below the rotations built in advance - where the eye looks for
    /// the one thrown together mid-fight - rather than wherever it was created. A
    /// no-op when there is no hot group.
    /// </summary>
    public void KeepHotGroupLast()
    {
        var hot = CharacterGroups.FirstOrDefault(g => g.Hot);
        if (hot is null) return;

        if (!ReferenceEquals(CharacterGroups[^1], hot))
        {
            CharacterGroups.Remove(hot);
            CharacterGroups.Add(hot);
        }

        if (Active.Groups.Contains(hot.Id, StringComparer.Ordinal) &&
            Active.Groups[^1] != hot.Id)
        {
            Active.Groups.Remove(hot.Id);
            Active.Groups.Add(hot.Id);
        }
    }

    /// <summary>
    /// Keeps the other rotations in step with the hot group.
    ///
    /// A pilot pulled into the hot group mid-fight is meant to answer that
    /// group's keys and nobody else's: every other group holding them steps them
    /// over. When they leave, only the skips that joining set are lifted - a skip
    /// the player put there by hand before the fight stays. Runs after any edit
    /// to the groups, whichever way it was made, so the rule holds for the
    /// gesture, a drag, the cross on a row and the "empty" button alike.
    /// </summary>
    /// <returns>True when a skip changed somewhere, so the cards should be redrawn.</returns>
    public bool ReconcileHotGroup()
    {
        var hot = CharacterGroups.FirstOrDefault(g => g.Hot);
        if (hot is null) return false;

        var changed = false;
        var others = CharacterGroups.Where(g => !ReferenceEquals(g, hot)).ToList();

        // A pilot in the hot group is muted in every other rotation as soon as
        // they join it - that is the whole point of pulling them in, and it must
        // not wait on the hot group being given a rotation key. Whether it can
        // cycle them is the player's to arm; the mute is what they asked for.
        // A hot group the profile in force does not use is off, so it mutes
        // nobody and gives back whoever it had muted.
        var active = hot.Enabled && Active.Uses(hot);
        // An account in another group is stepped over while one of its pilots is
        // in the hot group; pilots are benched below, one by one.
        foreach (var group in others)
        {
            var desired = active
                ? hot.Members.Select(pilot => MemberKey(group, pilot)).Where(key => IsAccount(key) && group.Holds(key)).ToHashSet(StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var member in group.AutoSkipped.Where(member => IsAccount(member) && !desired.Contains(member)).ToArray())
            {
                group.AutoSkipped.Remove(member);
                group.SetSkipped(member, false);
                changed = true;
            }
            foreach (var member in desired.Where(member => !group.IsSkipped(member)))
            {
                group.SetSkipped(member, true);
                if (!group.AutoSkipped.Contains(member, StringComparer.OrdinalIgnoreCase)) group.AutoSkipped.Add(member);
                changed = true;
            }
        }


        foreach (var slot in hot.Members.ToList())
        {
            if (!active) break;
            if (hot.Benched.Any(b => b.Equals(slot, StringComparison.OrdinalIgnoreCase))) continue;

            foreach (var group in others)
            {
                if (!group.Holds(slot) || group.IsSkipped(slot)) continue;
                group.SetSkipped(slot, true);
                group.AutoSkipped.Add(slot);
                changed = true;
            }

            hot.Benched.Add(slot);
        }

        foreach (var slot in hot.Benched.ToList())
        {
            if (active && hot.Holds(slot)) continue;

            foreach (var group in others)
            {
                var auto = group.AutoSkipped.RemoveAll(s => s.Equals(slot, StringComparison.OrdinalIgnoreCase)) > 0;
                if (!auto || !group.IsSkipped(slot)) continue;
                group.SetSkipped(slot, false);
                changed = true;
            }

            hot.Benched.RemoveAll(b => b.Equals(slot, StringComparison.OrdinalIgnoreCase));
        }

        return changed;
    }

    /// <summary>
    /// Empties the hot group and gives back every mute it set, so a restart puts
    /// the pilots pulled into it mid-fight back in the groups they came from.
    ///
    /// The hot group is a rotation thrown together for one fight; nobody expects
    /// last night's still assembled at launch, and "why is D1 muted in DPS and I
    /// never touched it" is exactly the state a persisted hot group leaves behind.
    /// Called once at startup. Returns true when it actually undid something.
    /// </summary>
    public bool ResetHotGroup()
    {
        var hot = CharacterGroups.FirstOrDefault(g => g.Hot);
        if (hot is null || (hot.Members.Count == 0 && hot.Benched.Count == 0)) return false;

        hot.Members.Clear();
        hot.Skipped.Clear();

        // Benched is left for this one call: Reconcile reads it to find the
        // auto-skips joining set on the other groups, lifts them, and clears it.
        ReconcileHotGroup();
        return true;
    }

    // ---- sitting out: the cross on the preview ------------------------------------

    /// <summary>
    /// Whether a pilot wears the cross: some rotation that holds them steps over
    /// them because the player said so.
    ///
    /// Any such rotation, not every one (owner 07.12). The old rule - out of every
    /// rotation that holds them - left a skip in one group invisible, and an
    /// account a group holds keeps its skip for whoever logs in on it next: a
    /// pilot skipped in the account rotation and not in the named ones rotated
    /// past without a mark. The skips the hot group set do not count, and a
    /// pilot the hot group lands on is never crossed: they are in the fight.
    /// </summary>
    internal bool SittingOut(string pilot)
    {
        var byHand = false;

        foreach (var group in CharacterGroups)
        {
            var member = MemberKey(group, pilot);
            if (!group.Holds(member)) continue;

            if (!group.IsSkipped(member))
            {
                if (group.Hot) return false;
                continue;
            }

            if (!group.AutoSkipped.Contains(member, StringComparer.OrdinalIgnoreCase)) byHand = true;
        }

        return byHand;
    }

    /// <summary>
    /// The skip gesture: a crossed pilot comes back into every rotation that
    /// holds them, anyone else is stepped over in all of them. The hot group's
    /// own skips are left for it to lift. Returns the groups touched and whether
    /// the pilot is out now; no groups means nobody holds the pilot.
    /// </summary>
    internal (IReadOnlyList<string> Groups, bool Out) ToggleSkipEverywhere(string pilot)
    {
        var holders = CharacterGroups.Where(g => HoldsPilot(g, pilot)).ToList();
        if (holders.Count == 0) return (Array.Empty<string>(), false);

        var goingOut = !SittingOut(pilot);
        foreach (var group in holders)
        {
            var member = MemberKey(group, pilot);
            if (goingOut) group.SetSkipped(member, true);
            else if (!group.AutoSkipped.Contains(member, StringComparer.OrdinalIgnoreCase)) group.SetSkipped(member, false);
        }

        return (holders.Select(g => g.Name).ToList(), goingOut);
    }
}
