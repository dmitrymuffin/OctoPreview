using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using OctoPreview.Input;
using OctoPreview.Config;
using OctoPreview.Interop;

namespace OctoPreview.Preview;

/// <summary>
/// A borderless always-on-top window that mirrors another window - either whole
/// (a client preview) or a cropped rectangle of it (a pinned region).
///
/// Three hard-won details are baked in here:
///
///  1. DWM composites the thumbnail ON TOP of whatever this window draws, so a
///     caption or a highlight cannot simply be painted over the image. The fix is
///     geometric: the mirror is pointed at a sub-rectangle of the window and the
///     caption and frame live in the space left over.
///
///     An earlier version put them in a second, always-on-top window stacked above
///     this one. That worked until the user touched anything: clicking a preview
///     re-raises it inside the topmost band, it ends up above its own caption, and
///     the name and the active-client highlight silently vanish under the image.
///     Two windows fighting over z-order cannot be made reliable - one window can.
///
///  2. DWM speaks physical pixels; WPF speaks device-independent units. On a
///     125% monitor the two differ by a quarter, so every rectangle handed to
///     DwmUpdateThumbnailProperties is converted through the window's own DPI.
///
///  3. The window must not be fully transparent anywhere it wants the mouse -
///     see the background comment in the constructor.
/// </summary>
public class ThumbnailWindow : Window
{
    private const double CaptionStripHeight = 18;

    /// <summary>Fixed. See <see cref="SetHighlight"/> for why it never changes.</summary>
    private const double FrameThickness = 2;

    private IntPtr _thumb = IntPtr.Zero;
    private IntPtr _source = IntPtr.Zero;

    /// <summary>The window being mirrored, or zero.</summary>
    public IntPtr Source => _source;
    private IntPtr _self = IntPtr.Zero;

    /// <summary>This preview's own window, or zero before it has one.</summary>
    public IntPtr Self => _self;

    private Point _dragOrigin;
    private bool _dragging;

    private readonly Border _frame = new();
    private readonly Border _imageArea = new();
    private readonly Border _captionStrip = new();
    private readonly TextBlock _captionText = new();

    /// <summary>
    /// A notification's word, laid over the right end of the strip. The name
    /// starts at the left and is never rewritten or moved to make room, so the
    /// plate only ever covers what reached the far end - the tail of a long
    /// name. It is solid under the word and fades out to the left, so it runs
    /// onto the name rather than cutting it off.
    /// </summary>
    private readonly Border _captionAlert = new()
    {
        HorizontalAlignment = HorizontalAlignment.Right,
        Padding = new Thickness(18, 1, 5, 1),
        Visibility = Visibility.Collapsed,
        IsHitTestVisible = false,
    };

    private readonly TextBlock _captionAlertText = new()
    {
        Foreground = Brushes.White,
        FontSize = Controls.Ui.CaptionSize,
        FontWeight = FontWeights.Bold,
        VerticalAlignment = VerticalAlignment.Center,
    };

    private string _captionAlertWord = "";
    private Color _captionAlertColour;

