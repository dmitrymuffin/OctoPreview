using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using OctoPreview.Clients;
using OctoPreview.Config;
using OctoPreview.Input;
using OctoPreview.Localization;

namespace OctoPreview.Controls;

/// <summary>
/// A pilot in the inspector: their preview - caption, size, colours, place -
/// the groups they are in, their client, and in developer mode their crops.
/// The foot switches to their client, or forgets a pilot who is away.
/// </summary>
public sealed partial class PreviewsPanel
{
    /// <summary>The pilot's own size dial, followed by the wheel over their floating preview.</summary>
    private ScaleSlider? _dial;

    private string PilotSignature()
    {
        var text = new System.Text.StringBuilder();
        text.Append("pilot~").Append(_pilot).Append('~').Append(_pilotClient is not null)
            .Append(_pilotClient?.Health).Append(_previews.HasOwnPlace(_pilot)).Append(_config.MinimizeInactive)
            .Append(_config.SharedPlacementKey(_pilot)).Append(_previews.OverridesAccountPosition(_pilot)).Append('|');
        foreach (var group in _config.CharacterGroups)
        {
            text.Append(group.Id).Append(group.Name).Append(group.Members.Count).Append(_config.Active.Uses(group));
            var member = _config.MemberKey(group, _pilot);
            var at = group.Members.FindIndex(m => Same(m, member));
            if (at >= 0) text.Append('@').Append(at).Append(group.IsSkipped(member)).Append(group.HotkeyFor(group.Members[at]));
            text.Append(',');
        }
        if (_config.DeveloperMode)
            foreach (var region in _previews.Regions.Where(r => Same(r.Character, _pilot)))
                text.Append(region.Label).Append(region.Enabled).Append(region.SourceWidth).Append('x').Append(region.SourceHeight).Append(';');
        return text.ToString();
    }

    private View PilotView()
    {
        if (_pilot.Length == 0) return AllView();
        var slot = _pilot;
        var running = _pilotClient is not null;
        var holders = _config.CharacterGroups.Where(g => _config.HoldsPilot(g, slot)).ToList();

        // Whether they are in the game, in words and colour: the lamp on the face
        // is the one dot, so the word has none of its own.
        var state = !running ? Fact(L.T("StateOffline"))
            : _pilotClient!.Health is ClientHealth.Hung or ClientHealth.Cloaked ? Fact(L.T("StateStuck"), Ui.Ailing)
            : Fact(L.T("StateRunning"), Ui.Live);
        AutomationProperties.SetAutomationId(state, "pilot.state");
        var facts = new List<UIElement> { state, Fact(L.T("GroupsCount", holders.Count)) };
        if (_config.SharedPlacementKey(slot) is not null) facts.Add(Fact(L.T("AccountSharedPreview")));
        else if (_previews.HasOwnPlace(slot)) facts.Add(Fact(L.T("OwnPlace")));

        var face = Face(slot, 44);
        face.VerticalAlignment = VerticalAlignment.Top;
        var head = Head(face, slot, facts, id: "pilot.title");

        var blocks = new List<UIElement> { PreviewBlock(slot), PilotGroupsBlock(slot, holders), PilotClientBlock(slot) };
        if (_config.DeveloperMode) blocks.Add(CropsBlock(slot));

        UIElement foot;
        if (running)
        {
            var go = Ui.Primary(FootButton("\uE72A", L.T("SwitchToClient"), "pilot.switch"));
            go.Click += (_, _) => SwitchToClient(slot);
            foot = Foot("", go);
        }
        else
        {
            var forget = DangerFootButton("\uE74D", L.T("ForgetPilotButton"), "pilot.forget-button");
            forget.Click += (_, _) => Forget(slot);
            foot = Foot(L.T("PilotAwayHint"), forget);
        }

        return new View(head, blocks, foot);
    }

    // ---- the preview -----------------------------------------------------------------

