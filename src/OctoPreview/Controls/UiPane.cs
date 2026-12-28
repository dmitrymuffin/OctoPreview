using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;

namespace OctoPreview.Controls;

/// <summary>
/// The parts of a page made of two full-height panes - the previews page's
/// navigator and inspector: the pane itself, the one scroller every pane uses,
/// the blocks inside a pane and the rows inside a block.
///
/// A pane is a pane of glass that scrolls itself. Its bar is thin, sits inside
/// the pane at its right edge with the same insets everywhere, and lies over the
/// content rather than beside it, so nothing moves when it appears; the content
/// fades out softly at an edge it continues past. The pilots list once scrolled
/// inside its card while the group board scrolled the column outside its cards -
/// two kinds of scrolling on one page, which is what this replaced.
/// </summary>
public static partial class Ui
{
    /// <summary>A line between parts, and the edge of a block inside a pane: a breath of light.</summary>
    public static readonly Brush Hairline = Frozen(Color.FromArgb(18, 255, 255, 255));

    /// <summary>What a block inside a pane sits on: lighter than the glass by a shade.</summary>
    public static readonly Brush BlockWash = Frozen(Color.FromArgb(9, 255, 255, 255));

    /// <summary>A row under the pointer inside a pane.</summary>
    public static readonly Brush RowHoverWash = Frozen(Color.FromArgb(15, 255, 255, 255));

    /// <summary>The picked row inside a pane.</summary>
    public static readonly Brush RowPickedWash = Frozen(Color.FromArgb(19, 255, 255, 255));

    /// <summary>A button-like face inside a pane - the profile switcher - at rest and under the pointer.</summary>
    public static readonly Brush FaceWash = Frozen(Color.FromArgb(11, 255, 255, 255));

    /// <summary>The edge of the twin of the switcher that is not about a profile.</summary>
    public static readonly Brush FaceEdge = Frozen(Color.FromArgb(23, 255, 255, 255));

    /// <summary>A dashed place to drop something on.</summary>
    public static readonly Brush DropEdge = Frozen(Color.FromArgb(46, 255, 255, 255));

    /// <summary>The glyph of a profile: on the switcher, on a profile's head, and after a heading whose values a profile keeps.</summary>
    public const string ProfileGlyph = "\uE81E";

    /// <summary>The glyph of the hot group.</summary>
    public const string HotGlyph = "\uE945";

    /// <summary>The space the panes keep from each other and from their own content.</summary>
    public const double PaneGap = 10, PaneInset = 20;

    /// <summary>
    /// What a scrolled pane's content keeps clear on its right: the bar lies in
    /// this strip, the same 7 px from the pane's edge as from the content, and
    /// the content ends as far from the edge as it begins on the left.
    /// </summary>
    public const double ScrollGutter = 20;

    /// <summary>A full-height pane of glass: a head that stays, a foot that stays, and between them what scrolls.</summary>
    public static Border Pane(UIElement? head, UIElement body, UIElement? foot)
    {
        var dock = new DockPanel { LastChildFill = true };
        if (head is not null)
        {
            DockPanel.SetDock(head, Dock.Top);
            dock.Children.Add(head);
        }
        if (foot is not null)
        {
            var under = new Border
            {
                Child = foot,
                BorderBrush = Hairline,
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(PaneInset, Gap3, PaneInset, Gap3),
                MinHeight = 56,
            };
            DockPanel.SetDock(under, Dock.Bottom);
            dock.Children.Add(under);
        }
        dock.Children.Add(body);
        return Glass.Make(new Border { Child = dock, ClipToBounds = true });
    }

    private const string PaneScrollXaml = """
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                         xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="ScrollViewer">
          <Grid Background="{TemplateBinding Background}">
            <ScrollContentPresenter x:Name="PART_ScrollContentPresenter" Margin="{TemplateBinding Padding}"
                                    CanContentScroll="{TemplateBinding CanContentScroll}"/>
            <ScrollBar x:Name="PART_VerticalScrollBar" HorizontalAlignment="Right" Margin="0,10,5,10" Cursor="Arrow"
                       Minimum="0" Maximum="{TemplateBinding ScrollableHeight}"
                       ViewportSize="{TemplateBinding ViewportHeight}"
                       Value="{Binding VerticalOffset, Mode=OneWay, RelativeSource={RelativeSource TemplatedParent}}"
                       Visibility="{TemplateBinding ComputedVerticalScrollBarVisibility}"/>
          </Grid>
        </ControlTemplate>
        """;

