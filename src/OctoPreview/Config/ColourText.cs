using System.Windows.Media;

namespace OctoPreview.Config;

/// <summary>
/// A colour as the settings file writes it: "#AARRGGBB", or the empty string
/// for "none of my own - take it from whoever is above me".
/// </summary>
public static class ColourText
{
    /// <summary>The colour a setting names, or null when it names none. A bad string is treated as none.</summary>
    public static Color? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;

        try { return (Color)ColorConverter.ConvertFromString(text); }
        catch (System.Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); return null; }
    }

    /// <summary>The form a colour takes in the settings. Null - inherit - is the empty string.</summary>
    public static string Describe(Color? colour) =>
        colour is { } c ? $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}" : "";
}