    /// <summary>The notification's word over the right end of the name strip, or none.</summary>
    public void SetCaptionAlert(string? word, Color colour)
    {
        var said = word ?? "";
        if (said == _captionAlertWord && colour == _captionAlertColour) return;

        var fresh = _captionAlertWord.Length == 0;
        _captionAlertWord = said;
        _captionAlertColour = colour;

        if (said.Length == 0)
        {
            _captionAlert.Visibility = Visibility.Collapsed;
            return;
        }

        // Dark enough for white letters whatever the rule's colour is, and
        // still that colour: solid under the word, gone by the left edge.
        var solid = Color.FromArgb(245, (byte)(colour.R * 0.7), (byte)(colour.G * 0.7), (byte)(colour.B * 0.7));
        var plate = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        plate.GradientStops.Add(new GradientStop(Color.FromArgb(0, solid.R, solid.G, solid.B), 0));
        plate.GradientStops.Add(new GradientStop(solid, 0.28));
        plate.GradientStops.Add(new GradientStop(solid, 1));
        plate.Freeze();

        _captionAlert.Background = plate;
        _captionAlertText.Text = said;
        _captionAlert.Visibility = Visibility.Visible;

        if (!fresh) return;

        // It arrives rather than appears: a short slide in from the edge.
        var ease = new Duration(TimeSpan.FromMilliseconds(180));
        _captionAlert.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, ease));
        var slide = new TranslateTransform();
        _captionAlert.RenderTransform = slide;
        slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(10, 0, ease));
    }

    /// <summary>Crop rectangle in source-window pixels. Null mirrors the whole window.</summary>
    public RECT? SourceRect { get; set; }

    // ---- the picture, there or away ---------------------------------------------

    /// <summary>How much of the client's picture is on the tile: 1 is all of it, 0 is none and the tile is plain.</summary>
    private double _pictureShare = 1.0;

    private bool _pictureWanted = true;
    private DispatcherTimer? _pictureFade;

    /// <summary>The picture is fully away, so whatever the tile says can be drawn without covering any of it.</summary>
    public bool PictureGone => _pictureShare <= 0;

    /// <summary>The fade's step. Out quickly, so a notification is not kept waiting; back slowly, so the return is not a flash.</summary>
    private static readonly TimeSpan FadeStep = TimeSpan.FromMilliseconds(30);
    private const double FadeOutPerStep = 0.2;      // 150 ms
    private const double FadeInPerStep = 0.1;       // 300 ms

    /// <summary>
    /// Puts the client's picture away or brings it back, with a short fade
    /// either way. Only the picture fades: the backdrop, the frame and the name
    /// stay as they are, so the tile itself never blinks.
    /// </summary>
    public void SetPicture(bool shown, bool instantly = false)
    {
        if (shown != _pictureWanted && Diagnostics.DevLog.Enabled)
            Diagnostics.DevLog.Note("tile", $"{Caption}: picture {(shown ? "back" : "away")}{(instantly ? " at once" : "")} (thumb {(_thumb != IntPtr.Zero ? "registered" : "none")})");
        _pictureWanted = shown;
        var target = shown ? 1.0 : 0.0;

        if (instantly || _pictureShare == target)
        {
            _pictureFade?.Stop();
            if (_pictureShare == target) return;
            _pictureShare = target;
            ApplyPlate();
            UpdateThumbnail();
            return;
        }

        if (_pictureFade is null)
        {
            _pictureFade = new DispatcherTimer(DispatcherPriority.Render) { Interval = FadeStep };
            _pictureFade.Tick += (_, _) => StepPicture();
        }
        if (!_pictureFade.IsEnabled) _pictureFade.Start();
    }

    private void StepPicture()
    {
        var target = _pictureWanted ? 1.0 : 0.0;
        var step = _pictureWanted ? FadeInPerStep : FadeOutPerStep;
        _pictureShare = _pictureWanted ? Math.Min(target, _pictureShare + step) : Math.Max(target, _pictureShare - step);
        if (Math.Abs(_pictureShare - target) < 1e-9) _pictureShare = target;
        ApplyPlate();
        UpdateThumbnail();
        if (_pictureShare == target) _pictureFade!.Stop();
    }

    private byte _thumbnailOpacity = 255;

    /// <summary>What a tile without its picture stands on: the plate of the mock-up, solid so nothing behind the tile shows through.</summary>
    private static readonly Color Plate = Color.FromRgb(29, 32, 38);

    /// <summary>
    /// The plate under the picture, as strong as the picture is gone. While the
    /// picture is there it covers the plate anyway, and at a faded overlay the
    /// picture must stay see-through as it always was - so the plate comes in
    /// only as the picture goes out. Without it a plain tile on the default
    /// "no backdrop" was a hole onto whatever sat behind it: the game itself.
    ///
    /// Solid whatever the opacity dial says. At 80% the game behind still read
    /// clearly through the plate - a tile that looked like a preview of the
    /// wrong client, with the word hard to read on top.
    /// </summary>
    private void ApplyPlate()
    {
        var strength = 1 - _pictureShare;
        _imageArea.Background = strength <= 0
            ? HitTestable
            : FrozenBrush(Color.FromArgb((byte)Math.Max(1, Math.Round(255 * strength)), Plate.R, Plate.G, Plate.B));
    }

    /// <summary>The image area's own fill while the picture is there: all but clear, still catching the mouse.</summary>
    private static readonly Brush HitTestable = Frozen(new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)));

    private static Brush Frozen(SolidColorBrush brush) { brush.Freeze(); return brush; }

    /// <summary>
    /// How solid the whole overlay is, mirror and chrome together.
    ///
    /// DWM composites the thumbnail over this window rather than into it, so its
    /// own alpha says nothing about the black the window paints behind it or the
    /// frame it paints around it. Fading only the mirror left a see-through picture
    /// inside an opaque black box - technically what was asked for and obviously
    /// not what was meant. The backdrop and the frame now fade with it.
    ///
    /// The backdrop never goes fully clear: at zero alpha the window stops being
    /// hit-testable and cannot be dragged any more.
    /// </summary>
    public byte ThumbnailOpacity
    {
        get => _thumbnailOpacity;
        set
        {
            if (_thumbnailOpacity == value) return;
            _thumbnailOpacity = value;
            ApplyChromeOpacity();
        }
    }

    /// <summary>
    /// Applies the current alpha to the whole overlay.
    ///
    /// Two routes were tried first and both are dead ends worth writing down.
    /// An alpha inside a brush does nothing: a plain WPF window is composited
    /// opaquely, so #19000000 flattens to solid black - the black box that appeared
    /// when the mirror faded and its backdrop did not. WS_EX_LAYERED does not work
    /// either: SetWindowLong reports success, Windows drops the bit anyway, and
    /// SetLayeredWindowAttributes then fails with ERROR_INVALID_PARAMETER (87).
    /// Measured on this machine, not assumed.
    ///
    /// What is left is DWM glass. The window stays unlayered, the frame is extended
    /// across the whole client area, and anything WPF paints at zero alpha shows
    /// the desktop through it - so the backdrop can genuinely get out of the way
    /// while the mirror keeps its own opacity.
    /// </summary>
    private void ApplyChromeOpacity()
    {
        if (_self == IntPtr.Zero) return;        // applied again on SourceInitialized

        var alpha = _thumbnailOpacity;
        var share = alpha / 255.0;

        _captionStrip.Background =
            FrozenBrush(Color.FromArgb((byte)(200 * share), 16, 18, 22));

        // The name fades with its own strip. Leaving it solid white made a preview
        // turned right down look broken rather than faint: the picture, the frame
        // and the plate were gone and the caption was still sitting there at full
        // strength, apparently ignoring the setting.
        _captionText.Foreground =
            FrozenBrush(Color.FromArgb((byte)(255 * share), 255, 255, 255));

        _frameAlpha = share;
        ApplyFrame(_frameBrush ?? IdleFrame, force: true);

        // The backdrop is the same colour as the resting frame, so the band around
        // the picture and whatever shows under it read as one surface. Opaque only
        // when both the overlay and the colour itself are: anything less needs
        // the glass, and then the backdrop is painted here rather than by the
        // window, at the strength the fade asks for.
        var opaque = alpha == 255 && _idleColour.A == 255;
        Background = FrozenBrush(opaque ? _idleColour : Color.FromArgb(0, 0, 0, 0));
        _frame.Background = opaque ? null : FrozenBrush(Faded(_idleColour, share));

        // Extending the glass is a one-off. Doing it again for every notch of the
        // slider makes the compositor rebuild the frame under a picture that is
        // already on screen, and the picture jumps.
        //
        // A layered window (a crop, see OpenRegionWindow) needs no glass at all:
        // per-pixel alpha is the whole point of it, so the faded backdrop above
        // is simply what shows.
        //
        // And only once the window is on the screen. A preview made while the
        // previews stand down gets its handle long before it is shown, and glass
        // extended on a window never yet shown does not take: the band round the
        // picture came up black. The first show comes back here.
        if (!opaque && !_glass && !AllowsTransparency && IsVisible)
        {
            if (PresentationSource.FromVisual(this) is HwndSource source &&
                source.CompositionTarget is not null)
            {
                source.CompositionTarget.BackgroundColor = Colors.Transparent;

                var margins = new Dwm.MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
                Dwm.DwmExtendFrameIntoClientArea(_self, ref margins);
                _glass = true;
            }
        }

        // The mirror carries its own alpha, and DWM only reads it when told.
        ApplyPlate();
        UpdateThumbnail();
    }

    private bool _glass;

    private double _frameAlpha = 1.0;

    public bool ClientAreaOnly { get; set; } = true;

    /// <summary>When true the window ignores the mouse completely and cannot be dragged.</summary>
    public bool ClickThrough { get; set; }

    /// <summary>Raised on a left click when the window is not click-through.</summary>
    public event Action? Activated2;

    /// <summary>Raised after the user drags the window, so the caller can persist the position.</summary>
    public event Action? Moved;

    /// <summary>
    /// The gesture that drops this preview's pilot out of the rotation, or None.
    ///
    /// Handled here rather than through the global mouse hook on purpose. A mouse
    /// gesture claimed globally is swallowed everywhere on the desktop, and losing
    /// Shift+LMB in a browser is not a fair price for a button that only ever means
    /// anything while the pointer is on a preview.
    /// </summary>
    public Gesture SkipGesture { get; set; } = Gesture.None;

    /// <summary>Puts this pilot into the hot group, or takes them out.</summary>
    public Gesture HotGesture { get; set; } = Gesture.None;

    /// <summary>Raised when that gesture happens on this window.</summary>
    public event Action? SkipRequested;

    public event Action? HotRequested;

    /// <summary>A matching press is in flight, so its release is not a click.</summary>
    private bool _skipDown;

    public ThumbnailWindow()
    {
        WindowStyle          = WindowStyle.None;
        ResizeMode           = ResizeMode.NoResize;
        ShowInTaskbar        = false;
        Topmost              = true;
        ShowActivated        = false;
        SnapsToDevicePixels  = true;

        // Not transparent, and not layered - for a client preview. A crop opts
        // into AllowsTransparency in its initializer, before the HWND exists,
        // because click-through needs the layered bit and WPF grants it no
        // other way; see ApplyExtendedStyles. AllowsTransparency implies WS_EX_LAYERED,
        // which is exactly what the fading path had to give up on - see
        // ApplyChromeOpacity. A window that is fully transparent where it wants the
        // mouse is also not hit-testable there, so the backdrop stays solid until
        // an opacity below full deliberately trades it for glass.
        AllowsTransparency   = false;
        Background           = new SolidColorBrush(Color.FromArgb(255, 10, 11, 14));

        BuildContent();

        // The overlay is owned, which settles z-order and nothing else: it is
        // moved, resized, hidden and shown by hand, from here.
        LocationChanged += (_, _) => { FollowOverlay(); FollowFrameOverlay(); };
        SizeChanged += (_, _) => { FollowOverlay(); FollowFrameOverlay(); };
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible)
            {
                if (Diagnostics.DevLog.Enabled)
                    Diagnostics.DevLog.Note("frame", $"{Caption} tile hidden - overlays down (activeOn={_activeOn})");
                if (_overlay is not null) { _overlay.Hide(); _overlayShown = false; }
                if (_frameOverlay is not null) { _frameOverlay.Hide(); _frameOverlayShown = false; }
                return;
            }

            if (Diagnostics.DevLog.Enabled)
                Diagnostics.DevLog.Note("frame", $"{Caption} tile shown - reapply (activeOn={_activeOn})");
            if (!_glass) ApplyChromeOpacity();
            if (_overlay is not null) { FollowOverlay(); SyncOverlay(); }
            if (_activeOn) ApplyActiveFrame();
        };
    }

    // ---- the layer over the picture ------------------------------------------

    private TileOverlay? _overlay;

    /// <summary>The words the overlay shows now - for a test to read what the player would see.</summary>
    /// <summary>The system the tile is showing, "" for none - for a test to look at.</summary>
    internal string SystemShown => _system;

    internal IReadOnlyList<Alerts.AlertWord> OverlayWords => _overlay?.Shown ?? Array.Empty<Alerts.AlertWord>();

    /// <summary>An alert wash, word or corner reading is currently up.</summary>
    private bool _alertShown;

    /// <summary>The outranked mark (SKIP and dim) is wanted, alert or no.</summary>
    private bool _locked;

    /// <summary>Whether the overlay window is actually on screen right now.</summary>
    private bool _overlayShown;

    private Rect _overlayArea = Rect.Empty;

    // The active frame lives on its own overlay, over the whole tile. The style,
    // speed and thickness are settings, pushed in; the colour and the on/off come
    // from the ring logic on every tick.
    private ActiveFrameOverlay? _frameOverlay;
    private bool _frameOverlayShown;
    private Rect _frameArea = Rect.Empty;
    private bool _activeOn;
    private Color _activeColour;
    private ActiveFrameStyle _activeStyle = ActiveFrameStyle.Pulse;
    private int _activeSpeed = 50;
    private int _activeThickness = 3;

    /// <summary>
    /// Paints over the mirror: a wash in a colour at a strength, and a word.
    /// Null clears it. The window that does the painting is made on first
    /// use and kept, hidden, between uses - it is the one thing that can be
    /// drawn over the picture, see <see cref="TileOverlay"/>.
    /// </summary>
    /// <summary>
    /// How the word is drawn, when there is one: its size against the tile,
    /// where on the tile, and in what colour. Set before the word itself, so
    /// the first frame it appears on is already the right shape.
    /// </summary>
    public void StyleWord(int scale, AlertLook.WordPlace at)
    {
        if (EnsureOverlay()) _overlay!.StyleWord(scale, at);
    }

    /// <param name="meter">The readings as a shape along the foot of the picture, or null for none.</param>
    public void SetOverlay(Color? colour, double strength, IReadOnlyList<Alerts.AlertWord>? words,
                           Alerts.IncomingRates corner = default, Controls.MeterReading? meter = null)
    {
        var lit = colour is not null && (strength > 0 || words is { Count: > 0 })
               || !corner.Quiet
               || meter is not null;

        if (!lit)
        {
            // The alert is done, but a locked tile keeps its overlay for the
            // SKIP mark. Clear the wash and word, keep the window if it is still
            // wanted for the mark.
            _alertShown = false;
            _overlay?.Apply(null, 0, null);
            _overlay?.SetMeter(null);
            SyncOverlay();
            return;
        }

        if (!EnsureOverlay()) return;

        // Twenty times a second is the animation's rate; the rectangle changes
        // only when the window moves. Asked once per frame, moved only when
        // the answer differs - a layered window repaints whole on every move.
        var area = ImageAreaOnScreen();
        if (area != _overlayArea)
        {
            _overlayArea = area;
            _overlay!.Follow(area);
        }
        _overlay!.Apply(colour, strength, words, corner);
        _overlay.SetMeter(meter);
        _alertShown = true;
        SyncOverlay();
    }

    /// <summary>
    /// Marks the tile as one a hotkey cannot switch: the client outranks the tool,
    /// so the mirror shows but the rotation passes it by. SKIP across a dim,
    /// kept up whether or not an alert is also lighting the tile. Set once, when
    /// the client is known; the answer is stable for the life of the process.
    /// </summary>
    public void SetLocked(bool locked)
    {
        _locked = locked;
        ApplyLock();
    }

    private bool _sittingOut;

    /// <summary>
    /// Marks the tile as one the rotation passes by because the player took it
    /// out: a big see-through cross over the picture. Asked every tick; a
    /// value it already has costs nothing.
    /// </summary>
    public void SetSittingOut(bool sittingOut)
    {
        if (_sittingOut == sittingOut) return;
        _sittingOut = sittingOut;
        ApplySittingOut();
    }

    private void ApplySittingOut()
    {
        if (_sittingOut)
        {
            if (!EnsureOverlay()) return;   // no handle yet; reapplied from OnSourceInitialized
            _overlay!.SetSittingOut(true);

            var area = ImageAreaOnScreen();
            if (area != _overlayArea) { _overlayArea = area; _overlay.Follow(area); }
        }
        else _overlay?.SetSittingOut(false);

        SyncOverlay();
    }

    private void ApplyLock()
    {
        if (_locked)
        {
            if (!EnsureOverlay()) return;   // no handle yet; reapplied from OnSourceInitialized
            _overlay!.SetLocked(true);

            var area = ImageAreaOnScreen();
            if (area != _overlayArea) { _overlayArea = area; _overlay.Follow(area); }
        }
        else _overlay?.SetLocked(false);

        SyncOverlay();
    }

    /// <summary>The solar system on the picture, along the bottom, or none. Kept up like the lock, apart from the alert wash.</summary>
    private string _system = "";

    private bool _astray;

    public void SetSystem(string? system, bool astray = false)
    {
        var s = system ?? "";
        if (s == _system && astray == _astray) return;   // unchanged - do not re-fire the fade
        var moved = s != _system;
        _system = s;
        _astray = astray;
        if (moved) ApplySystem();
        else _overlay?.SetAstray(astray);
    }

    private void ApplySystem()
    {
        if (_system.Length > 0)
        {
            if (!EnsureOverlay()) return;   // no handle yet; reapplied from OnSourceInitialized
            _overlay!.SetSystem(_system);
            _overlay.SetAstray(_astray);

            var area = ImageAreaOnScreen();
            if (area != _overlayArea) { _overlayArea = area; _overlay.Follow(area); }
        }
        else _overlay?.SetSystem(null);

        SyncOverlay();
    }

    private bool EnsureOverlay()
    {
        if (_overlay is not null) return true;
        if (_self == IntPtr.Zero) return false;
        _overlay = new TileOverlay(this);
        _overlay.SetCorner(InnerCorner, squareFoot: ShowCaption);
        return true;
    }

    /// <summary>Shows the overlay while anything wants it - an alert or the lock - and hides it otherwise.</summary>
    private void SyncOverlay()
    {
        if (_overlay is null) return;

        var want = (_alertShown || _locked || _sittingOut || _system.Length > 0) && IsVisible;
        if (want && !_overlayShown)
        {
            if (!ShowOverlay(_overlay, ref _overlayShown)) DropOverlay();
        }
        else if (!want && _overlayShown) { _overlay.Hide(); _overlayShown = false; }
    }

    /// <summary>
    /// Shows an overlay window, noting it as shown first. The first show creates
    /// the window, and creating a window lets Windows hand this thread what was
    /// waiting for it - on a fast roll, a foreground change, which ticks the
    /// previews, which asks for the same overlay again. Noted first, the second
    /// ask is a no-op; noted after, it showed the window from inside its own
    /// show and the outer one failed (build 84: a pilot logging in mid-roll).
    /// </summary>
    private static bool ShowOverlay(Window overlay, ref bool shown)
    {
        shown = true;
        try
        {
            overlay.Show();
            return true;
        }
        catch (Exception caught)
        {
            Diagnostics.ExceptionWatch.Caught(caught);
            shown = false;
            return false;
        }
    }

    /// <summary>How many times in a row the overlay would not show; past a few, it is left for the next change.</summary>
    private int _overlayFailures;

    /// <summary>
    /// A layer that failed to show is half made and will not show again: it is
    /// thrown away, and a fresh one made a moment later for what was on it.
    /// </summary>
    private void DropOverlay()
    {
        Diagnostics.DevLog.Note("tile", $"{Caption} overlay would not show - made again ({_overlayFailures + 1})");
        try { _overlay?.Close(); } catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); }
        _overlay = null;
        _overlayShown = false;
        _overlayArea = Rect.Empty;

        if (++_overlayFailures > 3) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            if (_self == IntPtr.Zero || !IsLoaded) return;
            if (_locked) ApplyLock();
            if (_sittingOut) ApplySittingOut();
            if (_system.Length > 0) ApplySystem();
            if (_overlayShown) _overlayFailures = 0;
        }));
    }

    /// <summary>
    /// Puts right what can go wrong with a preview while nobody touches it, and
    /// says what it found, or null when nothing was wrong. Once a second, from
    /// the tick, for every preview on screen.
    ///
    /// A preview that had lost its place above everything was covered by the
    /// client behind it while its labels - windows of their own, above
    /// everything too - stayed in the air with nothing under them: the "only
    /// the system names at start" picture. Only the preview in front used to
    /// be put back on top, so the others stayed under the game until they were
    /// switched to. And a label still up over a preview that is not is a
    /// label floating over nothing.
    /// </summary>
    public string? KeepStanding()
    {
        if (_self == IntPtr.Zero) return null;
        string? found = null;

        if (IsVisible)
        {
            var ex = NativeMethods.GetWindowLongW(_self, NativeMethods.GWL_EXSTYLE);
            if ((ex & NativeMethods.WS_EX_TOPMOST) == 0 || !NativeMethods.IsWindowVisible(_self))
            {
                found = (ex & NativeMethods.WS_EX_TOPMOST) == 0 ? "had lost its place above everything" : "was not on screen though shown";
                NativeMethods.SetWindowPos(_self, NativeMethods.HWND_TOPMOST, 0, 0, 0, 0,
                    NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
            }
        }
        else if (_overlay is not null && NativeMethods.IsWindowVisible(new System.Windows.Interop.WindowInteropHelper(_overlay).Handle))
        {
            found = "its labels were up while it was hidden";
            _overlay.Hide();
            _overlayShown = false;
        }

        return found;
    }

    private void FollowOverlay()
    {
        if (_overlay is null) return;
        var area = ImageAreaOnScreen();
        if (area == _overlayArea) return;
        _overlayArea = area;
        _overlay.Follow(area);
    }

    /// <summary>Where the picture is on the screen, in WPF units - the rectangle the overlay covers.</summary>
    private Rect ImageAreaOnScreen()
    {
        try
        {
            if (_imageArea.ActualWidth <= 0 || PresentationSource.FromVisual(this) is not { } source) return Rect.Empty;

            var topLeft = _imageArea.PointToScreen(new Point(0, 0));
            var bottomRight = _imageArea.PointToScreen(new Point(_imageArea.ActualWidth, _imageArea.ActualHeight));
            var transform = source.CompositionTarget!.TransformFromDevice;
            var a = transform.Transform(topLeft);
            var b = transform.Transform(bottomRight);
            return new Rect(a, b);
        }
        catch (Exception caught)
        {
            Diagnostics.ExceptionWatch.Caught(caught);
            return Rect.Empty;
        }
    }

    private void BuildContent()
    {
        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // The rectangle DWM is aimed at. Nothing drawn inside it would be visible.
        _imageArea.Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));

        _imageArea.SizeChanged += (_, _) => UpdateThumbnail();

        Grid.SetRow(_imageArea, 0);
        layout.Children.Add(_imageArea);

        // The name in the program's own caption size and ink, on the program's
        // window colour: the strip is a piece of the program, not of the game.
        _captionText.Foreground = Controls.Ui.Ink;
        _captionText.FontSize = Controls.Ui.CaptionSize;
        _captionText.FontWeight = FontWeights.SemiBold;
        _captionText.Margin = new Thickness(6, 0, 6, 0);
        _captionText.VerticalAlignment = VerticalAlignment.Center;
        _captionText.TextTrimming = TextTrimming.CharacterEllipsis;

        _captionStrip.Background = FrozenBrush(Color.FromArgb(225, 21, 23, 27));
        _captionStrip.Height = CaptionStripHeight;
        _captionAlert.Child = _captionAlertText;
        var strip = new Grid { ClipToBounds = true };
        strip.Children.Add(_captionText);
        strip.Children.Add(_captionAlert);
        _captionStrip.Child = strip;
        Grid.SetRow(_captionStrip, 1);
        layout.Children.Add(_captionStrip);

        _frame.BorderBrush = new SolidColorBrush(Color.FromArgb(160, 90, 90, 90));
        _frame.BorderThickness = new Thickness(FrameThickness);
        _frame.Child = layout;

        Content = _frame;
    }

    // Frozen and shared. A layered window repaints its whole surface when its
    // content changes, and assigning a freshly constructed brush counts as a
    // change even when the colour is identical - which turned the status tick into
    // a steady flicker across six overlays.
    private static readonly Dictionary<Color, Brush> BrushCache = new();

    private static readonly Color DefaultIdleColour = Color.FromArgb(160, 90, 90, 90);

    private Color _idleColour = DefaultIdleColour;

    /// <summary>
    /// The frame this window falls back to when nothing is highlighting it, and
    /// the colour of the backdrop behind the picture. Per window, not per class:
    /// the whole point is that two pilots can differ.
    /// </summary>
    private Brush IdleFrame { get; set; } = FrozenBrush(DefaultIdleColour);

    /// <summary>Sets the resting frame and backdrop colour. Transparent means neither.</summary>
    public void SetIdleFrame(Color colour)
    {
        if (colour == _idleColour) return;

        var wasIdle = ReferenceEquals(_frameBrush, IdleFrame) || _frameBrush is null;
        _idleColour = colour;
        IdleFrame = FrozenBrush(colour);

        if (wasIdle) ApplyFrame(IdleFrame, force: true);

        // The backdrop lives on the window, and whether it needs the glass depends
        // on the colour's own alpha - so the whole chrome is worked out again.
        ApplyChromeOpacity();
    }

    private static Color Faded(Color c, double share) =>
        Color.FromArgb((byte)(c.A * share), c.R, c.G, c.B);

    private static Brush FrozenBrush(Color colour)
    {
        if (BrushCache.TryGetValue(colour, out var cached)) return cached;

        var brush = new SolidColorBrush(colour);
        brush.Freeze();
        BrushCache[colour] = brush;
        return brush;
    }

    private Brush? _frameBrush;

    private string _caption = "";
    private int _struck;

    /// <summary>Caption shown under the mirror.</summary>
    public string Caption
    {
        get => _caption;
        set
        {
            // Same guard: rewriting identical text would re-layout and repaint.
            if (_caption == value) return;
            _caption = value;
            WriteCaption();
        }
    }

    /// <summary>
    /// How many letters from the start of the caption are struck through: the
    /// name of a pilot out of the rotation, and not the system or the numbers
    /// after it. Zero is none.
    /// </summary>
    public int StruckLetters
    {
        get => _struck;
        set
        {
            if (_struck == value) return;
            _struck = value;
            WriteCaption();
        }
    }

    private void WriteCaption()
    {
        var struck = Math.Min(_struck, _caption.Length);
        if (struck <= 0) { _captionText.Text = _caption; return; }

        _captionText.Inlines.Clear();
        _captionText.Inlines.Add(new System.Windows.Documents.Run(_caption[..struck]) { TextDecorations = TextDecorations.Strikethrough });
        if (struck < _caption.Length) _captionText.Inlines.Add(new System.Windows.Documents.Run(_caption[struck..]));
    }

    /// <summary>Pinned regions are a crop of a client, not a client - they get no caption.</summary>
    public bool ShowCaption
    {
        get => _captionStrip.Visibility == Visibility.Visible;
        set
        {
            _captionStrip.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            UpdateThumbnail();
            _overlay?.SetCorner(InnerCorner, squareFoot: value);
        }
    }

    /// <summary>
    /// Tints the frame - the active client, or an alert.
    ///
    /// Only the colour ever changes. The thickness is fixed, because changing it
    /// re-runs layout: the image area would resize, which re-registers the DWM
    /// destination rectangle. That was happening on every single switch, and it
    /// is the last thing you want while somebody is clicking through twenty
    /// clients in five seconds. A colour swap repaints the border and nothing else.
    /// </summary>
    /// <summary>A plain tint - an alert flash or a dropped client. Never the active
    /// ring, so it takes the animated frame away if one was up.</summary>
    public void SetHighlight(Color colour)
    {
        if (Diagnostics.DevLog.Enabled)
            Diagnostics.DevLog.Note("frame", $"{Caption} tint {colour} (alert/dropped) - active frame yields");
        ClearActiveFrame();
        ApplyFrame(FrozenBrush(colour));
    }

    public void ClearHighlight()
    {
        ClearActiveFrame();
        ApplyFrame(IdleFrame);
    }

    /// <summary>The style the active frame draws in, how fast it moves and how thick it is. Settings, pushed in.</summary>
    public void SetActiveStyle(ActiveFrameStyle style, int speed, int thickness)
    {
        if (style == _activeStyle && speed == _activeSpeed && thickness == _activeThickness) return;

        _activeStyle = style;
        _activeSpeed = speed;
        _activeThickness = thickness;

        if (_activeOn) ApplyActiveFrame();   // restart in the new style
    }

    /// <summary>
    /// The frame on the client in front. Drawn on its own overlay, over the whole
    /// tile, so the preview and its mirror never repaint for the animation.
    /// </summary>
    public void SetActiveHighlight(Color colour)
    {
        if (_activeOn && _activeColour == colour) return;

        _activeOn = true;
        _activeColour = colour;
        ApplyActiveFrame();
    }

    private void ApplyActiveFrame()
    {
        // Any leftover alert or dropped tint on the window's own border goes: the
        // active frame is the overlay's job now, and the border rests idle under it.
        ApplyFrame(IdleFrame);

        if (!EnsureFrameOverlay()) return;

        _frameOverlay!.Set(_activeColour, _activeStyle, _activeSpeed, _activeThickness);

        var area = WholeTileOnScreen();
        if (area != _frameArea)
        {
            _frameArea = area;
            if (!area.IsEmpty) _frameOverlay.Follow(area);
        }

        // Never put an overlay with no rectangle on screen. It would be shown
        // and invisible - a frame that "disappeared" while the switch plainly
        // worked - and nothing would notice. Without a place yet, the next
        // follow (first layout, a move, a resize) shows it the moment it has one.
        if (Diagnostics.DevLog.Enabled)
            Diagnostics.DevLog.Note("frame",
                $"{Caption} apply colour={_activeColour} style={_activeStyle} area={_frameArea} " +
                $"shown={_frameOverlayShown} visible={IsVisible}");

        if (!_frameOverlayShown && IsVisible && !_frameArea.IsEmpty && !ShowOverlay(_frameOverlay, ref _frameOverlayShown))
            DropFrameOverlay();
    }

    private void ClearActiveFrame()
    {
        if (!_activeOn && !_frameOverlayShown) return;

        if (Diagnostics.DevLog.Enabled)
            Diagnostics.DevLog.Note("frame", $"{Caption} clear (was on={_activeOn} shown={_frameOverlayShown})");

        _activeOn = false;
        if (_frameOverlayShown) { _frameOverlay?.Hide(); _frameOverlayShown = false; }
        _frameOverlay?.Set(null, _activeStyle, _activeSpeed, _activeThickness);
    }

    private bool EnsureFrameOverlay()
    {
        if (_frameOverlay is not null) return true;
        if (_self == IntPtr.Zero) return false;
        _frameOverlay = new ActiveFrameOverlay(this);
        _frameOverlay.SetCorner(_rounded ? CornerRadiusRound : 0);
        return true;
    }

    private void FollowFrameOverlay()
    {
        // While the tile is active, not only while the overlay is up: an overlay
        // that could not be placed at activation is placed - and shown - here,
        // on the first layout that gives the tile a rectangle.
        if (_frameOverlay is null || !_activeOn) return;

        var area = WholeTileOnScreen();
        if (area == _frameArea) return;
        _frameArea = area;
        if (area.IsEmpty) return;

        _frameOverlay.Follow(area);
        if (!_frameOverlayShown && IsVisible && !ShowOverlay(_frameOverlay, ref _frameOverlayShown))
            DropFrameOverlay();
    }

    /// <summary>The frame's layer, when it would not show: thrown away, and made again on the next activation.</summary>
    private void DropFrameOverlay()
    {
        Diagnostics.DevLog.Note("tile", $"{Caption} frame overlay would not show - made again");
        try { _frameOverlay?.Close(); } catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); }
        _frameOverlay = null;
        _frameOverlayShown = false;
        _frameArea = Rect.Empty;
    }

    /// <summary>The whole tile on the screen, in WPF units - the rectangle the frame overlay covers.</summary>
    private Rect WholeTileOnScreen()
    {
        try
        {
            if (Content is not FrameworkElement root || root.ActualWidth <= 0 ||
                PresentationSource.FromVisual(this) is not { } source) return Rect.Empty;

            var topLeft = root.PointToScreen(new Point(0, 0));
            var bottomRight = root.PointToScreen(new Point(root.ActualWidth, root.ActualHeight));
            var transform = source.CompositionTarget!.TransformFromDevice;
            return new Rect(transform.Transform(topLeft), transform.Transform(bottomRight));
        }
        catch (Exception caught)
        {
            Diagnostics.ExceptionWatch.Caught(caught);
            return Rect.Empty;
        }
    }

    private void ApplyFrame(Brush brush, bool force = false)
    {
        if (!force && ReferenceEquals(_frameBrush, brush)) return;

        _frameBrush = brush;

        // The frame fades with everything else, so a faded crop is faded all the way
        // round rather than outlined in solid grey.
        if (_frameAlpha < 1.0 && brush is SolidColorBrush solid)
        {
            _frame.BorderBrush = FrozenBrush(Faded(solid.Color, _frameAlpha));
        }
        else
        {
            _frame.BorderBrush = brush;
        }
    }

    // ---- corners ---------------------------------------------------------------------

    /// <summary>The radius Windows 11 rounds a window to, in WPF units - the program's block radius too.</summary>
    public const double CornerRadiusRound = Controls.Ui.RadiusBlock;

    private bool _roundWanted = true;
    private bool _rounded;

    /// <summary>
    /// Rounded corners, asked for. Windows rounds the window itself, picture
    /// and all - nothing drawn here could clip the mirror - and the frame and
    /// the layers over it follow the same curve.
    /// </summary>
    public bool RoundCorners
    {
        get => _roundWanted;
        set
        {
            if (value == _roundWanted) return;
            _roundWanted = value;
            ApplyCorners();
        }
    }

    /// <summary>The picture's own corner: the window's, less the frame inside it.</summary>
    private double InnerCorner => _rounded ? Math.Max(0, CornerRadiusRound - FrameThickness) : 0;

    private void ApplyCorners()
    {
        if (_self == IntPtr.Zero) return;

        // A crop is a layered, click-through cut of the screen: Windows does
        // not round those, and a cut is square by nature.
        var want = _roundWanted && !AllowsTransparency;
        var took = Interop.Dwm.SetCorners(_self, want);
        _rounded = want && took;

        if (want && !took)
            Diagnostics.DevLog.Note("tile", $"{Caption} corners: Windows did not take rounding (before Windows 11?) - square");

        _frame.CornerRadius = new CornerRadius(_rounded ? CornerRadiusRound : 0);
        _overlay?.SetCorner(InnerCorner, squareFoot: ShowCaption);
        _frameOverlay?.SetCorner(_rounded ? CornerRadiusRound : 0);
    }

    /// <summary>
    /// Window height that gives the mirror the requested aspect ratio, once the
    /// frame and the caption strip have taken their share.
    /// </summary>
    public double HeightForWidth(double windowWidth, double aspect)
    {
        if (aspect <= 0) aspect = 16.0 / 9.0;

        var imageWidth = Math.Max(1, windowWidth - 2 * FrameThickness);
        var chrome = 2 * FrameThickness + (ShowCaption ? CaptionStripHeight : 0);

        return imageWidth / aspect + chrome;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        _self = new WindowInteropHelper(this).Handle;
        ApplyExtendedStyles();

        HwndSource.FromHwnd(_self)?.AddHook(HitTest);

        // The alpha lives on the HWND, which exists only from here.
        ApplyChromeOpacity();
        ApplyCorners();

        if (_source != IntPtr.Zero) Register();

        // If the tile was marked outranked before it had a handle, the overlay
        // could not be made yet; now it can.
        if (_locked) ApplyLock();
        if (_sittingOut) ApplySittingOut();
        if (_system.Length > 0) ApplySystem();
        if (_activeOn) ApplyActiveFrame();
    }

    private void ApplyExtendedStyles()
    {
        if (_self == IntPtr.Zero) return;

        var ex = NativeMethods.GetWindowLongW(_self, NativeMethods.GWL_EXSTYLE);

        // NOACTIVATE keeps a click from stealing focus away from the game; TOOLWINDOW
        // keeps the overlay out of Alt-Tab. Both matter a lot in practice.
        //
        // WS_EX_LAYERED is never set here, and setting it would do nothing: WPF
        // answers WM_STYLECHANGING by stripping the bit from any window it did
        // not create with AllowsTransparency. That is the "SetWindowLong reports
        // success and Windows drops the bit" measured earlier - it was WPF, not
        // Windows. A client preview stays unlayered on purpose, off the
        // CPU-painted path; a crop is created layered, because that is the only
        // way the next flag means anything.
        //
        // WS_EX_TRANSPARENT is what makes a click go through. Input routing
        // skips a window that carries it together with WS_EX_LAYERED before a
        // single message is sent, so the click reaches whatever is underneath,
        // the game included. On an unlayered window the flag alone does nothing
        // for the mouse, and neither does answering WM_NCHITTEST with "not me":
        // that answer is only ever re-tested against windows of this thread, so
        // over the game the click simply dies - the "click-through crop that
        // just blocks the area" from the field.
        ex |= NativeMethods.WS_EX_NOACTIVATE
            | NativeMethods.WS_EX_TOOLWINDOW;

        if (ClickThrough) ex |= NativeMethods.WS_EX_TRANSPARENT;
        else              ex &= ~NativeMethods.WS_EX_TRANSPARENT;

        NativeMethods.SetWindowLongW(_self, NativeMethods.GWL_EXSTYLE, ex);
    }

    /// <summary>Points this window at a new source window, re-registering the thumbnail.</summary>
    public void SetSource(IntPtr source)
    {
        if (_source == source) return;
        Unregister();
        _source = source;
        if (_self != IntPtr.Zero) Register();
    }

    public void SetClickThrough(bool value)
    {
        ClickThrough = value;
        ApplyExtendedStyles();
    }

    /// <summary>
    /// Answers the hit test with "not me" while clicks are meant to pass through.
    ///
    /// This is not what makes click-through work, and it is worth saying why it
    /// stays. WindowFromPoint honours the answer and carries on to the window
    /// underneath, in another process or not - which is how a bench declared
    /// click-through working. Real mouse input does not: the system picks the
    /// window under the cursor without sending anything, delivers the message,
    /// and only then asks. A "not me" at that point is re-tested against this
    /// thread's own windows and nothing else, so over the game the click dies.
    /// The layered pair in ApplyExtendedStyles is what routes the click; this
    /// answer only keeps WPF from treating the pointer as ours when, for some
    /// reason, the message arrives anyway.
    /// </summary>
    private IntPtr HitTest(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != NativeMethods.WM_NCHITTEST || !ClickThrough) return IntPtr.Zero;

        handled = true;
        return new IntPtr(NativeMethods.HTTRANSPARENT);
    }

    /// <summary>
    /// Registers the mirror with DWM again, from nothing. After a wake or a
    /// display change a thumbnail can be left registered and drawing nothing;
    /// a fresh one is the cure, and on a mirror that was fine it is invisible.
    /// </summary>
    public void Reattach()
    {
        Unregister();
        Register();
    }

    private void Register()
    {
        if (_source == IntPtr.Zero || _self == IntPtr.Zero) return;
        if (!NativeMethods.IsWindow(_source)) return;

        try
        {
            Dwm.DwmRegisterThumbnail(_self, _source, out _thumb);
            UpdateThumbnail();
            if (Diagnostics.DevLog.Enabled)
                Diagnostics.DevLog.Note("dwm", $"'{Caption}' mirror of {Diagnostics.WindowFacts.Hex(_source)} registered" +
                                               (SourceRect is { } r ? $", crop {r.Left},{r.Top} {r.Right - r.Left}x{r.Bottom - r.Top}" : ""));
        }
        catch (Exception caught)
        {
            Diagnostics.ExceptionWatch.Caught(caught);
            // Composition disabled, or the source died between the check and the call.
            _thumb = IntPtr.Zero;
            Diagnostics.DevLog.Note("dwm", $"'{Caption}' mirror of {Diagnostics.WindowFacts.Hex(_source)} NOT registered [{Diagnostics.ErrorCodes.Of(caught)}] - the picture stays empty");
        }
    }

    private void Unregister()
    {
        if (_thumb == IntPtr.Zero) return;
        try { Dwm.DwmUnregisterThumbnail(_thumb); } catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); }
        _thumb = IntPtr.Zero;
    }

    /// <summary>Pushes the current geometry and opacity to DWM. Cheap - safe to call often.</summary>
    public void UpdateThumbnail()
    {
        if (_thumb == IntPtr.Zero) return;

        var dpi = VisualTreeHelper.GetDpi(this);

        // Aim DWM at the image area only, so the frame and the caption strip stay
        // uncovered. Until layout has run, fall back to the whole client area.
        double left = 0, top = 0, width = ActualWidth, height = ActualHeight;

        if (_imageArea.ActualWidth > 0 && _imageArea.ActualHeight > 0)
        {
            try
            {
                var origin = _imageArea.TransformToAncestor(this).Transform(new Point(0, 0));
                left = origin.X;
                top = origin.Y;
                width = _imageArea.ActualWidth;
                height = _imageArea.ActualHeight;
            }
            catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); /* not in the tree yet - the fallback rectangle stands */ }
        }

        int l = (int)Math.Round(left * dpi.DpiScaleX);
        int t = (int)Math.Round(top * dpi.DpiScaleY);
        int r = (int)Math.Round((left + width) * dpi.DpiScaleX);
        int b = (int)Math.Round((top + height) * dpi.DpiScaleY);
        if (r <= l || b <= t) return;

        var props = new DWM_THUMBNAIL_PROPERTIES
        {
            dwFlags = Dwm.DWM_TNP_RECTDESTINATION
                    | Dwm.DWM_TNP_VISIBLE
                    | Dwm.DWM_TNP_OPACITY
                    | Dwm.DWM_TNP_SOURCECLIENTAREAONLY,
            rcDestination = new RECT { Left = l, Top = t, Right = r, Bottom = b },
            opacity = (byte)Math.Round(ThumbnailOpacity * _pictureShare),
            fVisible = _pictureShare > 0,
            fSourceClientAreaOnly = ClientAreaOnly,
        };

        if (SourceRect is { } src)
        {
            props.dwFlags |= Dwm.DWM_TNP_RECTSOURCE;
            props.rcSource = src;
        }

        try { Dwm.DwmUpdateThumbnailProperties(_thumb, ref props); }
        catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); /* source vanished mid-update */ }
    }

    /// <summary>Native size of the source window, for aspect-correct sizing.</summary>
    public SIZE? QuerySourceSize()
    {
        if (_thumb == IntPtr.Zero) return null;
        try
        {
            Dwm.DwmQueryThumbnailSourceSize(_thumb, out var size);
            return size;
        }
        catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); return null; }
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        UpdateThumbnail();
    }

    protected override void OnPreviewMouseUp(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseUp(e);

        // Left and right releases are consumed by the handlers below, which clear the
        // flag themselves. Clearing it here would happen first - tunnelling runs
        // before bubbling - and the click would go through as well as the gesture,
        // which is how Shift+LMB briefly both benched a pilot and switched to them.
        if (e.ChangedButton is MouseButton.Left or MouseButton.Right) return;

        _skipDown = false;
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        // Moving between monitors of different scaling changes the pixel size of the
        // same DIP rectangle, so the thumbnail has to be re-pushed.
        UpdateThumbnail();
    }

    // Left button switches to the client, right button moves the preview. Keeping
    // them apart means a preview can be both a button and a draggable widget
    // without a modifier key or a lock mode in the way.

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseDown(e);

        if (ClickThrough) return;

        // Skip first, so two gestures bound to the same click cannot both fire.
        var raise = SkipGesture.Matches(e.ChangedButton, Keyboard.Modifiers) ? SkipRequested
                  : HotGesture.Matches(e.ChangedButton, Keyboard.Modifiers) ? HotRequested
                  : null;

        if (raise is null) return;

        _skipDown = true;
        e.Handled = true;
        raise.Invoke();
    }

    /// <summary>
    /// A gesture's release that never came - the pointer had left the tile by
    /// then - must not be waited for: the next click on the tile was eaten.
    /// </summary>
    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _skipDown = false;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);

        // Shift+LMB means "sit this one out", not "switch to it" as well.
        if (_skipDown) { _skipDown = false; return; }

        if (ClickThrough || _dragging) return;
        ClickLagMs = Diagnostics.InputLag.Since(e.Timestamp);
        Activated2?.Invoke();
    }

    /// <summary>How late the last switching click was handled, in milliseconds after the button came up.</summary>
    public int ClickLagMs { get; private set; }

    /// <summary>
    /// Rectangles this preview magnetically aligns to while dragging - normally the
    /// other previews. In DEVICE PIXELS, like everything else on the drag path.
    /// </summary>
    public Func<ThumbnailWindow, IReadOnlyList<Rect>>? SnapNeighbours { get; set; }

    public bool IsDragging => _dragging;

    /// <summary>
    /// Where the pointer says the window is, before magnets are applied. Tracking
    /// this separately stops the snap correction from being folded back into the
    /// drag, which would make the window drift away from the cursor every time it
    /// passed a magnet.
    /// </summary>
    private Point _unsnappedDevice;

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonDown(e);
        if (_skipDown) return;
        if (ClickThrough) return;

        _dragOrigin = PointToScreen(e.GetPosition(this));
        if (NativeMethods.GetWindowRect(_self, out var rect))
            _unsnappedDevice = new Point(rect.Left, rect.Top);

        _dragging = false;
        CaptureMouse();
        e.Handled = true;
    }

    // The whole drag runs in device pixels: PointToScreen already reports them,
    // GetWindowRect and the monitor work area are in them, and SetWindowPos takes
    // them. Converting to and from WPF units on every mouse move only added
    // rounding wobble on top of a coordinate space that was never needed here.
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (ClickThrough || !IsMouseCaptured) return;
        if (e.RightButton != MouseButtonState.Pressed) return;

        var now = PointToScreen(e.GetPosition(this));
        var dx = now.X - _dragOrigin.X;
        var dy = now.Y - _dragOrigin.Y;

        // A few pixels of slop keeps a normal click from being read as a drag.
        if (!_dragging && Math.Abs(dx) < 4 && Math.Abs(dy) < 4) return;

        _dragging = true;
        _dragOrigin = now;

        if (!NativeMethods.GetWindowRect(_self, out var current)) return;

        _unsnappedDevice.X += dx;
        _unsnappedDevice.Y += dy;

        var proposed = new Rect(
            _unsnappedDevice.X, _unsnappedDevice.Y, current.Width, current.Height);

        var neighbours = SnapNeighbours?.Invoke(this) ?? Array.Empty<Rect>();
        var landing = SnapEngine.Snap(proposed, neighbours, WorkAreaDevice(), bleed: BorderBleedDevice());

        NativeMethods.MoveTo(_self, (int)Math.Round(landing.X), (int)Math.Round(landing.Y));
    }

    /// <summary>This window's rectangle in device pixels.</summary>
    public bool TryGetDeviceRect(out Rect rect)
    {
        rect = default;
        if (_self == IntPtr.Zero) return false;
        if (!NativeMethods.GetWindowRect(_self, out var r)) return false;
        if (r.Width <= 0 || r.Height <= 0) return false;

        rect = new Rect(r.Left, r.Top, r.Width, r.Height);
        return true;
    }

    /// <summary>
    /// How far two previews overlap when they butt up, in device pixels: one
    /// border, so the two borders land on each other and the pictures are as
    /// close as a border drawn inside a window lets them be.
    ///
    /// It was two borders for one build, and that was wrong in a way worth
    /// writing down. A border lives inside its own window, so overlapping by
    /// both of them puts one window's border on top of the other window's
    /// picture: the highlight of the client in front then reads as a white line
    /// ruled across the bottom of its neighbour rather than as a frame around
    /// itself. One border covers nothing and still closes the gap.
    ///
    /// Asked of this window rather than assumed: two device pixels at 100% are
    /// three at 150%.
    /// </summary>
    private double BorderBleedDevice()
    {
        var scale = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice.M11 ?? 1;
        return FrameThickness * scale;
    }

    /// <summary>Work area of the monitor under this window, in device pixels.</summary>
    private Rect? WorkAreaDevice()
    {
        if (_self == IntPtr.Zero) return null;
        if (!NativeMethods.TryGetWorkArea(_self, out var area)) return null;
        return new Rect(area.Left, area.Top, area.Width, area.Height);
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        if (_skipDown) { _skipDown = false; return; }

        base.OnMouseRightButtonUp(e);
        if (IsMouseCaptured) ReleaseMouseCapture();
        if (ClickThrough) return;

        if (_dragging)
        {
            SyncPositionFromDevice();
            Moved?.Invoke();
        }

        _dragging = false;
        e.Handled = true;
    }

    /// <summary>
    /// Dragging moves the window with SetWindowPos, which leaves WPF's Left and Top
    /// holding the pre-drag values. Copy the real position back so the saved layout
    /// records where the preview actually is.
    /// </summary>
    private void SyncPositionFromDevice()
    {
        if (!NativeMethods.GetWindowRect(_self, out var rect)) return;

        var transform = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice;
        if (transform is null) return;

        var topLeft = transform.Value.Transform(new Point(rect.Left, rect.Top));
        Left = topLeft.X;
        Top  = topLeft.Y;
    }

    /// <summary>When true the wheel resizes this window instead of doing nothing.</summary>
    public bool ScaleOnWheel { get; set; }

    /// <summary>Keeps the mirrored image undistorted while the wheel resizes it.</summary>
    public double AspectRatio { get; set; }

    /// <summary>
    /// Wheel turned over a preview that manages its own size elsewhere. The owner
    /// translates this into a scale change so the wheel and the settings slider
    /// stay in agreement instead of fighting each other.
    /// </summary>
    public event Action<int>? WheelNudged;

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (ClickThrough) return;

        if (!ScaleOnWheel)
        {
            WheelNudged?.Invoke(e.Delta > 0 ? 1 : -1);
            e.Handled = true;
            return;
        }

        var factor = e.Delta > 0 ? 1.08 : 1 / 1.08;

        var width  = Math.Clamp(ActualWidth * factor, 60, 4000);
        var height = AspectRatio > 0 ? width / AspectRatio
                                     : Math.Clamp(ActualHeight * factor, 40, 4000);

        // Grow from the centre so the thing under the cursor stays put.
        Left -= (width  - ActualWidth)  / 2;
        Top  -= (height - ActualHeight) / 2;
        Width = width;
        Height = height;

        UpdateThumbnail();
        Moved?.Invoke();
        e.Handled = true;
    }

    protected override void OnClosed(EventArgs e)
    {
        Unregister();
        try { _overlay?.Close(); } catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); }
        _overlay = null;
        try { _frameOverlay?.Close(); } catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); }
        _frameOverlay = null;
        base.OnClosed(e);
    }
}
