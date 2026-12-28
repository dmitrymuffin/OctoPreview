namespace OctoPreview.Controls;

/// <summary>
/// Our crab, as dots: seventeen wide and twelve high, in three inks - dark,
/// shell and light - with two frames of the claws (open, shut) and two of the
/// legs. Painted into a dot buffer the way the backdrop paints its arms, each
/// dot <c>scale</c> by <c>scale</c>.
///
/// Two places use it: the backdrop (Kraken), where an arm comes down for it,
/// and the update screen (UpdateWindow), where it walks to and fro while the
/// player chooses. A crab walks sideways, so it has no front to turn round:
/// the same drawing goes either way.
/// </summary>
internal static class CrabSprite
{
    /// <summary>The inks it is painted in, as Kraken numbers them: dark, shell, light.</summary>
    public const byte Dark = 10, Shell = 11, Light = 12;

    /// <summary>Its size in dots before scaling.</summary>
    public const int Width = 17, Height = 12;

    /// <summary>The colours of <see cref="Dark"/>, <see cref="Shell"/> and <see cref="Light"/>.</summary>
    public static readonly (double R, double G, double B) DarkRgb = (78, 36, 26), ShellRgb = (168, 84, 52), LightRgb = (206, 142, 98);

    // Its two frames: S shell, L light, D dark. The claws open or shut, the legs one way or the other.
    private static readonly string[][] Claws =
    {
        new[] { ".LL...........LL.", "S..S.........S..S", "SS.S.........S.SS" },
        new[] { ".................", ".LL...........LL.", "SSSS.........SSSS" },
    };
    private static readonly string[] Body =
    {
        ".SSS..D...D..SSS.", "...S..S...S..S...", "....SSSSSSSSS....", "...SLLLLLLLLLS...",
        "..SSSSSSSSSSSSS..", "..SSSSSSSSSSSSS..", "...DSSSSSSSSSD...",
    };
    private static readonly string[][] Legs =
    {
        new[] { "..S.S.S...S.S.S..", ".S.S.S.....S.S.S." },
        new[] { "...S.S.S.S.S.S...", "..S.S.S...S.S.S.." },
    };

    /// <summary>
    /// Paints the crab with its top left dot at (<paramref name="gx0"/>, <paramref name="gy0"/>)
    /// into a buffer of <paramref name="cols"/> by <paramref name="rows"/> dots,
    /// marking each dot it covers as <paramref name="id"/>'s. What falls outside is left out.
    /// </summary>
    /// <param name="legs">Which frame of the legs: 0 or 1.</param>
    /// <param name="claws">Which frame of the claws: 0 open, 1 shut.</param>
    public static void Paint(byte[] P, int[] O, int id, int cols, int rows, int gx0, int gy0, int scale, int legs, int claws)
    {
        var lines = new System.Collections.Generic.List<string>(Claws[claws]);
        lines.AddRange(Body);
        lines.AddRange(Legs[legs]);
        for (var ry = 0; ry < lines.Count; ry++)
            for (var rx = 0; rx < Width; rx++)
            {
                byte ink = lines[ry][rx] switch { 'D' => Dark, 'S' => Shell, 'L' => Light, _ => 0 };
                if (ink == 0) continue;
                for (var dy = 0; dy < scale; dy++)
                    for (var dx = 0; dx < scale; dx++)
                    {
                        int gx = gx0 + rx * scale + dx, gy = gy0 + ry * scale + dy;
                        if (gx < 0 || gx >= cols || gy < 0 || gy >= rows) continue;
                        P[gy * cols + gx] = ink;
                        O[gy * cols + gx] = id;
                    }
            }
    }

    /// <summary>
    /// The crab as a picture, a dot to a pixel, on nothing: for a place that
    /// shows it standing still - the update button of the side menu. Shown
    /// larger with nearest-neighbour scaling, so the dots stay dots.
    /// </summary>
    /// <param name="claws">Which frame of the claws: 0 open, 1 shut.</param>
    public static System.Windows.Media.Imaging.BitmapSource Picture(int claws)
    {
        var lines = new System.Collections.Generic.List<string>(Claws[claws]);
        lines.AddRange(Body);
        lines.AddRange(Legs[0]);

        var pixels = new byte[Width * Height * 4];
        for (var y = 0; y < Height; y++)
            for (var x = 0; x < Width; x++)
            {
                var ink = lines[y][x] switch { 'D' => DarkRgb, 'S' => ShellRgb, 'L' => LightRgb, _ => (R: -1d, G: 0d, B: 0d) };
                if (ink.R < 0) continue;
                var at = (y * Width + x) * 4;
                pixels[at] = (byte)ink.B;
                pixels[at + 1] = (byte)ink.G;
                pixels[at + 2] = (byte)ink.R;
                pixels[at + 3] = 255;
            }

        var picture = System.Windows.Media.Imaging.BitmapSource.Create(Width, Height, 96, 96,
            System.Windows.Media.PixelFormats.Bgra32, null, pixels, Width * 4);
        picture.Freeze();
        return picture;
    }
}
