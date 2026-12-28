using System.Linq;
using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace OctoPreview.Controls;

/// <summary>
/// The parts a list-board-settings page is made of.
///
/// The previews page settled what such a page looks like: a list down the left
/// with pinned rows above it, a board of cards in the middle, and on the right
/// the settings of whatever was clicked last. It drew those parts for itself.
/// These are the same parts with the same numbers, taken out so a second and a
/// third page can be built from them and come out looking like the first
/// rather than like a relative of it.
/// </summary>
public static partial class Ui
{
    // ---- the list on the left ------------------------------------------------

    /// <summary>
    /// One row of the list: a lamp, a name, a word or two after it, and the
    /// amber bar down its left edge while it is the one chosen.
    /// </summary>
    public sealed class ListRow
    {
        private readonly Border _bar;

        public Border Root { get; }
        public Ellipse? Lamp { get; }
        public TextBlock Name { get; }
        public TextBlock Meta { get; }

        /// <summary>The second line under the name, when the row has one.</summary>
        public TextBlock? Sub { get; }

        /// <summary>The pilot's face, when the row has one: initials until the portrait arrives.</summary>
        public Ellipse? Face { get; }

        /// <summary>What the row sits on when it is neither picked nor under the pointer.</summary>
        private readonly Brush _resting;
        private bool _chosen;

        internal ListRow(Border root, Border bar, Ellipse? lamp, TextBlock name, TextBlock meta, TextBlock? sub, Ellipse? face = null,
                         Brush? resting = null)
        {
            Root = root;
            _bar = bar;
            Lamp = lamp;
            Name = name;
            Meta = meta;
            Sub = sub;
            Face = face;
            _resting = resting ?? Brushes.Transparent;
            Root.Background = _resting;

            // Under the pointer it lightens: the one sign, before a click, that
            // a row is something to press. Rows had none, and testers read the
            // pinned ones as captions.
            Root.MouseEnter += (_, _) => { if (!_chosen) Root.Background = RowHover; };
            Root.MouseLeave += (_, _) => Root.Background = _chosen ? RowFill : _resting;
        }

        /// <summary>Puts the portrait over the initials.</summary>
        public void ShowFace(ImageSource picture)
        {
            if (Face is null) return;
            Face.Fill = new ImageBrush(picture) { Stretch = Stretch.UniformToFill };
            Face.Visibility = Visibility.Visible;
        }

        /// <summary>Lit when it is the row whose settings are open.</summary>
        public void Paint(bool chosen)
        {
            _chosen = chosen;
            Root.Background = chosen ? RowFill : Root.IsMouseOver ? RowHover : _resting;
            _bar.Background = chosen ? Accent : Brushes.Transparent;
        }
    }

    /// <summary>A row for one thing in the list - a pilot, a rule.</summary>
    /// <param name="lamp">The colour of its status dot.</param>
    /// <param name="trailing">Something at the far end of the row, after the meta text: a cross, say.</param>
    /// <param name="sub">A second, smaller line under the name - what the row is, in a few words.</param>
    /// <param name="subInk">Its colour; faint when not given.</param>
    /// <param name="face">Give the row a face - initials, and the portrait over them once <see cref="ListRow.ShowFace"/> has one - with the lamp as a dot on its corner.</param>
    public static ListRow ListItem(string name, Action pick, Brush lamp, string meta = "", UIElement? trailing = null, string? sub = null, Brush? subInk = null, bool face = false) =>
        BuildRow(name, pick, lamp, meta, trailing, sub, subInk, face);

    private static readonly Brush RowHover = Frozen(Color.FromRgb(42, 45, 52));

    /// <summary>
    /// A row with an icon in front of the name instead of a lamp - a rule and
    /// its module - and the second line under the name.
    /// </summary>
    public static ListRow IconItem(string name, Action pick, UIElement icon, string sub, UIElement? trailing = null) =>
        BuildRow(name, pick, lamp: null, meta: "", trailing, sub, subInk: null, face: false, leading: icon);

    /// <summary>The size of a face in a list row.</summary>
    public const double FaceSize = 26;

    /// <summary>
    /// The colours initials sit on: muted, so a list of them reads as people and
    /// not as a row of status lights. Picked by the name, so a pilot keeps theirs.
    /// </summary>
    private static readonly Color[] FaceTints =
    {
        Color.FromRgb(86, 104, 138), Color.FromRgb(118, 96, 146), Color.FromRgb(74, 124, 114),
        Color.FromRgb(146, 106, 84), Color.FromRgb(108, 118, 84), Color.FromRgb(136, 86, 108),
    };

    /// <summary>The tint of a pilot's initials circle, the same wherever their face is drawn.</summary>
    public static Brush FaceTint(string name) => Frozen(FaceTints[Hash(name) % FaceTints.Length]);

    /// <summary>"Alpha Pilot" is AP, "fake pilot 22" is FP, "Octopus" is OC.</summary>
    public static string Initials(string name)
    {
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return "?";
        if (words.Length == 1) return words[0].Length > 1 ? words[0][..2].ToUpperInvariant() : words[0].ToUpperInvariant();
        return (words[0][..1] + words[1][..1]).ToUpperInvariant();
    }

