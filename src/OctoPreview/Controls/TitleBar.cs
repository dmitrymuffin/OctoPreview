using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;

namespace OctoPreview.Controls;

/// <summary>
/// Minimise, maximise and close, lying on the window's own content at its top
/// right - no strip of a title bar under them, the way the newer Windows apps
/// and the Mac do it. The menu runs to the top edge, and the empty top of the
/// page is where the window is dragged.
///
/// The window keeps everything the system bar gave it: dragging by the bar,
/// a double click to maximise, Win+arrows, Alt+Space, and on Windows 11 the
/// snap layouts that open on the maximise button - for those the system is
/// told the pointer is on its own maximise button (WM_NCHITTEST), so the
/// button's presses arrive as non-client messages and are handled here.
/// </summary>
public sealed class TitleBar : StackPanel
{
    /// <summary>How tall the strip along the top is that drags the window - and how tall the buttons are.</summary>
    public const double BarHeight = 32;

    private static readonly Brush Hover = Ui.Frozen(Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF));
    private static readonly Brush Pressed = Ui.Frozen(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
    private static readonly Brush CloseHover = Ui.Frozen(Color.FromRgb(0xC4, 0x2B, 0x1C));

    private readonly Window _window;
    private readonly Border _maxFace;
    private readonly TextBlock _maxGlyph;
    private bool _maxHot;

    public TitleBar(Window window)
    {
        _window = window;
        Orientation = Orientation.Horizontal;
        HorizontalAlignment = HorizontalAlignment.Right;
        VerticalAlignment = VerticalAlignment.Top;
        Panel.SetZIndex(this, 100);

        var buttons = this;
        buttons.Children.Add(CaptionButton("\uE921", "titlebar.minimise", L("Minimise"), () => _window.WindowState = WindowState.Minimized, out _, out _));
        buttons.Children.Add(CaptionButton("\uE922", "titlebar.maximise", L("Maximise"), ToggleMaximise, out _maxFace, out _maxGlyph));
        buttons.Children.Add(CaptionButton("\uE8BB", "titlebar.close", L("Close"), _window.Close, out _, out _, close: true));

        _window.StateChanged += (_, _) => ShowState();
        _window.Loaded += (_, _) =>
        {
            ShowState();
            if (PresentationSource.FromVisual(_window) is HwndSource source) source.AddHook(Hook);
        };
    }

    private static string L(string key) => Localization.L.T("TitleBar" + key);

    private void ToggleMaximise() =>
        _window.WindowState = _window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void ShowState()
    {
        var maximised = _window.WindowState == WindowState.Maximized;
        _maxGlyph.Text = maximised ? "\uE923" : "\uE922";
        AutomationProperties.SetName((DependencyObject)_maxFace.Parent ?? _maxFace, L(maximised ? "Restore" : "Maximise"));
    }

    private Button CaptionButton(string glyph, string id, string name, Action click, out Border face, out TextBlock mark, bool close = false)
    {
        mark = new TextBlock
        {
            Text = glyph,
            FontFamily = Ui.IconFont,
            FontSize = 10,
            Foreground = Ui.Ink,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var surface = new Border { Width = 46, Height = BarHeight, Background = Brushes.Transparent, Child = mark };
        face = surface;
        var glyphText = mark;
        surface.MouseEnter += (_, _) =>
        {
            surface.Background = close ? CloseHover : Hover;
            if (close) glyphText.Foreground = Brushes.White;
        };
        surface.MouseLeave += (_, _) =>
        {
            surface.Background = Brushes.Transparent;
            glyphText.Foreground = Ui.Ink;
        };

        var bare = new ControlTemplate(typeof(Button)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
        var button = new Button { Content = surface, Template = bare, Focusable = false };
        button.Click += (_, _) => click();
        AutomationProperties.SetAutomationId(button, id);
        AutomationProperties.SetName(button, name);
        WindowChrome.SetIsHitTestVisibleInChrome(button, true);
        return button;
    }

    // ---- the maximise button as Windows' own, for snap layouts ---------------------

    private const int WM_NCHITTEST = 0x0084, WM_NCMOUSELEAVE = 0x02A2, WM_NCLBUTTONDOWN = 0x00A1, WM_NCLBUTTONUP = 0x00A2;
    private const int HTMAXBUTTON = 9;

    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case WM_NCHITTEST:
                if (OverMaximise(lParam))
                {
                    MaxHot(true);
                    handled = true;
                    return new IntPtr(HTMAXBUTTON);
                }
                MaxHot(false);
                break;

            case WM_NCMOUSELEAVE:
                MaxHot(false);
                break;

            case WM_NCLBUTTONDOWN when wParam.ToInt32() == HTMAXBUTTON:
                _maxFace.Background = Pressed;
                handled = true;
                break;

            case WM_NCLBUTTONUP when wParam.ToInt32() == HTMAXBUTTON:
                handled = true;
                MaxHot(false);
                ToggleMaximise();
                break;
        }
        return IntPtr.Zero;
    }

    private bool OverMaximise(IntPtr lParam)
    {
        if (!_maxFace.IsVisible) return false;
        var value = lParam.ToInt64();
        var x = (short)(value & 0xFFFF);
        var y = (short)((value >> 16) & 0xFFFF);
        try
        {
            var at = _maxFace.PointFromScreen(new Point(x, y));
            return at.X >= 0 && at.Y >= 0 && at.X < _maxFace.ActualWidth && at.Y < _maxFace.ActualHeight;
        }
        catch (InvalidOperationException) { return false; }   // not on screen yet
    }

    private void MaxHot(bool hot)
    {
        if (_maxHot == hot) return;
        _maxHot = hot;
        _maxFace.Background = hot ? Hover : Brushes.Transparent;
    }
}
