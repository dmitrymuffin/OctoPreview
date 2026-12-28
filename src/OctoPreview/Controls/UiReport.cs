using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using OctoPreview.Localization;

namespace OctoPreview.Controls;

/// <summary>
/// The parts a report is made of, in the window's own look: a tile with a
/// number, bars, a table, a chart over time. The log pages and the report
/// builder share them, so a number reads the same wherever it is shown.
/// </summary>
public static partial class Ui
{
    /// <summary>Incoming damage, in charts and bars: a cool blue against the accent of outgoing.</summary>
    public static readonly Brush Incoming = Frozen(Color.FromRgb(143, 163, 196));

    /// <summary>Mined ore and gas: a sea green, the one colour that is neither damage nor repair.</summary>
    public static readonly Brush Ore = Frozen(Color.FromRgb(143, 196, 182));

    /// <summary>A loss, a capsuleer, a fight: muted red, never the delete red.</summary>
    public static readonly Brush Loss = Frozen(Color.FromRgb(217, 101, 107));

    /// <summary>Held in place - a scram, a point: a burnt orange, apart from the accent's amber.</summary>
    public static readonly Brush Hold = Frozen(Color.FromRgb(214, 142, 96));

    /// <summary>Capacitor taken - neuts and nosferatus: a muted violet.</summary>
    public static readonly Brush Neut = Frozen(Color.FromRgb(164, 142, 208));

    /// <summary>A jam: a dusty pink, the last of the three EWAR colours.</summary>
    public static readonly Brush Jam = Frozen(Color.FromRgb(198, 134, 174));

    private static readonly Brush TileFill = Frozen(Color.FromArgb(12, 255, 255, 255));
    private static readonly Brush Track = Frozen(Color.FromArgb(14, 255, 255, 255));
    private static readonly Brush RuleLine = Frozen(Color.FromArgb(16, 255, 255, 255));

    // ---- numbers as a player reads them -----------------------------------------

    /// <summary>"1 412 300": the whole number, thin spaces between thousands.</summary>
    public static string Whole(double value) =>
        Math.Round(value).ToString("N0", CultureInfo.CurrentCulture).Replace(' ', ' ');

    /// <summary>"4,82 млн", "212 тыс.", "960": short enough for a tile.</summary>
    public static string Short(double value)
    {
        var abs = Math.Abs(value);
        // The unit is chosen by what the figure rounds to, so that 999 700 is
        // "1,00 млн" and not "1000 тыс.".
        if (abs >= 999.95e6) return (value / 1e9).ToString(abs >= 9.995e9 ? "0.0" : "0.00", CultureInfo.CurrentCulture) + " " + L.T("UnitBillion");
        if (abs >= 999.5e3) return (value / 1e6).ToString(abs >= 9.995e6 ? "0.0" : "0.00", CultureInfo.CurrentCulture) + " " + L.T("UnitMillion");
        if (abs >= 1e4) return (value / 1e3).ToString("0", CultureInfo.CurrentCulture) + " " + L.T("UnitThousand");
        return Whole(value);
    }

    /// <summary>"1 ч 52 мин", "27 мин", "40 с".</summary>
    public static string Length(TimeSpan span)
    {
        if (span.TotalHours >= 1) return L.T("LengthHoursMinutes", (int)span.TotalHours, span.Minutes);
        // Whole ones gone by, as the hours are: rounded, 59 min 40 s was "60 мин".
        if (span.TotalMinutes >= 1) return L.T("LengthMinutes", (int)span.TotalMinutes);
        return L.T("LengthSeconds", (int)span.TotalSeconds);
    }

    /// <summary>"4:10" - a short stretch inside a table.</summary>
    public static string Clock(TimeSpan span) =>
        span.TotalHours >= 1
            ? $"{(int)span.TotalHours}:{span.Minutes:00}:{span.Seconds:00}"
            : $"{(int)span.TotalMinutes}:{span.Seconds:00}";

    // ---- tiles ------------------------------------------------------------------------