    private static int Hash(string text)
    {
        var h = 17;
        foreach (var c in text.ToLowerInvariant()) h = unchecked(h * 31 + c);
        return h & int.MaxValue;
    }

    /// <summary>The face: a circle of initials, a circle for the portrait over it, and the lamp as a dot on the corner.</summary>
    private static (Grid Holder, Ellipse Picture) Face(string text, Ellipse lamp)
    {
        var holder = new Grid { Width = FaceSize, Height = FaceSize, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        holder.Children.Add(new Ellipse { Fill = FaceTint(text) });
        holder.Children.Add(new TextBlock
        {
            Text = Initials(text),
            Foreground = Brushes.White,
            FontSize = Ui.MarkSize,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        });

        var picture = new Ellipse { Visibility = Visibility.Collapsed };
        holder.Children.Add(picture);

        lamp.Width = 9;
        lamp.Height = 9;
        lamp.Margin = new Thickness(0, 0, -2, -2);
        lamp.Stroke = PageFill;
        lamp.StrokeThickness = 2;
        lamp.HorizontalAlignment = HorizontalAlignment.Right;
        lamp.VerticalAlignment = VerticalAlignment.Bottom;
        holder.Children.Add(lamp);
        return (holder, picture);
    }

    private static ListRow BuildRow(string text, Action pick, Brush? lamp, string meta, UIElement? trailing,
                                    string? sub, Brush? subInk, bool face, UIElement? leading = null, Brush? resting = null)
    {
        var line = new Grid();
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        Ellipse? dot = null;
        Ellipse? faceDisc = null;
        if (lamp is not null)
        {
            dot = new Ellipse
            {
                Width = 7,
                Height = 7,
                Fill = lamp,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0),
            };
            AutomationProperties.SetAutomationId(dot, "lamp");
            if (face)
            {
                var (holder, picture) = Face(text, dot);
                faceDisc = picture;
                Grid.SetColumn(holder, 0);
                line.Children.Add(holder);
            }
            else
            {
                Grid.SetColumn(dot, 0);
                line.Children.Add(dot);
            }
        }

        if (leading is not null)
        {
            Grid.SetColumn(leading, 0);
            line.Children.Add(leading);
        }

        var name = new TextBlock
        {
            Text = text,
            Foreground = Ink,
            FontSize = Ui.BodySize,
            Margin = new Thickness(lamp is null && leading is null ? 16 : 0, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };

        // A second line, when the row has one: the name stays the thing read
        // first, and what it is sits under it, small, instead of crowding it
        // from the right.
        TextBlock? second = null;
        if (sub is not null)
        {
            second = new TextBlock
            {
                Text = sub,
                Foreground = subInk ?? Faint,
                FontSize = Ui.CaptionSize,
                Margin = new Thickness(0, 1, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            var both = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = name.Margin };
            name.Margin = new Thickness(0);
            both.Children.Add(name);
            both.Children.Add(second);
            Grid.SetColumn(both, 1);
            line.Children.Add(both);
        }
        else
        {
            Grid.SetColumn(name, 1);
            line.Children.Add(name);
        }

        var after = new TextBlock
        {
            Text = meta,
            Foreground = Faint,
            FontSize = Ui.CaptionSize,
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 120,
        };
        Grid.SetColumn(after, 2);
        line.Children.Add(after);

        if (trailing is not null)
        {
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(trailing, 3);
            line.Children.Add(trailing);
        }

        var bar = new Border { Width = 2, Background = Brushes.Transparent };
        var shell = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(bar, Dock.Left);
        shell.Children.Add(bar);
        shell.Children.Add(new Border { Child = line, Padding = face || leading is not null ? new Thickness(8, 4, 8, 4) : sub is null ? new Thickness(8, 4, 8, 4) : new Thickness(8, 8, 8, 8) });

        var row = new Border
        {
            Child = shell,
            Background = Brushes.Transparent,
            CornerRadius = new CornerRadius(RadiusBlock),
            Margin = new Thickness(0, 0, 0, 1),
            Cursor = Cursors.Hand,
        };
        row.MouseLeftButtonUp += (_, _) => pick();

        // Reachable from the keyboard: Tab to it, Enter or Space to pick it.
        row.Focusable = true;
        row.KeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Space)) return;
            e.Handled = true;
            pick();
        };

