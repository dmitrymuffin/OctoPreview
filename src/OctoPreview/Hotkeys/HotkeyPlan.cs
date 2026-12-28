using System;
using System.Collections.Generic;
using System.Linq;
using OctoPreview.Config;
using OctoPreview.Input;

namespace OctoPreview.Hotkeys;

/// <summary>
/// Every binding the window claims, in the order a shared key is offered to them.
///
/// Order is the whole point. The manager offers a press to each meaning of a key in
/// turn until one takes it, so when two things share a key the first one bound wins.
/// That used to be whatever the window happened to bind first - the global keys - so
/// Tab on a rotation and Tab on "next client" walked every client alphabetically,
/// and the rotation the player had arranged never saw a press. The rule now: the
/// narrower meaning first. A rotation before the cycle through every client; the
/// login screens before either, because they step aside once everyone is in.
///
/// Pure: the actions come in as delegates, so the order can be tested without a
/// window, a hook or a client.
/// </summary>
public static class HotkeyPlan
{
    /// <summary>
    /// One gesture and one meaning for it. <see cref="Run"/> says whether it took the press.
    /// <see cref="Repeats"/>: a held key steps again on every auto-repeat - the rotations,
    /// as in EVE-X Preview (owner, 02.12); everything else acts once per press.
    /// </summary>
    public sealed record Entry(string Gesture, string What, Func<bool> Run, bool Always = false, bool Repeats = false);

    /// <summary>What the bindings do, supplied by the window.</summary>
    public sealed class Actions
    {
        /// <summary>A global action by its config name, or null for a name this build does not know.</summary>
        public required Func<string, Action?> Global { get; init; }

        /// <summary>Steps a rotation. False when it had nobody to go to.</summary>
        public required Func<HotkeyGroup, int, bool> Advance { get; init; }

        /// <summary>Goes straight to one member. False when they are not there.</summary>
        public required Func<string, bool> Direct { get; init; }

        /// <summary>Steps the login screens. False once there are none.</summary>
        public required Func<int, bool> Blank { get; init; }

        public required Action Skip { get; init; }
        public required Action Hot { get; init; }

        /// <summary>Pauses the program's keys or ends the pause. Null: no such key.</summary>
        public Action? PauseKeys { get; init; }
    }

    /// <summary>The global actions that cycle every client - the broadest meaning a key can have.</summary>
    private static readonly HashSet<string> Cycles = new(StringComparer.Ordinal) { "NextClient", "PreviousClient" };

    public static IReadOnlyList<Entry> Build(AppConfig config, Actions actions)
    {
        var plan = new List<Entry>();

        void Add(string? gesture, string what, Func<bool> run, bool always = false, bool repeats = false)
        {
            if (!string.IsNullOrWhiteSpace(gesture)) plan.Add(new Entry(gesture, what, run, always, repeats));
        }

        // The pause before everything: it is the one key that has to answer
        // while the rest are let go, and on a shared key it wins.
        if (config.Preview.PauseKeysEnabled && actions.PauseKeys is { } pause)
            Add(config.Preview.PauseKeysGesture, "PauseKeys", () => { pause(); return true; }, always: true);

        // The toggles first: they mean one thing wherever they are pressed.
        foreach (var binding in config.Hotkeys.Where(b => !Cycles.Contains(b.Action)))
            if (actions.Global(binding.Action) is { } act)
                Add(binding.Gesture, binding.Action, () => { act(); return true; });

        // A keyboard gesture drops whoever is in front. A mouse one belongs to the
        // preview under the pointer and is handled there - claiming it globally
        // would take the same click away from every other window on the desktop.
        if (config.Preview.SkipGestureEnabled && Keyboard(config.Preview.SkipGesture))
            Add(config.Preview.SkipGesture, "Skip", () => { actions.Skip(); return true; });

        if (config.Preview.HotGestureEnabled && Keyboard(config.Preview.HotGesture))
            Add(config.Preview.HotGesture, "Hot", () => { actions.Hot(); return true; });

        // The login screens have no name to file a group under, so their rotation
        // is a pair of keys of its own, outside the profiles. Before the groups,
        // and yielding when there is no login screen left: the same Mouse4 then
        // steps through the login screens until everyone is in, and through the
        // pilots after.
        Add(config.Preview.BlankNext,     "BlankNext",     () => actions.Blank(1), repeats: true);
        Add(config.Preview.BlankPrevious, "BlankPrevious", () => actions.Blank(-1), repeats: true);

        foreach (var group in Claiming(config))
        {
            var captured = group;
            Add(captured.Next,     $"{captured.Name} forward", () => actions.Advance(captured, 1), repeats: true);
            Add(captured.Previous, $"{captured.Name} back",    () => actions.Advance(captured, -1), repeats: true);

            // Straight to one character, bypassing the rotation entirely.
            foreach (var (member, gesture) in captured.MemberHotkeys)
            {
                var key = member;
                Add(gesture, $"{captured.Name} -> {key}", () => actions.Direct(key));
            }
        }

        // Last: the cycle through every client, for a key nothing narrower wanted.
        foreach (var binding in config.Hotkeys.Where(b => Cycles.Contains(b.Action)))
            if (actions.Global(binding.Action) is { } act)
                Add(binding.Gesture, binding.Action, () => { act(); return true; }, repeats: true);

        return plan;
    }

    /// <summary>
    /// The rotations that claim keys right now: switched on, and used by the profile
    /// in force. A group switched off, or one this setup does not use, keeps its
    /// members and gestures and simply is not bound.
    /// </summary>
    private static IEnumerable<HotkeyGroup> Claiming(AppConfig config) =>
        config.CharacterGroups.Where(g => g.Enabled && config.Active.Uses(g));

    private static bool Keyboard(string? gesture)
    {
        var parsed = Gesture.Parse(gesture);
        return !parsed.IsEmpty && !parsed.IsMouse;
    }

    /// <summary>Which part of a group a clashing key belongs to.</summary>
    public enum Role { Forward, Back, Member }

    /// <summary>A group that is bound to the same key, and as what.</summary>
    public sealed record Clash(HotkeyGroup Group, Role Role, string? Member = null);

    /// <summary>
    /// The rotations that answer to this key as well. Only the ones that actually
    /// claim keys: a group switched off, or out of the profile, clashes with nothing.
    /// </summary>
    public static IReadOnlyList<Clash> ClashesWith(AppConfig config, string? gesture)
    {
        var wanted = Gesture.Parse(gesture);
        if (wanted.IsEmpty) return Array.Empty<Clash>();

        bool Same(string? other) => Gesture.Parse(other) == wanted;

        var clashes = new List<Clash>();
        foreach (var group in Claiming(config))
        {
            if (Same(group.Next)) clashes.Add(new Clash(group, Role.Forward));
            if (Same(group.Previous)) clashes.Add(new Clash(group, Role.Back));
            foreach (var (member, key) in group.MemberHotkeys)
                if (Same(key)) clashes.Add(new Clash(group, Role.Member, member));
        }

        return clashes;
    }
}
