using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using OctoPreview.Clients;
using OctoPreview.Config;
using OctoPreview.Localization;

namespace OctoPreview.Controls;

public sealed partial class PreviewsPanel
{
    private readonly ColumnDefinition _libraryColumn = new();
    private Border? _libraryPane;
    private StackPanel? _libraryHeaderWords;
    private readonly StackPanel _libraryStack = new() { Margin = new Thickness(6, 4, 6, 12) };
    /// <summary>The fold's arrow: left to fold the column, right to open it. Swapped, never turned - a turned glyph blurs.</summary>
    private const string FoldGlyph = "\uE76B", UnfoldGlyph = "\uE76C";
    private int _libraryTransition;
    private Button? _libraryToggle;

    /// <summary>
    /// Folded, the library is portraits and nothing else, so the portraits grow
    /// to be told apart at a glance: 22 px beside the names, 32 px alone. One
    /// transform for every portrait, so they grow together.
    /// </summary>
    private readonly ScaleTransform _libraryFaceScale = new(1, 1);
    private const double FoldedFaceScale = 32.0 / PilotListPortraitSize;
    private const double FoldedRowHeight = 40;

    /// <summary>The folded column: a 32 px portrait with the row padding on both sides, centred.</summary>
    private const double FoldedLibraryWidth = 82;
    private readonly List<(string Key, HotkeyGroup? Source, NavRow Row)> _libraryRows = new();
    private readonly List<(string Key, Ellipse Lamp)> _libraryLamps = new();
    private readonly List<TextBlock> _libraryLabels = new();
    private TextBlock? _libraryEmpty;
    private ScrollViewer? _libraryScroll;
    private string _librarySignature = "";

    private Border BuildPilotLibrary()
    {
        var head = new Grid { Height = ColumnTitleHeight, Margin = new Thickness(7, 4, 7, 0) };
        // The fold sits over the middle of the folded column: its width less the margins.
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(FoldedLibraryWidth - Ui.PaneGap - 16) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        // The fold: one arrow, as quiet as the other small icon buttons until the pointer is on it.
        _libraryToggle = Ui.GhostIcon(FoldGlyph, L.T("PilotLibraryHide"), "pilots.toggle");
        _libraryToggle.Margin = new Thickness(0);
        _libraryToggle.HorizontalAlignment = HorizontalAlignment.Center;
        _libraryToggle.Click += (_, _) => TogglePilotLibrary();
        head.Children.Add(_libraryToggle);
        // One line: the name and how many, beside the fold.
        _libraryHeaderWords = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
        // What the library lists: pilots, or accounts - a group takes either.
        var (plate, modes) = Ui.Segments("library.mode",
            (L.T("LibraryPilots"), !_config.PilotLibraryShowsAccounts), (L.T("GroupByAccounts"), _config.PilotLibraryShowsAccounts));
        plate.VerticalAlignment = VerticalAlignment.Center;
        // A little tighter than elsewhere: the two words share the column with the arrow.
        foreach (var mode in modes) mode.Padding = new Thickness(Ui.Gap2, 4, Ui.Gap2, 4);
        AutomationProperties.SetAutomationId(modes[0], "pilots.mode-pilots");
        AutomationProperties.SetAutomationId(modes[1], "pilots.mode-accounts");
        modes[0].Checked += (_, _) => ShowAccountsInLibrary(false);
        modes[1].Checked += (_, _) => ShowAccountsInLibrary(true);
        _libraryHeaderWords.Children.Add(plate);
        SetColumn(_libraryHeaderWords, 1);
        head.Children.Add(_libraryHeaderWords);
        _libraryScroll = Ui.PaneScroll(_libraryStack);
        AutomationProperties.SetAutomationId(_libraryScroll, "pilots.scroll");
        var pane = Ui.Pane(head, _libraryScroll, null);
        _libraryScroll.ApplyTemplate();
        ShowLibraryScrollBar(false, animate: false);
        pane.MouseEnter += (_, _) => ShowLibraryScrollBar(true);
        pane.MouseLeave += (_, _) => ShowLibraryScrollBar(false);
        pane.Loaded += (_, _) => ShowLibraryScrollBar(pane.IsMouseOver, animate: false);
        pane.PreviewDragOver += (_, _) => ShowLibraryScrollBar(true);
        pane.DragLeave += (_, _) => ShowLibraryScrollBar(pane.IsMouseOver);
        pane.Margin = new Thickness(0, 0, Ui.PaneGap, 0);
        AutomationProperties.SetAutomationId(pane, "pilots.library");
        BinTarget(pane);
        return pane;
    }

    private void ShowAccountsInLibrary(bool accounts)
    {
        if (_config.PilotLibraryShowsAccounts == accounts) return;
        Did("library", accounts ? "shows accounts" : "shows pilots");
        _config.PilotLibraryShowsAccounts = accounts;
        ClearDragSelection();
        _save();
        _librarySignature = "";
        Refresh();
    }

