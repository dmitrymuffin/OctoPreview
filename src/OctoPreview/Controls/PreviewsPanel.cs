using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using OctoPreview.Clients;
using OctoPreview.Config;
using OctoPreview.Localization;
using OctoPreview.Preview;

namespace OctoPreview.Controls;

/// <summary>
/// "Previews &amp; groups": an optional pilot library, the group navigator and
/// the inspector, each scrolling independently.
///
/// On the left the navigator - the pilot count, the profile in force with the
/// way to all the others, the way to every preview's settings, and one tree of
/// every group with its members under it. Every pilot, including those offline
/// or ungrouped, stays in the separate library. On the right the inspector of
/// whatever was picked there: a pilot, a group, all previews or a profile,
/// with a head that says what it is, blocks that scroll, and a foot with what
/// is done to it. A click on the left changes only the right.
///
/// The pilot library always keeps every pilot and adds them to groups without
/// removing other memberships. The profile is the outermost thing: the switch
/// beside a group says whether it works in the
/// profile in force, and a block whose values a profile keeps carries the
/// profile's mark after its name.
///
/// Files: this one is the frame, the pick and the refresh; Navigator is the
/// left pane's head, ProfileMenu the list of profiles under the
/// switcher, Tree the groups and pilots, Drag how a pilot is moved; Inspector
/// is the right pane's frame, and Pilot, Group, AllPreviews, Login, Profile and
/// Crops are what it shows.
/// </summary>
public sealed partial class PreviewsPanel : Grid
{
    private const double PilotListPortraitSize = 22;
    private const double PilotListRowHeight = 30;
    /// <summary>What the inspector is showing.</summary>
    private enum Pick { All, Pilot, Group, Profile, Account, Accounts }

    private readonly AppConfig _config;
    private readonly PreviewManager _previews;
    private readonly GroupService _groups;
    private readonly Action _save;

    /// <summary>Who the faces come from; null in a test, and then every face is initials.</summary>
    private readonly Portraits? _portraits;

    private Pick _pick = Pick.Pilot;
    private string _pilot = "";
    private string _account = "";
    private EveClient? _pilotClient;
    private HotkeyGroup? _group;
    private Profile? _profile;

    private readonly ColumnDefinition _navColumn = new() { Width = new GridLength(340) };

    /// <summary>A set-up guard: values written into controls by the code are not edits.</summary>
    private bool _syncing;

    // ---- what the rest of the window is told ----------------------------------

    /// <summary>Asked for a crop of this client. The window has to get out of the way first.</summary>
    public event Action<EveClient>? CropRequested;

    /// <summary>Something about a preview changed that the rest of the window needs to know.</summary>
    public event Action? Changed;

    /// <summary>A global hotkey was re-bound and has to be re-registered.</summary>
    public event Action? HotkeysChanged;

    /// <summary>A group was edited: its members, keys, look, or the profiles it works in.</summary>
    public event Action? GroupsChanged;

    /// <summary>The gestures, the login-screen keys or where new previews go were changed.</summary>
    public event Action? GesturesChanged;

    /// <summary>The hot group was cleared here - after the groups were said to have changed.</summary>
    public event Action? HotGroupEmptied;

    /// <summary>A profile was made active from this page. The settings already have it in force; the screen has to follow.</summary>
    public event Action<string>? ProfileSwitched;

    /// <summary>A profile was added, removed or renamed: the tray and the keys follow.</summary>
    public event Action? ProfilesRestructured;

    /// <summary>Where the switching hotkeys apply was changed; true means only while EVE is in front.</summary>
    public event Action<bool>? HotkeyScopeChanged;

    /// <summary>"Minimize inactive clients" was flipped; the setting is already saved.</summary>
    public event Action? MinimizeInactiveChanged;

    /// <summary>The login-screen previews are to go back to lining themselves up.</summary>
    public event Action? ReturnToStackRequested;

    /// <summary>
    /// Starts the import from another tool's settings and calls back with the
    /// profile made, if one was. The window's: it asks for a file and shows
    /// what the file holds over the whole window (Controls/ImportWindow).
    /// </summary>
    public Action<Action<Profile>>? Import { get; set; }

