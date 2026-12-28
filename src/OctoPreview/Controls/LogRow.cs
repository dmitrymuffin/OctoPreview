using System.Windows.Media;

namespace OctoPreview.Controls;

/// <summary>One row of the result list, built only when it scrolls into view.</summary>
public sealed class LogRow
{
    public required string Time { get; init; }

    /// <summary>The whole timestamp. What gets copied - "08-30" helps nobody in a
    /// chat window three days later.</summary>
    public required string Stamp { get; init; }
    public required string Character { get; init; }
    public required string System { get; init; }

    /// <summary>Who spoke, for a chat line. Empty on everything else - a combat
    /// line's actor is already inside its text, and a name in front of it would
    /// only read as noise.</summary>
    public required string Actor { get; init; }
    public required string Text { get; init; }
    public required Brush Accent { get; init; }
    public required string[] Terms { get; init; }
    public int Amount { get; init; }
}
