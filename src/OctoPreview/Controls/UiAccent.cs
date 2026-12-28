using System.Windows.Media;
using OctoPreview.Config;

namespace OctoPreview.Controls;

/// <summary>
/// The accent, the player's pick in the general settings: copper by default,
/// or dry rose, plum or bone. Each is one colour that reads both as text on
/// the glass and as a fill under dark ink - copper and dry rose were chosen
/// against the blood-red tentacles in dist/mockups/glass.html, plum and bone
/// offered beside them.
///
/// Taken up once, at start, before a single control is built: everything that
/// wears the accent - brushes, button faces, the chip and drop-down templates -
/// reads it from here. A new pick needs the restart the settings offer, the
/// same manners as the language.
/// </summary>
public static partial class Ui
{
    private sealed record AccentTones(Color Fill, Color Over, Color Down, Color Ink);

    private static AccentTones TonesOf(AccentChoice choice) => choice switch
    {
        AccentChoice.DryRose => new(Color.FromRgb(216, 167, 177), Color.FromRgb(228, 188, 196), Color.FromRgb(194, 144, 155), Color.FromRgb(43, 22, 27)),
        AccentChoice.Plum    => new(Color.FromRgb(169, 133, 178), Color.FromRgb(186, 154, 194), Color.FromRgb(148, 112, 158), Color.FromRgb(38, 22, 44)),
        AccentChoice.Bone    => new(Color.FromRgb(228, 211, 187), Color.FromRgb(238, 226, 208), Color.FromRgb(206, 188, 162), Color.FromRgb(42, 33, 24)),
        _                    => new(Color.FromRgb(210, 154, 98),  Color.FromRgb(224, 176, 128), Color.FromRgb(188, 134, 80),  Color.FromRgb(42, 22, 6)),
    };

    private static AccentTones _tones = TonesOf(AccentChoice.Copper);

    /// <summary>The accent under the pointer, a step lighter.</summary>
    public static Color AccentOver => _tones.Over;

    /// <summary>The accent pressed, a step darker.</summary>
    public static Color AccentDown => _tones.Down;

    /// <summary>Ink on the accent: a deep shade of its own hue.</summary>
    public static Color OnAccentColour => _tones.Ink;

    /// <summary>A wash of the accent at the given strength (0-255), frozen.</summary>
    public static Brush AccentTint(byte alpha) => Frozen(Color.FromArgb(alpha, AccentColour.R, AccentColour.G, AccentColour.B));

    /// <summary>A colour as XAML writes it, for the templates that are text.</summary>
    internal static string Hex(Color colour) => $"#{colour.R:X2}{colour.G:X2}{colour.B:X2}";

    /// <summary>Takes up the player's accent. Called once, before the window is built.</summary>
    public static void UseAccent(AccentChoice choice)
    {
        _tones = TonesOf(choice);
        AccentColour = _tones.Fill;
        Accent = Frozen(AccentColour);
        AccentWash = AccentTint(40);
        Selection = AccentTint(90);
        ChipLit = AccentTint(0x26);
    }
}
