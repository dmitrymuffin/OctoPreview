using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using OctoPreview.Alerts;
using OctoPreview.Config;
using OctoPreview.Localization;
using OctoPreview.Preview;

namespace OctoPreview.Controls;

/// <summary>
/// What a rule looks like, shown beside its settings: a stand-in preview with
/// the tint, the word and the name bar the rule would put on a real one, and a
/// line of a compact list under it. It plays the notification over and over -
/// lit for the rule's duration, then a short rest - so a blink or a pulse is
/// seen moving rather than described in milliseconds.
///
/// Drawn by the same rules as the previews themselves: the same beat, the same
/// sixteen steps of tint, the same word fitting. Only the picture is a
/// stand-in; nothing here touches a client.
/// </summary>
public sealed class AlertPreview : StackPanel
{
    public const double PictureWidth = 208, PictureHeight = 130;

    /// <summary>The pause between two plays, so the start of one is seen as a start.</summary>
    private static readonly TimeSpan Rest = TimeSpan.FromMilliseconds(900);

    /// <summary>How long "while it lasts" plays here: there are no lines arriving to hold it.</summary>
    private static readonly TimeSpan Lasting = TimeSpan.FromSeconds(3);

    private static readonly Color Plate = Color.FromRgb(29, 32, 38);

    private readonly Border _wash = new();
    private readonly StackPanel _words = new();
    private readonly Border _captionAlert = new() { Padding = new Thickness(14, 0, 6, 0), HorizontalAlignment = HorizontalAlignment.Right };
    private readonly TextBlock _captionWord = new() { Foreground = Brushes.White, FontSize = 10.5, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _row = new() { CornerRadius = new CornerRadius(4), Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock _rowWord = new() { FontSize = 11, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(50) };

    private AlertLook _look = new();
    private Color _colour = Colors.OrangeRed;
    private string _label = "";
    private DateTime _start = DateTime.Now;
    private byte _lastAlpha = 1;

    public AlertPreview(string pilot)
    {
        Width = PictureWidth;
        HorizontalAlignment = HorizontalAlignment.Left;

        // The picture: a dark plate with a hint of space in it - enough to see a
        // tint land on something, not enough to pass for a client.
        var sky = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        sky.GradientStops.Add(new GradientStop(Color.FromRgb(18, 24, 34), 0));
        sky.GradientStops.Add(new GradientStop(Color.FromRgb(30, 38, 52), 0.55));
        sky.GradientStops.Add(new GradientStop(Color.FromRgb(16, 18, 26), 1));
        sky.Freeze();

        var picture = new Grid { Height = PictureHeight - 18, Background = sky, ClipToBounds = true };
        picture.Children.Add(_wash);
        _words.Margin = new Thickness(WordFit.Left, WordFit.Top, 0, 0);
        picture.Children.Add(_words);

        // The name bar, with the rule's word on its right as the previews have it.
        var name = new TextBlock
        {
            Text = pilot,
            Foreground = Brushes.Gainsboro,
            FontSize = 11,
            Margin = new Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        _captionAlert.Child = _captionWord;
        var bar = new Grid { Height = 18, Background = new SolidColorBrush(Plate) };
        bar.Children.Add(name);
        bar.Children.Add(_captionAlert);

        // Each of the two named over it: a tile as the previews show it, and a
        // line of the compact list.
        Children.Add(Caption(L.T("AlertPreviewTile"), 0));

        var tile = new StackPanel();
        tile.Children.Add(picture);
        tile.Children.Add(bar);
        Children.Add(new Border
        {
            Child = tile,
            BorderBrush = Ui.CardEdge,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3),
            ClipToBounds = true,
        });

        // A line of a compact list: the same pilot, lit the way the list lights it.
        var line = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_rowWord, Dock.Right);
        line.Children.Add(_rowWord);
        line.Children.Add(new TextBlock { Text = pilot, Foreground = Brushes.Gainsboro, FontSize = 11, VerticalAlignment = VerticalAlignment.Center });
        _row.Child = line;
        _row.Margin = new Thickness(0);
        Children.Add(Caption(L.T("AlertPreviewRow"), Ui.Gap3));
        Children.Add(_row);

        _tick.Tick += (_, _) => Draw(DateTime.Now);
        // Only while it can be seen. Loaded and Unloaded alone left it drawing
        // twenty times a second with the window in the tray or its block folded.
        void Gate() { if (IsLoaded && IsVisible) _tick.Start(); else _tick.Stop(); }
        Loaded += (_, _) => Gate();
        Unloaded += (_, _) => _tick.Stop();
        IsVisibleChanged += (_, _) => Gate();
    }

    private static TextBlock Caption(string text, double top) => new()
    {
        Text = text,
        Foreground = Ui.Sub,
        FontSize = Ui.CaptionSize,
        Margin = new Thickness(0, top, 0, Ui.Gap1),
    };

    /// <summary>Plays this look from its start: a changed setting is seen from the beginning.</summary>
    public void Show(AlertLook look, Color colour, string label)
    {
        _look = look;
        _colour = colour;
        _label = label;
        _start = DateTime.Now;
        _lastAlpha = 1;
        LayoutWords();
        Draw(_start);
    }

    private TimeSpan Lit => _look.WhileItLasts ? Lasting : TimeSpan.FromMilliseconds(Math.Max(500, _look.DurationMs));

    private void Draw(DateTime now)
    {
        var cycle = Lit + Rest;
        var into = TimeSpan.FromTicks((now - _start).Ticks % cycle.Ticks);
        var on = into < Lit;
        var phase = on ? EffectTrack.Phase(_look, now) : 0;

        // Sixteen steps of tint, as on the previews.
        var strength = _look.Fill ? _look.FillStrength / 100.0 * phase : 0;
        var alpha = (byte)(Math.Round(Math.Clamp(strength, 0, 1) * 16) / 16 * 255);
        if (alpha != _lastAlpha)
        {
            _lastAlpha = alpha;
            _wash.Background = new SolidColorBrush(Color.FromArgb(alpha, _colour.R, _colour.G, _colour.B));
        }

        _words.Visibility = on && _look.Overlay && Word.Length > 0 ? Visibility.Visible : Visibility.Hidden;

        var captioned = on && _look.Caption && _label.Length > 0;
        _captionAlert.Visibility = captioned ? Visibility.Visible : Visibility.Hidden;

        // The list line wears the colour for as long as it is on and says the word.
        var listed = on && _look.Row;
        // ...at the strength the real line has: the blink scaled into the bar's own alpha.
        _row.Background = listed
            ? new SolidColorBrush(Color.FromArgb((byte)(Preview.CompactList.AlertFill * Math.Clamp(phase, 0, 1)), _colour.R, _colour.G, _colour.B))
            : Ui.RowFill;
        _rowWord.Text = listed ? _label : "";
    }

    /// <summary>The word on the picture: the rule's own, or the event's.</summary>
    private string Word => _look.OverlayText.Length > 0 ? _look.OverlayText : _label;

    private void LayoutWords()
    {
        _words.Children.Clear();

        var solid = Color.FromArgb(245, (byte)(_colour.R * 0.7), (byte)(_colour.G * 0.7), (byte)(_colour.B * 0.7));
        var plate = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        plate.GradientStops.Add(new GradientStop(Color.FromArgb(0, solid.R, solid.G, solid.B), 0));
        plate.GradientStops.Add(new GradientStop(solid, 0.28));
        plate.GradientStops.Add(new GradientStop(solid, 1));
        _captionAlert.Background = plate;
        _captionWord.Text = _label;
        _rowWord.Foreground = Brushes.White;

        var word = Word;
        if (word.Length == 0) return;

        var height = PictureHeight - 18;
        var fit = WordFit.For(PictureWidth, height, footTaken: 0, cornerTaken: 0, lines: 1,
                              scale: Math.Clamp(_look.WordScale, 25, 300) / 100.0,
                              widthPerUnit: _ => PerUnit(word));
        var size = fit.Size;

        _words.VerticalAlignment = _look.WordAt switch
        {
            AlertLook.WordPlace.Top    => VerticalAlignment.Top,
            AlertLook.WordPlace.Bottom => VerticalAlignment.Bottom,
            _                          => VerticalAlignment.Center,
        };
        _words.Margin = new Thickness(WordFit.Left, WordFit.Top, 0, fit.Foot);

        var ink = _look.WordColour.Length > 0 && ColourText.Parse(_look.WordColour) is { } chosen ? chosen : Colors.White;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Height = size * WordFit.Pitch };
        row.Children.Add(new System.Windows.Shapes.Rectangle
        {
            Width = Math.Max(2, size * 0.14),
            Height = size * 0.9,
            Fill = new SolidColorBrush(_colour),
            Margin = new Thickness(0, 0, size * 0.28, 0),
            VerticalAlignment = VerticalAlignment.Center,
        });
        row.Children.Add(new TextBlock
        {
            Text = word,
            FontSize = size,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(ink),
            VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = Math.Max(10, fit.Wide - size * 0.42),
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        _words.Children.Add(row);
    }

    /// <summary>How wide the word and its bar are, per unit of letter size.</summary>
    private double PerUnit(string word)
    {
        var text = new FormattedText(word, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(TextElement.GetFontFamily(this), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), 100, Brushes.White,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);
        return text.WidthIncludingTrailingWhitespace / 100 + 0.42;
    }
}