    private void ShowLibraryScrollBar(bool show, bool animate = true)
    {
        if (_libraryScroll?.Template.FindName("PART_VerticalScrollBar", _libraryScroll) is not ScrollBar bar) return;
        // The bar overlays the list, so revealing it never shifts the portraits.
        bar.IsHitTestVisible = show;
        if ((double)bar.GetAnimationBaseValue(OpacityProperty) == (show ? 1 : 0)) return;
        AnimateLibraryValue(bar, OpacityProperty, show ? 1 : 0, animate && Shell.Motion && IsLoaded);
    }

    /// <summary>
    /// Below this width the library shows folded whatever the setting says: with
    /// it open the inspector is squeezed until names and fields vanish (16.11,
    /// the window on a laptop at 150 %). The setting is the player's and stays;
    /// the arrow still opens it here, for the session.
    /// </summary>
    private const double LibraryFoldsBelow = 1080;

    /// <summary>The library opened by hand on a page too narrow for it, until the page is wide again.</summary>
    private bool _openWhileNarrow;

    private bool LibraryOpen(double width) =>
        width > 0 && width < LibraryFoldsBelow ? _openWhileNarrow : !_config.PilotLibraryCollapsed;

    /// <summary>Whether the library shows folded now: the setting, or a page too narrow for it.</summary>
    private bool LibraryFolded => !LibraryOpen(ActualWidth);

    private void TogglePilotLibrary()
    {
        if (ActualWidth > 0 && ActualWidth < LibraryFoldsBelow)
        {
            _openWhileNarrow = !_openWhileNarrow;
            Did("library", (_openWhileNarrow ? "opened" : "folded") + " on a narrow page, for now");
        }
        else
        {
            _config.PilotLibraryCollapsed = !_config.PilotLibraryCollapsed;
            Did("library", LibraryFolded ? "folded" : "opened");
            _save();
        }
        SetLibraryWidth(ActualWidth, animate: Shell.Motion && IsLoaded);
    }

    private void SetLibraryWidth(double width, bool animate = false)
    {
        var transition = ++_libraryTransition;
        if (width >= LibraryFoldsBelow) _openWhileNarrow = false;
        var open = LibraryOpen(width);
        var label = L.T(open ? "PilotLibraryHide" : "PilotLibraryShow");
        if (_libraryToggle is not null)
        {
            AutomationProperties.SetName(_libraryToggle, label);
            if (_libraryToggle.Content is Border { Child: TextBlock arrow }) arrow.Text = open ? FoldGlyph : UnfoldGlyph;
        }
        if (_libraryHeaderWords is not null) FadeLibraryPart(_libraryHeaderWords, open, animate, transition);
        foreach (var name in _libraryLabels) FadeLibraryPart(name, open, animate, transition);
        if (_libraryEmpty is not null) FadeLibraryPart(_libraryEmpty, open, animate, transition);
        AnimateLibraryValue(_libraryFaceScale, ScaleTransform.ScaleXProperty, open ? 1 : FoldedFaceScale, animate);
        AnimateLibraryValue(_libraryFaceScale, ScaleTransform.ScaleYProperty, open ? 1 : FoldedFaceScale, animate);
        AnimateLibraryValue(_libraryCardScale, ScaleTransform.ScaleXProperty, open ? 1 : FoldedCardScale, animate);
        AnimateLibraryValue(_libraryCardScale, ScaleTransform.ScaleYProperty, open ? 1 : FoldedCardScale, animate);
        foreach (var (key, _, row) in _libraryRows)
            AnimateLibraryValue(row.Root, HeightProperty, AppConfig.IsAccount(key)
                ? open ? AccountRowHeight : FoldedAccountRowHeight
                : open ? PilotListRowHeight : FoldedRowHeight, animate);
        // Let the pane's animated width drive the column. The fixed portrait
        // column, row heights and header height never change during the transition.
        _libraryColumn.Width = GridLength.Auto;
        if (_libraryPane is not null)
            AnimateLibraryValue(_libraryPane, WidthProperty, (open ? Math.Clamp(width * 0.21, 230, 260) : FoldedLibraryWidth) - Ui.PaneGap, animate);
    }

