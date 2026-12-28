using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace OctoPreview.Controls;

/// <summary>
/// A strip with our crab walking along it, to and fro: legs going, a stop at
/// each end with a snap of the claws, then back. For the update screen, while
/// the player chooses - the owner's crab, there for company and nothing else.
///
/// The same drawing as the backdrop's (<see cref="CrabSprite"/>), one dot to a
/// pixel of a small bitmap stretched without smoothing, the way the backdrop
/// draws its dots. The clock runs only while the strip is on screen, eight
/// small steps a second; off screen, closed or with Windows' animations
/// turned off (<see cref="Shell.Motion"/>) it stands still and costs nothing.
/// </summary>
internal sealed class CrabStrip : Image
{
    /// <summary>One dot, in the window's units.</summary>
    public const double Dot = 3;

    private const int Rows = CrabSprite.Height;

    /// <summary>A step every this long: a dot sideways, so a stroll rather than a scuttle.</summary>
    private static readonly TimeSpan StepEvery = TimeSpan.FromMilliseconds(125);

    /// <summary>Steps it stands at an end, snapping its claws, before it turns.</summary>
    internal const int RestSteps = 12;

    private readonly int _cols;
    private readonly byte[] _pix;
    private readonly int[] _own;
    private readonly uint[] _colours;
    private readonly WriteableBitmap _bitmap;
    private readonly DispatcherTimer _clock;

    private int _legs, _claws, _rest, _strides;

    public CrabStrip(double width)
    {
        _cols = Math.Max(CrabSprite.Width + 2, (int)(width / Dot));
        var n = _cols * Rows;
        _pix = new byte[n];
        _own = new int[n];
        _colours = new uint[n];
        _bitmap = new WriteableBitmap(_cols, Rows, 96, 96, PixelFormats.Pbgra32, null);

        Source = _bitmap;
        Stretch = Stretch.Fill;
        Width = _cols * Dot;
        Height = Rows * Dot;
        HorizontalAlignment = HorizontalAlignment.Left;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
        SnapsToDevicePixels = true;

        // Starts a third of the way along, heading right.
        X = (_cols - CrabSprite.Width) / 3;

        _clock = new DispatcherTimer(DispatcherPriority.Background) { Interval = StepEvery };
        _clock.Tick += (_, _) => Step();
        IsVisibleChanged += (_, _) => Walk(IsVisible);
        Unloaded += (_, _) => Stop();

        Paint();
    }

    /// <summary>Where it is: its left edge, in dots from the strip's.</summary>
    public int X { get; private set; }

    /// <summary>+1 walking right, -1 walking left.</summary>
    public int Heading { get; private set; } = 1;

    /// <summary>The clock is running.</summary>
    public bool Walking => _clock.IsEnabled;

    /// <summary>How far it can go: the strip less the crab.</summary>
    private int Far => _cols - CrabSprite.Width;

    private void Walk(bool on)
    {
        if (on && Shell.Motion) _clock.Start();
        else _clock.Stop();
    }

    /// <summary>Stands it still for good: the screen is closing.</summary>
    public void Stop() => _clock.Stop();

    /// <summary>One step: a dot sideways, or a moment of the rest at an end.</summary>
    internal void Step()
    {
        if (_rest > 0)
        {
            _rest--;
            _claws = _rest / 3 % 2;
            if (_rest == 0)
            {
                Heading = -Heading;
                _claws = 0;
            }
        }
        else if (X + Heading < 0 || X + Heading > Far)
        {
            _rest = RestSteps;
            _legs = 0;
        }
        else
        {
            X += Heading;
            _strides++;
            _legs = _strides / 2 % 2;
        }
        Paint();
    }

    private void Paint()
    {
        Array.Clear(_pix);
        CrabSprite.Paint(_pix, _own, 1, _cols, Rows, X, 0, 1, _legs, _claws);
        for (var i = 0; i < _pix.Length; i++)
        {
            var (r, g, b) = _pix[i] switch
            {
                CrabSprite.Dark => CrabSprite.DarkRgb,
                CrabSprite.Shell => CrabSprite.ShellRgb,
                CrabSprite.Light => CrabSprite.LightRgb,
                _ => (-1d, 0d, 0d),
            };
            _colours[i] = r < 0 ? 0 : 0xFF000000u | (uint)r << 16 | (uint)g << 8 | (uint)b;
        }
        _bitmap.WritePixels(new Int32Rect(0, 0, _cols, Rows), _colours, _cols * 4, 0);
    }
}
