using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Shapes;
using OctoPreview.Config;
using OctoPreview.Localization;

namespace OctoPreview.Controls;

/// <summary>
/// A profile in the inspector, opened from its gear under the switcher: which
/// groups work in it, each with its pilots' faces and its switch. It is renamed
/// here and nowhere else; the foot makes it active, copies it, and deletes it -
/// or, for the base profile, which stays, clears it.
///
/// Until 15.11 it also explained what a profile holds and offered the import;
/// the owner had them out - the page is for seeing the groups, and the import
/// is in the list under the switcher.
/// </summary>
public sealed partial class PreviewsPanel
{
    private string ProfileSignature()
    {
        if (_profile is not { } profile) return "";
        var text = new System.Text.StringBuilder();
        text.Append("profile~").Append(profile.Id).Append(profile.Name).Append(profile.Placements.Count).Append(_config.Profiles.Count).Append('|');
        foreach (var group in _config.CharacterGroups)
            text.Append(group.Id).Append(group.Name).Append(group.Hot).Append(string.Join(";", group.Members)).Append(profile.Uses(group)).Append(',');
        return text.ToString();
    }

    private View ProfileView(Profile profile)
    {
        var active = ReferenceEquals(profile, _config.Active);
        var state = Fact(L.T(active ? "ProfileIsActive" : "ProfileNotActive"), active ? Ui.Live : Ui.Sub);
        AutomationProperties.SetAutomationId(state, "profile.state");
        var facts = new List<UIElement> { state };
        if (profile.Protected) facts.Add(Fact(L.T("ProfileBaseStays")));
        facts.Add(Fact(L.T("PilotsCount", profile.Placements.Count)));

        var head = Head(Ui.Tile(Ui.ProfileGlyph, Ui.Accent), L.Named(profile.Name), facts, name =>
        {
            Did("profile", $"renamed '{profile.Name}' to '{name}'");
            profile.Name = name;
            _save();
            ProfilesRestructured?.Invoke();
            Refresh();
        }, "profile.title");

        var blocks = new List<UIElement> { ProfileGroupsBlock(profile) };

        var buttons = new List<UIElement>();
        if (!active)
        {
            var use = Ui.Primary(FootButton("", L.T("ProfileMakeActive"), "profile.activate"));
            use.Click += (_, _) => ActivateProfile(profile);
            buttons.Add(use);
        }
        var copy = FootButton("\uE8C8", L.T("ProfileDuplicate"), "profile.duplicate");
        copy.Click += (_, _) => Duplicate(profile);
        buttons.Add(copy);

        if (profile.Protected)
        {
            var clear = DangerFootButton("", L.T("ProfileReset"), "profile.clear");
            clear.Click += (_, _) => ClearBase(profile);
            buttons.Add(clear);
        }
        else
        {
            var delete = DangerFootButton("\uE74D", L.T("Delete"), "profile.delete");
            delete.IsEnabled = _config.Profiles.Count > 1;
            delete.Click += (_, _) => DeleteProfile(profile);
            buttons.Add(delete);
        }

        var foot = Foot(L.T(!profile.Protected ? "ProfileDeleteHint" : _config.DeveloperMode ? "ProfileClearHintCrops" : "ProfileClearHint"), buttons.ToArray());
        return new View(head, blocks, foot);
    }