    /// <summary>
    /// The look of a pilot's or an account's previews, on the rows a look at
    /// four levels has (see OwnRow). The client's own switch is a block of its
    /// own again (28.12): it is about the game's window, not the preview.
    /// </summary>
    private UIElement PreviewBlock(string slot)
    {
        var body = new StackPanel();
        var account = AppConfig.IsAccount(slot);
        var sharedAccount = _config.SharedPlacementKey(slot);
        var id = account ? "account" : "pilot";
        var who = account ? AccountTitle(slot) : slot;

        // Where a value comes from when it is not one's own: the account while
        // it is in force for this pilot, everybody otherwise.
        string Above() => L.T(sharedAccount is not null ? "ColourFromAccount" : "ColourFromGlobal");

        // ---- the label: the field holds one's own, the grey words what shows without it
        var label = Ui.Field(_previews.OwnPreviewLabel(slot) ?? "", double.NaN);
        label.HorizontalAlignment = HorizontalAlignment.Stretch;
        label.Foreground = Ui.FieldInk;
        label.CaretBrush = Ui.Ink;
        label.Padding = new Thickness(6, 3, 6, 3);
        AutomationProperties.SetName(label, L.T("Label"));
        AutomationProperties.SetAutomationId(label, id + ".label");
        var placeholder = new TextBlock
        {
            Text = _previews.InheritedPreviewLabel(slot) is { Length: > 0 } shared ? shared : account ? L.T("LabelAsCharacter") : slot,
            Foreground = Ui.FieldHint,
            FontSize = Ui.BodySize,
            Margin = new Thickness(9, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Visibility = label.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed,
        };
        label.TextChanged += (_, _) => placeholder.Visibility = label.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var labelHolder = new Grid();
        labelHolder.Children.Add(label);
        labelHolder.Children.Add(placeholder);
        var labelRow = new OwnRow(L.T("LabelLower"), labelHolder, id + ".label-row");
        void PaintLabel()
        {
            var from = L.T(string.IsNullOrWhiteSpace(_previews.InheritedPreviewLabel(slot)) ? "LabelFromGame" : "ColourFromAccount");
            if (string.IsNullOrWhiteSpace(_previews.OwnPreviewLabel(slot))) { labelRow.Inherits(from); return; }
            labelRow.Own(from, () =>
            {
                _previews.SetClientLabel(slot, null);
                label.Text = "";
                Did("look", $"label of '{who}' given back");
                PaintLabel();
                Changed?.Invoke();
            });
        }
        void Commit()
        {
            if (_syncing) return;
            var now = _previews.OwnPreviewLabel(slot) ?? "";
            if (label.Text == now) return;
            _previews.SetClientLabel(slot, label.Text);
            PaintLabel();
            Changed?.Invoke();
        }
        label.KeyDown += (_, e) => { if (e.Key == Key.Enter) Commit(); };
        label.LostFocus += (_, _) => Commit();
        PaintLabel();
        body.Children.Add(labelRow.Root);

        // ---- the size: the dial is always there and always the preview's size;
        // moving it is what makes the size one's own.
        var dial = new ScaleSlider(PreviewSettings.MinScale, PreviewSettings.MaxScale);
        dial.SetSilently(_previews.EffectiveScale(slot));
        var sizeRow = new OwnRow(L.T("SizeLower"), dial, id + ".size");
        bool? sizeOwn = null;
        void PaintSize()
        {
            // On every tick, and built again only when it changed: a press made anew under the pointer would lose its click.
            var own = _previews.HasOwnEditorScale(slot);
            if (sizeOwn == own) return;
            sizeOwn = own;
            if (!own) { sizeRow.Inherits(Above()); return; }
            sizeRow.Own(Above(), () =>
            {
                _previews.SetEditorScale(slot, null);
                _syncing = true;
                try { dial.SetSilently(_previews.EffectiveScale(slot)); }
                finally { _syncing = false; }
                Did("look", $"size of '{who}' given back: {_previews.EffectiveScale(slot)}");
                PaintSize();
                Changed?.Invoke();
            });
        }
        dial.ValueChanged += value =>
        {
            if (_syncing) return;
            var was = _previews.HasOwnEditorScale(slot);
            _previews.SetEditorScale(slot, value);
            PaintSize();
            if (!was)
            {
                Did("look", $"'{who}' has a size of their own: {value}");
                Changed?.Invoke();
            }
        };
        PaintSize();
        body.Children.Add(sizeRow.Root);
        _dial = dial;
        _inPlace.Add(PaintSize);

        // ---- the colours: the button shows the colour the preview has; the row
        // says whose it is, and is shut when a group's colours win.
        string From(HotkeyGroup? group, bool accountColour) =>
            group is null ? L.T(accountColour ? "ColourFromAccount" : "ColourFromGlobal") : L.T("ColourFromGroup", L.Named(group.Name));

        void Colour(string caption, string title, string rowId, Func<Color?> own, Func<(Color Colour, HotkeyGroup? From)> inherited,
                    Func<bool> fromAccount, Func<HotkeyGroup?> forced, Func<Color> inForce, Action<Color?> set)
        {
            var button = new ColourButton(inheritable: true, title) { FaceSaysValue = true };
            var row = new OwnRow(caption, button, rowId);
            void Paint()
            {
                var (colour, from) = inherited();
                if (forced() is { } group)
                {
                    // What the preview wears, not what the pilot once chose: the choice is kept and waits.
                    button.Show(null);
                    button.ShowInherited(inForce(), L.T("ColourFromGroup", L.Named(group.Name)));
                    row.Locked(L.T("OwnSetBy"), L.T("OwnGroupNamed", L.Named(group.Name)), () => PickGroup(group));
                    return;
                }

                button.Show(own());
                button.ShowInherited(colour, From(from, fromAccount()));
                if (own() is null) { row.Inherits(From(from, fromAccount())); return; }
                row.Own(From(from, fromAccount()), () =>
                {
                    set(null);
                    Did("look", $"{rowId} of '{who}' given back");
                    Paint();
                    Changed?.Invoke();
                });
            }
            button.Picked += picked =>
            {
                if (_syncing) return;
                set(picked);
                Paint();
            };
            Paint();
            body.Children.Add(row.Root);
        }

        Colour(L.T("BackdropLower"), L.T("Backdrop"), id + ".backdrop",
            () => _previews.Colours.OwnFrame(slot), () => _previews.Colours.InheritedFrame(slot),
            () => _previews.Colours.SharedFrame(slot) is not null, () => _previews.Colours.BackdropForcedBy(slot),
            () => _previews.Colours.FrameFor(slot), picked => _previews.SetClientFrameColour(slot, picked));
        Colour(L.T("ActiveFrameLower"), L.T("ActiveFrame"), id + ".ring",
            () => _previews.Colours.OwnActive(slot), () => _previews.Colours.InheritedActive(slot),
            () => _previews.Colours.SharedActive(slot) is not null, () => _previews.Colours.RingForcedBy(slot),
            () => _previews.Colours.ActiveFor(slot), picked => _previews.SetClientActiveColour(slot, picked));

        // ---- the place: the one thing set on the screen, not here - dragging the
        // preview is what gives it a place of its own. The row says which it has
        // and gives it back; under an account it also lets the pilot stand apart.
        var ownPosition = _previews.OverridesAccountPosition(slot);
        var apart = sharedAccount is null || ownPosition;
        var placed = _previews.HasOwnPlace(slot);
        var where = new StackPanel { Orientation = Orientation.Horizontal };
        where.Children.Add(new TextBlock
        {
            Text = L.T(placed ? "PlaceOwn" : "PlaceAutomatic"),
            Foreground = Ui.Ink,
            FontSize = Ui.BodySize,
            VerticalAlignment = VerticalAlignment.Center,
        });
        var placeRow = new OwnRow(L.T("PlacementLower"), where, id + ".place");
        if (sharedAccount is not null && !ownPosition)
        {
            var take = SmallButton(L.T("PlaceTakeOwn"), "pilot.position-own");
            take.Margin = new Thickness(Ui.Gap3, 0, 0, 0);
            take.Click += (_, _) =>
            {
                _previews.SetPilotPositionOverride(slot, true);
                Did("look", $"'{slot}' stands apart from the account");
                Refresh();
            };
            where.Children.Add(take);
            placeRow.Inherits(L.T("ColourFromAccount"));
        }
        else if (sharedAccount is not null)
        {
            placeRow.Own(L.T("ColourFromAccount"), () =>
            {
                _previews.SetPilotPositionOverride(slot, false);
                Did("look", $"'{slot}' stands with the account again");
                Refresh();
            });
        }
        else if (apart && placed)
        {
            placeRow.Own(L.T("PlaceAutomatic"), () =>
            {
                _previews.ReturnToStack(slot);
                Did("look", $"'{who}' back in the stack");
                Changed?.Invoke();
                Refresh();
            });
        }
        else
        {
            placeRow.Plain();
        }
        body.Children.Add(placeRow.Root);

        // "Look", as on a group, and no profile's mark (20.11).
        return Ui.PaneBlock(L.T("PreviewLookSection"), body, id: account ? "block.account-preview" : "block.preview");
    }

    // ---- the groups -------------------------------------------------------------------

    /// <summary>The groups a pilot - or an account, on its page - stands in, and the way into another.</summary>
    private UIElement PilotGroupsBlock(string slot, IReadOnlyList<HotkeyGroup> holders)
    {
        var account = AppConfig.IsAccount(slot);
        var body = new StackPanel();
        if (holders.Count == 0) body.Children.Add(Explain(L.T(account ? "AccountInNoGroup" : "PilotInNoGroup"), 0));

        var first = true;
        foreach (var group in holders)
        {
            var index = group.Members.FindIndex(m => Same(m, _config.MemberKey(group, slot)));
            var member = group.Members[index];
            var skipped = group.IsSkipped(member);

            var line = new Grid { MinHeight = 40 };
            foreach (var width in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto, GridLength.Auto })
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = width });

