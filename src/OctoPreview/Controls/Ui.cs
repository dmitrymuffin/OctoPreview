using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace OctoPreview.Controls;

/// <summary>
/// The one look of this window, in one place.
///
/// The previews, groups and profiles tabs were built by hand and came out the
/// way the owner wants everything to look: a dark page, framed blocks with a
/// white name on top, three tiers of text under it, fields and buttons cut
/// from the same dark cloth. The rest of the window grew its own colours and
/// sizes as it went and drifted. Every tab now takes its palette, its type and
/// its containers from here, and nothing else in the window names a colour.
///
/// docs/style.md says the same in words, with pictures of what goes where.
/// </summary>
public static partial class Ui
{
    // ---- palette -------------------------------------------------------------

    /// <summary>The amber that marks what is chosen, live, or yours.</summary>
    public static Color AccentColour { get; private set; } = Color.FromRgb(210, 154, 98);

    /// <summary>The window itself, under the tentacles (Kraken) and the panes of glass.</summary>
    public static readonly Brush Window    = Frozen(Color.FromRgb(21, 23, 27));

    /// <summary>The page under a tab.</summary>
    public static readonly Brush PageFill  = Frozen(Color.FromRgb(26, 28, 33));
    public static readonly Brush BlockEdge = Frozen(Color.FromRgb(46, 50, 58));
    public static readonly Brush CardEdge  = Frozen(Color.FromArgb(150, 120, 128, 140));

    /// <summary>A row on glass: a breath of light, so the frosted swarm still shows through it.</summary>
    public static readonly Brush RowFill   = Frozen(Color.FromArgb(16, 255, 255, 255));

    /// <summary>A text field, a number, a key box: a shade darker than the glass it sits in.</summary>
    public static readonly Brush FieldFill = Frozen(Color.FromArgb(70, 0, 0, 0));

    /// <summary>The ink of what is typed into a field: a shade brighter than body ink, so a value stands out from its caption.</summary>
    public static readonly Brush FieldInk  = Frozen(Color.FromRgb(222, 226, 232));

    /// <summary>The hint in a field nothing has been typed into.</summary>
    public static readonly Brush FieldHint = Frozen(Color.FromRgb(139, 145, 157));

    /// <summary>What opens under a field: a calendar, a list of suggestions.</summary>
    public static readonly Brush PopupFill = Frozen(Color.FromRgb(32, 35, 41));

    /// <summary>The wash behind selected text.</summary>
    public static Brush Selection { get; private set; } = Frozen(Color.FromArgb(90, 210, 154, 98));
    public static readonly Brush FieldEdge = Frozen(Color.FromArgb(90, 120, 120, 120));

    public static Brush Accent { get; private set; } = Frozen(Color.FromRgb(210, 154, 98));

    /// <summary>A wash of the accent: what a chosen chip or a live pill sits on.</summary>
    public static Brush AccentWash { get; private set; } = Frozen(Color.FromArgb(40, 210, 154, 98));

    /// <summary>Text that is read: labels of switches, names, values.</summary>
    public static readonly Brush Ink       = Frozen(Color.FromRgb(220, 220, 220));

    /// <summary>
    /// Text that names a field or a column - the caption above a slider.
    ///
    /// The three greys below were lifted together: the old ones read at 3.1 to
    /// 4.5 to 1 against the panels, under the 4.5 to 1 that small text needs
    /// (WCAG 2.1, 1.4.3). Now none is under 4.6 to 1 even on a picked row.
    /// </summary>
    public static readonly Brush Sub       = Frozen(Color.FromRgb(153, 161, 174));

    /// <summary>Text that explains - the hint under a block, the count next to a heading.</summary>
    public static readonly Brush Faint     = Frozen(Color.FromRgb(138, 145, 157));

    /// <summary>The lamps: in the game, not, and not well.</summary>
    public static readonly Brush Live      = Frozen(Color.FromRgb(95, 191, 112));
    public static readonly Brush Sleeping  = Frozen(Color.FromRgb(84, 89, 99));
    public static readonly Brush Ailing    = Frozen(Color.FromRgb(226, 196, 92));

    /// <summary>What dims the whole window under a question that has to be answered first (see ImportWindow).</summary>
    public static readonly Brush Scrim     = Frozen(Color.FromArgb(184, 8, 10, 14));

    /// <summary>Removal, and nothing else.</summary>
    public static readonly Brush Danger    = Frozen(Color.FromRgb(235, 80, 80));

    /// <summary>The icon font: Windows 11's Segoe Fluent Icons, and Windows 10's MDL2 under the same codes.</summary>
    public static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    public static Brush Frozen(Color colour)
    {
        var brush = new SolidColorBrush(colour);
        brush.Freeze();
        return brush;
    }

