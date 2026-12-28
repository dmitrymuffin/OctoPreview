using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OctoPreview.Config;

namespace OctoPreview.Controls;

/// <summary>
/// The window's backdrop: a swarm of tentacles coming in from beyond the top
/// right corner, drawn the way ANSI art draws - half blocks, two dots to a
/// character cell, a dozen inks.
///
/// Arms the old way: each is a line whose bend is a formula of where along it
/// you are and what time it is, integrated step by step - no physics, nothing
/// remembered between frames. Octopus, not hose: a bend rolls from the root to
/// the tip, the tip curls and lets go, the arm reaches out and draws back. Four
/// layers: a murk of small dark arms, a far layer, a middle and a near one,
/// thicker, brighter and with suckers the nearer they are.
///
/// The dots are a bitmap the size of the character grid, stretched without
/// smoothing - the same blocks on screen, without setting a glyph for each.
/// A few milliseconds a frame on a full HD window, ten frames a
/// second, and none at all while the window is not in front: the player is in
/// EVE then, and the swarm waits. Still, it draws one frame and stops; off, it
/// draws nothing.
///
/// It keeps out of the way of the work: strongest in the corner it comes from
/// and faded towards the middle, and while the player clicks and types it
/// nearly stops and dims, waking again after a quiet spell.
///
/// Once in an hour of it moving - or on every fifteenth click on the bare
/// background - a crab scuttles in at the lower left, an arm shoots down for it
/// and yanks it off through the swarm. Worked out in dist/mockups/tentacles.html.
/// </summary>
public sealed class Kraken : Border
{
    // One dot: half a cell of 10 px Consolas. The numbers below are the ones
    // the owner settled on in the mock: twenty arms, slow, ten frames a second.
    private const double Pw = 5.5, Ph = 6;
    private const int Count = 20;
    private const double Thick = 62;
    private const double Strength = 0.24;          // muted: a backdrop, not a poster - and a tester found 34% pulling the eye

    // Full at the top right corner the swarm comes from, fading towards the
    // middle and the lower left, where the work is: this much of it is left there.
    private const double FarKeeps = 0.45;

    // Settled while the player works: a click, a key or the wheel and within a
    // second it nearly stops and dims; fifteen seconds of nothing and it wakes.
    private static readonly TimeSpan WorkLingers = TimeSpan.FromSeconds(15);
    private const double SettledPace = 0.15, SettledDim = 0.6;
    private const double Pace = 0.1;              // the swarm's clock against the wall clock
    private static readonly TimeSpan FrameTime = TimeSpan.FromMilliseconds(100);

    // The window under it, and what the glass does to it (see Glass): blurred by
    // about two dots, drained to under half its colour, dimmed, and tinted.
    private static readonly (double R, double G, double B) Under = (21, 23, 27);
    private static readonly (double R, double G, double B, double A) Tint = (18, 20, 25, 0.52);
    private const int FrostRadius = 2;
    private const double FrostSaturation = 0.45, FrostBrightness = 0.62;

    /// <summary>
    /// An hour of the swarm moving between two crabs - an hour of this window in
    /// front, which is days of play. Seven was a crab nobody would ever see.
    /// </summary>
    public const double CrabEvery = 3600;

    private const double LX = -0.5, LY = -0.85;  // the light: from the upper left

    // Inks: 1 shade, 2 half light, 3 light, 4 shine, 5 sucker rim, 6 sucker cup,
    // 7 8 9 the murk's shade, light and suckers, 10 11 12 the crab's dark, shell and light.
    private static readonly (double R, double G, double B, double A)[] InkColours = MakeInkColours(150, 52, 62);

    private sealed class Arm
    {
        public int Z;
        public double Q, F, X, Y, A, Len, W, B, Reach;
        public Prey? Prey;
    }

    private sealed class Prey { public double X, Y, R; }

    private sealed class Crab { public double Age, X, Y, P, Tug; public int Legs, Claws; }

    private readonly Image _image = new() { Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };

    /// <summary>
    /// The crab and the arm dragging it, over the page rather than under the
    /// glass: with the menu and the pilot list on panes, its whole way lay
    /// behind them, frosted out of sight. Six seconds once in a long while, and
    /// clicks go straight through it. The window puts it over its content.
    /// </summary>
    public Image CrabLayer { get; } = new()
    {
        Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
        IsHitTestVisible = false, Visibility = Visibility.Collapsed,
    };
    private WriteableBitmap? _crabBitmap;
    private byte[] _crabPix = Array.Empty<byte>();
    private int[] _crabOwn = Array.Empty<int>();
    private uint[] _crabColours = Array.Empty<uint>();