    [ThreadStatic] private static ControlTemplate? _paneScroll;

    /// <summary>How deep the soft edge is where the content goes on past the pane.</summary>
    private const double FadeDepth = 16;

    /// <summary>
    /// The scroller of a pane: the bar over the content's right gutter, with air
    /// on every side - 12 px from the pane's top and bottom, 7 px from its edge
    /// and from the content - and the content fading out at an edge it continues
    /// past. The content keeps <see cref="ScrollGutter"/> clear on its right.
    /// </summary>
    public static ScrollViewer PaneScroll(UIElement content)
    {
        _paneScroll ??= (ControlTemplate)XamlReader.Parse(PaneScrollXaml);
        var scroll = new ScrollViewer
        {
            Content = content,
            Template = _paneScroll,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
        };

        void Fade()
        {
            if (scroll.Template.FindName("PART_ScrollContentPresenter", scroll) is not FrameworkElement shown) return;
            var height = shown.ActualHeight;
            var above = scroll.VerticalOffset > 1;
            var below = scroll.VerticalOffset < scroll.ScrollableHeight - 1;
            if (height < FadeDepth * 3 || (!above && !below))
            {
                shown.OpacityMask = null;
                return;
            }

            var edge = FadeDepth / height;
            var mask = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            mask.GradientStops.Add(new GradientStop(above ? Colors.Transparent : Colors.Black, 0));
            mask.GradientStops.Add(new GradientStop(Colors.Black, edge));
            mask.GradientStops.Add(new GradientStop(Colors.Black, 1 - edge));
            mask.GradientStops.Add(new GradientStop(below ? Colors.Transparent : Colors.Black, 1));
            mask.Freeze();
            shown.OpacityMask = mask;
        }

        scroll.ScrollChanged += (_, _) => Fade();
        scroll.SizeChanged += (_, _) => Fade();
        return scroll;
    }

