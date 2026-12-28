using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using OctoPreview.Logs.Query;

namespace OctoPreview.Controls;

/// <summary>
/// The search box, coloured the way an editor colours code.
///
/// A RichTextBox rather than a TextBox because WPF has no other way to paint parts
/// of a line differently while they are being typed. The cost is that every
/// keystroke rebuilds the paragraph, so the caret has to be measured before and
/// put back after - which is what most of this class is.
/// </summary>
public sealed class QueryBox : RichTextBox
{
    private static readonly Brush FieldBrush    = Ui.Frozen(Color.FromRgb(122, 172, 255));
    private static readonly Brush ValueBrush    = Ui.Frozen(Color.FromRgb(111, 209, 166));
    private static readonly Brush OperatorBrush = Ui.Frozen(Color.FromRgb(128, 138, 153));
    private static readonly Brush NegationBrush = Ui.Frozen(Color.FromRgb(226, 85, 78));
    private static readonly Brush TimeBrush     = Ui.Frozen(Color.FromRgb(201, 160, 255));
    private static readonly Brush BracketBrush  = Ui.Frozen(Color.FromRgb(184, 184, 184));
    private static readonly Brush PlainBrush    = Ui.Frozen(Color.FromRgb(230, 230, 230));
    private static readonly Brush UnknownBrush  = Ui.Frozen(Color.FromRgb(226, 85, 78));

    private bool _painting;

    /// <summary>Raised on every edit, with the plain text of the query.</summary>
    public event Action<string>? QueryChanged;

    /// <summary>Raised on Enter, for "search now" without waiting out the debounce.</summary>
    public event Action? Submitted;

    public QueryBox()
    {
        AcceptsReturn = false;
        AcceptsTab = false;
        VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden;

        Background = new SolidColorBrush(Color.FromRgb(32, 35, 41));
        BorderBrush = new SolidColorBrush(Color.FromArgb(120, 120, 128, 140));
        BorderThickness = new Thickness(1);
        Padding = new Thickness(8, 8, 8, 8);
        FontFamily = new FontFamily("Consolas, Cascadia Mono, Courier New");
        FontSize = Ui.BodySize;
        Foreground = PlainBrush;
        CaretBrush = Brushes.Gainsboro;
        SelectionBrush = Ui.Selection;

        Document.PageWidth = 4000;                 // never wrap: a query is one line
        Document.Blocks.Clear();
        Document.Blocks.Add(new Paragraph { Margin = new Thickness(0) });

        TextChanged += (_, _) => OnEdited();
        PreviewKeyDown += OnKey;
    }

    /// <summary>The query as plain text, with the paragraph's own break stripped.</summary>
    public string Query
    {
        get
        {
            var range = new TextRange(Document.ContentStart, Document.ContentEnd);
            return range.Text.Replace("\r", "").Replace("\n", "");
        }
        set
        {
            if (Query == value) return;
            _painting = true;
            try
            {
                Document.Blocks.Clear();
                Document.Blocks.Add(new Paragraph(new Run(value)) { Margin = new Thickness(0) });
            }
            finally { _painting = false; }

            Repaint();
            CaretPosition = Document.ContentEnd;
            QueryChanged?.Invoke(Query);
        }
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            Submitted?.Invoke();
            e.Handled = true;
        }
    }

    private void OnEdited()
    {
        if (_painting) return;
        Repaint();
        QueryChanged?.Invoke(Query);
    }

    /// <summary>
    /// Rebuilds the paragraph as coloured runs.
    ///
    /// The caret is measured as a character offset rather than kept as a
    /// TextPointer, because every pointer into the old document is dangling the
    /// moment the runs are replaced.
    /// </summary>
    private void Repaint()
    {
        var text = Query;
        var caret = OffsetOf(CaretPosition);

        _painting = true;
        try
        {
            var paragraph = new Paragraph { Margin = new Thickness(0) };
            int cursor = 0;

            foreach (var token in QueryLanguage.Tokenize(text))
            {
                if (token.Start > cursor)
                    paragraph.Inlines.Add(new Run(text[cursor..token.Start]) { Foreground = PlainBrush });

                var slice = text.Substring(token.Start, Math.Min(token.Length, text.Length - token.Start));
                var run = new Run(slice) { Foreground = BrushFor(token.Role) };
                if (token.Role == TokenRole.UnknownField) run.TextDecorations = TextDecorations.Underline;

                paragraph.Inlines.Add(run);
                cursor = token.Start + token.Length;
            }

            if (cursor < text.Length)
                paragraph.Inlines.Add(new Run(text[cursor..]) { Foreground = PlainBrush });

            Document.Blocks.Clear();
            Document.Blocks.Add(paragraph);
        }
        finally { _painting = false; }

        var restored = Document.ContentStart.GetPositionAtOffset(0, LogicalDirection.Forward);
        CaretPosition = PositionAt(caret) ?? restored ?? Document.ContentEnd;
    }

    private int OffsetOf(TextPointer pointer)
    {
        try { return new TextRange(Document.ContentStart, pointer).Text.Replace("\r", "").Replace("\n", "").Length; }
        catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); return 0; }
    }

    /// <summary>
    /// Walks forward counting only real characters. GetPositionAtOffset counts
    /// element edges too, so it lands in the wrong place once the paragraph holds
    /// more than one run - which is exactly what colouring produces.
    /// </summary>
    private TextPointer? PositionAt(int offset)
    {
        var pointer = Document.ContentStart;
        int seen = 0;

        while (pointer is not null)
        {
            if (pointer.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.Text)
            {
                var run = pointer.GetTextInRun(LogicalDirection.Forward);
                if (seen + run.Length >= offset)
                    return pointer.GetPositionAtOffset(offset - seen, LogicalDirection.Forward);
                seen += run.Length;
            }

            var next = pointer.GetNextContextPosition(LogicalDirection.Forward);
            if (next is null) return pointer;
            pointer = next;
        }
        return null;
    }

    private static Brush BrushFor(TokenRole role) => role switch
    {
        TokenRole.Field        => FieldBrush,
        TokenRole.Value        => ValueBrush,
        TokenRole.Operator     => OperatorBrush,
        TokenRole.Negation     => NegationBrush,
        TokenRole.Time         => TimeBrush,
        TokenRole.Bracket      => BracketBrush,
        TokenRole.UnknownField => UnknownBrush,
        _                      => PlainBrush,
    };
}
