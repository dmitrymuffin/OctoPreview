using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using OctoPreview.Config;
using OctoPreview.Input;
using OctoPreview.Localization;

namespace OctoPreview.Controls;

/// <summary>
/// A group in the inspector: its keys, how many of its members the keys step
/// through, how it looks in the profile in force, how it behaves, and which
/// profiles it works in. The foot duplicates it and offers deletion for regular
/// groups or clearing for the hot group.
/// </summary>
public sealed partial class PreviewsPanel
{
    private string GroupSignature()
    {
        if (_group is not { } group) return "";
        var text = new System.Text.StringBuilder();
        text.Append("group~").Append(group.Id).Append(group.Name).Append('|');
        foreach (var key in group.Members) text.Append(key).Append(group.IsSkipped(key)).Append(',');
        foreach (var profile in _config.Profiles) text.Append(profile.Id).Append(profile.Name).Append(profile.Uses(group)).Append(profile.Placements.Count).Append(';');
        return text.ToString();
    }

    private View GroupView(HotkeyGroup group)
    {
        var works = _config.Active.Uses(group);

        // No tile in the head (20.11): the name is the head.
        var facts = new List<UIElement>();
        if (group.Hot) facts.Add(Fact(L.T("HotGroupSystem"), Ui.Ailing));
        facts.Add(Fact(L.T("MembersCount", group.Members.Count)));

        // The "Members" block went on 20.11 - a whole block for two numbers.
        // The one the head did not say yet stands here.
        var skipped = group.Members.Count(m => group.IsSkipped(m));
        if (skipped > 0) facts.Add(Fact(L.T("SkippedCount") + " " + skipped));

        var head = Head(null, L.Named(group.Name), facts, group.Hot ? null : name =>
        {
            Did("group", $"renamed '{group.Name}' to '{name}'");
            group.Name = name;
            GroupsEdited();
        }, "group.title");

        var blocks = new List<UIElement>
        {
            GroupKeysBlock(group),
            GroupLookBlock(group),
            GroupProfilesBlock(group),
        };

        var duplicate = FootButton("\uE8C8", L.T("GroupDuplicate"), "group.duplicate");
        duplicate.Click += (_, _) => DuplicateGroup(group);

        UIElement foot;
        if (group.Hot)
        {
            var clear = FootButton("", L.T("EmptyHot"), "group.empty");
            clear.IsEnabled = group.Members.Count > 0;
            clear.Click += (_, _) =>
            {
                Did("group", $"emptied the hot group: {List(group.Members)}");
                group.Members.Clear();
                group.Skipped.Clear();
                GroupsEdited();
                HotGroupEmptied?.Invoke();
            };
            foot = Foot(L.T("HotGroupFootHint"), duplicate, clear);
        }
        else
        {
            foot = GroupFoot(group, duplicate);
        }

        return new View(head, blocks, foot);
    }

    private void DuplicateGroup(HotkeyGroup source)
    {
        var baseName = L.T("GroupCopyName", L.Named(source.Name));
        var name = baseName;
        for (var number = 2; _config.CharacterGroups.Any(g => g.Name.Equals(name, StringComparison.OrdinalIgnoreCase)); number++)
            name = $"{baseName} {number}";

        var copy = _config.CopyCharacterGroup(source, name);
        Did("group", $"copied '{source.Name}' as '{name}' ({copy.Id})");
        OpenNewGroup(copy);
    }

