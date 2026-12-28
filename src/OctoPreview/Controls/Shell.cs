using System;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using OctoPreview.Localization;

namespace OctoPreview.Controls;

/// <summary>
/// The window's frame: the side menu on the left, the page on the right with
/// its title and one line of what it is for, and the status line under it.
///
/// The menu has two looks and the player picks: wide, with icons and names,
/// as in the Windows 11 settings; or a narrow strip of icons, as in Discord,
/// for whoever wants the room. The burger at the top flips between them, and
/// the choice is kept.
///
/// From the strip, the burger brings the wide menu out over the page - over
/// it, so nothing on the page moves - and it goes away by itself the way a
/// Windows navigation pane does: on a click anywhere outside it or on Esc
/// ("light dismiss"), <see cref="CloseAfter"/> after the pointer has left it,
/// and <see cref="LingerAfterPick"/> after a page is picked from it - long
/// enough to see where you went and pick again. Only the burger opens it: a menu that opened
/// on a passing pointer got in the way of whatever the pointer was on its way
/// to. The burger inside the open menu pins it wide. And a window too narrow
/// for the wide menu (<see cref="NarrowBelow"/>) gets the strip whatever the
/// choice, until it is wide again.
///
/// It moves softly: the menu widens and narrows, the mark of the page on show
/// glides to the one picked, the new page fades in. With the animations of
/// Windows switched off (<see cref="Motion"/>), all of it happens at once.
///
/// It replaced a row of six tabs that mixed the page used every day with the
/// ones opened once a month, and that gave every page a different idea of
/// where its own title was.
/// </summary>
public sealed partial class Shell : Grid
{
    /// <summary>One entry of the menu and the page behind it.</summary>
    /// <param name="Glyph">The icon, a character of Segoe Fluent Icons.</param>
    /// <param name="Bottom">Sits at the foot of the menu instead of in the list - settings.</param>
    /// <param name="GroupStart">A thin line above it: the start of a new kind of page.</param>
    /// <param name="Action">The page's main button, at the right of its head: one place for it on every page that has one.</param>
    /// <param name="Tag">A word after the name, in the accent: "beta" on a page that is still being shaped.</param>
    public sealed record Section(string Key, string Glyph, string Title, UIElement Page,
                                 bool Bottom = false, bool GroupStart = false, UIElement? Action = null, string? Tag = null);

    /// <summary>The small word after a page's name, in the menu and on the page's head.</summary>
    private static TextBlock TagMark(string text, double size) => new()
    {
        Text = text,
        Foreground = Ui.Accent,
        FontSize = size,
        FontWeight = FontWeights.SemiBold,
        VerticalAlignment = VerticalAlignment.Center,
    };

    public const double WideWidth = 232;
    public const double NarrowWidth = 68;

    // The icons stand in the same place and at the same size in the wide menu
    // and the strip - the same column, the same rows - so going from one to the
    // other only shows or hides the names; nothing jumps or grows.
    private const double IconSize = 18;
    private const double RowHeight = 38;
    private const double Edge = 10;            // the menu's own margin, both looks
    private const double IconLeft = 15;        // wide: from the row's edge to the icon
    private const double TileWidth = 44;       // the strip: the tile round the icon
    private const double TileLeft = 2;         // ...placed so its icon lands where the wide one is
    private const double BurgerLeft = 6;

    /// <summary>
    /// How long after the pointer leaves the wide menu goes back. A submenu
    /// usually waits 0.3-0.5 s; a whole navigation pane closing that fast felt
    /// snatched away, so a second - and coming back before it is up keeps it.
    /// </summary>
    public static readonly TimeSpan CloseAfter = TimeSpan.FromSeconds(1);

    /// <summary>
    /// How long the wide menu stays out after a page is picked from it. Gone at
    /// once, the menu took the player's bearings with it; this keeps the names
    /// in view while the new page arrives, then puts them away.
    /// </summary>
    public static readonly TimeSpan LingerAfterPick = TimeSpan.FromSeconds(2);

    /// <summary>Narrower than this, the window keeps the strip whatever the choice - the page needs the room.</summary>
    public const double NarrowBelow = 1000;

    /// <summary>
    /// Whether things move or simply arrive: Windows' own "animation effects"
    /// switch, read once. A test turns it off, so what it reads is the end state.
    /// </summary>
    internal static bool Motion = SystemParameters.ClientAreaAnimation;

