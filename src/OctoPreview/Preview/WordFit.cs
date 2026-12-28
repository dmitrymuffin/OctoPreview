using System;

namespace OctoPreview.Preview;

/// <summary>
/// How large the words of the notifications can be on a tile, and how many of
/// them get a line. Pure arithmetic, so the rule - everything fits, nothing is
/// smaller than a word, the rest is counted - is pinned by numbers rather than
/// by looking at a tile.
/// </summary>
public readonly record struct WordFit(double Size, int Lines, double Wide, double Foot)
{
    /// <summary>The gap between the picture's edge and the column, left and top.</summary>
    public const double Left = 5, Top = 4;

    /// <summary>Nothing smaller than this is a word; past it, the column is cut short instead.</summary>
    public const double Smallest = 9;

    /// <summary>A line's height against its letters.</summary>
    public const double Pitch = 1.15;

    /// <summary>The gap kept between the column and the readings in the corner.</summary>
    private const double Gap = 8;

    /// <param name="width">The picture's width.</param>
    /// <param name="height">The picture's height.</param>
    /// <param name="footTaken">What the meter and the system's name take along the foot.</param>
    /// <param name="cornerTaken">How wide the readings in the corner are; zero for none.</param>
    /// <param name="lines">How many words want a line.</param>
    /// <param name="scale">The rule's own size, 1 for as designed.</param>
    /// <param name="widthPerUnit">The widest of the first N lines, per unit of letter size.</param>
    public static WordFit For(double width, double height, double footTaken, double cornerTaken,
                              int lines, double scale, Func<int, double> widthPerUnit)
    {
        var foot = footTaken + 4;
        var high = Math.Max(Smallest * Pitch, height - Top - foot);
        var wide = Math.Max(30, width - Left - (cornerTaken > 0 ? cornerTaken + Gap : Left));

        // As many as fit at the smallest size; the last of them counts the rest.
        var most = Math.Max(1, (int)(high / (Smallest * Pitch)));
        var shown = Math.Min(lines, most);

        var byHeight = high / (shown * Pitch);
        var byWidth = wide / Math.Max(0.1, widthPerUnit(shown));
        var ceiling = height / 3 * scale;

        var size = Math.Max(Smallest, Math.Min(ceiling, Math.Min(byHeight, byWidth)));
        return new WordFit(Math.Floor(size * 2) / 2, shown, wide, foot);
    }
}
