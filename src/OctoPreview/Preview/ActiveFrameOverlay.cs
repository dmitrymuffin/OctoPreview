using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using OctoPreview.Config;
using OctoPreview.Interop;

namespace OctoPreview.Preview;

/// <summary>
/// The frame around the client in front, on its own layer over the whole tile.
///
/// It is a second window, not the preview's own border, for two reasons the
/// border cannot meet at once: the border wraps only what WPF lays out, and it
/// cannot be made thick without re-running layout and re-registering the DWM
/// mirror. This window sits above the mirror and the caption both, so the frame
/// goes all the way round the tile at any thickness, and it animates here without
/// the preview - and its mirror - repainting at all. Owned by the preview, so it
/// keeps its z-order and is moved and hidden by hand; only ever one is up, on the
/// active tile.
/// </summary>
public sealed class ActiveFrameOverlay : Window
{
    private readonly Rectangle _frame = new()
    {
        IsHitTestVisible = false,
        SnapsToDevicePixels = true,
    };

    private readonly SolidColorBrush _stroke = new(Colors.White);

    public ActiveFrameOverlay(Window owner)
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

        _frame.Stroke = _stroke;
        Content = _frame;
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

    private double _corner;

    /// <summary>The tile's corner radius, so the frame bends with a rounded tile. Zero is square.</summary>
    public void SetCorner(double radius)
    {
        _corner = Math.Max(0, radius);
        BendFrame();
    }

    /// <summary>The stroke runs down the middle of its width, so its curve is the tile's less half of it.</summary>
    private void BendFrame()
    {
        var r = Math.Max(0, _corner - _frame.StrokeThickness / 2.0);
        _frame.RadiusX = r;
        _frame.RadiusY = r;
    }

    /// <summary>Sits over the given rectangle of the screen, in WPF units.</summary>
    public void Follow(Rect area)
    {
        if (area.Width < 1 || area.Height < 1) return;
        Left = area.X;
        Top = area.Y;
        Width = area.Width;
        Height = area.Height;
    }

    private ActiveFrameStyle _style = ActiveFrameStyle.Static;
    private int _speed = 50;
    private int _thickness = 3;
    private Color _colour = Colors.White;

    /// <summary>
    /// Draws the frame in the chosen style, colour and thickness. A null colour
    /// takes it away. Restarts only when something it cares about changed, so a
    /// tick that repeats the same request does not reset a running animation.
    /// </summary>
    public void Set(Color? colour, ActiveFrameStyle style, int speed, int thickness)
    {
        thickness = Math.Clamp(thickness, 1, 24);

        if (colour is not { } c)
        {
            Stop();
            _frame.Visibility = Visibility.Collapsed;
            return;
        }

        var unchanged = _frame.Visibility == Visibility.Visible
                        && style == _style && speed == _speed
                        && thickness == _thickness && c == _colour;
        if (unchanged) return;

        _style = style;
        _speed = speed;
        _thickness = thickness;
        _colour = c;

        Stop();

        _frame.StrokeThickness = thickness;
        _frame.Margin = new Thickness(thickness / 2.0);   // keep the stroke off the clip edge
        BendFrame();
        _frame.Visibility = Visibility.Visible;

        // Rgb owns its colour; every other style wears the picked one.
        if (style != ActiveFrameStyle.Rgb) _stroke.Color = c;

        var period = new Duration(PeriodFor(speed));

        switch (style)
        {
            case ActiveFrameStyle.Static:
                break;   // a plain frame, at the chosen thickness

            case ActiveFrameStyle.Pulse:
                _frame.BeginAnimation(OpacityProperty,
                    new DoubleAnimation(1.0, 0.25, period) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
                break;

            case ActiveFrameStyle.Blink:
                _frame.BeginAnimation(OpacityProperty, new DoubleAnimationUsingKeyFrames
                {
                    Duration = period,
                    RepeatBehavior = RepeatBehavior.Forever,
                    KeyFrames =
                    {
                        new DiscreteDoubleKeyFrame(1, KeyTime.FromPercent(0)),
                        new DiscreteDoubleKeyFrame(0, KeyTime.FromPercent(0.5)),
                    },
                });
                break;

            case ActiveFrameStyle.MarchingAnts:
                // Dash lengths are in stroke-thickness units, so the loop is the sum
                // of the pattern; running the offset over exactly that makes a
                // seamless crawl at any thickness.
                _frame.StrokeDashArray = new DoubleCollection { 3, 2 };
                _frame.BeginAnimation(Shape.StrokeDashOffsetProperty,
                    new DoubleAnimation(0, 5, period) { RepeatBehavior = RepeatBehavior.Forever });
                break;

            case ActiveFrameStyle.Glow:
                var glow = new DropShadowEffect { Color = c, ShadowDepth = 0, BlurRadius = 8, Opacity = 0.95 };
                _frame.Effect = glow;
                glow.BeginAnimation(DropShadowEffect.BlurRadiusProperty,
                    new DoubleAnimation(5, 18, period) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
                break;

            case ActiveFrameStyle.Rgb:
                _stroke.BeginAnimation(SolidColorBrush.ColorProperty, HueCycle(speed));
                break;
        }
    }

    private void Stop()
    {
        _frame.BeginAnimation(OpacityProperty, null);
        _frame.BeginAnimation(Shape.StrokeDashOffsetProperty, null);
        _stroke.BeginAnimation(SolidColorBrush.ColorProperty, null);
        if (_frame.Effect is DropShadowEffect g)
            g.BeginAnimation(DropShadowEffect.BlurRadiusProperty, null);

        _frame.Effect = null;
        _frame.Opacity = 1;
        _frame.StrokeDashArray = null;
        _frame.StrokeDashOffset = 0;
    }

    /// <summary>
    /// A smooth loop around the colour wheel, the lava-lamp flow. Its own, slower
    /// clock than the other styles: a spectrum that raced round would just read as
    /// flicker.
    /// </summary>
    private static ColorAnimationUsingKeyFrames HueCycle(int speed)
    {
        var t = Math.Clamp(speed, 1, 100) / 100.0;
        var whole = TimeSpan.FromMilliseconds(9000 - t * (9000 - 2200));

        var colours = new[]
        {
            Color.FromRgb(0xFF, 0x40, 0x40),   // red
            Color.FromRgb(0xFF, 0xC0, 0x40),   // amber
            Color.FromRgb(0x60, 0xFF, 0x60),   // green
            Color.FromRgb(0x40, 0xE0, 0xFF),   // cyan
            Color.FromRgb(0x60, 0x80, 0xFF),   // blue
            Color.FromRgb(0xD0, 0x60, 0xFF),   // violet
        };

        var anim = new ColorAnimationUsingKeyFrames
        {
            Duration = new Duration(whole),
            RepeatBehavior = RepeatBehavior.Forever,
        };

        // Even steps round the wheel, closing back on the first for a seamless loop.
        for (var i = 0; i <= colours.Length; i++)
        {
            var colour = colours[i % colours.Length];
            var at = KeyTime.FromPercent(i / (double)colours.Length);
            anim.KeyFrames.Add(new LinearColorKeyFrame(colour, at));
        }

        return anim;
    }

    /// <summary>
    /// The animation period from the 1-100 speed dial: slow and calm at the bottom,
    /// a fast strobe at the top. A pulse's full breathe is twice this, as it reverses.
    /// </summary>
    private static TimeSpan PeriodFor(int speed)
    {
        var t = Math.Clamp(speed, 1, 100) / 100.0;
        return TimeSpan.FromMilliseconds(1700 - t * (1700 - 350));
    }
}