    // How long each movement takes: quick enough not to be waited for, slow
    // enough to be followed by the eye.
    private static readonly Duration WidthTime = new(TimeSpan.FromMilliseconds(200));
    private static readonly Duration GlideTime = new(TimeSpan.FromMilliseconds(220));
    private static readonly Duration TintTime = new(TimeSpan.FromMilliseconds(160));
    private static readonly Duration FadeTime = new(TimeSpan.FromMilliseconds(160));
    private static readonly IEasingFunction Ease = new CubicEase { EasingMode = EasingMode.EaseInOut };

    /// <summary>The icon font; see <see cref="Ui.IconFont"/>.</summary>
    public static FontFamily Icons => Ui.IconFont;

    // On glass: breaths of light rather than shades of grey, so the frosted swarm shows through.
    private static readonly Brush MenuEdge = Ui.Frozen(Color.FromArgb(15, 255, 255, 255));
    private static readonly Brush MenuBackground = Ui.Frozen(Color.FromArgb(179, 16, 17, 19));
    private static readonly Brush ItemHover = Ui.Frozen(Color.FromArgb(15, 255, 255, 255));
    private static readonly Brush ItemChosen = Ui.Frozen(Color.FromArgb(19, 255, 255, 255));
    private static readonly Color IconRest = Color.FromRgb(154, 161, 173);
    private static readonly Color LabelRest = Color.FromRgb(201, 204, 211);
    private static Color OnAccent => Ui.OnAccentColour;

    /// <summary>One drawn menu - the one in the column, or the wide one brought out over the page.</summary>
    private sealed class MenuView
    {
        public required Grid Root { get; init; }
        public required Border Mark { get; init; }
        public required TranslateTransform MarkAt { get; init; }
        public required bool Wide { get; init; }
        public Dictionary<string, (Border Item, TextBlock Icon, TextBlock? Label)> Items { get; } = new();

        /// <summary>The update button at the foot; see Shell.Update.cs.</summary>
        public UpdateItem? Update { get; set; }

        /// <summary>The mark has been put somewhere once: from then on it glides rather than jumps.</summary>
        public bool Placed { get; set; }
    }

    private readonly IReadOnlyList<Section> _sections;
    private readonly Action<bool> _collapsedChanged;
    private readonly Border _menu = new() { ClipToBounds = true };
    private MenuView? _main;

    /// <summary>The wide menu brought out over the page from the strip. Collapsed when not out.</summary>
    private readonly Border _peek = new();
    private MenuView? _peekView;
    private bool _peekClosing;
    private readonly DispatcherTimer _closeTimer = new() { Interval = CloseAfter };

    private readonly ContentControl _page = new();
    private readonly TextBlock _title = new();
    private readonly TextBlock _titleTag = TagMark("", 12);
    private readonly ContentControl _action = new();

    /// <summary>The page's main button: one size on every page.</summary>
    private const double ActionWidth = 184, ActionHeight = 32;

    /// <summary>How far down the head the button starts: under the window's own buttons, a gap below them. The page sits 14 from the top.</summary>
    private const double ActionTop = TitleBar.BarHeight + Ui.Gap3 - 14;

    /// <summary>The player's choice: the strip rather than the wide menu.</summary>
    private bool _collapsed;

    /// <summary>The window is too narrow for the wide menu right now.</summary>
    private bool _narrowWindow;
    private string _current = "";

    /// <summary>A page was chosen, by key.</summary>
    public event Action<string>? Selected;

