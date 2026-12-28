using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using OctoPreview.Alerts;
using OctoPreview.Config;
using OctoPreview.Interop;

namespace OctoPreview.Preview;

/// <summary>
/// The one thing that can be drawn over a DWM mirror: a second window.
///
/// The mirror is composited on top of the preview's own content, so the
/// preview cannot paint over its picture. This window can, because it is
/// above the preview - and it stays above it, through every click and every
/// re-raise, because it is OWNED by the preview: Windows keeps an owned
/// window over its owner in z-order. An earlier attempt with a plain topmost
/// strip lost that fight at the first click. Measured over a live client: the
/// wash shows through the mirror, a click through it lands on the preview,
/// and re-raising the preview leaves it where it is.
///
/// Layered (per-pixel alpha), click-through, never activated, never in the
/// taskbar. Owned is z-order only, so the preview moves and hides it by hand.
/// </summary>
public sealed class TileOverlay : Window
{
    private readonly Grid _wash = new();

    /// <summary>
    /// The notifications as words: a column down the left of the picture, one
    /// line each, sized so that all of them fit. One word is large; five are
    /// small; a long one of the player's own is as large as its length allows.
    /// </summary>
    private readonly StackPanel _words = new()
    {
        HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Center,
        Effect = new DropShadowEffect { BlurRadius = 6, ShadowDepth = 0, Opacity = 0.9 },
    };

    /// <summary>The readings, small, in the top-right corner of the picture.</summary>
    private readonly TextBlock _corner = new();

