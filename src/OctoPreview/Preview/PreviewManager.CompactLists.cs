using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using OctoPreview.Alerts;
using OctoPreview.Clients;
using OctoPreview.Config;
using OctoPreview.Localization;

namespace OctoPreview.Preview;

/// <summary>
/// A group shown as a list of lines instead of a tile per pilot: which groups
/// asked for one, what each line says this second, the mirror that opens
/// beside a hovered line, and the notifications of pilots who have no tile to
/// carry them.
/// </summary>
public sealed partial class PreviewManager
{
    private readonly Dictionary<string, CompactList> _lists = new();

    /// <summary>A rotation's order was changed by dragging its lines. The host saves and redraws the groups.</summary>
    public event Action? RotationReordered;

    /// <summary>
    /// The window a group's lines go into: its own, or the one shared by every
    /// group that asked to share. The compact flags are the active profile's, so
    /// this is an instance question now, not a static one.
    /// </summary>
    private const string SharedList = "shared";

    /// <summary>Whether this pilot is shown in a list rather than a preview of their own.</summary>
    private bool InCompactList(string character) =>
        character.Length > 0 && _config.CharacterGroups.Any(
            g => _config.GroupCompact(g) && _config.HoldsPilot(g, character));

    private string ListKey(HotkeyGroup group) => _config.GroupCompactShared(group) ? SharedList : group.Id;

