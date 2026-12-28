using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using OctoPreview.Clients;
using OctoPreview.Interop;

namespace OctoPreview.Preview;

/// <summary>The rectangle the user drew, in source-window client-area pixels.</summary>
public sealed record PickedRegion(int Left, int Top, int Width, int Height);

/// <summary>
/// Drag-to-select overlay for choosing which slice of a client to pin.
///
/// The overlay is positioned with SetWindowPos in physical pixels rather than by
/// assigning WPF's Left/Top, because those are device-independent units: on a
/// 125% or mixed-DPI desktop the DIP rectangle lands somewhere other than the
/// pixels we measured, and the crop comes out shifted. Positioning in pixels and
/// converting the mouse the other way keeps one source of truth.
///
/// The overlay covers exactly the client area, so an offset inside this window is
/// already the offset DWM wants for rcSource - no title-bar arithmetic anywhere.
/// </summary>
public sealed class RegionPicker : Window
{
    private readonly Canvas _canvas = new();
    private readonly System.Windows.Shapes.Path _dim = new();
    private readonly Rectangle _outline = new();
    private readonly Border _readout = new();
    private readonly TextBlock _readoutText = new();
    private readonly Border _hint = new();
    private readonly TextBlock _hintText = new();

    private readonly RECT _clientArea;
    private readonly string _character;

    /// <summary>The client being cropped - the one window allowed to take the front from the picker without ending it, early on.</summary>
    private readonly IntPtr _client;

    /// <summary>When the picker took the front, and how often it has taken it back since.</summary>
    private DateTime _readyAt;
    private int _reclaimed;

    /// <summary>
    /// How long after opening the client may still turn up in front on its own.
    /// The switch that brought it forward is asked off when the picker opens,
    /// but the shell answers its own switcher in its own time and can still
    /// land it after that - and a picker that cancels on it closes in the
    /// player's face (a tester: "it closes after two seconds, I do not even
    /// move the mouse"). Past this, a client in front is the player's doing.
    /// </summary>
    private static readonly TimeSpan ReclaimWindow = TimeSpan.FromSeconds(3);
    private const int MostReclaims = 3;

    private Point _anchor;
    private Rect _selection = Rect.Empty;
    private bool _dragging;
    private bool _confirmed;

    /// <summary>
    /// Set once the overlay is up and focused. Without it, the Deactivated handler
    /// can fire during the show sequence - before we ever had focus - and cancel
    /// the picker the instant it opens.
    /// </summary>
    private bool _ready;

    /// <summary>Set when the user accepts a selection; null when they cancel.</summary>
    public PickedRegion? Result { get; private set; }

    /// <summary>
    /// Raised with true while the overlay is up, and false when it is gone.
    ///
    /// The host uses it to stand the rotation keys down, the same way it does
    /// for a gesture field being filled in. A rotation press while the overlay
    /// is open brings a client to the front, the overlay loses focus, and it
    /// cancels - so the player brushes a side button mid-drag and the crop they
    /// were drawing simply disappears.
    /// </summary>
    public static event Action<bool>? PickingChanged;

