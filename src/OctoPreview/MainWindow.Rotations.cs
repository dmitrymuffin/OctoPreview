using System;
using System.Linq;
using OctoPreview.Clients;
using OctoPreview.Config;
using OctoPreview.Diagnostics;
using OctoPreview.Hotkeys;
using OctoPreview.Interop;
using OctoPreview.Localization;

namespace OctoPreview;

/// <summary>
/// What happens when the rotations change: a profile is switched, a group is
/// edited, a pilot is skipped or pulled into the hot group - and the hotkeys
/// that follow from all of it.
///
/// Every edit ends the same way, whichever page or gesture made it: the hot
/// group's rule is applied, the settings are saved, the keys are bound again
/// and every page that shows a group is brought up to date.
/// </summary>
public sealed partial class MainWindow
{
    // ---- profiles ------------------------------------------------------------

    /// <summary>
    /// A profile was added, removed, or had its rotations reticked. Saving is not
    /// enough: the group cards carry the tags, and the rotations that answer their
    /// hotkeys have just changed.
    /// </summary>
    private void OnProfilesRestructured()
    {
        Save();

        BindHotkeys();
        _previewsPanel?.Rebuild();
        UpdateTrayProfiles();
    }

    /// <summary>
    /// Puts a profile in force and makes the screen agree with it: previews move,
    /// resize and recolour, crops are rebuilt, and the rotations this profile does
    /// not use stop answering their hotkeys.
    /// </summary>
    private void SwitchProfile(string id)
    {
        DevLog.Note("life", $"profile: switching to {id}");
        HangWatch.Doing("switching profile");
        _config.SwitchTo(id);

        // The hot group mutes others only where the profile uses it.
        _config.ReconcileHotGroup();
        Save();

        _previews.ApplyProfile();
        BindHotkeys();

        _previewsPanel?.Rebuild();
        UpdateTrayProfiles();
    }

    /// <summary>A profile by the name the player gave it, or the stand-in for one left unnamed.</summary>
    private static string NameOf(Profile profile) => L.Named(profile.Name);

    /// <summary>Keeps the tray menu showing the profiles that actually exist.</summary>
    private void UpdateTrayProfiles() =>
        _tray?.SetProfiles(
            _config.Profiles.Select(p => (p.Id, NameOf(p))).ToList(),
            _config.ActiveProfileId);

    // ---- groups ----------------------------------------------------------------

    /// <summary>
    /// A group changed - a drag, a cross, the gesture, the empty button. The
    /// hot group's rule is applied before anything is saved or drawn.
    /// </summary>
    private void OnGroupsChanged()
    {
        _config.ReconcileHotGroup();

        Save();
        UpdateTrayProfiles();

        // Rebinding on every edit keeps the keys in step with the list without a
        // save button to forget.
        BindHotkeys();

        // Membership and group colour both feed the frames, and both change here.
        _previews.ApplyFrameColours();

        UpdateStatus();
    }

    /// <summary>The same, for an edit made away from the group cards: they and the pilot list are redrawn as well.</summary>
    private void AfterPreviewAction()
    {
        OnGroupsChanged();
        _previews.RefreshSkipDim();
        _previewsPanel?.Refresh();
    }

    /// <summary>
    /// Saves the gesture settings and puts them into effect: the previews take a
    /// mouse gesture, the hotkey table takes a keyboard one, and everyone re-reads
    /// how far a pilot sitting out should fade.
    /// </summary>
    private void ApplyGestureSettings()
    {
        Save();

        _previews.ApplyGestures();
        _previews.RefreshSkipDim();
        _previews.LayoutUnplaced();
        BindHotkeys();
    }

    /// <summary>Steps over a pilot in every group that holds them, or stops doing so.</summary>
    private void ToggleSkipEverywhere(string slot)
    {
        // Out everywhere, or back in. "Back in" leaves alone the skips the hot
        // group put there: a hot pilot brought back is back in the hot rotation,
        // not suddenly in every other one as well.
        var (groups, isOut) = _config.ToggleSkipEverywhere(slot);
        if (groups.Count == 0)
        {
            DevLog.Note("skip", $"{slot}: no group holds this pilot - nothing to skip");
            return;
        }

        DevLog.Note("skip", $"{slot} {(isOut ? "skipped" : "back")} in {string.Join(", ", groups)}");
        AfterPreviewAction();
    }