    /// <param name="status">What the tool would tell the player: at the foot of the menu, over the settings.</param>
    public Shell(IReadOnlyList<Section> sections, bool collapsed, Action<bool> collapsedChanged, StatusLine status)
    {
        // What the tool would tell the player goes to the log now, not under the menu.
        _ = status;
        _sections = sections;
        _collapsed = collapsed;
        _collapsedChanged = collapsedChanged;

        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // The navigation belongs to the window edge, from top to bottom.
        // Tint only its background: the animation shows through, the labels stay opaque.
        MakeDrawer(_menu);
        SetColumn(_menu, 0);
        Children.Add(_menu);

        _closeTimer.Tick += (_, _) => { _closeTimer.Stop(); ClosePeek(); };

        // Light dismiss: a click anywhere but the open menu, or Esc, puts it away.
        PreviewMouseDown += (_, e) =>
        {
            if (Peeking && e.OriginalSource is DependencyObject hit && !IsInside(hit, _peek)) ClosePeek();
        };
        PreviewKeyDown += (_, e) =>
        {
            if (Peeking && e.Key == Key.Escape) { ClosePeek(); e.Handled = true; }
        };

        // The page: its title and the page itself. No line under it: what the
        // tool has to say sits at the foot of the menu.
        // The page keeps its own frame beside the edge-to-edge navigation.
        var right = new Grid { Margin = new Thickness(Ui.Frame) };
        right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var words = new StackPanel();
        _title.FontSize = 20;
        _title.FontWeight = FontWeights.SemiBold;
        _title.TextTrimming = TextTrimming.CharacterEllipsis;
        _title.Foreground = Ui.Ink;
        AutomationProperties.SetAutomationId(_title, "shell.title");
        // Only the title: a line under it saying what the page is for was read
        // once and then stood in the way on every visit. It sits on the line of
        // the page's main button, not up by the window's own buttons.
        var titleLine = new StackPanel { Orientation = Orientation.Horizontal };
        titleLine.Children.Add(_title);
        _titleTag.Margin = new Thickness(8, 5, 0, 0);
        _titleTag.Visibility = Visibility.Collapsed;
        AutomationProperties.SetAutomationId(_titleTag, "shell.tag");
        titleLine.Children.Add(_titleTag);
        words.Children.Add(titleLine);
        words.VerticalAlignment = VerticalAlignment.Bottom;
        words.Margin = new Thickness(0, 0, 0, (ActionHeight - 27) / 2);

        // The page's main button sits at the right of its head, a clear gap under
        // the window's own buttons in the corner above it, and the head is that
        // tall on every page - with a button or without - so the page under it
        // starts on the same line whichever one is open.
        _action.VerticalAlignment = VerticalAlignment.Top;
        _action.Margin = new Thickness(Ui.Gap4, ActionTop, 0, 0);
        var head = new DockPanel { LastChildFill = true, Margin = new Thickness(2, 0, 0, 12), MinHeight = ActionTop + ActionHeight };
        DockPanel.SetDock(_action, Dock.Right);
        head.Children.Add(_action);
        head.Children.Add(words);
        SetRow(head, 0);
        right.Children.Add(head);

        SetRow(_page, 1);
        right.Children.Add(_page);

        SetColumn(right, 1);
        Children.Add(right);

        // Over the page, from the window's left edge: the wide menu, brought out.
        MakeDrawer(_peek);
        _peek.HorizontalAlignment = HorizontalAlignment.Left;
        _peek.ClipToBounds = true;
        _peek.Visibility = Visibility.Collapsed;
        _peek.Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 0, Opacity = 0.55, Color = Colors.Black };
        _peek.MouseEnter += (_, _) => _closeTimer.Stop();
        _peek.MouseLeave += (_, _) => CloseIn(CloseAfter);
        SetColumnSpan(_peek, 2);
        Panel.SetZIndex(_peek, 10);
        Children.Add(_peek);

        SizeChanged += (_, e) => NoteWidth(e.NewSize.Width);

        // One size for every page's main button, so the corner does not change
        // shape from page to page: "Add a group", "Build report", "Copy".
        foreach (var section in sections)
        {
            switch (section.Action)
            {
                case Button one:
                    Fit(one);
                    one.Width = ActionWidth;
                    one.Margin = new Thickness(0);
                    break;

                // A row of buttons: the main one is the last, in the corner, and
                // keeps the corner's size - at least; a longer word widens it
                // rather than being cut. The rest are as wide as what they say,
                // with the gaps the page gave them.
                case Panel some when some.Children.OfType<Button>().ToList() is { Count: > 0 } row:
                    foreach (var button in row) Fit(button);
                    row[^1].MinWidth = ActionWidth;
                    break;
            }
        }

        static void Fit(Button button)
        {
            button.Height = ActionHeight;
            button.Padding = new Thickness(Ui.Gap3, 0, Ui.Gap3, 0);
            button.FontSize = Ui.BodySize;
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            button.VerticalContentAlignment = VerticalAlignment.Center;
        }