    private RegionPicker(RECT clientArea, string character, IntPtr client)
    {
        _clientArea = clientArea;
        _character = character;
        _client = client;

        WindowStyle        = WindowStyle.None;
        ResizeMode         = ResizeMode.NoResize;
        AllowsTransparency = true;

        // Same layered-window rule as ThumbnailWindow: alpha 0 is a hole the mouse
        // falls through. The dim overlay covers most of this window, but the hole
        // it cuts for the current selection would otherwise stop accepting drags.
        Background         = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));

        ShowInTaskbar      = false;
        Topmost            = true;
        ShowActivated      = true;                  // we need the keyboard for Esc / Enter
        Cursor             = Cursors.Cross;

        BuildVisuals();
        Content = _canvas;

        MouseLeftButtonDown += OnDown;
        MouseMove           += OnMove;
        MouseLeftButtonUp   += OnUp;
        KeyDown             += OnKeyDown;
        Deactivated         += (_, _) =>
        {
            if (!_ready || _confirmed) return;
            if (Reclaim(NativeMethods.GetForegroundWindow(), DateTime.UtcNow))
                Dispatcher.BeginInvoke(new Action(() => { if (!_confirmed) { TakeFront(); Focus(); } }));
            else Cancel($"lost the front to {Diagnostics.WindowFacts.Describe(NativeMethods.GetForegroundWindow())}");
        };
    }

    private void BuildVisuals()
    {
        // A null background is not hit-testable, so the canvas would swallow nothing
        // and the drag would depend on the window's own background alone.
        _canvas.Background = Brushes.Transparent;

        _dim.Fill = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0));
        _dim.IsHitTestVisible = false;
        _canvas.Children.Add(_dim);

        _outline.Stroke = new SolidColorBrush(Color.FromRgb(90, 190, 255));
        _outline.StrokeThickness = 1.5;
        _outline.Fill = Brushes.Transparent;
        _outline.IsHitTestVisible = false;
        _outline.Visibility = Visibility.Collapsed;
        _canvas.Children.Add(_outline);

        _readoutText.Foreground = Brushes.White;
        _readoutText.FontFamily = new FontFamily("Consolas, Courier New, monospace");
        _readoutText.FontSize = 12;
        _readoutText.Margin = new Thickness(6, 3, 6, 3);

        _readout.Background = new SolidColorBrush(Color.FromArgb(220, 20, 22, 26));
        _readout.BorderBrush = new SolidColorBrush(Color.FromRgb(90, 190, 255));
        _readout.BorderThickness = new Thickness(1);
        _readout.Child = _readoutText;
        _readout.IsHitTestVisible = false;
        _readout.Visibility = Visibility.Collapsed;
        _canvas.Children.Add(_readout);

        _hintText.Foreground = Brushes.White;
        _hintText.FontSize = 13;
        _hintText.Margin = new Thickness(12, 7, 12, 7);
        _hintText.TextAlignment = TextAlignment.Center;

        _hint.Background = new SolidColorBrush(Color.FromArgb(230, 20, 22, 26));
        _hint.BorderBrush = new SolidColorBrush(Color.FromArgb(120, 140, 140, 140));
        _hint.BorderThickness = new Thickness(1);
        _hint.Child = _hintText;
        _hint.IsHitTestVisible = false;
        _canvas.Children.Add(_hint);

        SetHint($"{_character}  —  drag to select a region     Esc: cancel");
    }

    private void SetHint(string text)
    {
        _hintText.Text = text;
        _hint.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(_hint, Math.Max(0, (ActualWidth - _hint.DesiredSize.Width) / 2));
        Canvas.SetTop(_hint, 24);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var hwnd = new WindowInteropHelper(this).Handle;

        // Physical pixels, straight onto the client area of the target window.
        NativeMethods.SetWindowPos(
            hwnd, NativeMethods.HWND_TOPMOST,
            _clientArea.Left, _clientArea.Top,
            _clientArea.Width, _clientArea.Height,
            NativeMethods.SWP_SHOWWINDOW);
    }

    protected override void OnContentRendered(EventArgs e)
    {
        base.OnContentRendered(e);
        Redraw();
        SetHint($"{_character}  —  drag to select a region     Esc: cancel");
        TakeFront();
        Focus();
        _readyAt = DateTime.UtcNow;
        _ready = true;
    }

    /// <summary>
    /// Takes the front through the switcher rather than with a plain Activate.
    /// Asking it for this window is what calls off the switch still bringing the
    /// client forward - its retries and its pursuit stop for a newer request -
    /// and it gets the front even when the shell would refuse a plain call.
    /// </summary>
    private void TakeFront()
    {
        var self = new WindowInteropHelper(this).Handle;
        if (self == IntPtr.Zero || !WindowSwitcher.Focus(self)) Activate();
    }

    /// <summary>
    /// The client turned up in front just after the picker opened: the late end
    /// of the switch that brought it, not the player. The picker takes the front
    /// back instead of cancelling - a few times, early on, and only for that one
    /// window, so a player who really leaves still leaves.
    /// </summary>
    internal bool Reclaim(IntPtr front, DateTime now)
    {
        if (_client == IntPtr.Zero || front != _client) return false;
        if (now - _readyAt > ReclaimWindow || _reclaimed >= MostReclaims) return false;

        _reclaimed++;
        Diagnostics.DevLog.Note("crop", $"picker: the client took the front {(now - _readyAt).TotalMilliseconds:0}ms in - taking it back ({_reclaimed})");
        return true;
    }

    /// <summary>For a test: as if the picker had just taken the front.</summary>
    internal void ReadyAt(DateTime at) { _readyAt = at; _ready = true; }

    private DpiScale Dpi => VisualTreeHelper.GetDpi(this);

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        _anchor = e.GetPosition(this);
        _selection = new Rect(_anchor, _anchor);
        _dragging = true;
        CaptureMouse();
        Redraw();
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (!_dragging) return;
        var p = e.GetPosition(this);

        // Rect(Point, Point) normalises, so dragging up-left works exactly like down-right.
        _selection = new Rect(_anchor, p);
        Redraw();
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        if (IsMouseCaptured) ReleaseMouseCapture();

        if (_selection.Width < 8 || _selection.Height < 8)
        {
            // Treat a stray click as "nothing selected yet" rather than pinning a 2px sliver.
            _selection = Rect.Empty;
            Redraw();
            SetHint($"{_character}  —  too small, drag again     Esc: cancel");
            return;
        }

        // Letting go is the decision. Asking for Enter afterwards made the gesture
        // two-handed for no reason - and the confirmation it bought was worthless,
        // because a region that came out wrong is redrawn in three seconds anyway.
        Redraw();
        Accept();
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { Cancel("Esc"); return; }

        // Enter still works for anyone who drew a rectangle and then reached for it
        // out of habit, but nothing waits for it.
        if ((e.Key == Key.Enter || e.Key == Key.Return) && !_selection.IsEmpty)
            Accept();
    }

    private void Accept()
    {
        var dpi = Dpi;

        // DIPs inside this window -> physical pixels inside the client area.
        var left   = (int)Math.Round(_selection.X      * dpi.DpiScaleX);
        var top    = (int)Math.Round(_selection.Y      * dpi.DpiScaleY);
        var width  = (int)Math.Round(_selection.Width  * dpi.DpiScaleX);
        var height = (int)Math.Round(_selection.Height * dpi.DpiScaleY);

        // Clamp so a drag that ran past the edge cannot produce a crop DWM rejects.
        left   = Math.Clamp(left, 0, Math.Max(0, _clientArea.Width  - 1));
        top    = Math.Clamp(top,  0, Math.Max(0, _clientArea.Height - 1));
        width  = Math.Clamp(width,  1, _clientArea.Width  - left);
        height = Math.Clamp(height, 1, _clientArea.Height - top);

        Result = new PickedRegion(left, top, width, height);
        Diagnostics.DevLog.Note("crop", $"picker for {_character}: drawn {width}x{height} at {left},{top}");
        Finish(true);
    }

    private void Cancel(string why = "cancelled")
    {
        Result = null;
        Diagnostics.DevLog.Note("crop", $"picker for {_character} closed without a crop: {why}" +
                                        (_readyAt == default ? "" : $", {(DateTime.UtcNow - _readyAt).TotalSeconds:0.0}s after it opened"));
        Finish(false);
    }

    /// <summary>
    /// Ends the overlay, whichever way it ended and however it was opened.
    ///
    /// Setting DialogResult on a window that was not shown as a dialog throws,
    /// and so does setting it on one that is already closing. Both happen: the
    /// overlay is shown modally in the tool but not in a test bench, and the
    /// deactivation that cancels it can arrive as part of the close it is
    /// already doing. The throw came out of a WM_ACTIVATE handler, so nothing
    /// on the path could catch it - it reached the application handler, which
    /// logs it and, after enough of them, shuts the tool down. What the player
    /// saw was crops that "break" and a region that cannot be drawn at all.
    /// </summary>
    private void Finish(bool accepted)
    {
        if (_confirmed) return;
        _confirmed = true;

        try { DialogResult = accepted; }
        catch (InvalidOperationException caught) { Diagnostics.ExceptionWatch.Caught(caught); /* not modal, or already on its way out */ }

        try { Close(); }
        catch (InvalidOperationException caught) { Diagnostics.ExceptionWatch.Caught(caught); /* already closing */ }
    }

    private void Redraw()
    {
        var full = new Rect(0, 0, ActualWidth, ActualHeight);

        var geometry = new GeometryGroup { FillRule = FillRule.EvenOdd };
        geometry.Children.Add(new RectangleGeometry(full));

        if (!_selection.IsEmpty && _selection.Width > 0 && _selection.Height > 0)
            geometry.Children.Add(new RectangleGeometry(_selection));

        _dim.Data = geometry;

        if (_selection.IsEmpty || _selection.Width <= 0 || _selection.Height <= 0)
        {
            _outline.Visibility = Visibility.Collapsed;
            _readout.Visibility = Visibility.Collapsed;
            return;
        }

        _outline.Visibility = Visibility.Visible;
        _outline.Width  = _selection.Width;
        _outline.Height = _selection.Height;
        Canvas.SetLeft(_outline, _selection.X);
        Canvas.SetTop(_outline, _selection.Y);

        var dpi = Dpi;
        var px = (int)Math.Round(_selection.X * dpi.DpiScaleX);
        var py = (int)Math.Round(_selection.Y * dpi.DpiScaleY);
        var pw = (int)Math.Round(_selection.Width * dpi.DpiScaleX);
        var ph = (int)Math.Round(_selection.Height * dpi.DpiScaleY);

        _readoutText.Text = $"{pw} x {ph} px   @ {px},{py}";
        _readout.Visibility = Visibility.Visible;
        _readout.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

        // Sit under the selection, or above it when there is no room below.
        var rx = _selection.X;
        var ry = _selection.Bottom + 6;
        if (ry + _readout.DesiredSize.Height > ActualHeight)
            ry = Math.Max(0, _selection.Y - _readout.DesiredSize.Height - 6);

        Canvas.SetLeft(_readout, Math.Min(rx, Math.Max(0, ActualWidth - _readout.DesiredSize.Width)));
        Canvas.SetTop(_readout, ry);
    }

    /// <summary>
    /// Raises the client, then lets the user drag a rectangle over it.
    /// Returns null if they cancel.
    /// </summary>
    /// <summary>How long the client is given to come forward before the picker opens over it anyway.</summary>
    private const int ArriveMs = 600;

    public static PickedRegion? Pick(EveClient client, Window? owner)
    {
        if (!client.IsAlive) return null;

        // The player has to see what they are cropping, so put the client in front
        // first. Our overlay is topmost and will still land above it. Given a
        // moment to arrive, so the picture under the dim is the client's; the
        // picker then asks for the front itself, which calls this switch off.
        ClientTracker.Focus(client);
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (NativeMethods.GetForegroundWindow() != client.Handle && waited.ElapsedMilliseconds < ArriveMs)
            System.Threading.Thread.Sleep(15);
        Diagnostics.DevLog.Note("crop", $"picker for {client.Character}: client {(NativeMethods.GetForegroundWindow() == client.Handle ? "in front" : "not in front yet")} after {waited.ElapsedMilliseconds}ms");

        if (!NativeMethods.TryGetClientAreaScreenRect(client.Handle, out var area))
        {
            Diagnostics.DevLog.Note("crop", $"picker for {client.Character}: the client's area could not be read [{Diagnostics.ErrorCodes.OfWin32(System.Runtime.InteropServices.Marshal.GetLastWin32Error())}] - not opened");
            return null;
        }
        Diagnostics.DevLog.Note("crop", $"picker for {client.Character} opens over {area.Width}x{area.Height} at {area.Left},{area.Top}");

        var picker = new RegionPicker(area, client.Character, client.Handle);
        if (owner is not null && !ReferenceEquals(owner, picker)) picker.Owner = owner;

        PickingChanged?.Invoke(true);
        try { picker.ShowDialog(); }
        finally { PickingChanged?.Invoke(false); }

        return picker.Result;
    }
}