    /// <summary>The page's head: the profile, every preview's settings and "Add group", for the window to put at the top right.</summary>
    internal FrameworkElement HeaderAction { get; }

    public PreviewsPanel(AppConfig config, PreviewManager previews, GroupService groups, Action save, Portraits? portraits = null)
    {
        _config = config;
        _previews = previews;
        _groups = groups;
        _save = save;
        _portraits = portraits;

        HeaderAction = BuildHeadButtons();

        ColumnDefinitions.Add(_libraryColumn);
        ColumnDefinitions.Add(_navColumn);
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        _libraryPane = BuildPilotLibrary();
        Children.Add(_libraryPane);
        var navigator = BuildNavigator();
        navigator.Margin = new Thickness(0, 0, Ui.PaneGap, 0);
        SetColumn(navigator, 1);
        Children.Add(navigator);

        var inspector = BuildInspector();
        SetColumn(inspector, 2);
        Children.Add(inspector);

        // The navigator gives up some of its width on a narrow window, never all
        // of it: the inspector needs room for a row and its caption. Below
        // LibraryFoldsBelow the pilot library folds to its faces on its own (see
        // SetLibraryWidth): three full columns do not fit a laptop at 150 %.
        SizeChanged += (_, e) =>
        {
            _navColumn.Width = new GridLength(Math.Clamp(e.NewSize.Width * 0.30, 240, 340));
            SetLibraryWidth(e.NewSize.Width);
            CompactHead(e.NewSize.Width);
        };
        SetLibraryWidth(ActualWidth);

        AttachDrag();
        Refresh();
    }

    // ---- the refresh tick -------------------------------------------------------

    private string _rosterSignature = "";

    /// <summary>
    /// Re-reads everything and touches the panes only where something changed.
    /// Called on the window's tick, so "nothing changed" is the usual answer.
    /// </summary>
    public void Refresh(Diagnostics.UiTiming.Laps? laps = null)
    {
        using var accounts = _config.RememberAccounts();
        var roster = _groups.Roster(GroupKind.Character);
        laps?.Mark("page roster");

        // Building the roster is also what notices a pilot for the first time,
        // so the moment the set changes is the moment it is written down.
        var known = string.Join("|", roster.Select(e => e.Key));
        if (_rosterSignature.Length > 0 && known != _rosterSignature) _save();
        _rosterSignature = known;

        // Nobody picked yet, or the pick is gone: the first pilot, somebody
        // playing whenever anybody is; nobody at all - every preview's settings.
        // A pilot a group or an account still holds is not "gone" for being out
        // of the roster - forgotten, or known only from the settings files: their
        // row is on the page, and the pick bounced off it to the first pilot.
        if (_pick == Pick.Pilot && !roster.Any(e => Same(e.Key, _pilot))
            && (_pilot.Length == 0 || (_config.AccountKey(_pilot) is null && !_config.CharacterGroups.Any(g => g.Holds(_pilot)))))
        {
            _pilot = roster.FirstOrDefault()?.Key ?? "";
            if (_pilot.Length == 0) _pick = Pick.All;
        }
        if (_pick == Pick.Group && (_group is null || !_config.CharacterGroups.Contains(_group))) _pick = Pick.All;
        if (_pick == Pick.Profile && (_profile is null || !_config.Profiles.Contains(_profile))) _pick = Pick.All;
        if (_pick == Pick.Account && !_config.Accounts().Contains(_account)) _pick = Pick.All;

        _pilotClient = Client(roster, _pilot);

        RefreshNavigator(roster, laps);
        RefreshInspector();
        laps?.Mark("page inspector");
    }

    /// <summary>The tree and the inspector built again whatever they say - after a profile switch, a new hot group.</summary>
    public void Rebuild()
    {
        _librarySignature = "";
        _treeSignature = "";
        _inspectorSignature = "";
        Refresh();
    }

    /// <summary>Builds the faces again, so ones that were not to be had before - or are not wanted now - are as they should be.</summary>
    public void RefreshFaces() => Rebuild();

    private static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    /// <summary>What the player did on this page, in the dev log: groups, profiles, accounts, the library.</summary>
    private static void Did(string area, string what) => Diagnostics.DevLog.Note(area, what);