    // ---- type ----------------------------------------------------------------
    //
    // Three tiers and a heading. A heading names a block; a caption names a
    // field; a hint explains; everything else is body. Sizes are fixed here so
    // no tab can be a point louder than the next.

    public const double HeadingSize = 15;
    public const double BodySize    = 13;
    public const double CaptionSize = 12;
    public const double HintSize    = 12;
    public const double TitleSize   = 20;

    /// <summary>Numbers in a badge, initials in a face: inside a shape smaller than a line of text.</summary>
    public const double MarkSize    = 10;

    /// <summary>The spacing grid: every gap on a page is one of these.</summary>
    public const double Gap1 = 4, Gap2 = 8, Gap3 = 12, Gap4 = 16, Gap6 = 24;

    /// <summary>
    /// The three corners of the window, and nothing in between: the smaller the
    /// thing, the smaller its corner. A panel of glass (the menu, the navigator
    /// and inspector, a card, a popup) is 12; what sits inside one - a block, a
    /// row of a list or the menu, a tile - is 8; a control - a button, a field,
    /// a drop-down - is 4. Round things (a switch, a chip, a dot, a face) are
    /// half their height and are not on the scale.
    /// </summary>
    public const double RadiusPanel = 12, RadiusBlock = 8, RadiusControl = 4;

    /// <summary>The window's outer margin: menu and page alike, on every side.</summary>
    public const double Frame = Gap4;

    /// <summary>The name of a block. White, so it is the brightest thing in it.</summary>
    public static TextBlock Heading(string text) => new()
    {
        Text = text,
        Foreground = Brushes.White,
        FontSize = HeadingSize,
        FontWeight = FontWeights.SemiBold,
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>What a field or a column is called.</summary>
    public static TextBlock Caption(string text) => new()
    {
        Text = text,
        Foreground = Sub,
        FontSize = CaptionSize,
        Margin = new Thickness(0, 0, 0, 4),
    };

    /// <summary>A caption that stands in a row next to its field rather than above it.</summary>
    public static TextBlock InlineCaption(string text) => new()
    {
        Text = text,
        Foreground = Sub,
        FontSize = CaptionSize,
        Margin = new Thickness(12, 0, 8, 0),
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>
    /// Why, or what happens. Wraps; never the brightest thing in a block.
    ///
    /// A long one shows its first sentence and "More", which opens the rest in
    /// place. The audit counted 149
    /// of these, a fifth of them over 250 characters, open between the fields
    /// they explain - more words on a page than settings.
    /// </summary>
    public static TextBlock Hint(string text, double top = 6)
    {
        var hint = new TextBlock
        {
            Foreground = Faint,
            FontSize = HintSize,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, top, 0, 0),
        };
        if (Lead(text) is not { } lead)
        {
            hint.Text = text;
            return hint;
        }

        void Show(bool open)
        {
            hint.Inlines.Clear();
            hint.Inlines.Add(new System.Windows.Documents.Run(open ? text : lead));
            hint.Inlines.Add(new System.Windows.Documents.Run(" "));
            var more = new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run(Localization.L.T(open ? "HintLess" : "HintMore")))
            {
                Foreground = Ink,
                TextDecorations = null,
                Cursor = System.Windows.Input.Cursors.Hand,
            };
            more.Click += (_, _) => Show(!open);
            hint.Inlines.Add(more);
        }
        Show(false);
        return hint;
    }

    /// <summary>Hints longer than this fold to their first sentence.</summary>
    public const int LongHint = 160;

    /// <summary>The first sentence of a long hint, or null when the hint is short or is one sentence anyway.</summary>
    internal static string? Lead(string text)
    {
        if (text.Length <= LongHint) return null;
        var end = text.IndexOf(". ", 20, StringComparison.Ordinal);
        if (end < 0 || end + 1 > text.Length * 0.7) return null;
        return text[..(end + 1)];
    }

    /// <summary>Plain body text.</summary>
    public static TextBlock Text(string text) => new()
    {
        Text = text,
        Foreground = Ink,
        FontSize = BodySize,
        TextWrapping = TextWrapping.Wrap,
    };

    // ---- containers ----------------------------------------------------------

    /// <summary>
    /// A framed block: its name on top, its contents under it. Every tab is a
    /// column of these and nothing sits on the page outside one.
    /// </summary>
    /// <summary>
    /// Two blocks side by side, of one height, while there is room for both;
    /// one under the other when there is not. Short blocks stacked down a wide
    /// page left most of it empty.
    /// </summary>
    public static Grid Pair(FrameworkElement left, FrameworkElement right, double stackBelow = 760)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.Children.Add(left);
        grid.Children.Add(right);