    /// <summary>Every group, a line each: its name, its pilots' faces, and whether it works in this profile.</summary>
    private UIElement ProfileGroupsBlock(Profile profile)
    {
        var body = new StackPanel();
        var first = true;
        foreach (var group in _config.CharacterGroups)
        {
            var on = profile.Uses(group);
            var line = new Grid { MinHeight = 44 };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            if (group.Hot)
            {
                var bolt = Ui.Glyph(Ui.HotGlyph, 13, Ui.Ailing);
                bolt.Margin = new Thickness(0, 0, 6, 0);
                bolt.VerticalAlignment = VerticalAlignment.Center;
                line.Children.Add(bolt);
            }
            var name = new TextBlock
            {
                Text = L.Named(group.Name),
                Foreground = Ui.Ink,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                Opacity = on ? 1 : 0.55,
            };
            Grid.SetColumn(name, 1);
            line.Children.Add(name);

            var faces = GroupFaces(group, 24);
            faces.Margin = new Thickness(Ui.Gap3, 0, Ui.Gap3, 0);
            faces.Opacity = on ? 1 : 0.45;
            Grid.SetColumn(faces, 2);
            line.Children.Add(faces);

            var captured = group;
            var uses = Ui.Switch(on, now =>
            {
                Did("group", $"'{captured.Name}' {(now ? "on" : "off")} in profile '{profile.Name}'");
                _config.SetGroupInProfile(profile, captured, now);
                GroupsEdited();
            });
            uses.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetAutomationId(uses, "profile.group");
            AutomationProperties.SetName(uses, L.Named(group.Name));
            Grid.SetColumn(uses, 3);
            line.Children.Add(uses);

            body.Children.Add(new Border { Child = line, BorderBrush = Ui.Hairline, BorderThickness = new Thickness(0, first ? 0 : 1, 0, 0) });
            first = false;
        }
        if (_config.CharacterGroups.Count == 0) body.Children.Add(Explain(L.T("ProfileNoGroups"), 0));
        return Ui.PaneBlock(L.T("ProfileGroupsBlock"), body, id: "block.profile-groups");
    }

    /// <summary>
    /// A group's pilots as a row of faces, each a little over the one before,
    /// in the group's order; past eight, the rest as "+N". An account shows its
    /// first pilot.
    /// </summary>
    private FrameworkElement GroupFaces(HotkeyGroup group, double size)
    {
        const int Shown = 8;
        var keys = group.Members
            .Select(key => AppConfig.IsAccount(key) ? _config.AccountPilots(key).FirstOrDefault() : key)
            .OfType<string>().ToList();
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAutomationId(row, "profile.group-faces");
        var step = Math.Round(size * 0.7);
        var faces = new Grid { Height = size };
        var count = Math.Min(keys.Count, Shown);
        if (count > 0) faces.Width = size + step * (count - 1);
        for (var i = count - 1; i >= 0; i--)
        {
            var face = Face(keys[i], size, portraitOnly: true);
            face.Children.Add(new Ellipse { Stroke = Ui.PageFill, StrokeThickness = 1.5, IsHitTestVisible = false });
            face.HorizontalAlignment = HorizontalAlignment.Left;
            face.Margin = new Thickness(i * step, 0, 0, 0);
            faces.Children.Add(face);
        }
        row.Children.Add(faces);
        if (keys.Count > Shown)
            row.Children.Add(new TextBlock
            {
                Text = "+" + (keys.Count - Shown),
                Foreground = Ui.Sub,
                FontSize = Ui.CaptionSize,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0),
            });
        return row;
    }

    private void DeleteProfile(Profile profile)
    {
        var wasActive = ReferenceEquals(profile, _config.Active);
        if (!_config.RemoveProfile(profile.Id)) return;
        Did("profile", $"deleted '{profile.Name}'{(wasActive ? ", it was in force" : "")}");
        _save();
        ProfilesRestructured?.Invoke();
        if (wasActive) ProfileSwitched?.Invoke(_config.ActiveProfileId);
        _profile = _config.Active;
        _pick = Pick.Profile;
        Picked();
        Rebuild();
    }

    /// <summary>
    /// Asks, then empties the base profile. The question names what goes and says
    /// the profile itself stays, because "clear" and "delete" are easy to hear as one.
    /// </summary>
    private void ClearBase(Profile profile)
    {
        var answer = MessageBox.Show(
            L.T(_config.DeveloperMode ? "ProfileResetBodyCrops" : "ProfileResetBody",
                L.Named(profile.Name), profile.Placements.Count, profile.PinnedRegions.Count),
            L.T("ProfileResetTitle"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;

        _config.ResetProfile(profile.Id);
        _save();
        ProfilesRestructured?.Invoke();
        if (ReferenceEquals(profile, _config.Active)) ProfileSwitched?.Invoke(profile.Id);
        Rebuild();
    }
}
