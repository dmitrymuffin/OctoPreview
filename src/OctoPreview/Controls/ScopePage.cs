using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using OctoPreview.Localization;

namespace OctoPreview.Controls;

/// <summary>
/// The frame of a list-board-settings page.
///
/// Three places, always in the same spots: a list on the left under rows that
/// stand for whole scopes, a board in the middle, and on the right the settings
/// of whatever was clicked last. Choosing something changes what the right
/// column says and never where anything is - the rule the previews page was
/// rebuilt twice to arrive at.
///
/// A page with nothing to put on a board has two places instead of three; the
/// settings then take the width the board would have had.
///
/// On a window too narrow for three columns the settings become a drawer laid
/// over the board, opened by a pick and closed by its cross or by Esc. With
/// two columns there is nothing to lay the drawer over and none is needed.
///
/// A closed drawer left no sign the settings were there at all: the player
/// narrowed the window, and the right column was simply gone. So a closed
/// drawer leaves a strip with an arrow at the right edge; a click widens the
/// window just enough for the column to come back, or opens the drawer where
/// the monitor has no room for that.
/// </summary>
public class ScopePage : Grid
{
    /// <summary>Below this width the settings column stops being a column and becomes a drawer.</summary>
    private const double DrawerBelow = 1100;

    private readonly bool _hasBoard;
    private readonly Border _inspector;
    private readonly Button _closeDrawer;
    private readonly Border _showStrip;

    /// <summary>The middle column, moved clear of the arrow's strip while it stands at the edge.</summary>
    private FrameworkElement? _middle;
    private bool _drawer;
    private bool _drawerOpen;

    /// <summary>The rows pinned above the list, outside its scroller: still there with the list scrolled to its end.</summary>
    protected StackPanel Pinned { get; } = new();

    /// <summary>The list itself.</summary>
    protected StackPanel List { get; } = new();

    /// <summary>What sits under the list at the very bottom of the column, for the thing reached for once in a while.</summary>
    protected Border ListFoot { get; } = new();

    /// <summary>The settings, as a column of blocks.</summary>
    protected StackPanel Blocks { get; } = new();

    /// <summary>The left column itself, for a page that lets things be dropped back onto it.</summary>
    protected DockPanel Left { get; }

    /// <summary>The pane of glass the list sits on, and the column it stands in with its title.</summary>
    private readonly Border _leftPane;
    private readonly DockPanel _leftColumn;

    private readonly TextBlock _listTitle = new()
    {
        Foreground = Ui.Ink,
        FontSize = Ui.HeadingSize,
        FontWeight = FontWeights.SemiBold,
        Margin = new Thickness(0, 0, 0, 8),
        Visibility = Visibility.Collapsed,
    };

    /// <param name="board">The middle column, or null for a page of two.</param>
    /// <param name="boardFoot">What stays under the board without scrolling away: the button the whole page leads to.</param>
    /// <param name="boardScrolls">
    /// False for a board that scrolls itself - the group board's card list does,
    /// and it drags cards over its own scroller. True wraps the board in one.
    /// </param>
    /// <summary>The narrowest the list on the left goes on a narrow page.</summary>
    private const double ListAtLeast = 200;