        var wide = (bool?)null;
        void Lay(bool side)
        {
            if (wide == side) return;
            wide = side;
            Grid.SetColumnSpan(left, side ? 1 : 2);
            Grid.SetColumn(right, side ? 1 : 0);
            Grid.SetColumnSpan(right, side ? 1 : 2);
            Grid.SetRow(right, side ? 0 : 1);
            left.Margin = new Thickness(0, 0, side ? Gap3 : 4, 12);
        }

        grid.SizeChanged += (_, e) => Lay(e.NewSize.Width >= stackBelow);
        Lay(true);
        return grid;
    }

    public static Border Block(UIElement heading, UIElement body)
    {
        var stack = new StackPanel();
        stack.Children.Add(heading);
        stack.Children.Add(body);

        return Glass.Make(new Border
        {
            Child = stack,
            Padding = new Thickness(16, 12, 16, 12),
            Margin = new Thickness(0, 0, 4, 12),
        });
    }

    public static Border Block(string title, UIElement body) => Block(Heading(title), body);

    /// <summary>The body of a block: a column with the standard gap under the heading.</summary>
    public static StackPanel Body() => new() { Margin = new Thickness(0, 12, 0, 0) };

    /// <summary>A caption over a control, the way the dials are labelled.</summary>
    public static StackPanel Labelled(string caption, UIElement control, double top = 0)
    {
        var stack = new StackPanel { Margin = new Thickness(0, top, 16, 0) };
        stack.Children.Add(Caption(caption));
        stack.Children.Add(control);
        return stack;
    }

    /// <summary>A row of things that wrap when the block is narrow.</summary>
    public static WrapPanel Row(double top = 0) => new() { Margin = new Thickness(0, top, 0, 0) };

    // ---- controls ------------------------------------------------------------

    public static CheckBox Check(string text, bool isChecked) => new()
    {
        Content = text,
        ContentTemplate = WrappingText,
        IsChecked = isChecked,
        Foreground = Ink,
        FontSize = BodySize,
        Margin = new Thickness(0, 0, 0, 8),
        VerticalAlignment = VerticalAlignment.Center,
    };

    public static RadioButton Choice(string group, string text, bool selected) => new()
    {
        GroupName = group,
        Content = text,
        ContentTemplate = WrappingText,
        IsChecked = selected,
        Foreground = Ink,
        FontSize = BodySize,
        Margin = new Thickness(0, 0, 0, 4),
    };

    /// <summary>Text content that wraps when the line is short, instead of running off the edge.</summary>
    private static readonly DataTemplate WrappingText = MakeWrappingText();

    private static DataTemplate MakeWrappingText()
    {
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding());
        text.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        var template = new DataTemplate { VisualTree = text };
        template.Seal();
        return template;
    }

    /// <summary>A text field. Width is the caller's; the face is not.</summary>
    public static TextBox Field(string text, double width) => new()
    {
        Text = text,
        Width = width,
        Background = FieldFill,
        Foreground = Ink,
        BorderBrush = FieldEdge,
        BorderThickness = new Thickness(1),
        Padding = new Thickness(8, 4, 8, 4),
        FontSize = BodySize,
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>
    /// A small number field with a unit after it. Commits on every edit that
    /// parses and ignores what does not, so a half-typed number never becomes
    /// a zero behind your back.
    /// </summary>
    public static UIElement NumberBox(double value, Action<double> commit, string suffix, double width = 48)
    {
        var box = Field(value.ToString(System.Globalization.CultureInfo.InvariantCulture), width);
        box.Padding = new Thickness(4, 2, 4, 2);

        box.TextChanged += (_, _) =>
        {
            // A comma is a decimal mark here, as the Russian keypad types it. Read
            // as the invariant thousands separator it made "1,5" fifteen, saved
            // while the field went on showing "1,5".
            if (double.TryParse(box.Text.Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out var parsed)
                && double.IsFinite(parsed))
                commit(parsed);
        };

        if (suffix.Length == 0) return box;

        var wrap = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        wrap.Children.Add(box);
        var unit = InlineCaption(suffix);
        unit.Margin = new Thickness(4, 0, 0, 0);
        wrap.Children.Add(unit);
        return wrap;
    }

    /// <summary>A button. Its face comes from the window's button style; this fixes its size.</summary>
    public static Button Button(string text) => new()
    {
        Content = text,
        Padding = new Thickness(12, 4, 12, 4),
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>
    /// The scroll bar, for every scroll viewer in the tool: a thin rounded thumb
    /// on a track that is barely there, no arrow buttons.
    ///
    /// The Windows default is a light-grey gutter with white arrow boxes, and on
    /// this dark page it read as a rendering fault - "bugged white vertical lines"
    /// down the middle of the window, three of them once the page had three
    /// columns. The thumb lights up under the pointer and brighter while dragged,
    /// so it is still plainly something to grab.
    ///
    /// Written as XAML and parsed once, because a track's page buttons are
    /// properties holding elements, and the code-only template factory cannot
    /// build those.
    /// </summary>
    public static Style ScrollBarStyle()
    {
        const string xaml = """
            <Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                   xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                   TargetType="ScrollBar">
              <Style.Resources>
                <Style x:Key="Page" TargetType="RepeatButton">
                  <Setter Property="Focusable" Value="False"/>
                  <Setter Property="IsTabStop" Value="False"/>
                  <Setter Property="Template">
                    <Setter.Value>
                      <ControlTemplate TargetType="RepeatButton">
                        <Border Background="Transparent"/>
                      </ControlTemplate>
                    </Setter.Value>
                  </Setter>
                </Style>
                <Style x:Key="Grip" TargetType="Thumb">
                  <Setter Property="Focusable" Value="False"/>
                  <Setter Property="IsTabStop" Value="False"/>
                  <Setter Property="Template">
                    <Setter.Value>
                      <ControlTemplate TargetType="Thumb">
                        <Border x:Name="grip" Background="#4A505C" CornerRadius="3" Margin="2"/>
                        <ControlTemplate.Triggers>
                          <Trigger Property="IsMouseOver" Value="True">
                            <Setter TargetName="grip" Property="Background" Value="#6A7180"/>
                          </Trigger>
                          <Trigger Property="IsDragging" Value="True">
                            <Setter TargetName="grip" Property="Background" Value="#8A92A2"/>
                          </Trigger>
                        </ControlTemplate.Triggers>
                      </ControlTemplate>
                    </Setter.Value>
                  </Setter>
                </Style>
              </Style.Resources>
              <Setter Property="SnapsToDevicePixels" Value="True"/>
              <Setter Property="Background" Value="Transparent"/>
              <Setter Property="Width" Value="10"/>
              <Setter Property="MinWidth" Value="10"/>
              <Setter Property="Margin" Value="4,8,2,8"/>
              <Setter Property="Template">
                <Setter.Value>
                  <ControlTemplate TargetType="ScrollBar">
                    <Border Background="{TemplateBinding Background}">
                      <Track x:Name="PART_Track" IsDirectionReversed="True">
                        <Track.DecreaseRepeatButton>
                          <RepeatButton Style="{StaticResource Page}" Command="ScrollBar.PageUpCommand"/>
                        </Track.DecreaseRepeatButton>
                        <Track.Thumb>
                          <Thumb Style="{StaticResource Grip}" MinHeight="24"/>
                        </Track.Thumb>
                        <Track.IncreaseRepeatButton>
                          <RepeatButton Style="{StaticResource Page}" Command="ScrollBar.PageDownCommand"/>
                        </Track.IncreaseRepeatButton>
                      </Track>
                    </Border>
                  </ControlTemplate>
                </Setter.Value>
              </Setter>
              <Style.Triggers>
                <Trigger Property="Orientation" Value="Horizontal">
                  <Setter Property="Width" Value="Auto"/>
                  <Setter Property="MinWidth" Value="0"/>
                  <Setter Property="Height" Value="10"/>
                  <Setter Property="MinHeight" Value="10"/>
                  <Setter Property="Margin" Value="8,4,8,2"/>
                  <Setter Property="Template">
                    <Setter.Value>
                      <ControlTemplate TargetType="ScrollBar">
                        <Border Background="{TemplateBinding Background}">
                          <Track x:Name="PART_Track" IsDirectionReversed="False">
                            <Track.DecreaseRepeatButton>
                              <RepeatButton Style="{StaticResource Page}" Command="ScrollBar.PageLeftCommand"/>
                            </Track.DecreaseRepeatButton>
                            <Track.Thumb>
                              <Thumb Style="{StaticResource Grip}" MinWidth="24"/>
                            </Track.Thumb>
                            <Track.IncreaseRepeatButton>
                              <RepeatButton Style="{StaticResource Page}" Command="ScrollBar.PageRightCommand"/>
                            </Track.IncreaseRepeatButton>
                          </Track>
                        </Border>
                      </ControlTemplate>
                    </Setter.Value>
                  </Setter>
                </Trigger>
              </Style.Triggers>
            </Style>
            """;

        return (Style)System.Windows.Markup.XamlReader.Parse(xaml);
    }

    /// <summary>A small button on a row - "test", "pick", "built-in".</summary>
    public static Button SmallButton(string text) => new()
    {
        Content = text,
        Padding = new Thickness(8, 2, 8, 2),
        Margin = new Thickness(8, 0, 0, 0),
        VerticalAlignment = VerticalAlignment.Center,
    };
}
