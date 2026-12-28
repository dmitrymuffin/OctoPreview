using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Effects;
using OctoPreview.Config;
using OctoPreview.Localization;

namespace OctoPreview.Controls;

/// <summary>
/// What opens under the profile switcher: every profile, a press on one making
/// it the one in force at once, and on every row a gear that opens it in the
/// inspector without switching to it. Under them, a new profile - a copy of the
/// one in force - and the import from EVE-O or EVE-X Preview, which makes one.
///
/// This took the place of the profiles page: a profile is switched far more
/// often than it is edited, and the switch is now where the profile is shown.
/// </summary>
public sealed partial class PreviewsPanel
{
    private readonly Popup _profileMenu = new()
    {
        StaysOpen = false,
        AllowsTransparency = true,
        Placement = PlacementMode.Bottom,
        VerticalOffset = 6,
    };

    private readonly StackPanel _profileRows = new();

    /// <summary>The list of profiles, open or not - for a test to press, and a picture to show.</summary>
    internal Border ProfileMenuCard { get; private set; } = new();

    private UIElement BuildProfileMenu(Button switcher)
    {
        var items = new StackPanel();
        items.Children.Add(_profileRows);
        items.Children.Add(new Border { Height = 1, Background = Ui.Hairline, Margin = new Thickness(4, 6, 4, 6) });
        items.Children.Add(MenuAction("\uE710", L.T("ProfileNew"), L.T("ProfileNewNote"), "profile.new", NewProfile));
        items.Children.Add(MenuAction("\uE896", L.T("ProfileImport"), L.T("ProfileImportNote"), "profile.import", ImportProfile));

        ProfileMenuCard = new Border
        {
            Child = items,
            Background = Ui.PopupFill,
            BorderBrush = Ui.BlockEdge,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(6),
            Margin = new Thickness(0, 0, 14, 14),
            Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 4, Direction = 270, Opacity = 0.55, Color = Colors.Black },
        };
        _profileMenu.Child = ProfileMenuCard;
        _profileMenu.PlacementTarget = switcher;
        // Under the switcher, right edges together: the switcher sits near the
        // window's right edge, and a list hanging off to its right would leave it.
        _profileMenu.Placement = PlacementMode.Custom;
        _profileMenu.CustomPopupPlacementCallback = (popup, target, _) => new[]
        {
            new CustomPopupPlacement(new Point(target.Width - popup.Width, target.Height + 6), PopupPrimaryAxis.Horizontal),
        };
        _profileMenu.Opened += (_, _) => { if (_switcherTurn is not null) _switcherTurn.Angle = 180; };
        _profileMenu.Closed += (_, _) =>
        {
            _menuClosedAt = System.Environment.TickCount64;
            if (_switcherTurn is not null) _switcherTurn.Angle = 0;
        };
        FillProfileMenu();
        return _profileMenu;
    }

    /// <summary>When the list last closed: a press on the switcher that closed it is not a press to open it again.</summary>
    private long _menuClosedAt;

    /// <summary>The list's width: the switcher in the head is narrower than the list needs.</summary>
    private const double ProfileMenuWidth = 340;

    private void OpenProfileMenu()
    {
        if (!_profileMenu.IsOpen && System.Environment.TickCount64 - _menuClosedAt < 300) return;
        FillProfileMenu();
        ProfileMenuCard.Width = ProfileMenuWidth;
        _profileMenu.IsOpen = !_profileMenu.IsOpen;
    }

    private void CloseProfileMenu() => _profileMenu.IsOpen = false;

    /// <summary>One row a profile: a dot that is lit on the one in force, its name and what it holds, and its gear.</summary>
    internal void FillProfileMenu()
    {
        _profileRows.Children.Clear();
        foreach (var profile in _config.Profiles)
        {
            var active = ReferenceEquals(profile, _config.Active);

            var dot = new Grid { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            dot.Children.Add(new System.Windows.Shapes.Ellipse { Stroke = active ? Ui.Accent : Ui.Faint, StrokeThickness = 1.5 });
            if (active) dot.Children.Add(new System.Windows.Shapes.Ellipse { Width = 6, Height = 6, Fill = Ui.Accent });

            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(new TextBlock { Text = L.Named(profile.Name), Foreground = Ui.Ink, FontWeight = FontWeights.SemiBold, FontSize = Ui.BodySize, TextTrimming = TextTrimming.CharacterEllipsis });
            words.Children.Add(new TextBlock
            {
                Text = profile.Protected ? L.T("ProfileBaseCount", profile.Placements.Count) : L.T("PilotsCount", profile.Placements.Count),
                Foreground = Ui.Faint,
                FontSize = Ui.CaptionSize,
            });

            var line = new DockPanel { LastChildFill = true, MinHeight = 40 };
            DockPanel.SetDock(dot, Dock.Left);
            line.Children.Add(dot);
            line.Children.Add(words);

            var hover = new Border { Child = line, Padding = new Thickness(8, 4, 8, 4), CornerRadius = new CornerRadius(6), Background = Brushes.Transparent };
            var pick = Ui.Bare(hover, "profile.row", L.Named(profile.Name));
            pick.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            var captured = profile;
            pick.Click += (_, _) => { CloseProfileMenu(); ActivateProfile(captured); };

            // A word, not a gear: there are no hover hints to say what a gear opens.
            var gear = Ui.SmallButton(L.T("ProfileOpenShort"));
            AutomationProperties.SetAutomationId(gear, "profile.gear");
            AutomationProperties.SetName(gear, L.T("ProfileOpen"));
            gear.VerticalAlignment = VerticalAlignment.Center;
            gear.Margin = new Thickness(Ui.Gap2, 0, 4, 0);
            gear.Click += (_, _) => { CloseProfileMenu(); PickProfile(captured); };

            var row = new DockPanel { LastChildFill = true, Background = Brushes.Transparent };
            DockPanel.SetDock(gear, Dock.Right);
            row.Children.Add(gear);
            row.Children.Add(pick);
            row.MouseEnter += (_, _) => hover.Background = Ui.RowHoverWash;
            row.MouseLeave += (_, _) => hover.Background = Brushes.Transparent;
            AutomationProperties.SetName(row, L.Named(profile.Name));
            _profileRows.Children.Add(row);
        }
    }

    /// <summary>An action under the list: its icon, its words, and a faint word or two at the right.</summary>
    private Button MenuAction(string glyph, string text, string note, string id, System.Action act)
    {
        var line = new DockPanel { LastChildFill = true, Height = 34 };
        var icon = Ui.Glyph(glyph, 13, Ui.Sub);
        icon.Margin = new Thickness(2, 0, 12, 0);
        DockPanel.SetDock(icon, Dock.Left);
        line.Children.Add(icon);
        var right = new TextBlock { Text = note, Foreground = Ui.Faint, FontSize = Ui.CaptionSize, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(right, Dock.Right);
        line.Children.Add(right);
        line.Children.Add(new TextBlock { Text = text, Foreground = Ui.Ink, FontSize = Ui.BodySize, VerticalAlignment = VerticalAlignment.Center });

        var hover = new Border { Child = line, Padding = new Thickness(8, 0, 8, 0), CornerRadius = new CornerRadius(6), Background = Brushes.Transparent };
        var button = Ui.Bare(hover, id, text);
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.MouseEnter += (_, _) => hover.Background = Ui.RowHoverWash;
        button.MouseLeave += (_, _) => hover.Background = Brushes.Transparent;
        button.Click += (_, _) => { CloseProfileMenu(); act(); };
        return button;
    }

    // ---- what the profile actions do ------------------------------------------------

    /// <summary>Puts a profile in force: the settings switch here, the screen follows through the window.</summary>
    private void ActivateProfile(Profile profile)
    {
        if (ReferenceEquals(profile, _config.Active)) return;
        Did("profile", $"switched from '{_config.Active.Name}' to '{profile.Name}'");
        _config.SwitchTo(profile.Id);
        _config.ReconcileHotGroup();
        _save();
        ProfileSwitched?.Invoke(profile.Id);
        Rebuild();
    }

    /// <summary>A copy of the profile in force, opened with its name ready to type. It is not switched to.</summary>
    private void NewProfile() => Duplicate(_config.Active);

    private void Duplicate(Profile source)
    {
        var copy = _config.CopyProfile(source, L.T("NewProfile", _config.Profiles.Count + 1));
        Did("profile", $"new '{copy.Name}', a copy of '{source.Name}'");
        _save();
        ProfilesRestructured?.Invoke();
        PickProfile(copy);
        StartRename();
    }

    /// <summary>A profile from EVE-O or EVE-X Preview: made, put in force, and opened.</summary>
    private void ImportProfile() => Import?.Invoke(made =>
    {
        ProfilesRestructured?.Invoke();
        ActivateProfile(made);
        PickProfile(made);
    });
}