    /// <summary>A number with its caption above and a line about it below: one of a block's totals.</summary>
    public static Border Stat(string caption, string number, string? unit = null, string? note = null, Brush? ink = null)
    {
        var value = new TextBlock { FontSize = TitleSize - 1, FontWeight = FontWeights.SemiBold, Foreground = ink ?? Ink, Margin = new Thickness(0, 2, 0, 0) };
        value.Inlines.Add(new System.Windows.Documents.Run(number));
        if (!string.IsNullOrEmpty(unit))
            value.Inlines.Add(new System.Windows.Documents.Run(" " + unit) { FontSize = CaptionSize, FontWeight = FontWeights.Normal, Foreground = Sub });

        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = caption, FontSize = CaptionSize - 1, Foreground = Sub, TextTrimming = TextTrimming.CharacterEllipsis });
        stack.Children.Add(value);
        if (!string.IsNullOrEmpty(note))
            stack.Children.Add(new TextBlock { Text = note, FontSize = CaptionSize - 1, Foreground = Faint, TextTrimming = TextTrimming.CharacterEllipsis });

        var tile = new Border
        {
            Child = stack,
            Background = TileFill,
            CornerRadius = new CornerRadius(RadiusBlock),
            Padding = new Thickness(Gap3, Gap2, Gap3, Gap2),
            Margin = new Thickness(0, 0, Gap2, Gap2),
        };
        AutomationProperties.SetName(tile, caption + ": " + number + (unit is null ? "" : " " + unit));
        return tile;
    }

    /// <summary>Tiles side by side, as many to a line as fit at their least width, the rest wrapping under.</summary>
    public static UIElement Stats(params UIElement[] tiles)
    {
        var grid = new UniformGrid { Rows = 1, Margin = new Thickness(0, 0, -Gap2, -Gap2) };
        foreach (var tile in tiles) grid.Children.Add(tile);
        grid.SizeChanged += (_, e) =>
        {
            // As many lines as it takes, and the tiles shared evenly between
            // them: seven in two lines are four and three, not six and one.
            var fit = Math.Max(1, (int)(e.NewSize.Width / 150));
            var rows = (int)Math.Ceiling(tiles.Length / (double)Math.Min(tiles.Length, fit));
            var columns = (int)Math.Ceiling(tiles.Length / (double)rows);
            if (grid.Columns != columns || grid.Rows != rows) { grid.Columns = columns; grid.Rows = rows; }
        };
        return grid;
    }

    // ---- bars ---------------------------------------------------------------------------

    /// <summary>
    /// Names and their shares as bars against the biggest: who was shot most,
    /// who shot us. The number stands at the end of each bar's line. Past
    /// <paramref name="most"/> the rest are one line, "N more", and that line
    /// is a press: it opens the whole list, and "show less" under it folds it
    /// back (owner, 28.12: a "more" that is only text is a dead end).
    /// </summary>
    public static UIElement Bars(IEnumerable<(string Name, double Amount, string Shown)> rows, Brush ink, int most = 6, string? restCaption = null,
                                 string lessCaption = "LogsLess")
    {
        var list = rows.ToList();
        var folds = list.Count > most && restCaption is not null;
        var host = new ContentControl { Focusable = false, IsTabStop = false };

        void Show(bool all)
        {
            var shown = (all || !folds ? list : list.Take(most)).ToList();
            var rest = folds && !all ? list.Skip(most).ToList() : null;
            if (rest is not null) shown.Add(("", rest.Sum(r => r.Amount), Whole(rest.Sum(r => r.Amount))));

            // The scale is the biggest single name in either state: opening the list moves no bar.
            var top = Math.Max(1, list.Count == 0 ? 1 : list.Max(r => r.Amount));
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star), MinWidth = 90 });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            for (var i = 0; i < shown.Count; i++)
            {
                var (name, amount, text) = shown[i];
                var isRest = rest is not null && i == shown.Count - 1;
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                FrameworkElement label = isRest
                    ? FoldPress(L.T(restCaption!, rest!.Count), "\uE70D", () => Show(true), "bars.more")
                    : new TextBlock { Text = name, Foreground = Ink, FontSize = CaptionSize, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
                label.Margin = new Thickness(0, 3, Gap2, 3);
                var bar = new Grid { Height = 8, VerticalAlignment = VerticalAlignment.Center };
                bar.Children.Add(new Border { Background = Track, CornerRadius = new CornerRadius(4) });
                var fill = new Border { Background = ink, CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Left, Opacity = isRest ? 0.45 : 1 };
                bar.Children.Add(fill);
                bar.SizeChanged += (_, e) => fill.Width = Math.Max(2, e.NewSize.Width * Math.Min(1, amount / top));
                var number = new TextBlock { Text = text, Foreground = Ink, FontSize = CaptionSize, Margin = new Thickness(Gap2, 3, 0, 3), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };

                Grid.SetRow(label, i); Grid.SetRow(bar, i); Grid.SetRow(number, i);
                Grid.SetColumn(bar, 1); Grid.SetColumn(number, 2);
                grid.Children.Add(label); grid.Children.Add(bar); grid.Children.Add(number);
            }

            if (folds && all)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var less = FoldPress(L.T(lessCaption), "\uE70E", () => Show(false), "bars.less");
                less.Margin = new Thickness(0, 3, Gap2, 3);
                Grid.SetRow(less, shown.Count);
                Grid.SetColumnSpan(less, 3);
                grid.Children.Add(less);
            }

            host.Content = grid;
        }

        Show(false);
        return host;
    }

    /// <summary>"12 more" with a chevron, in the accent: the press that opens or folds a long list.</summary>
    public static Button FoldPress(string text, string chevron, Action press, string id)
    {
        var face = new StackPanel { Orientation = Orientation.Horizontal };
        face.Children.Add(new TextBlock { Text = text, Foreground = Accent, FontSize = CaptionSize, VerticalAlignment = VerticalAlignment.Center });
        var mark = Glyph(chevron, 8, Accent);
        mark.Margin = new Thickness(5, 1, 0, 0);
        mark.VerticalAlignment = VerticalAlignment.Center;
        face.Children.Add(mark);
        var button = Bare(face, id, text);
        button.HorizontalAlignment = HorizontalAlignment.Left;
        button.VerticalAlignment = VerticalAlignment.Center;
        button.Click += (_, _) => press();
        return button;
    }

    // ---- tables ---------------------------------------------------------------------------

    /// <summary>A column of a table: its caption, and whether it holds numbers (right-aligned).</summary>
    public readonly record struct Column(string Caption, bool Number = true);

    /// <summary>A cell: its text, an ink when it is not the plain one, and a picture when it is not text.</summary>
    public sealed record Cell(string Text, Brush? Ink = null, UIElement? Picture = null)
    {
        public static implicit operator Cell(string text) => new(text);
    }

    /// <summary>
    /// A table in the window's look: faint captions over a hairline, rows a
    /// hairline apart, numbers on the right. <paramref name="pick"/> makes rows
    /// clickable.
    /// </summary>
    public static UIElement Table(IReadOnlyList<Column> columns, IEnumerable<Cell[]> rows, Action<int>? pick = null)
    {
        var grid = new Grid();
        for (var c = 0; c < columns.Count; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = c == 0 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto, MinWidth = c == 0 ? 120 : 0 });

        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var c = 0; c < columns.Count; c++)
        {
            var head = new TextBlock
            {
                Text = columns[c].Caption,
                Foreground = Sub,
                FontSize = CaptionSize - 1,
                Margin = new Thickness(c == 0 ? 0 : Gap3, 0, 0, Gap1),
                HorizontalAlignment = columns[c].Number ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            };
            Grid.SetColumn(head, c);
            grid.Children.Add(head);
        }
        var rule = new Border { Height = 1, Background = RuleLine, VerticalAlignment = VerticalAlignment.Bottom };
        Grid.SetColumnSpan(rule, columns.Count);
        grid.Children.Add(rule);

        var r = 0;
        foreach (var row in rows)
        {
            r++;
            var index = r - 1;
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var back = new Border { Background = Brushes.Transparent, BorderBrush = RuleLine, BorderThickness = new Thickness(0, 0, 0, 1) };
            Grid.SetRow(back, r);
            Grid.SetColumnSpan(back, columns.Count);
            grid.Children.Add(back);

            for (var c = 0; c < columns.Count && c < row.Length; c++)
            {
                var cell = row[c];
                FrameworkElement shown = cell.Picture as FrameworkElement ?? new TextBlock
                {
                    Text = cell.Text,
                    Foreground = cell.Ink ?? Ink,
                    FontSize = CaptionSize,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                };
                shown.Margin = new Thickness(c == 0 ? 0 : Gap3, 5, 0, 5);
                shown.VerticalAlignment = VerticalAlignment.Center;
                shown.HorizontalAlignment = columns[c].Number ? HorizontalAlignment.Right : HorizontalAlignment.Left;
                shown.IsHitTestVisible = false;
                Grid.SetRow(shown, r);
                Grid.SetColumn(shown, c);
                grid.Children.Add(shown);
            }

            if (pick is not null)
            {
                back.Cursor = System.Windows.Input.Cursors.Hand;
                back.MouseEnter += (_, _) => back.Background = RowHoverBrush;
                back.MouseLeave += (_, _) => back.Background = Brushes.Transparent;
                back.MouseLeftButtonUp += (_, _) => pick(index);
            }
        }

        return grid;
    }

    private static readonly Brush RowHoverBrush = Frozen(Color.FromArgb(14, 255, 255, 255));

    /// <summary>A pilot's face and name in one cell.</summary>
    public static UIElement NameWithFace(string name, string? under = null, Clients.Portraits? faces = null)
    {
        var (holder, picture, lamp) = PilotFace(name, Brushes.Transparent, 22);
        lamp.Visibility = Visibility.Collapsed;
        if (faces?.Want(name, image => Show(picture, image)) is { } kept) Show(picture, kept);

        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(Gap2, 0, 0, 0) };
        words.Children.Add(new TextBlock { Text = name, Foreground = Ink, FontSize = CaptionSize, TextTrimming = TextTrimming.CharacterEllipsis });
        if (!string.IsNullOrEmpty(under))
            words.Children.Add(new TextBlock { Text = under, Foreground = Faint, FontSize = CaptionSize - 1, TextTrimming = TextTrimming.CharacterEllipsis });

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(holder);
        row.Children.Add(words);
        return row;

        static void Show(System.Windows.Shapes.Ellipse e, ImageSource image)
        {
            e.Fill = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
            e.Visibility = Visibility.Visible;
        }
    }

    /// <summary>
    /// How a weapon's hits landed, best to worst, as one striped bar: Wrecks,
    /// Smashes, Penetrates, Hits, Glances Off, Grazes - from the accent at its
    /// brightest down to its darkest.
    /// </summary>
    public static UIElement Landing(IReadOnlyDictionary<string, int> qualities, double width = 220)
    {
        var order = new[] { "Wrecks", "Smashes", "Penetrates", "Hits", "Glances Off", "Grazes" };
        var total = Math.Max(1, qualities.Values.Sum());
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Height = 8, Width = width, ClipToBounds = true };
        for (var k = 0; k < order.Length; k++)
        {
            var n = qualities.TryGetValue(order[k], out var v) ? v : 0;
            if (n == 0) continue;
            var shade = 1.0 - k * 0.14;
            var c = AccentColour;
            bar.Children.Add(new Border
            {
                Width = width * n / total,
                Background = Frozen(Color.FromRgb((byte)(c.R * shade), (byte)(c.G * shade), (byte)(c.B * shade))),
            });
        }
        return new Border { Child = bar, CornerRadius = new CornerRadius(4), ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Left };
    }
}