            var badge = Ui.Badge(index + 1, skipped);
            badge.Margin = new Thickness(0, 0, Ui.Gap3 - 2, 0);
            line.Children.Add(badge);

            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var name = new TextBlock { Text = L.Named(group.Name), Foreground = Ui.Ink, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
            var open = Ui.Bare(name, "pilot.group", L.Named(group.Name));
            open.HorizontalAlignment = HorizontalAlignment.Left;
            open.MouseEnter += (_, _) => name.Foreground = new SolidColorBrush(Ui.AccentOver);
            open.MouseLeave += (_, _) => name.Foreground = Ui.Ink;
            var captured = group;
            open.Click += (_, _) => PickGroup(captured);
            words.Children.Add(open);
            var where = L.T("PlaceOf", index + 1, group.Members.Count);
            if (!_config.Active.Uses(group)) where += ", " + L.T("NotInThisProfile");
            if (group.Hot) where += ", " + L.T("HotBadge");
            words.Children.Add(new TextBlock { Text = where, Foreground = Ui.Faint, FontSize = Ui.CaptionSize, TextTrimming = TextTrimming.CharacterEllipsis });
            Grid.SetColumn(words, 1);
            line.Children.Add(words);

            var skip = Ui.SkipChip(skipped, on => { captured.SetSkipped(member, on); GroupsEdited(); });
            skip.Margin = new Thickness(Ui.Gap2, 0, 0, 0);
            Grid.SetColumn(skip, 2);
            line.Children.Add(skip);

            var key = Ui.SmallKey(Gesture.Parse(group.HotkeyFor(member)), g =>
            {
                captured.SetHotkey(member, g.IsEmpty ? null : g.ToString());
                GroupsEdited();
            }, "pilot.member-key");
            key.Margin = new Thickness(Ui.Gap1 + 2, 0, 0, 0);
            AutomationProperties.SetName(key, L.T("MemberKeyTip"));

            // What the field is: it stood bare beside "skip", and only a press told.
            var keyed = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(Ui.Gap3, 0, 0, 0) };
            keyed.Children.Add(new TextBlock
            {
                Text = L.T(account ? "MemberKeyAccount" : "MemberKeyPilot"),
                Foreground = Ui.Faint,
                FontSize = Ui.CaptionSize,
                VerticalAlignment = VerticalAlignment.Center,
            });
            keyed.Children.Add(key);
            Grid.SetColumn(keyed, 3);
            line.Children.Add(keyed);