    private static string List(IEnumerable<string> keys) => string.Join(", ", keys);

    private static EveClient? Client(IReadOnlyList<RosterEntry> roster, string slot) =>
        slot.Length == 0 ? null : roster.FirstOrDefault(e => Same(e.Key, slot))?.Client;

    // ---- picking ------------------------------------------------------------------

    private void PickPilot(string slot)
    {
        if (_pick == Pick.Pilot && Same(_pilot, slot)) return;
        _pick = Pick.Pilot;
        _pilot = slot;
        _pilotClient = Client(_groups.Roster(GroupKind.Character), slot);
        Picked();
    }

    private void PickGroup(HotkeyGroup group)
    {
        if (_pick == Pick.Group && ReferenceEquals(_group, group)) return;
        _pick = Pick.Group;
        _group = group;
        Picked();
    }

    private void PickAccount(string key)
    {
        if (_pick == Pick.Account && _account == key) return;
        _pick = Pick.Account;
        _account = key;
        Picked();
    }

    private void PickAll()
    {
        if (_pick == Pick.All) return;
        _pick = Pick.All;
        Picked();
    }

    private void PickProfile(Profile profile)
    {
        if (_pick == Pick.Profile && ReferenceEquals(_profile, profile)) return;
        _pick = Pick.Profile;
        _profile = profile;
        Picked();
    }

    /// <summary>The pick changed: the tree lights the new one and the inspector starts again from its top.</summary>
    private void Picked()
    {
        if (_pick is not (Pick.Pilot or Pick.Account or Pick.Accounts)) ClearDragSelection();
        if (_pick != Pick.Accounts) _renamingAccount = null;
        _renaming = false;
        PaintPicks();
        ShowInspector(fromTop: true);
    }

    /// <summary>The name of the profile in force, as the profile's mark says it.</summary>
    private string ProfileName => L.Named(_config.Active.Name);

    /// <summary>Something about the groups changed here: saved, said, and the panes brought up to date.</summary>
    private void GroupsEdited()
    {
        _save();
        GroupsChanged?.Invoke();
        Refresh();
    }

    // ---- from outside ---------------------------------------------------------------

    /// <summary>Picks a pilot from outside - after a crop, so its owner is in view.</summary>
    public void Select(string slot)
    {
        if (_groups.Roster(GroupKind.Character).Any(e => Same(e.Key, slot))) PickPilot(slot);
    }

    /// <summary>Opens all previews at the login screens and where new previews go.</summary>
    public void ShowPlacement() => ShowAllAt("block.login");

    /// <summary>Opens all previews at "Visibility": the one home of the client's picture during a notification.</summary>
    public void ShowVisibility() => ShowAllAt("block.visibility");

    private void ShowAllAt(string block)
    {
        PickAll();
        BringBlockIntoView(block);
    }

    /// <summary>Makes a group, files it in the profile in force, and opens it with its name ready to type.</summary>
    public void AddGroup()
    {
        var group = _config.AddCharacterGroup(L.T("NewGroup", _config.CharacterGroups.Count(g => !g.Hot) + 1));
        Did("group", $"added '{group.Name}' ({group.Id})");
        OpenNewGroup(group);
    }

    private void OpenNewGroup(HotkeyGroup group)
    {
        GroupsEdited();
        PickGroup(group);
        StartRename();
        RevealInTree(group);
    }

    /// <summary>The wheel over a floating preview edits the same dial as the pilot's slider.</summary>
    public void SyncScale(string slot)
    {
        if (_dial is null || !(_pick == Pick.Pilot && Same(slot, _pilot) ||
            _pick == Pick.Account && _config.ScaleAccount(slot) == _account)) return;

        _syncing = true;
        try { _dial.SetSilently(_previews.EffectiveScale(slot)); }
        finally { _syncing = false; }
    }

    /// <summary>A drag moved a nameless preview: the corner picker shows the stack in its own place now.</summary>
    public void RefreshPlacement()
    {
        _paintPlacement?.Invoke();
    }

    /// <summary>Repaints the corner picker without claiming a drag caused it.</summary>
    public void RefreshPlacementQuietly() => _paintPlacement?.Invoke();
}
