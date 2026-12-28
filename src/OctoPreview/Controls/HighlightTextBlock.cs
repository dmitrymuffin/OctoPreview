using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace OctoPreview.Controls;

/// <summary>
/// A TextBlock that paints the searched-for words inside the line, the way an
/// editor paints find-in-file hits.
/// </summary>
public sealed class HighlightTextBlock : TextBlock
{
    private static readonly Brush Marker = Build();

    private static Brush Build()
    {
        var b = new SolidColorBrush(Color.FromArgb(70, 210, 154, 98));
        b.Freeze();
        return b;
    }

    // The sender's name, in front of what they said. A colour of its own so the
    // eye splits "who" from "what" without a column stealing width from every
    // combat line that has no sender at all.
    private static readonly Brush SpeakerInk = FreezeInk();

    private static Brush FreezeInk()
    {
        var b = new SolidColorBrush(Color.FromRgb(150, 173, 158));
        b.Freeze();
        return b;
    }

    public static readonly DependencyProperty SpeakerProperty = DependencyProperty.Register(
        nameof(Speaker), typeof(string), typeof(HighlightTextBlock),
        new PropertyMetadata("", (d, _) => ((HighlightTextBlock)d).Rebuild()));

    public string Speaker
    {
        get => (string)GetValue(SpeakerProperty);
        set => SetValue(SpeakerProperty, value);
    }

    public static readonly DependencyProperty SourceTextProperty = DependencyProperty.Register(
        nameof(SourceText), typeof(string), typeof(HighlightTextBlock),
        new PropertyMetadata("", (d, _) => ((HighlightTextBlock)d).Rebuild()));

    public static readonly DependencyProperty TermsProperty = DependencyProperty.Register(
        nameof(Terms), typeof(string[]), typeof(HighlightTextBlock),
        new PropertyMetadata(Array.Empty<string>(), (d, _) => ((HighlightTextBlock)d).Rebuild()));

    public string SourceText
    {
        get => (string)GetValue(SourceTextProperty);
        set => SetValue(SourceTextProperty, value);
    }

    public string[] Terms
    {
        get => (string[])GetValue(TermsProperty);
        set => SetValue(TermsProperty, value);
    }

    private void Rebuild()
    {
        Inlines.Clear();

        var speaker = Speaker;
        if (!string.IsNullOrEmpty(speaker))
            Inlines.Add(new Run(speaker + "  ") { Foreground = SpeakerInk });

        var text = SourceText ?? "";
        var terms = Terms;

        if (terms is null || terms.Length == 0 || text.Length == 0)
        {
            Inlines.Add(new Run(text));
            return;
        }

        int cursor = 0;
        while (cursor < text.Length)
        {
            var bestAt = -1;
            var bestLength = 0;

            foreach (var term in terms)
            {
                if (term.Length == 0) continue;
                var at = text.IndexOf(term, cursor, StringComparison.OrdinalIgnoreCase);
                if (at < 0) continue;
                if (bestAt < 0 || at < bestAt) { bestAt = at; bestLength = term.Length; }
            }

            if (bestAt < 0)
            {
                Inlines.Add(new Run(text[cursor..]));
                return;
            }

            if (bestAt > cursor) Inlines.Add(new Run(text[cursor..bestAt]));
            Inlines.Add(new Run(text.Substring(bestAt, bestLength)) { Background = Marker });
            cursor = bestAt + bestLength;
        }
    }
}
