using System;
using System.Collections.Generic;
using System.Linq;

namespace OctoPreview.Config;

/// <summary>
/// An ordered rotation of clients or characters with its own pair of hotkeys.
///
/// Members are stored as opaque keys whose meaning depends on which list the group
/// lives in: a character name for character groups, a launch-order slot number for
/// client groups. Order in the list IS the rotation order - that is what the
/// numbers next to the names in the UI are showing.
/// </summary>
public sealed class HotkeyGroup
{
    /// <summary>
    /// Fields this build does not know - written by a newer one - kept as they
    /// came and written back unchanged, so running an older build does not wipe
    /// them (16.11: build 116 took every account with it). See UnknownFieldsTests.
    /// </summary>
    [System.Text.Json.Serialization.JsonExtensionData]
    public System.Collections.Generic.Dictionary<string, System.Text.Json.JsonElement>? Unknown { get; set; }

    /// <summary>
    /// Stable identity, so a profile can point at a group without depending on its
    /// name. Names get renamed and duplicated; this does not.
    ///
    /// Handed out here rather than only when a config is loaded. A group made while
    /// the tool is running used to start with an empty id, and every such group then
    /// had the SAME id - so ticking one in a profile ticked all of them, and the
    /// only group that could be picked on its own was the one that predated the
    /// change and had been given an id on the way in.
    /// </summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = "New group";



    /// <summary>
    /// When false the group's hotkeys are not registered at all. No longer set by
    /// anything on screen: whether a group works is whether the profile in force
    /// uses it. A file that has a group switched off is moved over to that on
    /// load (see AppConfig.Normalise), so this reads true from then on.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Folded in the editor. Purely cosmetic - many groups get long.</summary>
    public bool Collapsed { get; set; }

    /// <summary>
    /// Backdrop colour for everyone in this group, as #AARRGGBB. Empty means they
    /// keep the global one. This is the cheap way to say "logi are yellow, damage
    /// is red" without colouring six pilots by hand.
    /// </summary>
    public string Colour { get; set; } = "";

    /// <summary>Frame of the client in front, for everyone in this group. Empty inherits.</summary>
    public string ActiveColour { get; set; } = "";

    /// <summary>
    /// Whether this group's colours beat the colours its members set for
    /// themselves.
    ///
    /// Off, which is the old behaviour and the one that needs no explaining: a
    /// pilot who chose a colour keeps it, and the group dresses everybody else.
    ///
    /// On, it is the other way round for as long as the tick is there - "tonight
    /// these six are one fleet, all of them yellow" - and nothing is lost: the
    /// personal colours sit where they were and come back the moment it is
    /// cleared. That is the whole point of a switch rather than a repaint.
    ///
    /// When two overriding groups hold the same pilot, the first in the list
    /// wins. Same rule as the ordinary inheritance, said out loud on the card.
    /// </summary>
    public bool ColourOverridesMembers { get; set; }

    /// <summary>
    /// Show this group as one compact list instead of a preview each.
    ///
    /// Twelve mirrors are half a screen and twelve lines are a strip. While it
    /// is on, the previews of everyone in the group are away - that is the
    /// point of it - and their places, sizes and colours are untouched and come
    /// back when it goes off.
    /// </summary>
    public bool Compact { get; set; }

    /// <summary>
    /// Share one window with the other groups that ask for it, instead of
    /// having a list of its own.
    ///
    /// Two lists side by side are two windows to line up by hand every time
    /// either is moved, and nothing holds them together. Put together, they are
    /// one window with a header above each group's lines - the headers stay
    /// because the keys are per group, and a flat column of twenty pilots could
    /// not say which rotation a line belongs to.
    ///
    /// Means nothing without <see cref="Compact"/>; the card only offers it
    /// while that is ticked.
    /// </summary>
    public bool CompactShared { get; set; }

    /// <summary>
    /// Coming back to this rotation from somewhere else - another group, the
    /// browser - it carries on from the pilot it last sent the player to. Off,
    /// it starts over from the first pilot (or, going backwards, the last).
    /// Presses in quick succession always carry on: this is about coming back,
    /// not about a fast hand.
    /// </summary>
    public bool ResumeWhereLeft { get; set; } = true;

    /// <summary>Gesture text, e.g. "Alt+F1" or "Mouse5". Empty means unbound.</summary>
    public string? Next { get; set; }
    public string? Previous { get; set; }

    /// <summary>
    /// Per-member gestures that jump straight to one character, outside the
    /// rotation. Keyed by member key; a member without an entry simply has none.
    /// </summary>
    public Dictionary<string, string> MemberHotkeys { get; set; } = new();

    public string? HotkeyFor(string key) =>
        MemberHotkeys.TryGetValue(key, out var gesture) ? gesture : null;

    public void SetHotkey(string key, string? gesture)
    {
        if (string.IsNullOrWhiteSpace(gesture)) MemberHotkeys.Remove(key);
        else MemberHotkeys[key] = gesture;
    }

    /// <summary>
    /// The one group the on-screen gesture edits.
    ///
    /// It is an ordinary group in every other way - it has a colour, hotkeys and a
    /// rotation like the rest - because a rotation thrown together mid-fight needs
    /// exactly the same things as one built in advance, and giving it a parallel
    /// implementation would mean fixing everything twice.
    /// </summary>
    public bool Hot { get; set; }

    public List<string> Members { get; set; } = new();

    /// <summary>
    /// Members temporarily out of the rotation. Kept as a separate list rather
    /// than a flag on each member so an older config still loads.
    /// </summary>
    public List<string> Skipped { get; set; } = new();

    public bool IsSkipped(string key) =>
        Skipped.Any(s => s.Equals(key, StringComparison.OrdinalIgnoreCase));

    public void SetSkipped(string key, bool skipped)
    {
        Skipped.RemoveAll(s => s.Equals(key, StringComparison.OrdinalIgnoreCase));
        if (skipped) Skipped.Add(key);
    }

    /// <summary>
    /// Members this group skips only because they are in the hot group. Told apart
    /// from a skip the player set by hand, so that leaving the hot group gives
    /// back exactly what joining it took, and nothing else.
    /// </summary>
    public List<string> AutoSkipped { get; set; } = new();

    /// <summary>
    /// On the hot group only: the members whose other rotations have already
    /// been stepped over. Whoever is in <see cref="Members"/> but not here has
    /// just arrived; whoever is here but not in <see cref="Members"/> has just left.
    /// </summary>
    public List<string> Benched { get; set; } = new();

    public bool Holds(string key) =>
        Members.Any(m => m.Equals(key, StringComparison.OrdinalIgnoreCase));

    /// <summary>Takes a member out, and with them everything the group kept about them: the skip, the key of their own.</summary>
    public void Drop(string key)
    {
        var member = Members.FirstOrDefault(m => m.Equals(key, StringComparison.OrdinalIgnoreCase)) ?? key;
        Members.RemoveAll(m => m.Equals(key, StringComparison.OrdinalIgnoreCase));
        SetSkipped(member, false);
        AutoSkipped.RemoveAll(m => m.Equals(member, StringComparison.OrdinalIgnoreCase));
        SetHotkey(member, null);
    }

    /// <summary>Every collection a list or a dictionary, whatever a hand-edited file left as null.</summary>
    internal void Normalise()
    {
        Members ??= new();
        Skipped ??= new();
        AutoSkipped ??= new();
        Benched ??= new();
        MemberHotkeys ??= new();
        Name ??= "";
        Colour ??= "";
        ActiveColour ??= "";
    }
}