        BuildMenu();
    }

    /// <summary>Whether the player chose the narrow strip of icons.</summary>
    public bool Collapsed => _collapsed;

    /// <summary>Whether the strip is what is on screen - by choice, or because the window is narrow.</summary>
    public bool Strip => _collapsed || _narrowWindow;

    /// <summary>Whether the wide menu is out over the page.</summary>
    public bool Peeking => _peek.Visibility == Visibility.Visible && !_peekClosing;

    /// <summary>The page on show, by key.</summary>
    public string Current => _current;

    public void Select(string key) => Show(key, fromPeek: false);

    /// <param name="fromPeek">Picked in the wide menu brought out over the page: it stays a little, rather than going at once.</param>
    private void Show(string key, bool fromPeek)
    {
        if (fromPeek && Peeking) CloseIn(LingerAfterPick);

        var section = Find(key);
        if (section is null || key == _current) return;

        var first = _current.Length == 0;
        _current = key;
        _page.Content = section.Page;
        _title.Text = section.Title;
        _titleTag.Text = section.Tag ?? "";
        _titleTag.Visibility = section.Tag is null ? Visibility.Collapsed : Visibility.Visible;
        _action.Content = section.Action;

        // The new page arrives rather than appears: a short fade in.
        if (Motion && !first)
            _page.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, FadeTime) { EasingFunction = Ease });

        Paint(animate: !first);
        if (!fromPeek) ClosePeek();
        Selected?.Invoke(key);
    }

    /// <summary>
    /// The burger. On the strip it brings the wide menu out over the page; in
    /// that menu it pins it wide (where the window has the room); on the wide
    /// menu it folds it back to the strip.
    /// </summary>
    public void Toggle()
    {
        if (Strip && !Peeking)
        {
            OpenPeek();
            return;
        }

        if (_narrowWindow)
        {
            ClosePeek();
            return;
        }

        var wasStrip = Strip;
        _collapsed = !_collapsed;
        ClosePeek();
        _collapsedChanged(_collapsed);

        if (!Motion || wasStrip == Strip)
        {
            BuildMenu();
            return;
        }

        if (wasStrip)
        {
            // Opening: the wide menu is drawn at once and fades in over the strip as the column widens.
            BuildMenu(widthFrom: NarrowWidth);
        }
        else
        {
            // Closing: the strip is drawn at once and shows through as the
            // column narrows over the wide menu.
            BuildMenu(widthFrom: WideWidth);
        }
    }

    /// <summary>The window's width changed: below <see cref="NarrowBelow"/> the strip stands in for the wide menu.</summary>
    internal void NoteWidth(double width)
    {
        var narrow = width > 0 && width < NarrowBelow;
        if (narrow == _narrowWindow) return;
        _narrowWindow = narrow;
        ClosePeek();
        BuildMenu();
    }

    /// <summary>Brings the wide menu out over the page, sliding from the strip.</summary>
    internal void OpenPeek()
    {
        if (!Strip || Peeking) return;
        _closeTimer.Stop();

        // Opened again while it was going: it turns round from where it is.
        var going = _peek.Visibility == Visibility.Visible;
        _peekClosing = false;
        if (!going)
        {
            _peekView = MakeMenu(wide: true, peek: true);
            _peek.Child = _peekView.Root;
            _peek.Visibility = Visibility.Visible;
            Paint(animate: false);
        }

        // It widens out of the strip and fades in over it: the icons stand
        // still, the names and the panel come up round them.
        Widen(_peek, going ? _peek.ActualWidth : NarrowWidth, WideWidth, null);
        Fade(_peek, going ? null : 0, 1, null);
    }

    /// <summary>Puts the wide menu away after a while, unless the pointer comes back to it first.</summary>
    private void CloseIn(TimeSpan after)
    {
        _closeTimer.Stop();
        _closeTimer.Interval = after;
        _closeTimer.Start();
    }

    /// <summary>Puts the wide menu away again, sliding back into the strip.</summary>
    internal void ClosePeek()
    {
        _closeTimer.Stop();
        if (!Peeking) return;

        _peekClosing = true;
        void Gone()
        {
            if (!_peekClosing) return;      // opened again while it was going
            _peekClosing = false;
            _peek.Visibility = Visibility.Collapsed;
            _peek.Child = null;
            _peekView = null;
            _peek.BeginAnimation(OpacityProperty, null);
            _peek.Opacity = 1;
        }

        if (Motion)
        {
            Widen(_peek, _peek.ActualWidth, NarrowWidth, Gone);
            Fade(_peek, null, 0, null);
        }
        else Gone();
    }

    /// <summary>Whether a clicked element is part of the given one, walking up the visual and logical trees.</summary>
    private static bool IsInside(DependencyObject hit, DependencyObject container)
    {
        for (var at = hit; at is not null;
             at = at is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(at) ?? LogicalTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
        {
            if (ReferenceEquals(at, container)) return true;
        }
        return false;
    }

    private Section? Find(string key)
    {
        foreach (var s in _sections) if (s.Key == key) return s;
        return null;
    }

    // ---- movement -------------------------------------------------------------------

    /// <summary>Animates a width, and leaves the plain value behind once done so nothing stays held by the animation.</summary>
    private static void Widen(FrameworkElement element, double from, double to, Action? done)
    {
        if (!Motion)
        {
            element.BeginAnimation(WidthProperty, null);
            element.Width = to;
            done?.Invoke();
            return;
        }

        var grow = new DoubleAnimation(from, to, WidthTime) { EasingFunction = Ease };
        grow.Completed += (_, _) =>
        {
            element.BeginAnimation(WidthProperty, null);
            element.Width = to;
            done?.Invoke();
        };
        element.BeginAnimation(WidthProperty, grow);
    }

    /// <summary>Animates an opacity from where it is (or <paramref name="from"/>), and leaves the plain value behind once done.</summary>
    private static void Fade(UIElement element, double? from, double to, Action? done)
    {
        if (!Motion)
        {
            element.BeginAnimation(OpacityProperty, null);
            element.Opacity = to;
            done?.Invoke();
            return;
        }

        var fade = new DoubleAnimation(to, WidthTime) { From = from, EasingFunction = Ease };
        fade.Completed += (_, _) =>
        {
            element.BeginAnimation(OpacityProperty, null);
            element.Opacity = to;
            done?.Invoke();
        };
        element.BeginAnimation(OpacityProperty, fade);
    }

    /// <summary>Takes an element out of whatever holds it, so it can be put somewhere else.</summary>
    private static void Detach(UIElement element)
    {
        switch (VisualTreeHelper.GetParent(element) ?? LogicalTreeHelper.GetParent(element))
        {
            case Panel panel: panel.Children.Remove(element); break;
            case Decorator holder: holder.Child = null; break;
        }
    }

    /// <summary>A text's colour, eased to its new one rather than switched.</summary>
    private static void Tint(TextBlock text, Color to, bool animate)
    {
        if (text.Foreground is SolidColorBrush brush && !brush.IsFrozen)
        {
            if (animate && Motion) brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(to, TintTime));
            else { brush.BeginAnimation(SolidColorBrush.ColorProperty, null); brush.Color = to; }
        }
        else text.Foreground = new SolidColorBrush(to);
    }

    // ---- the menu ----------------------------------------------------------------

    /// <param name="widthFrom">Move the column from this width to its own, the old look fading into the new, rather than set it at once.</param>
    private void BuildMenu(double? widthFrom = null)
    {
        var width = Strip ? NarrowWidth : WideWidth;
        var old = _main;
        _main = MakeMenu(wide: !Strip, peek: false);

        if (widthFrom is { } from && Motion && old is not null)
        {
            // Both looks in the column at once, one over the other: the icons
            // are in the same places in both, so only the names, the mark and
            // the panel's edge change while it moves.
            var fresh = _main.Root;
            Detach(old.Root);
            _menu.Child = null;
            var both = new Grid();
            both.Children.Add(old.Root);
            both.Children.Add(fresh);
            _menu.Child = both;

            Fade(old.Root, 1, 0, null);
            Fade(fresh, 0, 1, null);
            Widen(_menu, from, width, () =>
            {
                if (!ReferenceEquals(_menu.Child, both)) return;     // rebuilt again meanwhile
                both.Children.Clear();
                _menu.Child = fresh;
            });
        }
        else
        {
            if (old is not null) Detach(old.Root);
            _menu.Child = _main.Root;
            if (widthFrom is { } start) Widen(_menu, start, width, null);
            else { _menu.BeginAnimation(WidthProperty, null); _menu.Width = width; }
        }

        Paint(animate: false);
    }

    private static void MakeDrawer(Border pane)
    {
        pane.Background = MenuBackground;
        pane.BorderBrush = MenuEdge;
        pane.BorderThickness = new Thickness(0, 0, 1, 0);
    }

    /// <param name="wide">Icons and names, or the strip of icons.</param>
    /// <param name="peek">This wide menu is the one brought out over the page.</param>
    private MenuView MakeMenu(bool wide, bool peek)
    {
        var dock = new DockPanel { LastChildFill = false, Margin = new Thickness(Edge) };

        // A fixed width inside, so a menu sliding open or shut is clipped, not
        // squeezed: the names do not reflow and the icons do not move while it
        // goes - and the strip stays a strip when it sits under the wide one.
        dock.Width = (wide ? WideWidth : NarrowWidth) - 2 - 2 * Edge;

        // The mark of the page on show: one shape under the items that glides
        // from the old one to the new, rather than one item going dark and
        // another lighting up. Wide, a soft bar with the amber pill on its left
        // edge; the strip, an amber tile.
        var pill = new Border
        {
            Width = 3,
            Height = 16,
            CornerRadius = new CornerRadius(2),
            Background = Ui.Accent,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var at = new TranslateTransform();
        var mark = new Border
        {
            Background = wide ? ItemChosen : Ui.Accent,
            CornerRadius = new CornerRadius(Ui.RadiusBlock),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            RenderTransform = at,
            Visibility = Visibility.Hidden,
            IsHitTestVisible = false,
            Child = wide ? pill : null,
        };

        var root = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
        root.Children.Add(mark);
        root.Children.Add(dock);
        var view = new MenuView { Root = root, Mark = mark, MarkAt = at, Wide = wide };

        // The burger: the switch between the two looks.
        var top = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 0, 0, 12) };
        var tip = peek ? L.T("NavPin") : wide ? L.T("NavCollapse") : L.T("NavExpand");
        var burger = IconButton("\uE700", tip, Toggle);
        AutomationProperties.SetAutomationId(burger, peek ? "shell.pin" : "shell.toggle");

        // It sits in the strip along the top that drags the window; a press on it
        // is still a press on it.
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(burger, true);
        burger.Margin = new Thickness(BurgerLeft, 0, 0, 0);
        DockPanel.SetDock(burger, Dock.Left);
        top.Children.Add(burger);
        // No name beside it: the window's own bar says whose window this is.
        DockPanel.SetDock(top, Dock.Top);
        dock.Children.Add(top);

        foreach (var section in _sections)
        {
            if (section.Bottom) continue;
            if (section.GroupStart)
            {
                var line = new Border { Height = 1, Background = MenuEdge, Margin = new Thickness(6, 7, 6, 7) };
                DockPanel.SetDock(line, Dock.Top);
                dock.Children.Add(line);
            }
            var item = Item(view, section, peek);
            DockPanel.SetDock(item, Dock.Top);
            dock.Children.Add(item);
        }

        // The foot: whatever lives at the bottom, the first of them highest.
        // No lamps over them any more: the owner found even the warnings a thing
        // to look at under the menu, and the status goes to the log only.
        for (var i = _sections.Count - 1; i >= 0; i--)
        {
            if (!_sections[i].Bottom) continue;
            var item = Item(view, _sections[i], peek);
            DockPanel.SetDock(item, Dock.Bottom);
            dock.Children.Add(item);
        }

        // Over the settings, and only while a newer version is on offer.
        view.Update = MakeUpdateItem(wide, peek);
        DockPanel.SetDock(view.Update.Host, Dock.Bottom);
        dock.Children.Add(view.Update.Host);
        view.Update.Show(_offer);

        // Once laid out the mark can find its item; and again whenever the menu
        // is re-laid out - a window resized, a page picked while it was moving.
        root.SizeChanged += (_, _) => Place(view, animate: false);
        return view;
    }

    private UIElement Item(MenuView view, Section section, bool peek)
    {
        var wide = view.Wide;
        var icon = new TextBlock
        {
            Text = section.Glyph,
            FontFamily = Icons,
            FontSize = IconSize,
            Foreground = new SolidColorBrush(IconRest),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = wide ? HorizontalAlignment.Left : HorizontalAlignment.Center,
        };

        Border item;
        TextBlock? label = null;

        if (!wide)
        {
            item = new Border
            {
                Width = TileWidth,
                Height = RowHeight,
                CornerRadius = new CornerRadius(Ui.RadiusBlock),
                Margin = new Thickness(TileLeft, 1, 0, 1),
                HorizontalAlignment = HorizontalAlignment.Left,
                Child = icon,
            };
        }
        else
        {
            label = new TextBlock
            {
                Text = section.Title,
                FontSize = 13.5,
                Foreground = new SolidColorBrush(LabelRest),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis,
            };

            // Room on the left where the mark's pill passes.
            var gap = new Border { Width = IconLeft };

            var line = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(gap, Dock.Left);
            DockPanel.SetDock(icon, Dock.Left);
            line.Children.Add(gap);
            line.Children.Add(icon);
            if (section.Tag is { } tag)
            {
                var mark = TagMark(tag, 10.5);
                mark.Margin = new Thickness(6, 1, 0, 0);
                DockPanel.SetDock(label, Dock.Left);
                line.Children.Add(label);
                line.Children.Add(mark);
            }
            else line.Children.Add(label);

            item = new Border { Height = RowHeight, CornerRadius = new CornerRadius(Ui.RadiusBlock), Margin = new Thickness(0, 1, 0, 1), Child = line, Padding = new Thickness(0, 0, 8, 0) };
        }

        item.Background = Brushes.Transparent;
        item.MouseEnter += (_, _) => { if (section.Key != _current) item.Background = ItemHover; };
        item.MouseLeave += (_, _) => item.Background = Brushes.Transparent;

        view.Items[section.Key] = (item, icon, label);

        var host = Bare(item, () => Show(section.Key, fromPeek: peek));
        AutomationProperties.SetName(host, section.Title);
        if (!peek) AutomationProperties.SetAutomationId(host, "nav." + section.Key);
        return host;
    }

    /// <summary>
    /// A button that is only its content: what the menu's items and the burger
    /// are. A real button rather than a clickable border, so the menu works from
    /// the keyboard and is seen by screen readers and UI automation.
    /// </summary>
    private static Button Bare(UIElement content, Action click)
    {
        // A template of its own, not a shared one: a template belongs to the
        // thread that made it, and the tests build windows on threads of their own.
        var bare = new ControlTemplate(typeof(Button)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
        var button = new Button { Content = content, Template = bare, Cursor = Cursors.Hand, Focusable = true };
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>A small square button with an icon - the burger.</summary>
    private static Button IconButton(string glyph, string tip, Action click)
    {
        var face = new Border
        {
            Width = 36,
            Height = 32,
            CornerRadius = new CornerRadius(Ui.RadiusControl),
            Background = Brushes.Transparent,
            Child = new TextBlock
            {
                Text = glyph,
                FontFamily = Icons,
                FontSize = 16,
                Foreground = new SolidColorBrush(IconRest),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        face.MouseEnter += (_, _) => face.Background = ItemHover;
        face.MouseLeave += (_, _) => face.Background = Brushes.Transparent;

        var button = Bare(face, click);
        AutomationProperties.SetName(button, tip);
        return button;
    }

    // ---- the mark of the page on show ------------------------------------------------

    /// <summary>Lights the page on show in every menu drawn: the mark under it, its icon and name in their chosen colours.</summary>
    private void Paint(bool animate)
    {
        foreach (var view in new[] { _main, _peekView })
        {
            if (view is null) continue;

            foreach (var (key, (item, icon, label)) in view.Items)
            {
                var chosen = key == _current;
                item.Background = Brushes.Transparent;
                Tint(icon, chosen ? (view.Wide ? Ui.AccentColour : OnAccent) : IconRest, animate);
                if (label is not null) Tint(label, chosen ? Colors.White : LabelRest, animate);
            }

            Place(view, animate);
        }
    }

    /// <summary>Puts the mark under the page on show: gliding there once it has been placed, straight there the first time.</summary>
    private void Place(MenuView view, bool animate)
    {
        // Not laid out yet: hidden until it is - SizeChanged brings it back here.
        if (!view.Items.TryGetValue(_current, out var chosen) || chosen.Item.ActualHeight <= 0)
        {
            view.Mark.Visibility = Visibility.Hidden;
            return;
        }

        Point at;
        try { at = chosen.Item.TranslatePoint(new Point(0, 0), view.Root); }
        catch (InvalidOperationException) { return; }   // not in the same tree yet

        view.Mark.Width = chosen.Item.ActualWidth;
        view.Mark.Height = chosen.Item.ActualHeight;
        view.Mark.Margin = new Thickness(at.X, 0, 0, 0);
        view.Mark.Visibility = Visibility.Visible;

        if (animate && Motion && view.Placed)
        {
            view.MarkAt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(at.Y, GlideTime) { EasingFunction = Ease });
        }
        else
        {
            view.MarkAt.BeginAnimation(TranslateTransform.YProperty, null);
            view.MarkAt.Y = at.Y;
        }
        view.Placed = true;
    }
}