    // Over the page it has to be seen without hiding it for long: the crab
    // nearly solid, the arm a little see-through.
    private const double CrabStrength = 0.9, GrabStrength = 0.75;
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Render) { Interval = FrameTime };
    private readonly AppConfig _config;
    private readonly Action _save;

    private int _cols, _prow, _frameNo;
    private double _w, _h;
    private byte[] _pix = Array.Empty<byte>(), _far = Array.Empty<byte>();
    private int[] _own = Array.Empty<int>(), _farOwn = Array.Empty<int>();
    private uint[] _colours = Array.Empty<uint>();
    private WriteableBitmap? _bitmap;
    private uint[] _frostPixels = Array.Empty<uint>();
    private float[] _fr = Array.Empty<float>(), _fg = Array.Empty<float>(), _fb = Array.Empty<float>(), _tmp = Array.Empty<float>();

    /// <summary>The swarm frosted, for the panes of glass to show the piece of it under them.</summary>
    public WriteableBitmap? Frost { get; private set; }
    private Arm[] _arms = Array.Empty<Arm>();
    private Crab? _crab;
    private Arm? _grab;

    private double _clock = 10;
    private double[] _fade = Array.Empty<double>();
    private double _calm, _dim = 1;
    private DateTime _lastWork = DateTime.MinValue;
    private DateTime _last;
    private double _unsaved;
    private Window? _window;
    private int _taps;

    public Kraken(AppConfig config, Action save)
    {
        _config = config;
        _save = save;

        // Hit-testable over the whole window, so a click on bare background lands here.
        Background = Brushes.Transparent;
        Child = _image;
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.NearestNeighbor);
        RenderOptions.SetBitmapScalingMode(CrabLayer, BitmapScalingMode.NearestNeighbor);

        _timer.Tick += (_, _) => Tick();
        Glass.Under(this);
        SizeChanged += (_, _) => { Resize(); DrawOnce(); };
        Loaded += (_, _) => Attach();
        Unloaded += (_, _) => Detach();
    }

    /// <summary>The player's pick changed; take it up at once.</summary>
    public void Refresh()
    {
        // Off, the swarm is hidden and the glass shows the bare window, frosted.
        _image.Visibility = _config.Backdrop == BackdropMode.Off ? Visibility.Collapsed : Visibility.Visible;
        if (_config.Backdrop == BackdropMode.Off) { Array.Clear(_pix); MakeFrost(); }

        // The crab lives only while the picture moves. Left in place when the
        // player picked a still one, it stood frozen over the page with its arm.
        if (_config.Backdrop != BackdropMode.Live) { _crab = null; _grab = null; CrabLayer.Visibility = Visibility.Collapsed; }
        DrawOnce();
        Gate();
    }

    /// <summary>Only while the swarm would move: live, Windows' animations on, the window up and in front.</summary>
    private bool Moving =>
        _config.Backdrop == BackdropMode.Live && Shell.Motion && _window is { IsActive: true, WindowState: not WindowState.Minimized, IsVisible: true };

    private void Attach()
    {
        _window = Window.GetWindow(this);
        if (_window is null) return;
        _window.Activated += OnWindowChanged;
        _window.Deactivated += OnWindowChanged;
        _window.StateChanged += OnWindowChanged;
        _window.IsVisibleChanged += OnWindowVisible;
        _window.PreviewMouseLeftButtonDown += OnClick;
        _window.PreviewMouseDown += OnWork;
        _window.PreviewKeyDown += OnWork;
        _window.PreviewMouseWheel += OnWork;
        Refresh();
    }

    private void Detach()
    {
        _timer.Stop();
        if (_window is null) return;
        _window.Activated -= OnWindowChanged;
        _window.Deactivated -= OnWindowChanged;
        _window.StateChanged -= OnWindowChanged;
        _window.IsVisibleChanged -= OnWindowVisible;
        _window.PreviewMouseLeftButtonDown -= OnClick;
        _window.PreviewMouseDown -= OnWork;
        _window.PreviewKeyDown -= OnWork;
        _window.PreviewMouseWheel -= OnWork;
        _window = null;
    }

    private void OnWindowChanged(object? sender, EventArgs e) => Gate();
    private void OnWork(object sender, InputEventArgs e) => _lastWork = DateTime.UtcNow;
    private void OnWindowVisible(object sender, DependencyPropertyChangedEventArgs e) => Gate();

    private void Gate()
    {
        if (Moving)
        {
            if (!_timer.IsEnabled) { _last = DateTime.UtcNow; _timer.Start(); }
        }
        else if (_timer.IsEnabled)
        {
            _timer.Stop();
            if (_unsaved > 0) { _unsaved = 0; _save(); }
        }
    }

    private void Tick()
    {
        var now = DateTime.UtcNow;
        var dt = Math.Min(0.2, (now - _last).TotalSeconds);
        _last = now;

        // Settling comes quickly, waking slowly.
        var goal = now - _lastWork < WorkLingers ? 1.0 : 0.0;
        _calm += (goal - _calm) * Math.Min(1, dt * (goal > _calm ? 3 : 0.5));
        _dim = 1 - (1 - SettledDim) * _calm;
        _clock += dt * Pace * (1 - (1 - SettledPace) * _calm);

        // The time counts only while it moves, and is kept across runs: an hour
        // of the window in front rarely fits in one sitting.
        _config.BackdropAwake += dt;
        _unsaved += dt;
        if (_crab is null && _config.BackdropAwake >= CrabEvery) StartCrab();
        if (_unsaved >= 600) { _unsaved = 0; _save(); }

        if (_crab is not null) StepCrab(dt);
        Draw();
    }

    private void DrawOnce()
    {
        if (_config.Backdrop == BackdropMode.Off || _cols == 0) return;
        Draw();
    }

    // ---- every fifteenth click on the bare background ----------------------

    /// <summary>
    /// An hour of it moving is still rare, so every fifteenth click on the bare
    /// background brings one too - any fifteen, as slow as they come; clicks
    /// while a crab is on screen do not count towards the next.
    /// </summary>
    public const int CrabClicks = 15;

    private void OnClick(object sender, MouseButtonEventArgs e)
    {
        if (Bare(e.OriginalSource as DependencyObject)) Tap();
    }

    /// <summary>One click on the bare background, counted; true when it brought the crab.</summary>
    internal bool Tap()
    {
        if (_config.Backdrop != BackdropMode.Live || !Shell.Motion || _crab is not null) return false;
        if (++_taps < CrabClicks) return false;
        _taps = 0;
        StartCrab();
        return _crab is not null;
    }

    internal bool CrabOnScreen => _crab is not null;

    /// <summary>
    /// Nothing else would take this click: no control, no text, no row on the
    /// way up - only the backdrop, a pane of glass or a layout box with nothing
    /// painted. The walk ends where the backdrop and the page meet: past it is
    /// the window's own frame, filled with the window colour, and stopping there
    /// had every click on an empty bit of a page counted as "not background".
    /// </summary>
    internal bool Bare(DependencyObject? hit)
    {
        var root = VisualTreeHelper.GetParent(this);
        for (var at = hit; at is not null; at = at is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
        {
            if (ReferenceEquals(at, this) || ReferenceEquals(at, root) || at is Window) return true;
            if (at is ButtonBase or TextBoxBase or Selector or RangeBase or Thumb or ScrollBar or TextBlock or PasswordBox) return false;
            var fill = at switch { Border b => b.Background, Panel p => p.Background, Control c => c.Background, _ => null };
            if (fill is SolidColorBrush { Color.A: > 0 }) return false;
        }
        return true;
    }

    // ---- the swarm ---------------------------------------------------------

    private void Resize()
    {
        _w = ActualWidth;
        _h = ActualHeight;
        if (_w < 1 || _h < 1) { _cols = 0; return; }

        _cols = (int)Math.Ceiling(_w / Pw);
        var rows = (int)Math.Ceiling(_h / (Ph * 2));
        _prow = rows * 2;
        var n = _cols * _prow;
        _pix = new byte[n]; _far = new byte[n];
        _own = new int[n]; _farOwn = new int[n];
        _colours = new uint[n];
        _fade = new double[n];
        for (var gy = 0; gy < _prow; gy++)
            for (var gx = 0; gx < _cols; gx++)
            {
                double x = (gx + 0.5) * Pw, y = (gy + 0.5) * Ph;
                var d = Math.Min(1, Math.Sqrt(((_w - x) / _w) * ((_w - x) / _w) + (y / _h) * (y / _h)) / 1.15);
                var e = Math.Clamp((d - 0.15) / 0.7, 0, 1);
                _fade[gy * _cols + gx] = 1 - (1 - FarKeeps) * e * e * (3 - 2 * e);
            }
        _bitmap = new WriteableBitmap(_cols, _prow, 96, 96, PixelFormats.Pbgra32, null);
        _image.Source = _bitmap;
        Frost = new WriteableBitmap(_cols, _prow, 96, 96, PixelFormats.Bgr32, null);
        _frostPixels = new uint[n];
        _fr = new float[n]; _fg = new float[n]; _fb = new float[n]; _tmp = new float[n];
        MakeFrost();
        Glass.Refrosted();
        _image.Width = _cols * Pw;
        _image.Height = _prow * Ph;
        _crabBitmap = new WriteableBitmap(_cols, _prow, 96, 96, PixelFormats.Pbgra32, null);
        _crabPix = new byte[n];
        _crabOwn = new int[n];
        _crabColours = new uint[n];
        CrabLayer.Source = _crabBitmap;
        CrabLayer.Width = _cols * Pw;
        CrabLayer.Height = _prow * Ph;
        CrabLayer.Visibility = Visibility.Collapsed;

        var diagonal = Math.Sqrt(_w * _w + _h * _h);
        var arms = new System.Collections.Generic.List<Arm>();

        // The murk behind them all: the same arms, only far off - smaller, darker,
        // moving just as the others do, suckers and all. Those rooted farther left
        // hang lower, those lower on the right reach farther left.
        for (var k = 0; k < Count * 1.5; k++)
        {
            var q = Math.Abs(Math.Sin(k * 78.233 + 1) * 43758.5453 % 1);
            var f = (k * 0.618 + 0.3) % 1;
            var top = f < 0.5;
            var at = top ? f / 0.5 : (f - 0.5) / 0.5;
            arms.Add(new Arm
            {
                Z = -1, Q = q, F = f,
                X = top ? _w * (1.15 - 1.3 * (1 - at)) : _w + 40,
                Y = top ? -40 : _h * 1.15 * at - 40,
                A = Math.Atan2(0.62, -0.78) + (top ? -(1 - at) * 0.7 : at * 0.5) + (q - 0.5) * 0.6,
                Len = diagonal * (0.7 + 0.4 * q),
                W = Thick * (0.22 + 0.18 * q), B = 0.8,
            });
        }

        // Far, middle and near, from beyond the top edge and the right one.
        for (var k = 0; k < Count * 2; k++)
        {
            var z = k < Count * 0.9 ? 0 : k < Count * 1.5 ? 1 : 2;
            var q = Math.Abs(Math.Sin(k * 12.9898) * 43758.5453 % 1);
            var f = k * 0.618 % 1;
            var top = f < 0.55;
            var at = top ? f / 0.55 : (f - 0.55) / 0.45;
            arms.Add(new Arm
            {
                Z = z, Q = q, F = f,
                X = top ? _w * (1.1 - 1.2 * (1 - at)) : _w + 60,
                Y = top ? -60 : _h * 1.1 * at - 40,
                A = Math.Atan2(0.62, -0.78) + (q - 0.5) * 0.9,
                Len = diagonal * (0.8 + 0.35 * q) * (0.85 + 0.1 * z),
                W = Thick * (0.5 + 0.28 * z) * (0.8 + 0.4 * q),
                B = z == 0 ? 0.42 : z == 1 ? 0.7 : 1,
            });
        }

        _arms = arms.ToArray();
        _frameNo = 0;
        _crab = null;
    }

    private static double Wrap(double v) => Math.Atan2(Math.Sin(v), Math.Cos(v));

    /// <summary>
    /// One arm into a dot buffer: the body lit as a tube, a shadow round it on
    /// what is behind, the suckers down the inside of its curl. Sent for
    /// something (Prey), it bends towards it more the nearer the tip, and near
    /// it turns round it - eased in, never faster than a body bends.
    /// </summary>
    private void DrawArm(Arm arm, int id, double t, byte[] P, int[] O)
    {
        var m = arm.Prey;
        var murk = arm.Z < 0;
        var T = t * (0.5 + 0.25 * Math.Max(0, arm.Z)) + arm.Q * 40;
        var n = m is not null ? 140 : arm.Z > 0 ? 80 : 50;
        var reach = m is not null ? arm.Reach : 0.76 + 0.24 * Math.Sin(T * 0.31 + arm.F * 9);
        var curl = (arm.Q > 0.5 ? 1 : -1) * (0.85 + 1.0 * Math.Sin(T * 0.23 + arm.Q * 7) + 0.3 * Math.Sin(T * 0.61 + arm.F * 4));
        var side = curl > 0 ? 1 : -1;
        var ds = arm.Len * reach / n;
        double coil = 0, x = arm.X, y = arm.Y, walked = 0;
        var a = arm.A + (m is not null ? 0.3 : 1) * (0.5 * Math.Sin(T * 0.17 + arm.F * 5) + 0.15 * Math.Sin(T * 0.43 + arm.Q * 3));

        for (var i = 0; i < n; i++)
        {
            var u = (double)i / n;
            // a bend rolling to the tip, a quicker one over it, the curl, and the tip feeling about
            var bend = (0.1 * Math.Sin(u * 6 - T * 0.9) * (0.4 + u) + 0.04 * Math.Sin(u * 11 - T * 1.4 + arm.Q * 9) * u
                        + curl * 0.16 * Math.Pow(u, 4) + 0.3 * Math.Sin(T * 1.7 + arm.Q * 5) * Math.Pow(u, 6)) * 46 / n;
            if (m is null) a += bend;
            else
            {
                var d = Math.Sqrt((m.X - x) * (m.X - x) + (m.Y - y) * (m.Y - y));
                var to = Math.Atan2(m.Y - y, m.X - x);
                var w = Math.Clamp((m.R * 2.2 - d) / (m.R * 1.2), 0, 1);
                var round = w * w * (3 - 2 * w);
                if (d < m.R * 1.05 && (coil += ds) > m.R * 3.6) break;
                var turn = Wrap(to + side * (Math.PI / 2 - 0.25) * round - a) * (0.04 + 0.3 * u * u + 0.35 * round);
                a += bend * 0.5 * (1 - round) + Math.Clamp(turn, -0.22, 0.22);
            }

            var step = ds * (1 - 0.35 * u * u);
            x += Math.Cos(a) * step; y += Math.Sin(a) * step; walked += step;
            var r = arm.W * (m is not null ? 0.22 + 0.78 * Math.Pow(1 - u, 1.5) : Math.Pow(1 - u, 1.5)) + Pw * 0.7;
            var lit = arm.B * (0.7 + 0.3 * (1 - u));
            double nx = -Math.Sin(a), ny = Math.Cos(a), nl = nx * LX + ny * LY, r2 = r * 1.3;
            int x0 = Math.Max(0, (int)((x - r2) / Pw)), x1 = Math.Min(_cols - 1, (int)((x + r2) / Pw));
            int y0 = Math.Max(0, (int)((y - r2) / Ph)), y1 = Math.Min(_prow - 1, (int)((y + r2) / Ph));
            for (var gy = y0; gy <= y1; gy++)
                for (var gx = x0; gx <= x1; gx++)
                {
                    double dx = (gx + 0.5) * Pw - x, dy = (gy + 0.5) * Ph - y, d2 = dx * dx + dy * dy;
                    var j = gy * _cols + gx;
                    if (d2 >= r * r)
                    {
                        // just outside: a farther arm in its shadow
                        if (d2 < r2 * r2 && O[j] > 0 && O[j] != id)
                        {
                            var p = P[j];
                            P[j] = (byte)(p > 9 ? 10 : p > 6 ? 7 : p > 1 ? 1 : p);
                        }
                        continue;
                    }
                    var k = (dx * nx + dy * ny) / r;
                    var rim = Math.Sqrt(Math.Max(0, 1 - k * k));
                    var v = lit * (0.3 * rim + 0.7 * Math.Max(0, rim * 0.45 + k * nl * 0.85 + 0.25));
                    // the ink: shade, half light, light - and the wet shine on the lit side
                    byte ink = v < 0.18 ? (byte)1 : v < 0.42 ? (byte)2 : (byte)3;
                    if (Math.Abs(k + nl * 0.5) < 0.12 && r > Pw * 2 && arm.Z > 0) ink = 4;
                    if (murk) ink = ink > 2 ? (byte)8 : (byte)7;
                    if (O[j] != id || ink > P[j]) { P[j] = ink; O[j] = id; }
                }

            // a sucker every body width or so: a pale rim round a dark cup
            if (arm.Z != 0 && walked > r * 1.1 && r > Pw * 1.2 && u < 0.94)
            {
                walked = 0;
                double sx = x + nx * side * r * 0.56, sy = y + ny * side * r * 0.56, sr = Math.Max(Pw * 1.1, r * 0.3);
                int hx0 = Math.Max(0, (int)((sx - sr) / Pw)), hx1 = Math.Min(_cols - 1, (int)((sx + sr) / Pw));
                int hy0 = Math.Max(0, (int)((sy - sr) / Ph)), hy1 = Math.Min(_prow - 1, (int)((sy + sr) / Ph));
                for (var gy = hy0; gy <= hy1; gy++)
                    for (var gx = hx0; gx <= hx1; gx++)
                    {
                        double dx = (gx + 0.5) * Pw - sx, dy = (gy + 0.5) * Ph - sy, e = (dx * dx + dy * dy) / (sr * sr);
                        var j = gy * _cols + gx;
                        if (e < 1 && O[j] == id) P[j] = murk ? (byte)9 : e < 0.3 && sr > Pw * 1.6 ? (byte)6 : (byte)5;
                    }
            }
        }
    }

    private void Draw()
    {
        if (_bitmap is null || _cols == 0) return;

        // The far layers are slow and dim: worked out every third frame, kept between.
        if (_frameNo++ % 3 == 0)
        {
            Array.Clear(_far);
            Array.Fill(_farOwn, -1);
            for (var i = 0; i < _arms.Length; i++)
                if (_arms[i].Z <= 0) DrawArm(_arms[i], i + 1, _clock, _far, _farOwn);
        }
        Array.Copy(_far, _pix, _pix.Length);
        Array.Copy(_farOwn, _own, _own.Length);
        for (var i = 0; i < _arms.Length; i++)
            if (_arms[i].Z > 0) DrawArm(_arms[i], i + 1, _clock, _pix, _own);
        DrawCrabLayer();

        for (var i = 0; i < _pix.Length; i++)
        {
            var (r, g, b, _) = InkColours[_pix[i]];
            var a = AlphaAt(i);
            _colours[i] = (uint)(255 * a + 0.5) << 24 | (uint)(r * a + 0.5) << 16 | (uint)(g * a + 0.5) << 8 | (uint)(b * a + 0.5);
        }
        _bitmap.WritePixels(new Int32Rect(0, 0, _cols, _prow), _colours, _cols * 4, 0);
        MakeFrost();
    }

    /// <summary>The crab and its arm on their own layer over the page; the layer put away when there is none.</summary>
    private void DrawCrabLayer()
    {
        if (_crabBitmap is null) return;
        if (_crab is null || _grab is null)
        {
            CrabLayer.Visibility = Visibility.Collapsed;
            return;
        }

        Array.Clear(_crabPix);
        Array.Fill(_crabOwn, -1);
        DrawCrab(_crabPix, _crabOwn, _arms.Length + 2);
        if (_grab.Reach > 0) DrawArm(_grab, _arms.Length + 1, _clock, _crabPix, _crabOwn);
        for (var i = 0; i < _crabPix.Length; i++)
        {
            var ink = _crabPix[i];
            if (ink == 0) { _crabColours[i] = 0; continue; }
            var (r, g, b, _) = InkColours[ink];
            var a = ink > 9 ? CrabStrength : GrabStrength;
            _crabColours[i] = (uint)(255 * a + 0.5) << 24 | (uint)(r * a + 0.5) << 16 | (uint)(g * a + 0.5) << 8 | (uint)(b * a + 0.5);
        }
        _crabBitmap.WritePixels(new Int32Rect(0, 0, _cols, _prow), _crabColours, _cols * 4, 0);
        CrabLayer.Visibility = Visibility.Visible;
    }

    /// <summary>A rectangle of the window in dots - the frosted copy's own pixels.</summary>
    public Rect ToDots(Rect area) => new(area.X / Pw, area.Y / Ph, area.Width / Pw, area.Height / Ph);

    /// <summary>
    /// The frosted copy: each dot as it shows over the window, blurred (a box
    /// twice over, which is near enough a gaussian), drained of colour, dimmed
    /// and tinted the way the glass is.
    /// </summary>
    private void MakeFrost()
    {
        if (Frost is null || _cols == 0) return;
        var n = _pix.Length;
        for (var i = 0; i < n; i++)
        {
            var (r, g, b, _) = InkColours[_pix[i]];
            var a = AlphaAt(i);
            _fr[i] = (float)(Under.R + (r - Under.R) * a);
            _fg[i] = (float)(Under.G + (g - Under.G) * a);
            _fb[i] = (float)(Under.B + (b - Under.B) * a);
        }
        foreach (var plane in new[] { _fr, _fg, _fb })
            for (var pass = 0; pass < 2; pass++) { BoxRows(plane, _tmp); BoxColumns(_tmp, plane); }

        for (var i = 0; i < n; i++)
        {
            double r = _fr[i], g = _fg[i], b = _fb[i];
            var grey = 0.2126 * r + 0.7152 * g + 0.0722 * b;
            r = (grey + (r - grey) * FrostSaturation) * FrostBrightness;
            g = (grey + (g - grey) * FrostSaturation) * FrostBrightness;
            b = (grey + (b - grey) * FrostSaturation) * FrostBrightness;
            r = r * (1 - Tint.A) + Tint.R * Tint.A;
            g = g * (1 - Tint.A) + Tint.G * Tint.A;
            b = b * (1 - Tint.A) + Tint.B * Tint.A;
            _frostPixels[i] = 0xFF000000u | (uint)Math.Clamp(r, 0, 255) << 16 | (uint)Math.Clamp(g, 0, 255) << 8 | (uint)Math.Clamp(b, 0, 255);
        }
        Frost.WritePixels(new Int32Rect(0, 0, _cols, _prow), _frostPixels, _cols * 4, 0);
    }

    // A box blur along the rows, then down the columns: a running sum, the edges held.
    private void BoxRows(float[] from, float[] to)
    {
        const int k = FrostRadius;
        for (var y = 0; y < _prow; y++)
        {
            var row = y * _cols;
            float sum = from[row] * (k + 1);
            for (var x = 1; x <= k; x++) sum += from[row + Math.Min(x, _cols - 1)];
            for (var x = 0; x < _cols; x++)
            {
                to[row + x] = sum / (2 * k + 1);
                sum += from[row + Math.Min(x + k + 1, _cols - 1)] - from[row + Math.Max(x - k, 0)];
            }
        }
    }

    private void BoxColumns(float[] from, float[] to)
    {
        const int k = FrostRadius;
        for (var x = 0; x < _cols; x++)
        {
            float sum = from[x] * (k + 1);
            for (var y = 1; y <= k; y++) sum += from[Math.Min(y, _prow - 1) * _cols + x];
            for (var y = 0; y < _prow; y++)
            {
                to[y * _cols + x] = sum / (2 * k + 1);
                sum += from[Math.Min(y + k + 1, _prow - 1) * _cols + x] - from[Math.Max(y - k, 0) * _cols + x];
            }
        }
    }

    /// <summary>The inks and how strongly each is laid on; the crab a little stronger than the swarm - it is rare, it should be seen.</summary>
    private static (double R, double G, double B, double A)[] MakeInkColours(double r, double g, double b)
    {
        (double, double, double)[] rgb =
        {
            (0, 0, 0), (r * 0.38, g * 0.38, b * 0.38), (r * 0.7, g * 0.7, b * 0.7), (r, g, b),
            (Math.Min(255, r * 1.12 + 25), Math.Min(255, g * 1.12 + 20), Math.Min(255, b * 1.12 + 20)),
            (r * 0.45 + 190 * 0.55, g * 0.45 + 172 * 0.55, b * 0.45 + 160 * 0.55), (r * 0.3, g * 0.3, b * 0.3),
            (r * 0.4, g * 0.4, b * 0.4), (r * 0.52, g * 0.52, b * 0.52), (r * 0.6, g * 0.6, b * 0.6),
            CrabSprite.DarkRgb, CrabSprite.ShellRgb, CrabSprite.LightRgb,
        };
        var inks = new (double, double, double, double)[rgb.Length];
        for (var i = 1; i < rgb.Length; i++)
        {
            var (cr, cg, cb) = rgb[i];
            inks[i] = (cr, cg, cb, i > 9 ? Math.Min(1, Strength * 1.8) : Strength);
        }
        return inks;
    }

    /// <summary>How strongly the dot at i is laid on: its ink, faded by where it is and dimmed while the player works. The crab is neither.</summary>
    private double AlphaAt(int i)
    {
        var ink = _pix[i];
        if (ink == 0) return 0;
        var a = InkColours[ink].A;
        return ink > 9 ? a : a * _fade[i] * _dim;
    }

    // ---- the crab ----------------------------------------------------------

    // The drawing itself - its frames and inks - is CrabSprite, shared with the update screen.

    private static int CrabScale => Math.Max(1, (int)Math.Round(140 / (CrabSprite.Width * Pw)));

    /// <summary>
    /// A crab scuttles in at the lower left, an arm shoots down for it, it
    /// raises its claws - and is yanked off, faster and faster, up through the
    /// swarm and out of the corner. Six seconds.
    /// </summary>
    private void StartCrab()
    {
        if (_cols == 0) return;
        _config.BackdropAwake = 0;
        _crab = new Crab { X = -90, Y = _h * 0.8 };
        _grab = new Arm { Z = 2, Q = 0.7, F = 0.3, B = 1, W = Thick * 1.05, X = _w + 50, Y = -50, Prey = new Prey() };
        if (Diagnostics.DevLog.Enabled) Diagnostics.DevLog.Note("kraken", "the crab");
    }

    private void StepCrab(double dt)
    {
        var c = _crab!;
        var grab = _grab!;
        double sx = _w * 0.2, sy = _h * 0.8;
        c.Age += dt;
        if (c.Age < 2.5)
        {
            var e = c.Age / 2.5;
            c.X = -90 + (sx + 90) * (1 - (1 - e) * (1 - e));
            c.Y = sy;
        }
        else if (c.Age > 3.2)
        {
            var e = (c.Age - 3.2) / 2.6;                       // a jerk, then away
            c.Tug = Math.Pow(Math.Sin((c.Age - 3.2) * 5), 2) * (1 - Math.Min(1, e)) * 0.7;
            c.P = e * e;
            if (c.P >= 1) { _crab = null; _grab = null; return; }
            double v = 1 - c.P, mx = _w * 0.5, my = _h * 0.5;  // up and to the right, in a curve
            c.X = v * v * sx + 2 * v * c.P * mx + c.P * c.P * (_w + 110);
            c.Y = v * v * sy + 2 * v * c.P * my + c.P * c.P * -110;
        }
        var still = c.Age >= 2.5 && c.Age <= 3.2;              // it stops to face the arm
        c.Legs = still ? 0 : (int)(c.Age * 12) & 1;
        c.Claws = c.Age > 2.5 ? (int)(c.Age * 6) & 1 : 0;

        var sc = CrabScale;
        var reach = Math.Clamp((c.Age - 1.6) / 1.6, 0, 1);
        grab.Reach = reach * reach * (3 - 2 * reach);
        grab.Prey!.X = c.X;
        grab.Prey.Y = c.Y - c.Tug * sc * Ph * 3 + sc * Ph;
        grab.Prey.R = 6.5 * sc * Pw;
        grab.A = Math.Atan2(grab.Prey.Y - grab.Y, grab.Prey.X - grab.X) + 0.35;
        var dist = Math.Sqrt((grab.Prey.X - grab.X) * (grab.Prey.X - grab.X) + (grab.Prey.Y - grab.Y) * (grab.Prey.Y - grab.Y));
        grab.Len = dist * 1.2 + 2 * Math.PI * grab.Prey.R * 0.9;
    }

    private void DrawCrab(byte[] P, int[] O, int id)
    {
        var c = _crab!;
        var sc = CrabScale;
        var jig = c.Age > 3.2 ? (c.Legs == 1 ? sc : -sc) : 0;  // it struggles
        var gx0 = (int)Math.Round(c.X / Pw) - 8 * sc + jig;
        var gy0 = (int)Math.Round((c.Y - c.Tug * sc * Ph * 3) / Ph) - 6 * sc;
        CrabSprite.Paint(P, O, id, _cols, _prow, gx0, gy0, sc, c.Legs, c.Claws);
    }
}
