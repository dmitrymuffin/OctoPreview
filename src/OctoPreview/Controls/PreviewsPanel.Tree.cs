using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using OctoPreview.Clients;
using OctoPreview.Config;
using OctoPreview.Input;
using OctoPreview.Localization;

namespace OctoPreview.Controls;

/// <summary>
/// The navigator's tree: every group in its own order with its members under
/// it. The complete pilot library scrolls separately beside this tree.
///
/// A group's head says its name, its key, how many it holds, and - with the
/// switch at its end - whether it works in the profile in force. A group that
/// does not stays where it is, quieter. A member's row is its place in the
/// group, its face with the lamp, its name and its own key; under the pointer
/// it offers the key, the skip and the cross. A pilot in two groups is in the
/// tree twice, and picking one lights both.
///
/// A group's members sit in a body of their own under the head, so the group
/// folds and unfolds as one piece - the body's height glides, the chevron
/// turns - and a drag has one place to open a gap in.
/// </summary>
public sealed partial class PreviewsPanel
{
    // Transparent, not empty: the strips between rows take the pointer too, so a drag crossing one stays in the tree.
    private readonly StackPanel _treeStack = new() { Margin = new Thickness(4, 2, Ui.ScrollGutter, 12), Background = Brushes.Transparent };
    private ScrollViewer? _treeScroll;
    private string _treeSignature = "";

    private readonly List<(string Key, HotkeyGroup? Source, NavRow Row)> _pilotRows = new();
    private readonly List<(HotkeyGroup Group, NavRow Row)> _groupRows = new();
    private readonly List<GroupBlock> _groupBlocks = new();

    /// <summary>A group as the tree shows it: the head, the chevron's turn, and - unless folded - the body with the members' rows or the dashed empty place.</summary>
    private sealed class GroupBlock
    {
        public required HotkeyGroup Group { get; init; }
        public required NavRow Head { get; init; }
        public required RotateTransform Turn { get; init; }
        public StackPanel? Body { get; init; }
        public FrameworkElement? Empty { get; set; }
        public Action<bool>? LightEmpty { get; set; }
        public List<NavRow> Rows { get; } = new();
    }

    private static readonly Duration FoldTime = new(TimeSpan.FromMilliseconds(180));
    private readonly HashSet<HotkeyGroup> _folding = new();
    private readonly List<(string Key, Ellipse Lamp)> _lamps = new();

    private UIElement BuildTree()
    {
        _treeScroll = Ui.PaneScroll(_treeStack);
        _treeScroll.Background = Brushes.Transparent;
        AutomationProperties.SetAutomationId(_treeScroll, "previews.tree");
        TreeTarget(_treeScroll);
        return _treeScroll;
    }

    /// <summary>Builds the tree again when what it says has changed; otherwise only the lamps are repainted.</summary>
    private void RefreshTree(IReadOnlyList<RosterEntry> roster)
    {
        var signature = TreeSignature(roster);
        if (signature != _treeSignature)
        {
            _treeSignature = signature;
            BuildTreeRows();
            return;
        }

        foreach (var (key, lamp) in _lamps) lamp.Fill = LampFor(key);
    }

    private string TreeSignature(IReadOnlyList<RosterEntry> roster)
    {
        var text = new System.Text.StringBuilder();
        text.Append(_config.Active.Id).Append('|').Append('|');
        foreach (var group in _config.CharacterGroups)
        {
            text.Append(group.Id).Append('~').Append(group.Name).Append('~').Append(group.Next)
                .Append(group.Collapsed).Append(_config.Active.Uses(group)).Append(':');
            foreach (var key in group.Members)
            {
                text.Append(key).Append(group.IsSkipped(key) ? "!" : "").Append(group.HotkeyFor(key)).Append(',');
                if (AppConfig.IsAccount(key))
                    text.Append(_config.AccountNames.GetValueOrDefault(key)).Append(':').AppendJoin(',', _config.AccountPilots(key)).Append(';');
            }
            text.Append('|');
        }
        foreach (var entry in roster)
            text.Append(entry.Key).Append(entry.IsRunning ? "+" : "-").Append(_previews.HasClientScale(entry.Key) ? "s" : "").Append(',');
        return text.ToString();
    }