    protected ScopePage(double listWidth, UIElement? board, UIElement? boardFoot = null, bool boardScrolls = true)
    {
        _hasBoard = board is not null;

        Margin = new Thickness(0, 8, 0, 0);
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(listWidth) });

        // On a narrow page the list gives up some of its width, never below
        // ListAtLeast: the settings beside it need the room more (16.11, the
        // notifications page at the window's narrowest).
        SizeChanged += (_, e) =>
        {
            var width = Math.Clamp(e.NewSize.Width * 0.32, Math.Min(ListAtLeast, listWidth), listWidth);
            if (ColumnDefinitions[0].Width.Value != width) ColumnDefinitions[0].Width = new GridLength(width);
        };
        if (_hasBoard)
        {
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 340 });
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.25, GridUnitType.Star) });
        }
        else
        {
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }

        Left = new DockPanel { LastChildFill = true, Background = System.Windows.Media.Brushes.Transparent };
        DockPanel.SetDock(Pinned, Dock.Top);
        Left.Children.Add(Pinned);
        DockPanel.SetDock(ListFoot, Dock.Bottom);
        Left.Children.Add(ListFoot);
        Left.Children.Add(new ScrollViewer
        {
            Content = List,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        });
        // The list on a pane of glass of its own, so the names have something under
        // them - and, when the page gives it one, a title over it on the line of the
        // other columns' titles, so the three panes start level.
        _leftPane = Glass.Make(new Border { Child = Left, Padding = new Thickness(6, 8, 6, 8) });
        _leftColumn = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 12, 0) };
        DockPanel.SetDock(_listTitle, Dock.Top);
        _leftColumn.Children.Add(_listTitle);
        _leftColumn.Children.Add(_leftPane);
        SetColumn(_leftColumn, 0);
        Children.Add(_leftColumn);

        if (board is not null)
        {
            var middle = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 12, 0) };
            if (boardFoot is not null)
            {
                DockPanel.SetDock(boardFoot, Dock.Bottom);
                middle.Children.Add(boardFoot);
            }
            middle.Children.Add(boardScrolls
                ? new ScrollViewer
                {
                    Content = board,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                }
                : board);
            SetColumn(middle, 1);
            Children.Add(middle);
            _middle = middle;
        }

        var scroller = new ScrollViewer
        {
            Content = Blocks,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };

        // The cross only exists in drawer mode: a column cannot be closed, a
        // drawer over the board has to be.
        _closeDrawer = new Button
        {
            Content = "×",
            Padding = new Thickness(8, 0, 8, 2),
            FontSize = Ui.HeadingSize,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 0, 4, 8),
            Visibility = Visibility.Collapsed,
        };
        _closeDrawer.Click += (_, _) => { _drawerOpen = false; PlaceInspector(); };

        var inside = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_closeDrawer, Dock.Top);
        inside.Children.Add(_closeDrawer);
        inside.Children.Add(scroller);

        _inspector = new Border { Child = inside };
        Children.Add(_inspector);

        // The way back to the settings while the drawer is closed.
        var arrow = new TextBlock
        {
            Text = "\u2039",
            FontSize = Ui.TitleSize,
            Foreground = Ui.Sub,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _showStrip = new Border
        {
            Width = 18,
            HorizontalAlignment = HorizontalAlignment.Right,
            Background = Ui.PageFill,
            BorderBrush = Ui.BlockEdge,
            BorderThickness = new Thickness(1, 0, 0, 0),
            Cursor = Cursors.Hand,
            Child = arrow,
            Visibility = Visibility.Collapsed,
        };
        _showStrip.MouseEnter += (_, _) => arrow.Foreground = Ui.Accent;
        _showStrip.MouseLeave += (_, _) => arrow.Foreground = Ui.Sub;
        _showStrip.MouseLeftButtonUp += (_, e) => { e.Handled = true; ShowSettings(); };
        SetColumn(_showStrip, 1);
        Children.Add(_showStrip);

        // Esc closes the drawer, the way it closes anything laid over something else.
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || !_drawer || !_drawerOpen) return;
            _drawerOpen = false;
            PlaceInspector();
            e.Handled = true;
        };

        SizeChanged += (_, _) =>
        {
            var drawer = _hasBoard && ActualWidth < DrawerBelow;
            if (drawer == _drawer) return;
            _drawer = drawer;
            _drawerOpen = false;
            PlaceInspector();
        };

        PlaceInspector();
    }

    private void PlaceInspector()
    {
        SetColumnSpan(_inspector, 1);

        if (!_drawer)
        {
            if (_hasBoard) ColumnDefinitions[2].Width = new GridLength(1.25, GridUnitType.Star);
            SetColumn(_inspector, _hasBoard ? 2 : 1);
            _inspector.Background = null;
            _inspector.BorderThickness = new Thickness(0);
            _inspector.Padding = new Thickness(0);
            _inspector.Visibility = Visibility.Visible;
            _closeDrawer.Visibility = Visibility.Collapsed;
            _showStrip.Visibility = Visibility.Collapsed;
            if (_middle is not null) _middle.Margin = new Thickness(0, 0, 12, 0);
            return;
        }

        ColumnDefinitions[2].Width = new GridLength(0);
        SetColumn(_inspector, 1);
        _inspector.Background = Ui.PageFill;
        _inspector.BorderBrush = Ui.BlockEdge;
        _inspector.BorderThickness = new Thickness(1, 0, 0, 0);
        _inspector.Padding = new Thickness(12, 0, 0, 0);
        _inspector.Visibility = _drawerOpen ? Visibility.Visible : Visibility.Collapsed;
        _closeDrawer.Visibility = Visibility.Visible;
        _showStrip.Visibility = _drawerOpen ? Visibility.Collapsed : Visibility.Visible;
        if (_middle is not null) _middle.Margin = new Thickness(0, 0, _drawerOpen ? 12 : 26, 0);
    }

    /// <summary>
    /// The arrow: the window widened until the settings are a column again,
    /// moved left if its right edge would leave the monitor. A maximised window,
    /// or a monitor too narrow for the width needed, gets the drawer instead.
    /// </summary>
    private void ShowSettings()
    {
        var window = Window.GetWindow(this);
        var need = DrawerBelow - ActualWidth + 8;

        if (window is null || window.WindowState != WindowState.Normal || need <= 0 || !TryWorkArea(window, out var work)
            || window.ActualWidth + need > work.Width)
        {
            Diagnostics.DevLog.Note("ui", $"settings arrow: no room to widen ({ActualWidth:0} wide) - drawer opened");
            _drawerOpen = true;
            PlaceInspector();
            return;
        }

        var width = window.ActualWidth + need;
        var left = Math.Max(work.Left, Math.Min(window.Left, work.Right - width));
        Diagnostics.DevLog.Note("ui", $"settings arrow: window {window.ActualWidth:0} -> {width:0} wide, left {window.Left:0} -> {left:0}");

        window.Left = left;
        window.Width = width;
    }

    /// <summary>The work area of the monitor the window is on, in the units its Left and Width use.</summary>
    private static bool TryWorkArea(Window window, out Rect work)
    {
        work = Rect.Empty;
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return false;

        var area = System.Windows.Forms.Screen.FromHandle(handle).WorkingArea;
        var dpi = VisualTreeHelper.GetDpi(window);
        work = new Rect(area.Left / dpi.DpiScaleX, area.Top / dpi.DpiScaleY, area.Width / dpi.DpiScaleX, area.Height / dpi.DpiScaleY);
        return true;
    }

    /// <summary>Something was picked: in drawer mode, that is what opens the drawer.</summary>
    protected void Reveal()
    {
        if (!_drawer) return;
        _drawerOpen = true;
        PlaceInspector();
    }
}