    /// <summary>
    /// Puts a pilot into the hot group, or takes them out of it. This is the whole
    /// point of the group: a rotation assembled on the screen, mid-fight, without
    /// opening this window and without disturbing the rotations already set up.
    /// </summary>
    private void ToggleHotMembership(string slot)
    {
        var before = _config.CharacterGroups.Count;
        var group = _config.EnsureHotGroup(L.T("HotGroupName"));

        // The very first use of the gesture makes the group: the page builds its tree again.
        if (_config.CharacterGroups.Count != before) _previewsPanel?.Rebuild();

        if (group.Holds(slot))
        {
            group.Members.RemoveAll(n => string.Equals(n, slot, StringComparison.OrdinalIgnoreCase));
        }
        else
        {
            group.Members.Add(slot);

            // Joining is joining, not "joining, but stepped over". A pilot dropped
            // out earlier would otherwise arrive in the new group already skipped.
            group.SetSkipped(slot, false);
        }

        AfterPreviewAction();
    }

    // ---- hotkeys -----------------------------------------------------------------

    private void BindHotkeys()
    {
        // A safe start has no keys at all (StartHotkeys is not run). Every
        // settings edit comes through here, and without this the first one put
        // the mouse hook up with no window behind it: mouse bindings alive over
        // every program, keyboard ones dead, the switch run inside the hook.
        if (SafeStart.Active) return;

        _hotkeys.UnregisterAll();

        // Who gets a key that two bindings share is decided in HotkeyPlan: the
        // narrower meaning first, the cycle through every client last.
        var plan = HotkeyPlan.Build(_config, new HotkeyPlan.Actions
        {
            Global = action => action switch
            {
                // FocusNext already switches; this only tells the previews about it.
                "NextClient"     => () => NoteSwitch(_tracker.FocusNext(1)),
                "PreviousClient" => () => NoteSwitch(_tracker.FocusNext(-1)),
                "ToggleOverlays" => () => { _previews.ToggleOverlays(); _previewsPanel?.Refresh(); },
                // No crops outside developer mode, so no key claimed for them either.
                "ToggleCrops"    => _config.DeveloperMode ? () => { _previews.ToggleCrops(); _previewsPanel?.Refresh(); } : null,
                "ToggleLock"     => () => _previews.ToggleLock(),
                _ => null,
            },

            // A rotation or a member with nobody there says so, and the press goes
            // on to whatever else is bound to the key.
            Advance = (group, direction) => GoTo(_groupService.Advance(group, GroupKind.Character, direction),
                                                 $"{group.Name} {(direction > 0 ? "next" : "back")}"),
            Direct = key => GoTo(_groupService.Resolve(GroupKind.Character, key), $"straight to {key}"),
            Blank = direction => _groupService.AdvanceBlank(direction) is { } client && GoTo(client, "login screens"),

            // The keyboard half of the two gestures: with no pointer involved there
            // is no preview to aim at, and the client being looked at is the one
            // the player means.
            Skip = () => { if (ForegroundSlot() is { } slot) ToggleSkipEverywhere(slot); },
            Hot = () => { if (ForegroundSlot() is { } slot) ToggleHotMembership(slot); },
            PauseKeys = () => { _hotkeys.SetPaused(!_hotkeys.Paused); UpdateStatus(); },
        });

        // No key to end a pause with, no pause: switching the key off must not
        // leave the program deaf until a restart.
        if (_hotkeys.Paused && !plan.Any(e => e.Always))
        {
            _hotkeys.SetPaused(false);
            UpdateStatus();
        }

        foreach (var entry in plan) _hotkeys.Register(Input.Gesture.Parse(entry.Gesture), entry.Run, entry.Always, entry.Repeats);
    }

    /// <summary>
    /// Takes effect at once. The keyboard half means claiming or releasing every
    /// registered combination, which is why this goes through the manager rather
    /// than just writing the flag.
    /// </summary>
    private void ApplyHotkeyScope(bool onlyInEve)
    {
        _config.HotkeysOnlyInEve = onlyInEve;
        Save();

        _hotkeys.SetScope(onlyInEve);
        _hotkeys.NoteForeground(ForegroundState.InEve(_tracker.Clients));
        UpdateStatus();
    }

    /// <summary>The pilot whose client is in front, or nothing.</summary>
    private string? ForegroundSlot()
    {
        var foreground = ForegroundState.Front();
        if (foreground == IntPtr.Zero) return null;

        foreach (var client in _tracker.Clients)
        {
            if (client.Handle != foreground) continue;

            var slot = _previews.KeyOf(client.Handle) ?? client.Character;
            return slot.Length > 0 ? slot : null;
        }

        return null;
    }

    /// <summary>
    /// Tells the previews a switch was asked for, so the highlight follows the
    /// request rather than trailing the OS through a queue of activations.
    /// </summary>
    private void NoteSwitch(EveClient? client)
    {
        if (client is not null) _previews.NoteSwitchIntent(client.Handle);
    }

    /// <summary>Switches to a client. False when there was nobody to switch to.</summary>
    private bool GoTo(EveClient? client, string why)
    {
        if (client is null)
        {
            if (DevLog.Enabled) DevLog.Note("switch", "nobody to go to - press passed on");
            return false;
        }

        _previews.SwitchTo(client.Handle, why);
        return true;
    }
}
