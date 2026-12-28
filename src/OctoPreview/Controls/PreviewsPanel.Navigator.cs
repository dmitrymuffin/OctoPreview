using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using OctoPreview.Clients;
using OctoPreview.Localization;

namespace OctoPreview.Controls;

/// <summary>
/// The page's head and the navigator's own title.
///
/// The head is the row of buttons at the top right of the page, read from the
/// left: the profile in force with every other one under its arrow, the
/// settings of every preview, and "Add group" - the page's main button, last,
/// in the corner, as on every other page. Until 15.11 the profile and every
/// preview's settings were two tall plates at the top of the navigator; the
/// owner moved them up here so the navigator is the groups and nothing else.
///
/// The navigator's title is one line, "Groups", of the same height as the
/// pilot library's beside it, so the two columns start on one line.
/// </summary>
public sealed partial class PreviewsPanel
{
    /// <summary>The height of a column's title line: the navigator's and the pilot library's.</summary>
    private const double ColumnTitleHeight = 36;

    private readonly TextBlock _profileName = new() { FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 160 };
    private RotateTransform? _switcherTurn;
    private Button? _settingsButton;

    /// <summary>The switcher: what is pressed to see every profile.</summary>
    internal Button? Switcher { get; private set; }

    /// <summary>
    /// Below this width the head gives up the word "Profile:" before the
    /// profile's name, and nothing else. "Accounts" and "All previews" keep their
    /// words at every width (28.12): with a glyph alone and no hover hints in
    /// the program, nothing said what the two buttons were.
    /// </summary>
    private const double HeadCompactBelow = 980;

    private void CompactHead(double width)
    {
        var compact = width > 0 && width < HeadCompactBelow;
        // The profile: "Profile:" goes, its glyph, name and arrow stay.
        if (Switcher?.Content is Panel face && face.Children.Count > 1 && face.Children[1] is TextBlock caption)
            caption.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>The page's head: the profile, every preview's settings, and "Add group" in the corner.</summary>
    private StackPanel BuildHeadButtons()
    {
        // Every button is the head's own (Ui.HeadButton): glyph and words in the
        // button's ink, as on the notifications page.

        // The profile in force, and every other one under its arrow.
        _switcherTurn = new RotateTransform();
        var chevron = Ui.Glyph("", 10, Ui.Sub);
        chevron.ClearValue(TextBlock.ForegroundProperty);
        chevron.Margin = new Thickness(6, 1, 0, 0);
        chevron.RenderTransformOrigin = new Point(0.5, 0.5);
        chevron.RenderTransform = _switcherTurn;
        Switcher = Ui.HeadButton(Ui.ProfileGlyph, L.T("ProfileCaption") + ":", "profile.switcher");
        AutomationProperties.SetName(Switcher, L.T("ProfileCaption"));
        var profileFace = (Panel)Switcher.Content;
        _profileName.Margin = new Thickness(6, 0, 0, 0);
        profileFace.Children.Add(_profileName);
        profileFace.Children.Add(chevron);
        Switcher.Click += (_, _) => OpenProfileMenu();

        // Every account: who is on which, their names; the list opens in the inspector.
        _accountsButton = Ui.HeadButton("\uE716", L.T("GroupByAccounts"), "previews.accounts");
        _accountsButton.Click += (_, _) => PickAccounts();

        // Every preview's settings: keys, look, visibility.
        _settingsButton = Ui.HeadButton("", L.T("PreviewSettingsButton"), "previews.all");
        _settingsButton.Click += (_, _) => ToggleAll();

        // The page's main button, in the corner.
        var add = Ui.Primary(Ui.HeadButton("", L.T("AddGroupButton"), "group.add"));
        add.Click += (_, _) => AddGroup();

        var head = new StackPanel { Orientation = Orientation.Horizontal };
        head.Children.Add(BuildProfileMenu(Switcher));
        foreach (var button in new[] { Switcher, _accountsButton, _settingsButton, add })
        {
            if (head.Children.Count > 1) button.Margin = new Thickness(Ui.Gap2, 0, 0, 0);
            head.Children.Add(button);
        }
        return head;
    }

    private Border BuildNavigator()
    {
        var title = new TextBlock
        {
            Text = L.T("Groups"),
            Foreground = Ui.Ink,
            FontSize = Ui.BodySize,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetAutomationId(title, "previews.groups-title");
        var head = new Border { Child = title, Height = ColumnTitleHeight, Margin = new Thickness(Ui.PaneInset, 4, Ui.PaneInset, 0) };
        return Ui.Pane(head, BuildTree(), foot: null);
    }

    /// <summary>The name on the switcher, then the library and the tree.</summary>
    private void RefreshNavigator(IReadOnlyList<RosterEntry> roster, Diagnostics.UiTiming.Laps? laps = null)
    {
        _profileName.Text = ProfileName;
        RefreshPilotLibrary(roster);
        laps?.Mark("page library");
        RefreshTree(roster);
        laps?.Mark("page tree");
        PaintPicks();
        laps?.Mark("page picks");
    }
}
