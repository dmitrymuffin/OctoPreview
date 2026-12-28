using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using OctoPreview.Clients;
using OctoPreview.Config;
using OctoPreview.Localization;

namespace OctoPreview.Controls;

/// <summary>
/// How pilots are selected and moved or copied in the tree.
/// A preview of the dragged selection follows the pointer. Where it would
/// land, the group opens a place for it - a dashed row with the number it
/// will take - and a group's head edged in the accent takes it at its end. A
/// folded group opens when the drag rests on its head. The landing is worked
/// out for the tree as a whole (TreeLanding), not row by row, so it does not
/// blink between two rows. The lists scroll near their edges and on wheel
/// messages received through OLE's modal drag loop.
/// </summary>
public sealed partial class PreviewsPanel
{
    private const string DragFormat = "OctoPreview.TreePilot";

    private sealed class DragPayload
    {
        public required IReadOnlyList<string> Keys { get; init; }

        /// <summary>The group it was picked up from; null when it came from the pilots.</summary>
        public HotkeyGroup? Source { get; init; }
        public bool Library { get; init; }
    }

    private GhostAdorner? _ghost;
    private readonly HashSet<string> _dragKeys = new(StringComparer.OrdinalIgnoreCase);
    private HotkeyGroup? _dragSource;
    private string? _dragAnchor;
    private bool _dragMulti;
    private bool _dragLibrary;
    private DragPayload? _activeDrag;

    private const ModifierKeys SelectionModifiers = ModifierKeys.Control | ModifierKeys.Shift;

    private void ClearDragSelection()
    {
        _dragKeys.Clear();
        _dragSource = null;
        _dragAnchor = null;
        _dragMulti = false;
        _dragLibrary = false;
    }

    private IEnumerable<(string Key, HotkeyGroup? Source, NavRow Row)> DragRows() => _dragLibrary ? _libraryRows : _pilotRows;

    internal void SelectDragPilot(string key, HotkeyGroup? source, ModifierKeys modifiers, bool library = false)
    {
        if (!ReferenceEquals(source, _dragSource) || library != _dragLibrary) ClearDragSelection();
        _dragLibrary = library;
        _dragSource = source;
        var toggle = (modifiers & ModifierKeys.Control) != 0;
        var range = (modifiers & ModifierKeys.Shift) != 0;
        _dragMulti = toggle || range;

        if (range)
        {
            var keys = DragRows().Where(p => ReferenceEquals(p.Source, source)).Select(p => p.Key).ToList();
            var at = keys.FindIndex(k => Same(k, key));
            if (at < 0) return;
            var anchor = keys.FindIndex(k => _dragAnchor is not null && Same(k, _dragAnchor));
            if (anchor < 0)
            {
                _dragAnchor = key;
                anchor = at;
            }
            if (!toggle) _dragKeys.Clear();
            _dragKeys.UnionWith(keys.GetRange(Math.Min(anchor, at), Math.Abs(anchor - at) + 1));
        }
        else
        {
            _dragAnchor = key;
            if (!toggle) _dragKeys.Clear();
            if (!_dragKeys.Remove(key)) _dragKeys.Add(key);
        }
        PaintPicks();
    }

    /// <summary>How close to an edge of the tree a drag scrolls it, and by how much a step.</summary>
    private const double DragScrollBand = 40, DragScrollStep = 14;

    private void AttachDrag()
    {
        AllowDrop = true;
        PreviewDragOver += (_, e) =>
        {
            _ghost?.MoveTo(e.GetPosition(this));
            foreach (var scroll in new[] { _treeScroll, _libraryScroll })
            {
                if (scroll is null) continue;
                var at = e.GetPosition(scroll);
                if (at.X < 0 || at.X > scroll.ActualWidth || at.Y < 0 || at.Y > scroll.ActualHeight) continue;
                if (at.Y < DragScrollBand) scroll.ScrollToVerticalOffset(scroll.VerticalOffset - DragScrollStep);
                else if (at.Y > scroll.ActualHeight - DragScrollBand) scroll.ScrollToVerticalOffset(scroll.VerticalOffset + DragScrollStep);
            }
        };
    }