    /// <summary>Group actions, replaced by a confirmation when deletion is requested.</summary>
    private UIElement GroupFoot(HotkeyGroup group, Button duplicate)
    {
        var host = new ContentControl { Focusable = false, IsTabStop = false };

        var ask = DangerFootButton("\uE74D", L.T("GroupDelete"), "group.delete");
        var asking = Foot(L.T("GroupDeleteHint"), duplicate, ask);

        var yes = Ui.Dangerous(Ui.Button(L.T("Delete")));
        AutomationProperties.SetAutomationId(yes, "group.delete-yes");
        var no = Ui.Button(L.T("Cancel"));
        AutomationProperties.SetAutomationId(no, "group.delete-no");
        var confirm = Foot(L.T("GroupDeleteAsk", L.Named(group.Name)), yes, no);

        host.Content = asking;
        ask.Click += (_, _) => host.Content = confirm;
        no.Click += (_, _) => host.Content = asking;
        yes.Click += (_, _) =>
        {
            Did("group", $"deleted '{group.Name}' ({group.Id}): {List(group.Members)}");
            _config.CharacterGroups.Remove(group);
            foreach (var profile in _config.Profiles) profile.Groups.RemoveAll(id => id == group.Id);
            _pick = Pick.All;
            GroupsEdited();
            Picked();
        };
        return host;
    }

    private UIElement GroupKeysBlock(HotkeyGroup group)
    {
        var body = new StackPanel();

        var next = new GestureBox { Gesture = Gesture.Parse(group.Next) };
        AutomationProperties.SetAutomationId(next, "group.next");
        AutomationProperties.SetName(next, L.T("Forward"));
        next.GestureChanged += g => { group.Next = g.IsEmpty ? null : g.ToString(); GroupsEdited(); };
        body.Children.Add(Ui.LabelRow(L.T("ForwardLower"), next));

        var previous = new GestureBox { Gesture = Gesture.Parse(group.Previous) };
        AutomationProperties.SetAutomationId(previous, "group.previous");
        AutomationProperties.SetName(previous, L.T("Back"));
        previous.GestureChanged += g => { group.Previous = g.IsEmpty ? null : g.ToString(); GroupsEdited(); };
        body.Children.Add(Ui.LabelRow(L.T("BackLower"), previous));

        // What the keys do, so with the keys: it stood under "Preview look" (to 28.12).
        var resume = new CheckBox { IsChecked = group.ResumeWhereLeft };
        AutomationProperties.SetAutomationId(resume, "group.resume");
        resume.Checked += (_, _) => { group.ResumeWhereLeft = true; GroupsEdited(); };
        resume.Unchecked += (_, _) => { group.ResumeWhereLeft = false; GroupsEdited(); };
        body.Children.Add(Ui.SwitchRow(L.T("GroupResumeTitle"), resume));

        return Ui.PaneBlock(L.T("GroupKeysTitle"), body, id: "block.group-keys");
    }