    /// <summary>
    /// A block inside a pane: its name and its contents. Not a pane of glass of
    /// its own - glass on glass showed the swarm twice - but a shade over the
    /// pane. What a profile keeps is said in words where it matters, not by a
    /// mark on the heading: the mark was a pictogram nobody could read.
    /// </summary>
    public static Border PaneBlock(string title, UIElement body, string? id = null)
    {
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, Gap2), MinHeight = 22 };
        head.Children.Add(Heading(title));

        var stack = new StackPanel();
        stack.Children.Add(head);
        stack.Children.Add(body);

        var block = new Border
        {
            Child = stack,
            Background = BlockWash,
            BorderBrush = Hairline,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(RadiusBlock),
            Padding = new Thickness(Gap4, 14, Gap4, 14),
        };
        if (id is not null) AutomationProperties.SetAutomationId(block, id);
        AutomationProperties.SetName(block, title);
        return block;
    }

    /// <summary>A part of a block, under a line, with its own name.</summary>
    public static Border Part(string title, UIElement body, bool first = false)
    {
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 6) };
        head.Children.Add(new TextBlock
        {
            Text = title,
            Foreground = Frozen(Color.FromRgb(166, 173, 185)),
            FontSize = CaptionSize,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        });
        var stack = new StackPanel();
        stack.Children.Add(head);
        stack.Children.Add(body);
        return new Border
        {
            Child = stack,
            BorderBrush = Hairline,
            BorderThickness = new Thickness(0, first ? 0 : 1, 0, 0),
            Margin = new Thickness(-Gap4, first ? 0 : 10, -Gap4, 0),
            Padding = new Thickness(Gap4, first ? 0 : 10, Gap4, 0),
        };
    }

    /// <summary>The width of the captions down the left of a block's rows.</summary>
    public const double LabelWidth = 136;

    /// <summary>A row narrower than this puts its caption above its control.</summary>
    private const double NarrowRow = 380;

    /// <summary>A caption on the left, what sets it on the right: one row of a block.</summary>
    public static Grid LabelRow(string caption, UIElement control, bool top = false)
    {
        var grid = new Grid { MinHeight = 34, Margin = new Thickness(0, 1, 0, 1) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(LabelWidth) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var label = new TextBlock
        {
            Text = caption,
            Foreground = Sub,
            FontSize = CaptionSize,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = top ? VerticalAlignment.Top : VerticalAlignment.Center,
            Margin = new Thickness(0, top ? 7 : 0, Gap3, 0),
        };
        grid.Children.Add(label);
        if (control is FrameworkElement placed)
        {
            placed.VerticalAlignment = top ? VerticalAlignment.Top : VerticalAlignment.Center;
            if (placed.HorizontalAlignment == HorizontalAlignment.Stretch && placed is not TextBox and not Panel)
                placed.HorizontalAlignment = HorizontalAlignment.Left;
        }
        Grid.SetColumn(control, 1);
        grid.Children.Add(control);

        // On a narrow page the caption goes above its control, which then has the
        // row's whole width: side by side, a slider was squeezed to a stub and a
        // long caption broke mid-word (16.11, the window at its narrowest).
        var stacked = false;
        grid.SizeChanged += (_, e) =>
        {
            // Back side by side only with room to spare - see FlipBack.
            var narrow = e.NewSize.Width < NarrowRow + (stacked ? FlipBack : 0);
            if (narrow == stacked) return;
            stacked = narrow;
            Grid.SetColumnSpan(label, narrow ? 2 : 1);
            label.Margin = narrow ? new Thickness(0, 4, 0, 2) : new Thickness(0, top ? 7 : 0, Gap3, 0);
            Grid.SetRow(control, narrow ? 1 : 0);
            Grid.SetColumn(control, narrow ? 0 : 1);
            Grid.SetColumnSpan(control, narrow ? 2 : 1);
        };
        return grid;
    }

    /// <summary>What a switch does on the left, the switch on the right: a setting that takes effect the moment it is flipped.</summary>
    public static Grid SwitchRow(string text, CheckBox box, bool quiet = false)
    {
        var grid = new Grid { MinHeight = 34, Margin = new Thickness(0, 1, 0, 1) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(new TextBlock
        {
            Text = text,
            Foreground = quiet ? Faint : Ink,
            FontSize = BodySize,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
        });
        MakeSwitch(box);
        box.VerticalAlignment = VerticalAlignment.Center;
        box.Margin = new Thickness(Gap3, 0, 0, 0);
        if (AutomationProperties.GetName(box).Length == 0) AutomationProperties.SetName(box, text);
        Grid.SetColumn(box, 1);
        grid.Children.Add(box);
        return grid;
    }

    /// <summary>A note in a box with the information mark: a fact from elsewhere, and the one press that changes it.</summary>
    public static Border Note(TextBlock words)
    {
        words.Foreground = Sub;
        words.FontSize = CaptionSize;
        words.TextWrapping = TextWrapping.Wrap;
        var mark = new TextBlock
        {
            Text = "\uE946",
            FontFamily = IconFont,
            FontSize = 14,
            Foreground = Faint,
            Margin = new Thickness(0, 1, Gap2 + 2, 0),
        };
        var line = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(mark, Dock.Left);
        line.Children.Add(mark);
        line.Children.Add(words);
        return new Border
        {
            Child = line,
            Background = Frozen(Color.FromArgb(46, 0, 0, 0)),
            BorderBrush = Hairline,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(RadiusBlock),
            Padding = new Thickness(10, 8, 10, 8),
            Margin = new Thickness(0, 6, 0, 4),
        };
    }

    /// <summary>A press inside a line of text, in the accent.</summary>
    public static Hyperlink Link(string text, Action click, string? id = null)
    {
        var link = new Hyperlink(new Run(text))
        {
            Foreground = Accent,
            Cursor = Cursors.Hand,
        };
        link.Click += (_, _) => click();
        if (id is not null) AutomationProperties.SetAutomationId(link, id);
        return link;
    }

    /// <summary>A button that is only its content: a row, a face, a gear.</summary>
    public static Button Bare(UIElement content, string? id = null, string? name = null)
    {
        var template = new ControlTemplate(typeof(Button)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
        var button = new Button { Content = content, Template = template, Cursor = Cursors.Hand, FocusVisualStyle = null };
        if (id is not null) AutomationProperties.SetAutomationId(button, id);
        if (name is not null) AutomationProperties.SetName(button, name);
        return button;
    }

    /// <summary>
    /// A pilot's place in a group: the number in the accent, a ring of it for a
    /// pilot the group steps over. One colour for everyone - in the game or not
    /// is said by the lamp on the face, not by the number.
    /// </summary>
    public static Border Badge(int number, bool skipped, double size = 20)
    {
        var badge = new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size / 2),
            VerticalAlignment = VerticalAlignment.Center,
            Background = skipped ? Brushes.Transparent : Accent,
            BorderBrush = Accent,
            BorderThickness = new Thickness(skipped ? 1.5 : 0),
            Child = new TextBlock
            {
                Text = number.ToString(),
                Foreground = skipped ? Accent : Frozen(OnAccentColour),
                FontSize = MarkSize + (size >= 20 ? 1 : 0),
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        AutomationProperties.SetAutomationId(badge, skipped ? "badge.skip" : "badge");
        return badge;
    }

    /// <summary>
    /// A face: the initials on the pilot's tint, the portrait over them when it
    /// comes, and the lamp on its corner - the one dot that says in the game or not.
    /// </summary>
    public static (Grid Holder, Ellipse Picture, Ellipse Lamp) PilotFace(string name, Brush lamp, double size)
    {
        var holder = new Grid { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
        holder.Children.Add(new Ellipse { Fill = FaceTint(name) });
        holder.Children.Add(new TextBlock
        {
            Text = Initials(name),
            Foreground = Frozen(Color.FromArgb(220, 255, 255, 255)),
            FontSize = size >= 40 ? 15 : 9,
            FontWeight = FontWeights.Bold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        });
        var picture = new Ellipse { Visibility = Visibility.Collapsed };
        holder.Children.Add(picture);

        var dot = size >= 40 ? 11.0 : 8.0;
        var light = new Ellipse
        {
            Width = dot,
            Height = dot,
            Fill = lamp,
            Stroke = Frozen(Color.FromRgb(27, 29, 34)),
            StrokeThickness = 2,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, size >= 40 ? 0 : -2, size >= 40 ? 0 : -2),
        };
        AutomationProperties.SetAutomationId(light, "lamp");
        holder.Children.Add(light);
        return (holder, picture, light);
    }

    /// <summary>The square on a head that is not a pilot's: a group, all previews, a profile.</summary>
    public static Border Tile(string glyph, Brush ink, double size = 44)
    {
        return new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(RadiusBlock),
            Background = AccentTint(30),
            VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock
            {
                Text = glyph,
                FontFamily = IconFont,
                FontSize = size >= 40 ? 21 : 14,
                Foreground = ink,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
    }

    /// <summary>An icon on its own, in the given ink.</summary>
    public static TextBlock Glyph(string glyph, double size, Brush ink) => new()
    {
        Text = glyph,
        FontFamily = IconFont,
        FontSize = size,
        Foreground = ink,
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>
    /// "Skip" as a small chip that says it in words: faint until it is on, then
    /// in the accent - a toggle, so the row's own click leaves it alone.
    /// </summary>
    public static System.Windows.Controls.Primitives.ToggleButton SkipChip(bool on, Action<bool> changed)
    {
        var words = new TextBlock { Text = Localization.L.T("Skip"), FontSize = CaptionSize, VerticalAlignment = VerticalAlignment.Center };
        var face = new Border
        {
            CornerRadius = new CornerRadius(11),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(Gap2, 1, Gap2, 2),
            Child = words,
            MinHeight = 22,
        };
        var bare = new ControlTemplate(typeof(System.Windows.Controls.Primitives.ToggleButton)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
        var chip = new System.Windows.Controls.Primitives.ToggleButton
        {
            Content = face,
            Template = bare,
            IsChecked = on,
            Cursor = Cursors.Hand,
            Focusable = false,
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetAutomationId(chip, "member.skip");
        AutomationProperties.SetName(chip, Localization.L.T("Skip"));

        void Paint()
        {
            var lit = chip.IsChecked == true;
            face.BorderBrush = lit ? Accent : chip.IsMouseOver ? Sub : FieldEdge;
            face.Background = lit ? AccentTint(20) : Brushes.Transparent;
            words.Foreground = lit ? Accent : chip.IsMouseOver ? Ink : Sub;
        }
        Paint();
        chip.MouseEnter += (_, _) => Paint();
        chip.MouseLeave += (_, _) => Paint();
        chip.Checked += (_, _) => { Paint(); changed(true); };
        chip.Unchecked += (_, _) => { Paint(); changed(false); };
        return chip;
    }

    /// <summary>A key box at the size of a row in a list: the pilot's own key in a group.</summary>
    public static GestureBox SmallKey(Input.Gesture gesture, Action<Input.Gesture> changed, string id)
    {
        var box = new GestureBox
        {
            Gesture = gesture,
            MinWidth = 72,
            Padding = new Thickness(7, 2, 7, 2),
            CornerRadius = new CornerRadius(RadiusControl),
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetAutomationId(box, id);
        box.GestureChanged += changed;
        return box;
    }
}