    /// <summary>
    /// Lets a row be picked up. Nothing happens until the pointer has moved a few
    /// pixels with the button down, so a click still picks the pilot and only a
    /// deliberate pull becomes a drag.
    /// </summary>
    private void Draggable(NavRow row, string key, HotkeyGroup? source, bool library = false)
    {
        var start = new Point();
        var armed = false;

        row.Picked += () =>
        {
            SelectDragPilot(key, source, ModifierKeys.None, library);
            if (AppConfig.IsAccount(key)) PickAccount(key);
            else PickPilot(key);
        };
        row.Doubled += () =>
        {
            if ((Keyboard.Modifiers & SelectionModifiers) == 0) SwitchToClient(key);
        };
        row.Root.PreviewMouseLeftButtonDown += (_, e) =>
        {
            armed = !NavRow.OwnControl(e.OriginalSource);
            if (armed) row.Root.Focus();
            start = e.GetPosition(row.Root);
        };
        row.Root.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Delete || Keyboard.Modifiers != ModifierKeys.None ||
                !ReferenceEquals(e.OriginalSource, row.Root) || source is null ||
                !ReferenceEquals(source, _dragSource)) return;

            e.Handled = true;
            if (!e.IsRepeat) RemoveSelectedMembers(ConfirmRemoveMembers);
        };
        row.Root.PreviewMouseLeftButtonUp += (_, e) =>
        {
            var modifiers = Keyboard.Modifiers & SelectionModifiers;
            if (armed && !NavRow.OwnControl(e.OriginalSource) && modifiers != ModifierKeys.None)
            {
                SelectDragPilot(key, source, modifiers, library);
                e.Handled = true;
            }
            armed = false;
        };
        row.Root.PreviewMouseMove += (_, e) =>
        {
            if (!armed || e.LeftButton != MouseButtonState.Pressed) { armed = false; return; }
            var now = e.GetPosition(row.Root);
            if (Math.Abs(now.X - start.X) < 6 && Math.Abs(now.Y - start.Y) < 6) return;

            armed = false;
            var selection = library == _dragLibrary && ReferenceEquals(source, _dragSource) && _dragKeys.Contains(key);
            var dragged = (library ? _libraryRows : _pilotRows).Where(p => ReferenceEquals(p.Source, source) &&
                (selection ? _dragKeys.Contains(p.Key) : ReferenceEquals(row, p.Row))).ToArray();
            if (dragged.Length == 0) return;

            var payload = new DragPayload { Keys = dragged.Select(p => p.Key).ToArray(), Source = source, Library = library };
            _activeDrag = payload;
            try
            {
                PaintPicks();
                BeginGhost(dragged.Select(p => (FrameworkElement)p.Row.Root).ToArray(), e.GetPosition(this));
                using var wheel = new Input.DragWheel(ScrollDuringDrag);
                DragDrop.DoDragDrop(row.Root, new DataObject(DragFormat, payload), DragDropEffects.Move | DragDropEffects.Copy);
            }
            catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); }
            finally
            {
                EndGhost();
                ShowLanding(null, null);
                _activeDrag = null;
                PaintPicks();
            }
        };
    }

    private bool ScrollDuringDrag(Point screen, int delta)
    {
        foreach (var scroll in new[] { _treeScroll, _libraryScroll })
        {
            if (scroll is null || !scroll.IsVisible) continue;
            var at = scroll.PointFromScreen(screen);
            if (at.X < 0 || at.X > scroll.ActualWidth || at.Y < 0 || at.Y > scroll.ActualHeight) continue;
            scroll.ScrollToVerticalOffset(scroll.VerticalOffset - delta / 120.0 * 60);
            return true;
        }
        return false;
    }

    private static DragDropEffects DropEffect(DragEventArgs e, DragPayload payload, HotkeyGroup? target) =>
        DropEffect((e.KeyStates & DragDropKeyStates.ShiftKey) != 0, payload, target);

    private static DragDropEffects DropEffect(bool shift, DragPayload payload, HotkeyGroup? target)
    {
        if (target is null && (shift || payload.Source is null)) return DragDropEffects.None;
        return payload.Library || shift && !ReferenceEquals(payload.Source, target) ? DragDropEffects.Copy : DragDropEffects.Move;
    }

    /// <summary>
    /// What a drop on a group would do. A copy that would add nobody - they are
    /// all in the group already - is no drop at all, and the pointer says so.
    /// </summary>
    private DragDropEffects LandingEffect(bool shift, DragPayload payload, HotkeyGroup target)
    {
        var effect = DropEffect(shift, payload, target);
        return effect == DragDropEffects.Copy && _config.Joining(target, payload.Keys).Count == 0 ? DragDropEffects.None : effect;
    }

    private void DropPilots(DragEventArgs e, HotkeyGroup? target, int at)
    {
        if (e.Data.GetData(DragFormat) is not DragPayload payload) return;
        e.Effects = DropEffect(e, payload, target);
        if (e.Effects != DragDropEffects.None)
            TransferPilots(payload.Keys, payload.Source, target, at, copy: e.Effects == DragDropEffects.Copy);
    }

    // ---- where it lands -----------------------------------------------------------------

    /// <summary>How long a drag rests on a folded group's head before the group opens.</summary>
    internal static readonly TimeSpan SpringAfter = TimeSpan.FromMilliseconds(650);

    private static readonly Duration GapTime = new(TimeSpan.FromMilliseconds(120));

    private (HotkeyGroup Group, int At, TreeSlotKind On)? _land;
    private Border? _gap;
    private Border? _gapBadge;
    private TextBlock? _gapName;
    private bool _overTree;
    private DispatcherTimer? _spring;
    private HotkeyGroup? _springGroup;

    /// <summary>Where the drag would land now: the group, the place in it, and what the pointer is on. Null: nowhere.</summary>
    internal (HotkeyGroup Group, int At, TreeSlotKind On)? Landing => _land;

    /// <summary>
    /// The tree takes drops as a whole. One answer for every point of it, so
    /// the pointer crossing from a row to the next changes nothing it should not.
    /// </summary>
    private void TreeTarget(ScrollViewer tree)
    {
        tree.AllowDrop = true;
        tree.DragEnter += (_, _) => _overTree = true;
        tree.DragOver += (_, e) =>
        {
            e.Handled = true;
            _overTree = true;
            e.Effects = e.Data.GetData(DragFormat) is DragPayload payload
                ? OverTree(e.GetPosition(_treeStack).Y, payload, (e.KeyStates & DragDropKeyStates.ShiftKey) != 0)
                : DragDropEffects.None;
        };
        tree.DragLeave += (_, _) =>
        {
            // Crossing from one row to the next is a leave and an enter in one
            // breath; only a leave that nothing follows is the pointer gone.
            _overTree = false;
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                if (!_overTree) ShowLanding(null, null);
            });
        };
        tree.Drop += (_, e) =>
        {
            e.Handled = true;
            var drop = _land ?? LandingAt(e.GetPosition(_treeStack).Y);
            ShowLanding(null, null);
            if (drop is { } at) DropPilots(e, at.Group, at.At);
        };
    }

    /// <summary>The drag is at this height of the tree: shows where it would land and says what the drop would do.</summary>
    private DragDropEffects OverTree(double y, DragPayload payload, bool shift)
    {
        var drop = LandingAt(y);
        var effect = drop is { } at ? LandingEffect(shift, payload, at.Group) : DragDropEffects.None;
        ShowLanding(effect == DragDropEffects.None ? null : drop, payload);
        return effect;
    }

    /// <summary>A drag over the tree without OLE, for the tests: the same steps as the real one.</summary>
    internal DragDropEffects DragOverTree(double y, IReadOnlyList<string> keys, HotkeyGroup? source, bool library = false, bool shift = false) =>
        OverTree(y, new DragPayload { Keys = keys, Source = source, Library = library }, shift);

    /// <summary>The drag left the tree, for the tests.</summary>
    internal void DragLeftTree() => ShowLanding(null, null);

    /// <summary>
    /// Where a drag at this height of the tree lands. The rows are read where
    /// they lie without the gap opened for the landing, and on the gap itself
    /// the landing stays - or it would chase the rows it has pushed away.
    /// </summary>
    internal (HotkeyGroup Group, int At, TreeSlotKind On)? LandingAt(double y)
    {
        var (gapTop, gapHeight) = _gap is { Parent: not null } gap
            ? (gap.TranslatePoint(new Point(), _treeStack).Y, gap.ActualHeight)
            : (0.0, 0.0);
        if (TreeLanding.WithoutGap(y, gapTop, gapHeight) is not { } plain) return _land;

        double Top(UIElement row) => TreeLanding.TopWithoutGap(row.TranslatePoint(new Point(), _treeStack).Y, gapTop, gapHeight);

        var slots = new List<TreeSlot>();
        for (var g = 0; g < _groupBlocks.Count; g++)
        {
            var block = _groupBlocks[g];
            var count = block.Group.Members.Count;
            slots.Add(new TreeSlot(g, TreeSlotKind.Head, 0, Top(block.Head.Root), block.Head.Root.ActualHeight, count));
            if (block.Empty is { } empty) slots.Add(new TreeSlot(g, TreeSlotKind.Empty, 0, Top(empty), empty.ActualHeight, count));
            for (var i = 0; i < block.Rows.Count; i++)
                slots.Add(new TreeSlot(g, TreeSlotKind.Member, i, Top(block.Rows[i].Root), block.Rows[i].Root.ActualHeight, count));
        }

        return TreeLanding.At(slots, plain) is { } drop ? (_groupBlocks[drop.Group].Group, drop.At, drop.On) : null;
    }

    /// <summary>
    /// Shows where the drag would land, and only one place at a time: the gap
    /// among the members, the dashed place of an empty group lit, or a head
    /// edged - the end of its group, and the only sign a folded group gives
    /// until it opens.
    /// </summary>
    private void ShowLanding((HotkeyGroup Group, int At, TreeSlotKind On)? drop, DragPayload? payload)
    {
        if (drop is { } now && _land is { } was && ReferenceEquals(now.Group, was.Group) && now.At == was.At && now.On == was.On) return;
        if (drop is null && _land is null) return;
        _land = drop;

        foreach (var block in _groupBlocks)
        {
            block.Head.ShowTarget(false);
            block.LightEmpty?.Invoke(false);
        }
        _spring?.Stop();

        if (drop is not { } at || payload is null || _groupBlocks.FirstOrDefault(b => ReferenceEquals(b.Group, at.Group)) is not { } target)
        {
            RemoveGap();
            return;
        }

        if (at.On == TreeSlotKind.Head) target.Head.ShowTarget(true);

        if (target.Body is null)
        {
            // Folded: the head is all there is to show; resting on it opens the group.
            target.Head.ShowTarget(true);
            RemoveGap();
            Spring(at.Group);
            return;
        }
        if (target.Empty is not null)
        {
            target.LightEmpty?.Invoke(true);
            RemoveGap();
            return;
        }

        var reorder = !payload.Library && ReferenceEquals(payload.Source, at.Group);
        if (!reorder && _config.Joining(at.Group, payload.Keys).Count == 0)
        {
            // A move of somebody the group already holds: they leave the old group, and nothing is added here.
            target.Head.ShowTarget(true);
            RemoveGap();
            return;
        }
        PlaceGap(target, at.At, payload, reorder);
    }

    /// <summary>Opens the place in the group where the dragged pilot will stand, with the number they will have.</summary>
    private void PlaceGap(GroupBlock block, int at, DragPayload payload, bool reorder)
    {
        var body = block.Body!;
        var gap = _gap ??= BuildGap();
        var fresh = gap.Parent is null;
        if (gap.Parent is Panel old) old.Children.Remove(gap);

        // Moving within the group, the dragged rows above the place leave it: the number is the one after they have.
        var place = reorder
            ? at - block.Group.Members.Take(at).Count(m => payload.Keys.Contains(m, StringComparer.OrdinalIgnoreCase))
            : at;
        _gapBadge!.Child = Ui.Badge(place + 1, skipped: true);
        _gapName!.Text = payload.Keys.Count > 1 ? L.T("PilotsCount", payload.Keys.Count)
            : AppConfig.IsAccount(payload.Keys[0]) ? AccountTitle(payload.Keys[0])
            : _groups.Describe(GroupKind.Character, payload.Keys[0]).Title;

        body.Children.Insert(Math.Clamp(at, 0, body.Children.Count), gap);

        gap.BeginAnimation(HeightProperty, null);
        gap.BeginAnimation(OpacityProperty, null);
        if (fresh && Shell.Motion)
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            gap.BeginAnimation(HeightProperty, new DoubleAnimation(0, PilotListRowHeight, GapTime) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
            gap.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, GapTime) { FillBehavior = FillBehavior.Stop });
        }
    }

    private Border BuildGap()
    {
        var edge = new Rectangle
        {
            Stroke = Ui.Accent,
            StrokeThickness = 1.5,
            StrokeDashArray = new DoubleCollection { 4, 3 },
            RadiusX = 6,
            RadiusY = 6,
            Fill = Ui.AccentWash,
        };
        _gapBadge = new Border { VerticalAlignment = VerticalAlignment.Center };
        _gapName = new TextBlock
        {
            Foreground = Ui.Ink,
            FontSize = Ui.BodySize,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(Ui.Gap2, 0, Ui.Gap2, 0),
        };
        var line = new Grid { Margin = new Thickness(34, 0, 4, 0) };
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        line.Children.Add(_gapBadge);
        Grid.SetColumn(_gapName, 1);
        line.Children.Add(_gapName);

        var layers = new Grid();
        layers.Children.Add(edge);
        layers.Children.Add(line);
        var gap = new Border
        {
            Child = layers,
            Height = PilotListRowHeight,
            Margin = new Thickness(Ui.Gap2, 0, 2, 0),
            ClipToBounds = true,
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(gap, "tree.landing");
        return gap;
    }

    private void RemoveGap()
    {
        if (_gap?.Parent is Panel holder) holder.Children.Remove(_gap);
    }

    /// <summary>The tree is being built again: the rows the landing was shown on are gone.</summary>
    private void ForgetLanding()
    {
        RemoveGap();
        _land = null;
        _spring?.Stop();
    }

    /// <summary>A drag resting on a folded group's head opens the group, so the place in it can be chosen.</summary>
    private void Spring(HotkeyGroup group)
    {
        _springGroup = group;
        if (_spring is null)
        {
            _spring = new DispatcherTimer { Interval = SpringAfter };
            _spring.Tick += (_, _) =>
            {
                _spring.Stop();
                SpringOpen();
            };
        }
        _spring.Stop();
        _spring.Start();
    }

    /// <summary>What the spring does when its time is up; the tests call it without waiting.</summary>
    internal void SpringOpen()
    {
        if (_springGroup is not { Collapsed: true } group || _land is not { On: TreeSlotKind.Head } at || !ReferenceEquals(at.Group, group)) return;
        Did("group", $"'{group.Name}' opened under a drag");
        Fold(group, collapse: false);
    }

    /// <summary>
    /// The pilot library: a member dragged out of a group and dropped here leaves
    /// the group - a pilot or an account alike. What is dragged out of the library
    /// itself is not a member of anything and drops nowhere here.
    /// </summary>
    private void BinTarget(UIElement area)
    {
        area.AllowDrop = true;
        area.DragOver += (_, e) =>
        {
            e.Handled = true;
            ShowLanding(null, null);
            e.Effects = e.Data.GetData(DragFormat) is DragPayload payload
                ? DropEffect(e, payload, null) : DragDropEffects.None;
        };
        area.Drop += (_, e) =>
        {
            e.Handled = true;
            DropPilots(e, null, 0);
        };
    }

    /// <summary>Applies the entire drop in tree order and refreshes once.</summary>
    internal void TransferPilots(IReadOnlyList<string> keys, HotkeyGroup? source, HotkeyGroup? target, int at, bool copy)
    {
        var moving = keys.Where(key => source is null || source.Holds(key)).ToArray();
        if (moving.Length == 0) return;

        if (target is not null && ReferenceEquals(source, target))
        {
            var selected = moving.ToHashSet(StringComparer.OrdinalIgnoreCase);
            at -= target.Members.Take(at).Count(selected.Contains);
            target.Members.RemoveAll(selected.Contains);
            target.Members.InsertRange(Math.Clamp(at, 0, target.Members.Count), moving);
        }
        else
        {
            // Each as what it is: an account goes in as the account, a pilot as the pilot.
            if (source is not null && !copy)
                foreach (var key in moving) UnlinkMember(source, key);
            if (target is not null)
            {
                var joined = _config.JoinMembers(target, moving, at);
                if (joined.Count == 0 && (source is null || copy)) return;
                _config.ApplyHotGroupBench(target, joined);
            }
        }

        if (target is not null) target.Collapsed = false;
        Did("group", (source, target) switch
        {
            (_, null)                                  => $"took {List(moving)} out of '{source!.Name}'",
            var (s, t) when ReferenceEquals(s, t)      => $"reordered '{t!.Name}' at {at}: {List(t.Members)}",
            (null, _)                                  => $"put {List(moving)} into '{target.Name}' at {at}",
            _                                          => $"{(copy ? "copied" : "moved")} {List(moving)} from '{source!.Name}' into '{target!.Name}' at {at}",
        });
        ClearDragSelection();
        GroupsEdited();
    }

    /// <summary>Takes a pilot out of a group, with the skip and the key they had in it.</summary>
    private void RemoveMember(HotkeyGroup group, string key)
    {
        Did("group", $"took {key} out of '{group.Name}'");
        UnlinkMember(group, key);
        GroupsEdited();
    }

    internal void RemoveSelectedMembers(Func<HotkeyGroup, IReadOnlyList<string>, bool> confirm)
    {
        if (_dragSource is not { } source || _activeDrag is not null) return;
        var selected = source.Members.Where(_dragKeys.Contains).ToArray();
        if (selected.Length == 0 || !confirm(source, selected)) return;
        TransferPilots(selected, source, target: null, at: 0, copy: false);
    }

    private bool ConfirmRemoveMembers(HotkeyGroup group, IReadOnlyList<string> members)
    {
        if (Window.GetWindow(this) is not { } owner) return false;
        var name = L.Named(group.Name);
        var message = members.Count == 1
            ? L.T("MemberRemoveAsk", AppConfig.IsAccount(members[0]) ? AccountTitle(members[0]) : members[0], name)
            : L.T("MembersRemoveAsk", name, members.Count);
        return MessageBox.Show(owner, message, L.T("MemberRemoveTip"),
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
    }

    private static void UnlinkMember(HotkeyGroup group, string key) => group.Drop(key);

    private void BeginGhost(IReadOnlyList<FrameworkElement> sources, Point at)
    {
        EndGhost();
        if (AdornerLayer.GetAdornerLayer(this) is not { } layer) return;
        _ghost = new GhostAdorner(this, sources);
        layer.Add(_ghost);
        _ghost.MoveTo(at);
    }

    private void EndGhost()
    {
        if (_ghost is null) return;
        AdornerLayer.GetAdornerLayer(this)?.Remove(_ghost);
        _ghost = null;
    }
}