    /// <summary>Opens a list for every group that asked for one, and closes the rest.</summary>
    private void SyncCompactLists()
    {
        var wanted = _config.CharacterGroups
            .Where(g => _config.GroupCompact(g))
            .Select(ListKey)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var gone in _lists.Keys.Where(key => !wanted.Contains(key)).ToList())
        {
            Diagnostics.DevLog.Note("list", $"- {gone}");
            try { _lists[gone].Close(); } catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); }
            _lists.Remove(gone);
        }

        foreach (var key in wanted)
        {
            if (_lists.ContainsKey(key)) continue;
            _lists[key] = OpenList(key);
            Diagnostics.DevLog.Note("list", $"+ {key} at {_lists[key].Left:0},{_lists[key].Top:0} width {_lists[key].Width:0}");
        }
    }

    private CompactList OpenList(string key)
    {
        var list = new CompactList { RoundCorners = _config.Preview.RoundCorners };

        // Opened into whatever state the lock is in, or a list made while
        // everything was nailed down would come up loose.
        list.SetClickThrough(!_config.Preview.Unlocked);

        list.SnapNeighbours = NeighbourRects;

        if (_config.CompactPlacements.TryGetValue(key, out var saved) && saved.Positioned)
        {
            if (saved.Width is > 0) list.Width = saved.Width.Value;

            // Brought home like a tile: saved on a screen that is not plugged in
            // today, it opened where nobody could see it until the screens changed.
            var home = StackLayout.OnScreen(new Point(saved.Left, saved.Top), list.Width, list.Height, Desktop());
            list.Left = home.X;
            list.Top = home.Y;
        }
        else
        {
            var work = SystemParameters.WorkArea;
            list.Left = work.Left + StackLayout.Edge;

            // The hot group sits at the bottom by default - that is where it is
            // asked for, and it is the one list that is there before anyone put a
            // pilot in it. Everything else stacks from the top. Height is not
            // known until it lays out, so this is an estimate the player drags
            // once and the placement remembers.
            var isHot = _config.CharacterGroups.Any(g => g.Hot && ListKey(g) == key);
            list.Top = isHot ? Math.Max(work.Top + StackLayout.Edge, work.Bottom - 140) : work.Top + StackLayout.Edge;
        }

        list.Picked += row =>
        {
            if (!_config.Preview.ClickToSwitch || row.Handle == IntPtr.Zero) return;

            // The same path as a click on a preview.
            SwitchTo(row.Handle, $"list line {(row.Name.Length > 0 ? row.Name : row.Key)} ({list.PickLagMs} ms late)");
        };

        // The pointer resting on a line opens the mirror beside it; leaving
        // every line closes it. This is the only way a list ever grows, and it
        // is the hand doing it.
        list.Hovered += (row, where) => Peek(list, row, where);

        // The player's own gestures, the same two a preview answers to.
        list.SkipGesture = MouseSkipGesture();
        list.HotGesture = MouseHotGesture();

        list.SkipToggled += row =>
        {
            if (row.Key.Length > 0) SkipRequested?.Invoke(row.Key);
        };

        list.HotRequested += row =>
        {
            if (row.Key.Length > 0) HotRequested?.Invoke(row.Key);
        };

        // The lines dragged into a new order: that is the rotation's new order,
        // laid into the places of the pilots who were shown.
        list.Reordered += (groupId, shown) =>
        {
            var group = _config.CharacterGroups.FirstOrDefault(g => g.Id == groupId);
            if (group is null) return;

            var before = string.Join(", ", group.Members);
            group.Members = CompactOrder.Apply(group.Members, shown.Select(pilot => _config.MemberKey(group, pilot)).ToList());
            Diagnostics.DevLog.Note("list", $"rotation {group.Name}: {before} -> {string.Join(", ", group.Members)}");

            RotationReordered?.Invoke();
            PaintCompactLists(DateTime.UtcNow);
        };

        list.FoldToggled += groupId =>
        {
            var group = _config.CharacterGroups.FirstOrDefault(g => g.Id == groupId);
            if (group is null) return;

            var folded = !_config.GroupCompactFolded(group);
            _config.SetGroupCompactFolded(group, folded);
            Diagnostics.DevLog.Note("list", $"{group.Name} {(folded ? "folded" : "opened")}");
            Save();

            _peek?.Hide();
            PaintCompactLists(DateTime.UtcNow);
        };

        list.Moved += () =>
        {
            Diagnostics.DevLog.Note("list", $"~ {key} moved to {list.Left:0},{list.Top:0} width {list.Width:0}");
            _config.CompactPlacements[key] = new PreviewPlacement
            {
                Left = list.Left, Top = list.Top, Width = list.Width, Positioned = true,
            };
            Save();
        };

        list.Show();
        return list;
    }

    /// <summary>Fills every open list with what its group is doing this moment.</summary>
    private void PaintCompactLists(DateTime now)
    {
        if (_lists.Count == 0) return;

        var clients = _tracker.Clients;
        var active = ActiveHandle();

        foreach (var (key, list) in _lists)
        {
            var groups = _config.CharacterGroups.Where(g => _config.GroupCompact(g) && ListKey(g) == key).ToList();
            if (groups.Count == 0) continue;

            var sections = new List<CompactSection>();

            foreach (var group in groups)
            {
                var rows = new List<CompactRow>();

                foreach (var member in group.Members)
                {
                    var client = AppConfig.IsAccount(member) ? GroupService.ResolveAccount(_config, clients, member)
                        : clients.FirstOrDefault(c => c.EffectiveCharacter.Equals(member, StringComparison.OrdinalIgnoreCase));

                    // Only pilots who are in the game. The list is a glance at the
                    // rotation as it stands; a member with no client drawn in grey
                    // read as "skipped" - the same grey - and said nothing a press
                    // could act on. The groups page still lists everyone.
                    if (client is null) continue;

                    // Held twice - by name and by the account they are on - is one line.
                    if (rows.Any(r => r.Handle == client.Handle)) continue;

                    var effects = Effects(client.Handle);

                    // Only what asked to be seen here. A rule can live on the
                    // tile alone, and in a list there is no tile to live on.
                    var top = effects?.Live(now).FirstOrDefault(e => e.Look.Row);

                    // The stack: everything here with a word, highest first. A
                    // flow has none - its numbers are on the line already.
                    var said = effects?.Live(now).Where(e => e.Look.Row && e.Label.Length > 0).ToList();

                    var pilot = client.EffectiveCharacter;

                    // What a tile's caption says of a window something is wrong
                    // with, and in the same order: losing the server first.
                    var note = client.Dropped ? L.T("HealthDropped") : HealthNote(client.Health);
                    var trouble = client.Dropped ? RowTrouble.Dropped : note is null ? RowTrouble.None : RowTrouble.Window;
                    rows.Add(new CompactRow(
                        Key: pilot,
                        Name: EffectiveLabel(pilot, pilot),
                        Handle: client?.Handle ?? IntPtr.Zero,
                        InGame: client is not null,
                        Active: client is not null && client.Handle == active,
                        Lamp: LampFor(pilot, client, top),
                        Role: Colours.FrameFor(pilot),
                        Alert: top is null ? null : Blend(top, now),
                        Word: said is { Count: > 0 } ? said[0].Label : "",
                        Readings: ReadingsFor(pilot, now, Surface.Compact),
                        Locked: client is not null && Diagnostics.Elevation.Outranks(client.Handle),
                        System: SystemLabelFor(pilot, now, alertActive: false, s => s.OnCompact),   // the pilot: a member may be an account
                        Meter: ShowsIncoming(Surface.Compact) ? MeterFor(pilot, now) : null,
                        Stack: said?.Select(e => e.Colour).ToArray(),
                        SittingOut: SittingOut(pilot),
                        Frame: Colours.ActiveFor(pilot),
                        Trouble: trouble,
                        Note: note ?? ""));
                }

                sections.Add(new CompactSection(L.Named(group.Name), rows, group.Id, _config.GroupCompactFolded(group)));
            }

            list.Skipped = new SkipLook(SkipShare, _config.Preview.SkipCross, _config.Preview.SkipStrike);
            list.MeterWanted = _config.Readings.Model != MeterModel.Numbers;
            list.SystemWanted = _config.SystemLabel.Show && _config.SystemLabel.OnCompact;
            list.Show(sections);
        }
    }

    /// <summary>
    /// The one dot that has to answer two questions, because the line has no
    /// picture to answer them with: is this pilot turning with the keys, and is
    /// anything happening to them.
    ///
    /// The alert wins while it lasts. A pilot who was benched and is now being
    /// scrammed is the pilot the player is looking for, and a grey dot beside a
    /// red line would be the tool arguing with itself.
    /// </summary>
    private RowLamp LampFor(string member, EveClient? client, Effect? top)
    {
        if (top is not null)
            return AlertEngine.IsAlarm(top.Key) ? RowLamp.Alarm : RowLamp.Notice;

        if (client is null) return RowLamp.Out;

        return SittingOut(member) ? RowLamp.Out : RowLamp.Turning;
    }

    /// <summary>The colour a line wears this instant: the rule's colour, faded with the blink.</summary>
    private static Color? Blend(Effect top, DateTime now)
    {
        var phase = EffectTrack.Phase(top, now);
        if (phase <= 0) return null;

        return Color.FromArgb((byte)(Math.Round(phase * 16) / 16 * 255), top.Colour.R, top.Colour.G, top.Colour.B);
    }

    // ---- the mirror a line opens under the pointer ----------------------------

    private ThumbnailWindow? _peek;

    /// <summary>How far the mirror sits from the list, so the two do not touch.</summary>
    private const double PeekGap = 6;

    /// <summary>
    /// Shows the hovered pilot beside their line, or takes the mirror away when
    /// the pointer has left every line.
    ///
    /// One window, re-aimed. Twenty lines hovered in turn are twenty sources on
    /// one DWM registration rather than twenty registrations - the thing that
    /// used to take the tool down when several arrived at once.
    ///
    /// Click-through, because it appears under the player's hand: a window that
    /// took the pointer would steal the hover that opened it and flicker itself
    /// in and out. It is layered from birth for the same reason a crop is; the
    /// flag means nothing added later.
    /// </summary>
    private void Peek(CompactList list, CompactRow? row, Rect rect)
    {
        if (row is not { InGame: true, Handle: var handle } || handle == IntPtr.Zero)
        {
            _peek?.Hide();
            return;
        }

        if (rect.IsEmpty) { _peek?.Hide(); return; }

        _peek ??= new ThumbnailWindow
        {
            AllowsTransparency = true,
            ClickThrough = true,
            ShowCaption = false,
            ThumbnailOpacity = 255,
        };

        // The same picture a tile of this client would show: with or without
        // the window's own frame, with the corners the previews have.
        _peek.ClientAreaOnly = _config.Preview.ClientAreaOnly;
        _peek.RoundCorners = _config.Preview.RoundCorners;

        _peek.SetSource(handle);

        var width = PreviewSettings.WidthForScale(_config.Preview.PeekScale);
        var source = _peek.QuerySourceSize();
        var aspect = source is { cx: > 0, cy: > 0 } ? (double)source.Value.cx / source.Value.cy : DefaultAspect;
        var height = _peek.HeightForWidth(width, aspect);

        _peek.Width = width;
        _peek.Height = height;

        // Beside the list, not over it, and on the side where there is room -
        // a list parked against the right edge opens its mirrors to the left.
        // The room is the list's own monitor's: measured against the main one,
        // a list on any other screen threw its mirror across to the main screen.
        var work = list.WorkArea() ?? SystemParameters.WorkArea;
        var right = list.Left + list.ActualWidth + PeekGap;
        var left = list.Left - PeekGap - width;

        _peek.Left = right + width <= work.Right ? right
                   : left >= work.Left          ? left
                   :                              Math.Max(work.Left, work.Right - width);

        // Centred on the line, then kept on the screen.
        _peek.Top = Math.Clamp(
            rect.Top + rect.Height / 2 - height / 2,
            work.Top,
            Math.Max(work.Top, work.Bottom - height));

        if (!_peek.IsVisible) _peek.Show();
        _peek.UpdateThumbnail();
    }

    // ---- notifications for pilots who are lines -------------------------------

    /// <summary>Notification tracks for the pilots who are in a list, since they have no tile to hold one.</summary>
    private readonly Dictionary<IntPtr, EffectTrack> _listEffects = new();

    /// <summary>The notifications alive on a client that has no tile of its own.</summary>
    private EffectTrack? Effects(IntPtr handle) =>
        _tiles.TryGetValue(handle, out var tile) ? tile.Effects : _listEffects.TryGetValue(handle, out var track) ? track : null;

    /// <summary>
    /// A notification for somebody who is a line rather than a tile. Kept by
    /// window handle, like everything else about a client, and thrown away with
    /// the client - a track per pilot who was ever alerted would outlive them.
    /// </summary>
    private void NoteForList(string character, string key, AlertLook look, Color colour, string label, int rank)
    {
        if (!InCompactList(character)) return;

        var client = _tracker.Clients.FirstOrDefault(
            c => c.EffectiveCharacter.Equals(character, StringComparison.OrdinalIgnoreCase));

        if (client is null) return;

        if (!_listEffects.TryGetValue(client.Handle, out var track))
            _listEffects[client.Handle] = track = new EffectTrack();

        track.Note(key, look, colour, label, rank, DateTime.UtcNow);
        if (!_pulse.IsEnabled) _pulse.Start();
    }
}