            var cross = Ui.Cross(Ui.Faint, () => RemoveMember(captured, member), fontSize: 14);
            cross.Padding = new Thickness(Ui.Gap2, 0, 2, 2);
            AutomationProperties.SetAutomationId(cross, "pilot.leave");
            Grid.SetColumn(cross, 4);
            line.Children.Add(cross);

            body.Children.Add(new Border
            {
                Child = line,
                BorderBrush = Ui.Hairline,
                BorderThickness = new Thickness(0, first ? 0 : 1, 0, 0),
            });
            first = false;
        }

        // Into a group not yet theirs: every other group, and whether the profile uses it.
        var others = _config.CharacterGroups.Where(g => !_config.HoldsPilot(g, slot)).ToList();
        var add = Ui.ChipButton(L.T("AddToGroup"));
        AutomationProperties.SetAutomationId(add, "pilot.add-to-group");
        add.Margin = new Thickness(0, Ui.Gap2, 0, 0);
        add.HorizontalAlignment = HorizontalAlignment.Left;
        if (add.Content is TextBlock addWords) addWords.Foreground = Ui.Accent;
        add.IsEnabled = others.Count > 0;
        var menu = ChoiceMenu(add, others.Select(g => (L.Named(g.Name),
            _config.Active.Uses(g) ? L.T("MembersCount", g.Members.Count) : L.T("NotInThisProfile"),
            (Action)(() =>
            {
                if (account)
                {
                    // As a drop would: the account takes the place of its pilots already there.
                    Did("group", $"put account {slot} into '{g.Name}' from the account's card");
                    _config.JoinMembers(g, new[] { slot }, g.Members.Count);
                    g.Collapsed = false;
                    GroupsEdited();
                    return;
                }

                var member = _config.MemberKey(g, slot);
                Did("group", $"put {member} into '{g.Name}' from the pilot's card");
                g.Members.Add(member);
                g.SetSkipped(member, false);
                if (AppConfig.IsAccount(member) && _config.Placements.TryGetValue(slot, out var placement))
                    _config.SeedAccountPlacement(member, placement);
                _config.ApplyHotGroupBench(g, new[] { member });
                g.Collapsed = false;
                GroupsEdited();
            }))));
        var addLine = new StackPanel();
        addLine.Children.Add(add);
        addLine.Children.Add(menu);
        body.Children.Add(addLine);

        return Ui.PaneBlock(L.T("Groups"), body, id: account ? "block.account-groups" : "block.pilot-groups");
    }

    /// <summary>A short list that opens under a button: a name and a quiet note on each line, a press doing the thing.</summary>
    private static System.Windows.Controls.Primitives.Popup ChoiceMenu(Button opener, IEnumerable<(string Text, string Note, Action Act)> choices)
    {
        var popup = new System.Windows.Controls.Primitives.Popup
        {
            StaysOpen = false,
            AllowsTransparency = true,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
            PlacementTarget = opener,
            VerticalOffset = 4,
        };
        var list = new StackPanel { MinWidth = 240 };
        foreach (var (text, note, act) in choices)
        {
            var line = new DockPanel { LastChildFill = true, Height = 32 };
            var right = new TextBlock { Text = note, Foreground = Ui.Faint, FontSize = Ui.CaptionSize, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(Ui.Gap4, 0, 0, 0) };
            DockPanel.SetDock(right, Dock.Right);
            line.Children.Add(right);
            line.Children.Add(new TextBlock { Text = text, Foreground = Ui.Ink, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            var hover = new Border { Child = line, Padding = new Thickness(8, 0, 8, 0), CornerRadius = new CornerRadius(6), Background = Brushes.Transparent };
            var button = Ui.Bare(hover, "menu.choice", text);
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.MouseEnter += (_, _) => hover.Background = Ui.RowHoverWash;
            button.MouseLeave += (_, _) => hover.Background = Brushes.Transparent;
            button.Click += (_, _) => { popup.IsOpen = false; act(); };
            list.Children.Add(button);
        }
        popup.Child = new Border
        {
            Child = list,
            Background = Ui.PopupFill,
            BorderBrush = Ui.BlockEdge,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(6),
        };
        // A press on the opener that closed the list is not a press to open it again.
        long closedAt = 0;
        popup.Closed += (_, _) => closedAt = Environment.TickCount64;
        opener.Click += (_, _) =>
        {
            if (!popup.IsOpen && Environment.TickCount64 - closedAt < 300) return;
            popup.IsOpen = !popup.IsOpen;
        };
        return popup;
    }

    // ---- the client --------------------------------------------------------------------

    /// <summary>Whether this client is kept from being minimised, at the foot of the pilot's look.</summary>
    /// <summary>The pilot's client: whether it is left up when the others are minimized.</summary>
    private UIElement PilotClientBlock(string slot)
    {
        var body = new StackPanel();
        PilotClientRows(slot, body);
        return Ui.PaneBlock(L.T("ClientBlockTitle"), body, id: "block.client");
    }

    private void PilotClientRows(string slot, StackPanel body)
    {
        var minimising = _config.MinimizeInactive;

        var keep = new CheckBox { IsChecked = _config.KeepMirror.Contains(slot, StringComparer.OrdinalIgnoreCase) };
        AutomationProperties.SetAutomationId(keep, "pilot.keep");
        keep.Checked += (_, _) =>
        {
            if (!_config.KeepMirror.Contains(slot, StringComparer.OrdinalIgnoreCase)) _config.KeepMirror.Add(slot);
            Changed?.Invoke();
        };
        keep.Unchecked += (_, _) =>
        {
            _config.KeepMirror.RemoveAll(k => Same(k, slot));
            Changed?.Invoke();
        };
        body.Children.Add(Ui.SwitchRow(L.T("KeepAlive"), keep, quiet: !minimising));

        // What the switch depends on is a setting for every client: said here,
        // with the one press that changes it.
        var words = new TextBlock();
        words.Inlines.Add(new Run(L.T(minimising ? "KeepAliveNoteOn" : "KeepAliveNoteOff") + " "));
        words.Inlines.Add(Ui.Link(L.T(minimising ? "MinimizeTurnOff" : "MinimizeTurnOn"), () => SetMinimize(!minimising), "pilot.minimize-link"));
        body.Children.Add(Ui.Note(words));
    }

    /// <summary>"Minimize inactive clients", from wherever it is flipped: saved, then said.</summary>
    private void SetMinimize(bool on)
    {
        Did("setting", $"minimise inactive clients {(on ? "on" : "off")}");
        _config.MinimizeInactive = on;
        _save();
        MinimizeInactiveChanged?.Invoke();
        Refresh();
    }
}