    /// <summary>
    /// The group's colours, whether it is a compact list, and how it behaves.
    /// The behaviour was a block of its own until 20.11 and now stands under
    /// the look; the profile's mark went with it, as the block now holds both.
    /// </summary>
    private UIElement GroupLookBlock(HotkeyGroup group)
    {
        var body = new StackPanel();

        // The group's colours on the row a pilot's have (see OwnRow): the button
        // shows the colour in force, the row whether it is the group's own.
        void Colour(string caption, string title, string rowId, Func<string> own, Func<string> ofAll, Action<string> set)
        {
            var button = new ColourButton(inheritable: true, title) { FaceSaysValue = true };
            var row = new OwnRow(caption, button, rowId);
            void Paint()
            {
                button.Show(ColourText.Parse(own()));
                button.ShowInherited(ColourText.Parse(ofAll()) ?? Colors.Transparent, L.T("ColourFromGlobal"));
                if (ColourText.Parse(own()) is null) { row.Inherits(L.T("ColourFromGlobal")); return; }
                row.Own(L.T("ColourFromGlobal"), () =>
                {
                    set("");
                    Did("group", $"{rowId} of '{group.Name}' given back");
                    Paint();
                    GroupsEdited();
                });
            }
            button.Picked += colour =>
            {
                set(ColourText.Describe(colour));
                Paint();
                GroupsEdited();
            };
            Paint();
            body.Children.Add(row.Root);
        }

        Colour(L.T("BackdropLower"), L.T("Backdrop"), "group.backdrop",
            () => _config.GroupFrameColour(group), () => _config.Preview.FrameColour, colour => _config.SetGroupFrameColour(group, colour));
        Colour(L.T("ActiveFrameLower"), L.T("ActiveFrame"), "group.ring",
            () => _config.GroupActiveColour(group), () => _config.Preview.ActiveColour, colour => _config.SetGroupActiveColour(group, colour));

        // "In one window with the other lists" means nothing to a group shown as
        // previews, so it is there only while the group is a list.
        var shared = new CheckBox { IsChecked = _config.GroupCompactShared(group) };
        AutomationProperties.SetAutomationId(shared, "group.shared");
        var sharedRow = Ui.SwitchRow(L.T("GroupCompactSharedTitle"), shared);
        sharedRow.Visibility = _config.GroupCompact(group) ? Visibility.Visible : Visibility.Collapsed;
        shared.Checked += (_, _) => { _config.SetGroupCompactShared(group, true); GroupsEdited(); };
        shared.Unchecked += (_, _) => { _config.SetGroupCompactShared(group, false); GroupsEdited(); };

        var compact = new CheckBox { IsChecked = _config.GroupCompact(group) };
        AutomationProperties.SetAutomationId(compact, "group.compact");
        compact.Checked += (_, _) => { _config.SetGroupCompact(group, true); sharedRow.Visibility = Visibility.Visible; GroupsEdited(); };
        compact.Unchecked += (_, _) => { _config.SetGroupCompact(group, false); sharedRow.Visibility = Visibility.Collapsed; GroupsEdited(); };
        body.Children.Add(Ui.SwitchRow(L.T("GroupCompactTitle"), compact));
        body.Children.Add(sharedRow);

        var wins = new CheckBox { IsChecked = group.ColourOverridesMembers };
        AutomationProperties.SetAutomationId(wins, "group.wins");
        wins.Checked += (_, _) => { group.ColourOverridesMembers = true; GroupsEdited(); };
        wins.Unchecked += (_, _) => { group.ColourOverridesMembers = false; GroupsEdited(); };
        body.Children.Add(Ui.SwitchRow(L.T("GroupColourWinsTitle"), wins));

        return Ui.PaneBlock(L.T("PreviewLookSection"), body, id: "block.group-look");
    }

    /// <summary>A switch for every profile: whether the group works in it. The tree's switch is the active profile's.</summary>
    private UIElement GroupProfilesBlock(HotkeyGroup group)
    {
        var body = new StackPanel();
        var first = true;
        foreach (var profile in _config.Profiles)
        {
            var active = ReferenceEquals(profile, _config.Active);
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(new TextBlock { Text = L.Named(profile.Name), Foreground = Ui.Ink, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            words.Children.Add(new TextBlock
            {
                Text = active ? L.T("ProfileActiveCount", profile.Placements.Count) : L.T("PilotsCount", profile.Placements.Count),
                Foreground = Ui.Faint,
                FontSize = Ui.CaptionSize,
            });

            var captured = profile;
            var uses = Ui.Switch(profile.Uses(group), on =>
            {
                Did("group", $"'{group.Name}' {(on ? "on" : "off")} in profile '{captured.Name}'");
                _config.SetGroupInProfile(captured, group, on);
                GroupsEdited();
            });
            AutomationProperties.SetAutomationId(uses, "group.profile");
            AutomationProperties.SetName(uses, L.Named(profile.Name));

            var line = new DockPanel { LastChildFill = true, MinHeight = 40 };
            DockPanel.SetDock(uses, Dock.Right);
            line.Children.Add(uses);
            line.Children.Add(words);
            body.Children.Add(new Border { Child = line, BorderBrush = Ui.Hairline, BorderThickness = new Thickness(0, first ? 0 : 1, 0, 0) });
            first = false;
        }
        return Ui.PaneBlock(L.T("TabProfiles"), body, id: "block.group-profiles");
    }
}