    private void BuildTreeRows()
    {
        var focused = _pilotRows.FirstOrDefault(p => p.Row.Root.IsKeyboardFocused);
        _treeStack.Children.Clear();
        _pilotRows.Clear();
        _groupRows.Clear();
        _groupBlocks.Clear();
        _lamps.Clear();
        ForgetLanding();

        foreach (var group in _config.CharacterGroups) AddGroupRows(group);

        if (_dragAnchor is not null || _dragKeys.Count > 0)
        {
            var visible = DragRows().Where(p => ReferenceEquals(p.Source, _dragSource))
                .Select(p => p.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            _dragKeys.IntersectWith(visible);
            if (_dragAnchor is not null && !visible.Contains(_dragAnchor)) _dragAnchor = null;
            if (_dragKeys.Count == 0 && _dragAnchor is null) ClearDragSelection();
        }
        PaintPicks();

        if (focused.Row is not null)
        {
            var replacement = _pilotRows.FirstOrDefault(p => ReferenceEquals(p.Source, focused.Source) && Same(p.Key, focused.Key)).Row;
            replacement ??= _groupRows.FirstOrDefault(g => ReferenceEquals(g.Group, focused.Source)).Row;
            replacement?.Root.Focus();
        }
    }

    // ---- a group ----------------------------------------------------------------------

    private void AddGroupRows(HotkeyGroup group)
    {
        var inProfile = _config.Active.Uses(group);
        var quiet = inProfile ? 1.0 : 0.55;

        var head = new NavRow(36, new Thickness(4, 0, 4, 0), L.Named(group.Name));
        head.Root.Margin = new Thickness(Ui.Gap2, 6, 2, 0);
        AutomationProperties.SetAutomationId(head.Root, "tree.group");
        var line = head.Line;
        // The name takes what is left and is cut short when there is little: the switch at the end is never pushed out of the row.
        foreach (var width in new[] { GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto, GridLength.Auto, GridLength.Auto })
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = width });

        // The fold: a chevron that points down while the members show.
        var chevron = Ui.Glyph("\uE76C", 10, Ui.Sub);
        chevron.HorizontalAlignment = HorizontalAlignment.Center;
        chevron.RenderTransformOrigin = new Point(0.5, 0.5);
        var turn = new RotateTransform(group.Collapsed ? 0 : 90);
        chevron.RenderTransform = turn;
        var fold = Ui.Bare(new Border { Width = 22, Height = 22, Background = Brushes.Transparent, Child = chevron }, "group.fold", L.T("GroupFold"));
        fold.Opacity = quiet;
        fold.Click += (_, _) => Fold(group, !group.Collapsed);
        Grid.SetColumn(fold, 0);
        line.Children.Add(fold);

        if (group.Hot)
        {
            var bolt = Ui.Glyph(Ui.HotGlyph, 13, Ui.Ailing);
            bolt.Margin = new Thickness(2, 0, 4, 0);
            bolt.Opacity = quiet;
            Grid.SetColumn(bolt, 1);
            line.Children.Add(bolt);
        }

        var name = new TextBlock
        {
            Text = L.Named(group.Name),
            Foreground = Ui.Ink,
            FontSize = Ui.BodySize,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            Opacity = quiet,
        };
        Grid.SetColumn(name, 2);
        line.Children.Add(name);

        // Whether the group works in the profile in force: the profile is the
        // outer thing, and this is the one place a group is switched.
        var works = Ui.Switch(inProfile, on =>
        {
            Did("group", $"'{group.Name}' {(on ? "on" : "off")} in profile '{_config.Active.Name}'");
            _config.SetGroupInProfile(_config.Active, group, on);
            GroupsEdited();
        });
        works.Margin = new Thickness(Ui.Gap2, 0, 0, 0);
        works.LayoutTransform = new ScaleTransform(0.88, 0.88);
        AutomationProperties.SetAutomationId(works, "group.inprofile");
        AutomationProperties.SetName(works, L.T("GroupWorksIn", ProfileName));
        Grid.SetColumn(works, 6);
        line.Children.Add(works);

        head.Picked += () => PickGroup(group);
        _groupRows.Add((group, head));
        _treeStack.Children.Add(head.Root);

        var block = new GroupBlock
        {
            Group = group, Head = head, Turn = turn,
            Body = group.Collapsed ? null : new StackPanel { ClipToBounds = true },
        };
        _groupBlocks.Add(block);
        if (block.Body is not { } body) return;
        _treeStack.Children.Add(body);