        AutomationProperties.SetName(row, text);
        return new ListRow(row, bar, dot, name, after, second, faceDisc, resting);
    }

    /// <summary>
    /// A small cross that reddens under the pointer: "forget this pilot", "leave
    /// this group". What it does is the caller's; this is only how it looks.
    /// </summary>
    public static TextBlock Cross(Brush resting, Action click, double fontSize = 14)
    {
        var cross = new TextBlock
        {
            Text = "×",
            FontSize = fontSize,
            FontWeight = FontWeights.Bold,
            Foreground = resting,
            Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center,
        };
        cross.MouseEnter += (_, _) => cross.Foreground = Danger;
        cross.MouseLeave += (_, _) => cross.Foreground = resting;
        cross.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
        return cross;
    }

    /// <summary>
    /// What a button in a page's head shows: a glyph, 14, and its name six
    /// pixels on - both in the button's own ink, so the main button's are dark
    /// on the accent like its words. One face for every page's head; the
    /// notifications page set it, 08.11.
    /// </summary>
    public static StackPanel HeadFace(string glyph, string? text)
    {
        var face = new StackPanel { Orientation = Orientation.Horizontal };
        face.Children.Add(new TextBlock
        {
            Text = glyph,
            FontFamily = IconFont,
            FontSize = 14,
            VerticalAlignment = VerticalAlignment.Center,
        });
        if (text is not null)
            face.Children.Add(new TextBlock
            {
                Text = text,
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
            });
        return face;
    }

    /// <summary>A button of a page's head: <see cref="HeadFace"/> on an ordinary button, named for whoever cannot see it.</summary>
    public static Button HeadButton(string glyph, string text, string id)
    {
        var button = Button("");
        button.Content = HeadFace(glyph, text);
        AutomationProperties.SetAutomationId(button, id);
        AutomationProperties.SetName(button, text);
        return button;
    }

    /// <summary>
    /// A head button lit while what it opens is on show: its glyph and words in
    /// the accent; back to the button's ink after. Nothing else changes - no
    /// fill, no edge - on any page.
    /// </summary>
    public static void LightHead(Button? button, bool lit)
    {
        if (button?.Content is not Panel face) return;
        foreach (var part in face.Children)
        {
            if (part is not TextBlock text) continue;
            if (lit) text.Foreground = Accent;
            else text.ClearValue(TextBlock.ForegroundProperty);
        }
    }

    /// <summary>
    /// A small icon button with no face of its own until the pointer is on it -
    /// the gear and the bin on a group's line. The name is for whoever cannot see
    /// the icon; there are no hover hints.
    /// </summary>
    public static Button GhostIcon(string glyph, string name, string id)
    {
        var mark = new TextBlock
        {
            Text = glyph,
            FontFamily = IconFont,
            FontSize = 14,
            Foreground = Sub,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var face = new Border { Width = 30, Height = 28, CornerRadius = new CornerRadius(RadiusControl), Background = Brushes.Transparent, Child = mark };
        var bare = new ControlTemplate(typeof(Button)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
        var button = new Button { Content = face, Template = bare, Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 0) };
        button.MouseEnter += (_, _) => { face.Background = RowFill; mark.Foreground = Ink; };
        button.MouseLeave += (_, _) => { face.Background = Brushes.Transparent; mark.Foreground = Sub; };
        button.IsEnabledChanged += (_, _) => mark.Opacity = button.IsEnabled ? 1 : 0.35;
        AutomationProperties.SetAutomationId(button, id);
        AutomationProperties.SetName(button, name);
        return button;
    }

    /// <summary>The faint caption over a run of rows: "playing - 5".</summary>
    public static TextBlock ListSection(string text, bool first) => new()
    {
        Text = text,
        Foreground = Faint,
        FontSize = Ui.CaptionSize,
        Margin = new Thickness(4, first ? 2 : 14, 0, 4),
    };

    public enum PillKind
    {
        /// <summary>A plain fact: a count, a name.</summary>
        Plain,

        /// <summary>Something that is on, or is the one: the reference, a rule in force.</summary>
        Live,

        /// <summary>An absence. Quiet, not alarming.</summary>
        Missing,

        /// <summary>Chosen to take part: a pilot who will receive.</summary>
        Chosen,
    }

    /// <summary>A small tag on a card's header line.</summary>
    /// <param name="mono">In a fixed-pitch face, for a key combination.</param>
    public static Border Pill(string text, PillKind kind = PillKind.Plain, bool mono = false)
    {
        var (fill, edge, ink) = kind switch
        {
            PillKind.Live => (Color.FromArgb(40, AccentColour.R, AccentColour.G, AccentColour.B), AccentColour, AccentColour),
            PillKind.Chosen => (Color.FromArgb(36, 95, 191, 112), Color.FromArgb(150, 95, 191, 112), Color.FromRgb(120, 206, 136)),
            PillKind.Missing => (Color.FromArgb(28, 120, 128, 140),
                                 Color.FromArgb(120, 118, 124, 135),
                                 Color.FromRgb(145, 151, 162)),
            _ => (Color.FromArgb(26, 190, 196, 208),
                  Color.FromArgb(110, 120, 128, 140),
                  Color.FromRgb(196, 202, 212)),
        };

        return new Border
        {
            Background = Frozen(fill),
            BorderBrush = Frozen(edge),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(RadiusControl),
            Padding = new Thickness(8, 1, 8, 2),
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = text,
                Foreground = Frozen(ink),
                FontSize = Ui.CaptionSize,
                FontFamily = mono ? new FontFamily("Consolas, Courier New") : SystemFonts.MessageFontFamily,
            },
        };
    }

}