    private static void AnimateLibraryValue(DependencyObject target, DependencyProperty property, double value, bool animate)
    {
        void Begin(AnimationTimeline? animation)
        {
            if (target is UIElement element) element.BeginAnimation(property, animation);
            else ((Animatable)target).BeginAnimation(property, animation);
        }
        var from = (double)target.GetValue(property);
        Begin(null);
        target.SetValue(property, value);
        if (!animate || double.IsNaN(from)) return;
        Begin(new DoubleAnimation(from, value, TimeSpan.FromMilliseconds(200))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
            FillBehavior = FillBehavior.Stop,
        });
    }

    private void FadeLibraryPart(UIElement element, bool show, bool animate, int transition, bool keepSpace = false)
    {
        var from = element.Visibility == Visibility.Visible ? element.Opacity : 0;
        element.BeginAnimation(OpacityProperty, null);
        element.Opacity = show ? 1 : 0;
        var hidden = keepSpace ? Visibility.Hidden : Visibility.Collapsed;
        element.Visibility = show || animate ? Visibility.Visible : hidden;
        if (!animate) return;
        var fade = new DoubleAnimation(from, show ? 1 : 0, TimeSpan.FromMilliseconds(150)) { FillBehavior = FillBehavior.Stop };
        fade.Completed += (_, _) =>
        {
            if (transition == _libraryTransition && !show) element.Visibility = hidden;
        };
        element.BeginAnimation(OpacityProperty, fade);
    }

    private void RefreshPilotLibrary(IReadOnlyList<RosterEntry> roster)
    {
        // Who is in the game first, then who is not; each by name.
        var entries = roster.OrderByDescending(e => e.IsRunning).ThenBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase).ToArray();
        var signature = (_config.PilotLibraryShowsAccounts ? LibraryAccountsSignature() : "") + entries.Length + ":" + string.Join("|", entries.Select(e => e.Key + ":" + e.Title + ":" + e.IsRunning + ":" + PilotMeta(e.Key)));
        // Who is in the game is in the signature: a pilot coming or going moves, and the lamps are drawn again.
        if (_librarySignature == signature) return;
        _librarySignature = signature;
        _libraryStack.Children.Clear();
        _libraryRows.Clear();
        _libraryLamps.Clear();
        _libraryLabels.Clear();
        _libraryEmpty = null;
        if (_config.PilotLibraryShowsAccounts) FillLibraryWithAccounts(entries);
        else foreach (var entry in entries) _libraryStack.Children.Add(LibraryPilotRow(entry).Root);
        if (entries.Length == 0)
        {
            _libraryEmpty = Quiet(L.T("PilotLibraryEmpty"));
            _libraryEmpty.Visibility = LibraryFolded ? Visibility.Collapsed : Visibility.Visible;
            _libraryStack.Children.Add(_libraryEmpty);
        }
        if (_dragLibrary)
        {
            // By accounts the rows are accounts as well, and those keys are not in the roster.
            var rows = entries.Select(e => e.Key);
            if (_config.PilotLibraryShowsAccounts) rows = rows.Concat(_config.Accounts());
            var shown = rows.ToHashSet(StringComparer.OrdinalIgnoreCase);
            _dragKeys.IntersectWith(shown);
            if (_dragAnchor is not null && !shown.Contains(_dragAnchor)) _dragAnchor = null;
        }
        PaintPicks();
    }

    /// <summary>What the library in accounts shows, for its signature: every account's name and pilots.</summary>
    private string LibraryAccountsSignature() => "accounts|" + string.Join("|", AccountOrder().Select(a => a + "~" + AccountTitle(a) + ":" + string.Join(",", PilotsOf(a)))) + "|" +
        string.Join(",", _config.KnownAccountPilots().Where(p => _config.AccountKey(p) is null)) + "|";

    private NavRow LibraryPilotRow(RosterEntry entry)
    {
        var row = new NavRow(LibraryFolded ? FoldedRowHeight : PilotListRowHeight, new Thickness(11, 0, 11, 0), entry.Title);
        row.Root.Margin = new Thickness(2, 1, 2, 1);
        AutomationProperties.SetAutomationId(row.Root, "pilots.library.row");
        row.Line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var portrait = Face(entry.Key, PilotListPortraitSize, library: true);
        // The library's lamp says one thing: in the game, green, or not, grey.
        if (_libraryLamps.Count > 0 && Same(_libraryLamps[^1].Key, entry.Key))
            _libraryLamps[^1].Lamp.Fill = entry.IsRunning ? Ui.Live : Ui.Sleeping;
        portrait.HorizontalAlignment = HorizontalAlignment.Left;
        portrait.LayoutTransform = _libraryFaceScale;
        portrait.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetAutomationId(portrait, "pilots.library.portrait");
        row.Line.Children.Add(portrait);
        var name = new TextBlock
        {
            Text = entry.Title, Foreground = entry.IsRunning ? Ui.Ink : Ui.Faint,
            FontSize = Ui.BodySize, TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(Ui.Gap2, 0, 0, 0),
            Visibility = LibraryFolded ? Visibility.Collapsed : Visibility.Visible,
        };
        SetColumn(name, 1);
        row.Line.Children.Add(name);
        _libraryLabels.Add(name);
        Draggable(row, entry.Key, null, library: true);
        _libraryRows.Add((entry.Key, null, row));
        return row;
    }
}