        var members = group.Members.ToList();
        for (var i = 0; i < members.Count; i++)
        {
            var row = MemberRow(group, members[i], i, quiet);
            block.Rows.Add(row);
            body.Children.Add(row.Root);
        }

        if (members.Count == 0)
        {
            var (place, light) = EmptyGroup(group);
            block.Empty = place;
            block.LightEmpty = light;
            body.Children.Add(place);
        }
    }

    /// <summary>
    /// Folds a group or opens it. The members glide away under the head or out
    /// from under it and the chevron turns with them; with motion off in
    /// Windows it is at once. Folding is written down when the glide is over -
    /// the rows have to be there to glide - and a second press meanwhile is
    /// not taken.
    /// </summary>
    internal void Fold(HotkeyGroup group, bool collapse)
    {
        if (group.Collapsed == collapse || _folding.Contains(group)) return;
        var block = _groupBlocks.FirstOrDefault(b => ReferenceEquals(b.Group, group));
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };

        if (collapse)
        {
            void Done()
            {
                _folding.Remove(group);
                group.Collapsed = true;
                Did("group", $"'{group.Name}' folded");
                _save();
                Refresh();
            }

            if (!Shell.Motion || block?.Body is not { ActualHeight: > 0 } body)
            {
                Done();
                return;
            }

            _folding.Add(group);
            var shrink = new DoubleAnimation(body.ActualHeight, 0, FoldTime) { EasingFunction = ease };
            shrink.Completed += (_, _) => Done();
            body.BeginAnimation(HeightProperty, shrink);
            body.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, FoldTime));
            block.Turn.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(90, 0, FoldTime) { EasingFunction = ease });
            return;
        }

        group.Collapsed = false;
        Did("group", $"'{group.Name}' unfolded");
        _save();
        Refresh();

        // Built again with its members: they come out from under the head.
        block = _groupBlocks.FirstOrDefault(b => ReferenceEquals(b.Group, group));
        if (!Shell.Motion || block?.Body is not { } opened) return;
        opened.Measure(new Size(_treeStack.ActualWidth > 0 ? _treeStack.ActualWidth : double.PositiveInfinity, double.PositiveInfinity));
        var height = opened.DesiredSize.Height;
        if (height <= 0) return;
        opened.BeginAnimation(HeightProperty, new DoubleAnimation(0, height, FoldTime) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
        opened.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, FoldTime) { FillBehavior = FillBehavior.Stop });
        block.Turn.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 90, FoldTime) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
    }

    /// <summary>A dashed place in an empty group, to drop the first pilot on, and the way to light it under a drag.</summary>
    private (FrameworkElement Place, Action<bool> Light) EmptyGroup(HotkeyGroup group)
    {
        var edge = new Rectangle
        {
            Stroke = Ui.DropEdge,
            StrokeThickness = 1.5,
            StrokeDashArray = new DoubleCollection { 4, 3 },
            RadiusX = 8,
            RadiusY = 8,
        };
        var words = new TextBlock
        {
            Text = L.T(group.Hot ? "NoMembersHot" : "NoMembers"),
            Foreground = Ui.Faint,
            FontSize = Ui.CaptionSize,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(Ui.Gap2, 6, Ui.Gap2, 6),
        };
        // As tall as its words need: in a narrow tree they take three lines.
        var place = new Grid { MinHeight = 44, Margin = new Thickness(42, 4, 8, 4), Background = Brushes.Transparent };
        place.Children.Add(edge);
        place.Children.Add(words);
        AutomationProperties.SetAutomationId(place, "group.empty-drop");
        return (place, on =>
        {
            edge.Stroke = on ? Ui.Accent : Ui.DropEdge;
            words.Foreground = on ? Ui.Accent : Ui.Faint;
        });
    }

    /// <summary>
    /// A member: the place in the group, the face, the name and the own key;
    /// under the pointer, the key box, the skip and the cross instead of the key.
    /// </summary>
    private NavRow MemberRow(HotkeyGroup group, string key, int index, double quiet)
    {
        var entry = _groups.Describe(GroupKind.Character, key);
        var account = AppConfig.IsAccount(key);
        var title = account ? AccountTitle(key) : entry.Title;
        var pilots = account ? _config.AccountPilots(key).ToArray() : Array.Empty<string>();
        var skipped = group.IsSkipped(key);
        var benched = skipped && group.AutoSkipped.Contains(key, StringComparer.OrdinalIgnoreCase);

        var row = new NavRow(PilotListRowHeight, new Thickness(34, 0, 4, 0), title);
        AutomationProperties.SetAutomationId(row.Root, "tree.member");
        row.Line.Opacity = quiet < 1 ? 0.62 : 1;
        var line = row.Line;
        foreach (var width in new[] { GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto })
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = width });

        var badge = Ui.Badge(index + 1, skipped);
        Grid.SetColumn(badge, 0);
        line.Children.Add(badge);

        // An account is its card, as in the library and the list of accounts - a size
        // down, to sit in a pilot's row.
        FrameworkElement face = account ? AccountCard(pilots) : Face(key, PilotListPortraitSize);
        if (account) face.LayoutTransform = new ScaleTransform(0.72, 0.72);
        face.Margin = new Thickness(Ui.Gap2, 0, Ui.Gap2, 0);
        Grid.SetColumn(face, 1);
        line.Children.Add(face);

        var name = new TextBlock
        {
            Text = title,
            Foreground = entry.IsRunning ? Ui.Ink : Ui.Faint,
            FontSize = Ui.BodySize,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(name, 2);
        line.Children.Add(name);

        // The own key, said quietly while the pointer is elsewhere.
        var own = group.HotkeyFor(key);
        var meta = new Border { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(Ui.Gap2, 0, 0, 0) };
        if (!string.IsNullOrEmpty(own)) meta.Child = KeyLabel(Gesture.Display(own));
        Grid.SetColumn(meta, 3);
        line.Children.Add(meta);

        // Under the pointer: the key box, the skip and the cross, over the name and
        // against the row's right edge - so the cross is always in reach, however
        // wide the face before it (an account's three faces pushed it off the edge).
        var acts = new StackPanel
        {
            Orientation = Orientation.Horizontal, Visibility = Visibility.Collapsed,
            HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(Ui.Gap2, 0, 0, 0),
        };
        var box = Ui.SmallKey(Gesture.Parse(own), g =>
        {
            group.SetHotkey(key, g.IsEmpty ? null : g.ToString());
            GroupsEdited();
        }, "member.key");
        box.Height = 22;
        box.MinWidth = 64;
        AutomationProperties.SetName(box, L.T("MemberKeyTip"));
        acts.Children.Add(box);

        if (benched)
        {
            acts.Children.Add(new TextBlock
            {
                Text = L.T("BenchedByHot"),
                Foreground = Ui.Accent,
                FontSize = Ui.CaptionSize,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(Ui.Gap1 + 2, 0, 0, 0),
            });
        }
        else
        {
            var skip = Ui.SkipChip(skipped, on =>
            {
                group.SetSkipped(key, on);
                GroupsEdited();
            });
            skip.Margin = new Thickness(Ui.Gap1 + 2, 0, 0, 0);
            acts.Children.Add(skip);
        }

        var cross = Ui.Cross(Ui.Faint, () => RemoveMember(group, key), fontSize: 14);
        cross.Padding = new Thickness(6, 0, 2, 2);
        AutomationProperties.SetAutomationId(cross, "member.remove");
        acts.Children.Add(cross);
        Grid.SetColumn(acts, 2);
        Grid.SetColumnSpan(acts, 3);
        line.Children.Add(acts);

        void Reveal()
        {
            var near = row.Root.IsMouseOver || row.Root.IsKeyboardFocusWithin;
            acts.Visibility = near ? Visibility.Visible : Visibility.Collapsed;
            meta.Visibility = near ? Visibility.Collapsed : Visibility.Visible;
            name.Visibility = near ? Visibility.Hidden : Visibility.Visible;
        }
        row.Root.MouseEnter += (_, _) => Reveal();
        row.Root.MouseLeave += (_, _) => Reveal();
        row.Root.IsKeyboardFocusWithinChanged += (_, _) => Reveal();

        Draggable(row, key, group);
        _pilotRows.Add((key, group, row));
        return row;
    }

    /// <summary>A key as a quiet label in a row, the way the field shows it.</summary>
    private static Border KeyLabel(string text) => new()
    {
        Background = Ui.FieldFill,
        BorderBrush = Ui.FieldEdge,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(4),
        Padding = new Thickness(6, 0, 6, 1),
        Height = 20,
        Child = new TextBlock { Text = text, Foreground = Ui.FieldInk, FontSize = Ui.CaptionSize, VerticalAlignment = VerticalAlignment.Center },
    };

    // ---- the pilots ---------------------------------------------------------------------

    /// <summary>What a pilot row says after the name: an own size, or the groups of the profile that hold them.</summary>
    private string PilotMeta(string key)
    {
        if (_previews.HasClientScale(key)) return L.T("OwnSizeShort");
        return string.Join(", ", _config.CharacterGroups
            .Where(g => _config.Active.Uses(g) && _config.HoldsPilot(g, key))
            .Select(g => L.Named(g.Name)));
    }

    // ---- the pieces ------------------------------------------------------------------------

    private static TextBlock Quiet(string text) => new()
    {
        Text = text,
        Foreground = Ui.Faint,
        FontSize = Ui.CaptionSize,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(44, 2, 10, 4),
    };

    /// <summary>A pilot's face with the lamp, the portrait put in when it comes.</summary>
    private Grid Face(string key, double size, bool library = false, bool portraitOnly = false)
    {
        var (holder, picture, lamp) = Ui.PilotFace(key, LampFor(key), size);
        if (portraitOnly) lamp.Visibility = Visibility.Collapsed;
        void Show(ImageSource image)
        {
            picture.Fill = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
            picture.Visibility = Visibility.Visible;
        }
        if (_portraits?.Want(key, Show) is { } kept) Show(kept);
        (library ? _libraryLamps : _lamps).Add((key, lamp));
        return holder;
    }

    /// <summary>
    /// The lamp answers one question - is the pilot in the game and can the
    /// window be used: green in the game, amber when the client is there but will
    /// not answer, grey when the pilot is not in the game.
    /// </summary>
    private Brush LampFor(string key)
    {
        var client = _groups.Resolve(GroupKind.Character, key);
        if (client is null) return Ui.Sleeping;
        return client.Health is ClientHealth.Hung or ClientHealth.Cloaked ? Ui.Ailing : Ui.Live;
    }

    /// <summary>Lights every row of the pilot or group picked, and the head's profile or settings button when theirs is open.</summary>
    private void PaintPicks()
    {
        PaintPilotPicks(_pilotRows, library: false);
        PaintPilotPicks(_libraryRows, library: true);
        foreach (var (group, row) in _groupRows) row.IsPicked = _pick == Pick.Group && ReferenceEquals(group, _group);
        Ui.LightHead(_accountsButton, _pick == Pick.Accounts);
        Ui.LightHead(_settingsButton, _pick == Pick.All);
        Ui.LightHead(Switcher, _pick == Pick.Profile && ReferenceEquals(_profile, _config.Active));
    }

    private void PaintPilotPicks(IEnumerable<(string Key, HotkeyGroup? Source, NavRow Row)> rows, bool library)
    {
        foreach (var (key, source, row) in rows)
        {
            row.IsPicked = _dragMulti
                ? library == _dragLibrary && ReferenceEquals(source, _dragSource) && _dragKeys.Contains(key)
                : _pick == Pick.Pilot && Same(key, _pilot) || _pick == Pick.Account && key == _account;
            row.IsDragging = _activeDrag is { } drag && library == drag.Library && ReferenceEquals(source, drag.Source)
                && drag.Keys.Contains(key, StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>Brings a group's head into view in the tree.</summary>
    private void RevealInTree(HotkeyGroup group)
    {
        foreach (var (shown, row) in _groupRows)
            if (ReferenceEquals(shown, group)) row.Root.BringIntoView();
    }

    private void Forget(string key)
    {
        var groups = _config.CharacterGroups.Count(g => g.Holds(key));
        var account = _config.AccountKey(key);
        Did("pilot", $"forgot {key}: out of {groups} group(s), {(account is null ? "on no account" : "off " + account)}");
        _groups.Forget(key);

        // Their page is gone with them: the first pilot's, as when nobody is picked.
        if (Same(_pilot, key)) _pilot = "";
        GroupsEdited();
    }

    /// <summary>A double click on a pilot in the game, or the inspector's button: their client comes to the front.</summary>
    private void SwitchToClient(string key)
    {
        if (_groups.Resolve(GroupKind.Character, key) is not { } client) return;
        _previews.SwitchTo(client.Handle, $"pilot list: {key}");
    }
}