    /// <summary>
    /// The solar system: a line of its own at the foot of the picture, straight
    /// above the name, written the way a notification's word is - the same
    /// letters, a white bar beside it - but small: it is a label, not an alarm.
    /// It is the one line of the tile that is always there, always in the same
    /// place and always the same size.
    /// </summary>
    private readonly TextBlock _system = new()
    {
        Foreground = Brushes.White,
        FontWeight = FontWeights.Bold,
        VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    private readonly System.Windows.Shapes.Rectangle _systemBar = new()
    {
        Fill = Brushes.White,
        VerticalAlignment = VerticalAlignment.Center,
    };

    private readonly StackPanel _systemLine = new()
    {
        Orientation = Orientation.Horizontal,
        HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Bottom,
        Margin = new Thickness(WordFit.Left, 0, 0, SystemFoot),
        Visibility = Visibility.Collapsed,
        Effect = new DropShadowEffect { BlurRadius = 6, ShadowDepth = 0, Opacity = 0.9 },
    };

    /// <summary>The gap between the system's line and the bottom of the picture.</summary>
    private const double SystemFoot = 2;

    /// <summary>The system's letter size on this tile; zero until it has been laid out.</summary>
    private double _systemSize;

    /// <summary>
    /// The readings as a shape - the balance scale or the two bars - in the
    /// top-right corner, under the numbers it draws.
    /// </summary>
    private readonly Controls.MiniMeter _meter = new()
    {
        Height = MeterHeight,
        HorizontalAlignment = HorizontalAlignment.Right,
        VerticalAlignment = VerticalAlignment.Top,
        Visibility = Visibility.Collapsed,
        Effect = new DropShadowEffect { BlurRadius = 5, ShadowDepth = 0, Opacity = 0.6 },
    };

    private const double MeterHeight = 12;

    private Controls.MeterReading? _reading;

    /// <summary>
    /// The mark a client wears when it outranks the tool: a dim over the mirror
    /// and the word SKIP across the middle, to say the hotkey rotation will pass
    /// this one by. Kept apart from the alert wash - it is about the tool's footing, not a
    /// log event, and it stays whether or not an alert is also lighting the tile.
    /// </summary>
    private readonly Border _dim = new()
    {
        Background = new SolidColorBrush(Color.FromArgb(0x66, 0, 0, 0)),
        IsHitTestVisible = false,
        Visibility = Visibility.Collapsed,
    };

    /// <summary>
    /// The word across the middle. It was a small padlock in the corner until
    /// 20.11, and the owner found it too easy to miss: the window the keys
    /// pass by has to say so from across the screen.
    /// </summary>
    private readonly TextBlock _skip = new()
    {
        FontWeight = FontWeights.Bold,
        Foreground = Brushes.White,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        TextAlignment = TextAlignment.Center,
        Visibility = Visibility.Collapsed,
        Effect = new DropShadowEffect { BlurRadius = 6, ShadowDepth = 0, Opacity = 0.95 },
    };

    /// <summary>
    /// The mark of a window taken out of the rotation: a thick cross over the
    /// middle of the picture, see-through so the client still shows, and big
    /// enough to catch from across the screen. The dim of the picture alone was
    /// easy to miss (owner, 02.12). Drawn the way the words are - white, with a
    /// soft dark edge - so it reads over a bright scene and a dark one alike.
    /// </summary>
    private readonly System.Windows.Shapes.Path _cross = new()
    {
        Stroke = Brushes.White,
        StrokeStartLineCap = PenLineCap.Round,
        StrokeEndLineCap = PenLineCap.Round,
        Opacity = CrossOpacity,
        Stretch = Stretch.None,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        IsHitTestVisible = false,
        Visibility = Visibility.Collapsed,
        Effect = new DropShadowEffect { BlurRadius = 10, ShadowDepth = 0, Opacity = 0.8 },
    };

    /// <summary>How solid the cross is: the picture under it still has to be read.</summary>
    private const double CrossOpacity = 0.55;

    /// <summary>The cross's arm, against the picture's height, and the stroke against the arm.</summary>
    private const double CrossSpan = 0.62;
    private const double CrossStroke = 0.16;

    /// <summary>The cross fitted to the picture: a square across most of its height, centred.</summary>
    private void SizeCross()
    {
        var side = Math.Min(_wash.ActualWidth, _wash.ActualHeight) * CrossSpan;
        if (side < 8) return;
        var stroke = Math.Max(4, Math.Round(side * CrossStroke));
        var inset = stroke / 2;
        var geometry = new GeometryGroup();
        geometry.Children.Add(new LineGeometry(new Point(inset, inset), new Point(side - inset, side - inset)));
        geometry.Children.Add(new LineGeometry(new Point(side - inset, inset), new Point(inset, side - inset)));
        geometry.Freeze();
        _cross.Data = geometry;
        _cross.StrokeThickness = stroke;
        _cross.Width = side;
        _cross.Height = side;
    }

    /// <summary>Whether the cross is up, and how big; for the tests.</summary>
    internal (bool Shown, double Side, double Stroke) Cross =>
        (_cross.Visibility == Visibility.Visible, _cross.Width, _cross.StrokeThickness);

    /// <summary>Shows or hides the cross of a window out of the rotation.</summary>
    public void SetSittingOut(bool sittingOut)
    {
        _cross.Visibility = sittingOut ? Visibility.Visible : Visibility.Collapsed;
        if (sittingOut) SizeCross();
    }

    /// <summary>The word's size: a fifth of the picture's height, between the caption size and 32.</summary>
    private void SizeSkip()
    {
        var h = _wash.ActualHeight;
        _skip.FontSize = h > 0 ? Math.Clamp(Math.Round(h / 5), Controls.Ui.CaptionSize, 32) : 20;
    }

    public TileOverlay(Window owner)
    {
        Owner = owner;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        AllowsTransparency = true;
        ShowActivated = false;
        Topmost = true;
        Background = Brushes.Transparent;
        IsHitTestVisible = false;

        _corner.Foreground = Brushes.White;
        _corner.FontWeight = FontWeights.SemiBold;
        _corner.FontSize = 12;
        _corner.HorizontalAlignment = HorizontalAlignment.Right;
        _corner.VerticalAlignment = VerticalAlignment.Top;
        _corner.TextAlignment = TextAlignment.Right;
        _corner.Margin = new Thickness(0, 4, 6, 0);
        _corner.Effect = new DropShadowEffect { BlurRadius = 5, ShadowDepth = 0, Opacity = 0.95 };

        // The dim sits under the word and the readings so they stay legible over
        // it; the word sits over everything, across the middle.
        _systemLine.Children.Add(_systemBar);
        _systemLine.Children.Add(_system);

        _wash.Children.Add(_dim);
        _wash.Children.Add(_cross);
        _wash.Children.Add(_words);
        _wash.Children.Add(_corner);
        _wash.Children.Add(_systemLine);
        _wash.Children.Add(_meter);
        _wash.Children.Add(_skip);
        Content = _wash;
        _wash.SizeChanged += (_, _) => { ClipCorner(); SizeSkip(); SizeCross(); };
    }

    private double _cornerRadius;
    private bool _squareFoot = true;

    /// <summary>
    /// The picture's corner, so the wash and the dim follow a rounded tile
    /// instead of standing square in its corners. Zero is square. The foot
    /// stays square while the name strip is under the picture.
    /// </summary>
    public void SetCorner(double radius, bool squareFoot)
    {
        if (Math.Abs(radius - _cornerRadius) < 0.01 && squareFoot == _squareFoot) return;
        _cornerRadius = radius;
        _squareFoot = squareFoot;
        ClipCorner();
    }

    private void ClipCorner()
    {
        var w = _wash.ActualWidth;
        var h = _wash.ActualHeight;
        if (_cornerRadius <= 0 || w <= 0 || h <= 0) { _wash.Clip = null; return; }

        var round = new RectangleGeometry(new Rect(0, 0, w, h), _cornerRadius, _cornerRadius);
        Geometry clip = _squareFoot && h > 2 * _cornerRadius
            ? new CombinedGeometry(GeometryCombineMode.Union, round, new RectangleGeometry(new Rect(0, h / 2, w, h / 2)))
            : round;
        clip.Freeze();
        _wash.Clip = clip;
    }

    /// <summary>
    /// The meter as a shape under the readings in the corner, or nothing. The
    /// last reading is kept so a resize can redraw it without the caller.
    /// </summary>
    public void SetMeter(Controls.MeterReading? reading)
    {
        if (reading == _reading) return;
        _reading = reading;
        DrawMeter();
    }

    private void DrawMeter()
    {
        var was = _meter.Visibility;

        // Under the numbers when there are any: it is the same reading, drawn,
        // and the foot of the picture is the system's. What is left between the
        // two is the meter's; with three lines of numbers on a small tile that
        // is nothing, and the numbers then stand alone rather than under a bar
        // drawn through the system's name.
        var top = _corner.Margin.Top + 2 + (_lastCorner.Quiet ? 0 : CornerSize().Height + 3);
        var room = double.IsNaN(Height) ? MeterHeight : Height - FootTaken() - top - 2;

        if (_reading is not { } reading || double.IsNaN(_meter.Width) || _meter.Width < 4 || room < MeterHeight / 2)
        {
            _meter.Visibility = Visibility.Collapsed;
        }
        else
        {
            _meter.Height = Math.Min(MeterHeight, Math.Floor(room));
            _meter.Margin = new Thickness(0, top, _corner.Margin.Right, 0);
            _meter.Visibility = Visibility.Visible;
            _meter.Set(reading);
        }

        // The column of words keeps to the left of whatever is in the corner.
        if (_meter.Visibility != was) LayoutWords();
    }

    /// <summary>Shows or hides the outranked mark - the dim and the word together.</summary>
    public void SetLocked(bool locked)
    {
        var visible = locked ? Visibility.Visible : Visibility.Collapsed;
        _dim.Visibility = visible;
        _skip.Visibility = visible;
        if (!locked) return;

        // Read now rather than once: the language may have changed since.
        _skip.Text = Localization.L.T("Skip").ToUpperInvariant();
        SizeSkip();
    }

    private string _lastSystem = "";

    /// <summary>The solar system on its line at the foot, or none. Faded in when it changes; it does not move.</summary>
    public void SetSystem(string? system)
    {
        var s = system ?? "";
        if (s == _lastSystem) return;
        _lastSystem = s;

        if (s.Length == 0)
        {
            _systemLine.Visibility = Visibility.Collapsed;
            DrawMeter();
            LayoutWords();
            return;
        }

        _system.Text = s;
        _systemLine.Visibility = Visibility.Visible;
        LayoutSystem();
        DrawMeter();
        LayoutWords();

        // A quarter-second fade, so a jump reads as a change. In place: the
        // line is the fixed point of the tile.
        _systemLine.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, new Duration(TimeSpan.FromMilliseconds(220))));
    }

    private bool _astray;

    /// <summary>
    /// The system line in yellow - the program's "not right" colour - while
    /// this window is not in the system most of its fleet is in. Only the
    /// colour: the line keeps its place and its words.
    /// </summary>
    public void SetAstray(bool astray)
    {
        if (astray == _astray) return;
        _astray = astray;
        var ink = astray ? Controls.Ui.Ailing : Brushes.White;
        _system.Foreground = ink;
        _systemBar.Fill = ink;
    }

    /// <summary>The system's letters: the size the label always had, whatever the tile.</summary>
    private const double SystemSize = 12;

    /// <summary>
    /// Sizes the system's line: its own fixed size, smaller only when the name
    /// is wider than the picture. It never depends on what else is lit, so it is
    /// the same before, during and after an alert.
    /// </summary>
    private void LayoutSystem()
    {
        if (_lastSystem.Length == 0 || double.IsNaN(Width) || double.IsNaN(Height) || Width < 8 || Height < 8) return;

        var perUnit = WidthPerUnit(_lastSystem) + BarShare + BarGapShare;
        var size = Math.Max(WordFit.Smallest, Math.Min(SystemSize, (Width - 2 * WordFit.Left) / perUnit));
        size = Math.Floor(size * 2) / 2;
        if (Math.Abs(size - _systemSize) < 0.01) return;

        _systemSize = size;
        _system.FontSize = size;
        _system.MaxWidth = Math.Max(10, Width - 2 * WordFit.Left - size * (BarShare + BarGapShare));
        _systemBar.Width = Math.Max(2, size * BarShare);
        _systemBar.Height = size * 0.9;
        _systemBar.Margin = new Thickness(0, 0, size * BarGapShare, 0);
        _systemLine.Height = size * WordFit.Pitch;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var self = new WindowInteropHelper(this).Handle;
        var ex = NativeMethods.GetWindowLongW(self, NativeMethods.GWL_EXSTYLE)
               | NativeMethods.WS_EX_NOACTIVATE
               | NativeMethods.WS_EX_TOOLWINDOW
               | NativeMethods.WS_EX_TRANSPARENT;
        NativeMethods.SetWindowLongW(self, NativeMethods.GWL_EXSTYLE, ex);
    }

    private Color _lastColour;
    private IReadOnlyList<AlertWord> _shown = Array.Empty<AlertWord>();

    internal IReadOnlyList<AlertWord> Shown => _shown;
    private Alerts.IncomingRates _lastCorner;
    /// <summary>The word's size as a share of what fits, and where it sits.</summary>
    private double _wordScale = 1;
    private AlertLook.WordPlace _wordAt = AlertLook.WordPlace.Centre;

    /// <summary>
    /// How the words are drawn: the largest they may be against the tile, and
    /// whether the column hangs from the top, sits in the middle or stands on
    /// the foot. Set from the rule that is lighting the tile, before the words
    /// themselves arrive.
    /// </summary>
    public void StyleWord(int scale, AlertLook.WordPlace at)
    {
        var wanted = Math.Clamp(scale, 25, 300) / 100.0;
        if (Math.Abs(wanted - _wordScale) < 0.001 && at == _wordAt) return;

        _wordScale = wanted;
        _wordAt = at;
        LayoutWords();
    }

    /// <summary>The bar of the rule's colour beside a word, and the gap after it, as shares of the letter size.</summary>
    private const double BarShare = 0.14, BarGapShare = 0.28;

    /// <summary>
    /// Lays the column out to fit: under the top edge, above the system's line,
    /// left of the readings and the meter. The letter size is the largest that
    /// lets every line in by height and the longest line in by width, and never
    /// more than a third of the tile times what the rule asked for.
    /// </summary>
    private void LayoutWords()
    {
        _words.Children.Clear();
        if (_shown.Count == 0 || double.IsNaN(Width) || double.IsNaN(Height) || Width < 8 || Height < 8) return;

        var layout = WordFit.For(
            Width, Height,
            footTaken: FootTaken(),
            cornerTaken: CornerWidth(),
            lines: _shown.Count,
            scale: _wordScale,
            widthPerUnit: count => WidestPerUnit(count));

        var lines = Shortened(layout.Lines);
        var size = layout.Size;

        _words.VerticalAlignment = _wordAt switch
        {
            AlertLook.WordPlace.Top    => VerticalAlignment.Top,
            AlertLook.WordPlace.Bottom => VerticalAlignment.Bottom,
            _                          => VerticalAlignment.Center,
        };
        _words.Margin = new Thickness(WordFit.Left, WordFit.Top, 0, layout.Foot);

        foreach (var word in lines)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Height = size * WordFit.Pitch };
            row.Children.Add(new System.Windows.Shapes.Rectangle
            {
                Width = Math.Max(2, size * BarShare),
                Height = size * 0.9,
                Fill = Frozen(word.Bar),
                Margin = new Thickness(0, 0, size * BarGapShare, 0),
                VerticalAlignment = VerticalAlignment.Center,
            });
            row.Children.Add(new TextBlock
            {
                Text = word.Text,
                FontSize = size,
                FontWeight = FontWeights.Bold,
                Foreground = Frozen(word.Ink),
                VerticalAlignment = VerticalAlignment.Center,
                MaxWidth = Math.Max(10, layout.Wide - size * (BarShare + BarGapShare)),
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            _words.Children.Add(row);
        }
    }

    /// <summary>How much of the foot of the picture the system's line holds.</summary>
    private double FootTaken() =>
        _systemLine.Visibility == Visibility.Visible ? _systemSize * WordFit.Pitch + SystemFoot : 0;

    /// <summary>The first lines that fit, the rest counted on a last line of their own.</summary>
    private IReadOnlyList<AlertWord> Shortened(int fit)
    {
        if (_shown.Count <= fit) return _shown;

        var kept = new List<AlertWord>();
        for (var i = 0; i < fit - 1; i++) kept.Add(_shown[i]);
        kept.Add(new AlertWord($"+{_shown.Count - kept.Count}", Color.FromRgb(0xC8, 0xCE, 0xD8), Colors.White));
        return kept;
    }

    /// <summary>How much of the picture's width the corner holds - the readings, the meter under them - or nothing.</summary>
    private double CornerWidth()
    {
        var readings = _lastCorner.Quiet ? 0 : CornerSize().Width;
        var meter = _meter.Visibility == Visibility.Visible ? _meter.Width : 0;
        var widest = Math.Max(readings, meter);
        return widest > 0 ? widest + _corner.Margin.Right : 0;
    }

    private Size CornerSize()
    {
        _corner.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return _corner.DesiredSize;
    }

    /// <summary>The widest of the first lines, bar and all, per unit of letter size.</summary>
    private double WidestPerUnit(int count)
    {
        var widest = 0.0;
        foreach (var word in Shortened(count)) widest = Math.Max(widest, WidthPerUnit(word.Text));
        return widest + BarShare + BarGapShare;
    }

    /// <summary>How wide a word is in the bold of the column, per unit of letter size.</summary>
    private double WidthPerUnit(string word)
    {
        var face = new Typeface(FontFamily, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        var text = new FormattedText(word, System.Globalization.CultureInfo.CurrentUICulture,
                                     FlowDirection.LeftToRight, face, 100, Brushes.White,
                                     VisualTreeHelper.GetDpi(this).PixelsPerDip);
        return text.WidthIncludingTrailingWhitespace / 100;
    }

    private static Brush Frozen(Color colour)
    {
        var brush = new SolidColorBrush(colour);
        brush.Freeze();
        return brush;
    }

    /// <summary>
    /// Paints the wash, the words and the readings in the corner. A null colour
    /// clears the wash and the words; the corner has its own text. A layered
    /// window repaints whole on any change, so a frame that changes nothing
    /// changes nothing here either.
    /// </summary>
    public void Apply(Color? colour, double strength, IReadOnlyList<AlertWord>? words, Alerts.IncomingRates corner = default)
    {
        Color wash;
        IReadOnlyList<AlertWord> said;

        if (colour is not { } c || strength <= 0 && words is not { Count: > 0 })
        {
            wash = Colors.Transparent;
            said = Array.Empty<AlertWord>();
        }
        else
        {
            // Sixteen steps of alpha: enough for the eye, few enough that a
            // breathing wash is not a fresh brush and a fresh bitmap per frame.
            var alpha = (byte)(Math.Round(Math.Clamp(strength, 0, 1) * 16) / 16 * 255);
            wash = Color.FromArgb(alpha, c.R, c.G, c.B);
            said = words ?? Array.Empty<AlertWord>();
        }

        if (wash != _lastColour)
        {
            _lastColour = wash;
            var brush = new SolidColorBrush(wash);
            brush.Freeze();
            _wash.Background = brush;
        }

        var relay = false;

        if (corner != _lastCorner)
        {
            _lastCorner = corner;
            ReadingText.Write(_corner, corner, "\n");
            DrawMeter();
            relay = true;
        }

        if (!said.SequenceEqual(_shown))
        {
            _shown = said;
            relay = true;
        }

        if (relay) LayoutWords();
    }

    /// <summary>Sits over the given rectangle of the screen, in WPF units.</summary>
    public void Follow(Rect area)
    {
        if (area.Width < 1 || area.Height < 1) return;
        Left = area.X;
        Top = area.Y;
        Width = area.Width;
        Height = area.Height;

        // The meter follows the tile's width, within reason, and redraws for it.
        _meter.Width = Math.Clamp(area.Width * 0.4, 40, 140);

        LayoutSystem();
        DrawMeter();
        LayoutWords();
    }
}
