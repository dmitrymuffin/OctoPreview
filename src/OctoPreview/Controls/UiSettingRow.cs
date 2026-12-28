using System.Windows;
using System.Windows.Controls;

namespace OctoPreview.Controls;

/// <summary>
/// A settings page the way Windows 11 lays one out: a group's title, then one
/// card per setting - what it is and one line about it on the left, the
/// control on the right. A block per
/// topic with a paragraph under every switch made the page longer than the
/// settings deserved.
/// </summary>
public static partial class Ui
{
    /// <summary>One setting on a card of its own.</summary>
    /// <param name="line">One line about it, or null.</param>
    /// <param name="control">What sets it, on the right; null for a card that is only words.</param>
    /// <param name="below">Something the width of the card under the line: a path field, a status.</param>
    public static Border SettingRow(string title, string? line, UIElement? control, UIElement? below = null)
    {
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(new TextBlock { Text = title, Foreground = Ink, FontSize = BodySize, TextWrapping = TextWrapping.Wrap });
        if (line is not null)
            words.Children.Add(new TextBlock { Text = line, Foreground = Sub, FontSize = CaptionSize, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(words);
        if (control is FrameworkElement placed)
        {
            placed.VerticalAlignment = VerticalAlignment.Center;
            placed.Margin = new Thickness(Gap4, 0, 0, 0);
            Grid.SetColumn(placed, 1);
            grid.Children.Add(placed);
        }

        UIElement content = grid;
        if (below is not null)
        {
            var stack = new StackPanel();
            stack.Children.Add(grid);
            if (below is FrameworkElement under) under.Margin = new Thickness(0, Gap2, 0, 0);
            stack.Children.Add(below);
            content = stack;
        }

        return SettingCard(content);
    }

    /// <summary>
    /// A scrolling list inside a scrolling page hands the wheel to the page
    /// once it has nothing more to scroll that way - or none at all. Otherwise
    /// the pointer resting on it holds the whole page still.
    /// </summary>
    public static ScrollViewer PassWheel(ScrollViewer inner)
    {
        inner.PreviewMouseWheel += (_, e) =>
        {
            var up = e.Delta > 0;
            var stuck = inner.ScrollableHeight <= 0
                || up && inner.VerticalOffset <= 0
                || !up && inner.VerticalOffset >= inner.ScrollableHeight;
            if (!stuck || e.Handled) return;

            e.Handled = true;
            if (System.Windows.Media.VisualTreeHelper.GetParent(inner) is UIElement parent)
                parent.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
                {
                    RoutedEvent = UIElement.MouseWheelEvent,
                    Source = inner,
                });
        };
        return inner;
    }

    /// <summary>A card in a settings group for content of its own shape: a pane of glass of its own until a group takes it in.</summary>
    public static Border SettingCard(UIElement content) => Glass.Make(new Border
    {
        Child = content,
        Padding = new Thickness(Gap4, Gap3, Gap4, Gap3),
        Margin = new Thickness(0, 0, 0, Gap1),
    }, 8);

    /// <summary>
    /// A group's title and its settings on one pane of glass, a hairline
    /// between them - a stack of separate cards was a stack of frames.
    /// </summary>
    public static StackPanel SettingGroup(string title, params UIElement[] rows)
    {
        var group = new StackPanel { Margin = new Thickness(0, 0, 0, Gap6) };
        var heading = Heading(title);
        heading.Margin = new Thickness(0, 0, 0, Gap2);
        group.Children.Add(heading);

        var inside = new StackPanel();
        var first = true;
        foreach (var row in rows)
        {
            // A card made for the group gives up its own pane and becomes a line in this one.
            if (row is Border card && card.Background is System.Windows.Media.ImageBrush)
            {
                card.Background = null;
                card.CornerRadius = new CornerRadius(0);
                card.BorderBrush = SettingHairline;
                card.BorderThickness = new Thickness(0, first ? 0 : 1, 0, 0);
                card.Margin = new Thickness(0);
            }
            first = false;
            inside.Children.Add(row);
        }
        group.Children.Add(Glass.Make(new Border { Child = inside, Padding = new Thickness(0, 2, 0, 2) }));
        return group;
    }

    private static readonly System.Windows.Media.Brush SettingHairline = Frozen(System.Windows.Media.Color.FromArgb(15, 255, 255, 255));

    /// <summary>A choice of a few, for the right of a setting card.</summary>
    public static ComboBox SettingChoice(string automationId, int selected, params string[] items)
    {
        var box = new ComboBox { MinWidth = 240 };
        System.Windows.Automation.AutomationProperties.SetAutomationId(box, automationId);
        foreach (var item in items) box.Items.Add(item);
        box.SelectedIndex = selected;
        return box;
    }

    /// <summary>The bare switch for the right of a setting card, named for readers after the card's title.</summary>
    public static CheckBox SettingSwitch(string name, bool on)
    {
        var box = MakeSwitch(new CheckBox { IsChecked = on });
        System.Windows.Automation.AutomationProperties.SetName(box, name);
        return box;
    }

    /// <summary>
    /// One setting in a block: what it is and a line about it on the left, what
    /// sets it on the right, a hairline above - the pilot's and the group's
    /// settings are lists of these.
    /// </summary>
    /// <summary>The least width a setting line keeps for its words before its controls go under them.</summary>
    private const double WordsAtLeast = 160;

    /// <summary>
    /// How much more room a row that went narrow needs before it goes back.
    /// Without it a row could flip on every frame: beside its controls the
    /// words wrap and the page grows a scrollbar, the scrollbar takes the
    /// width, the controls go under, the page gets shorter, the scrollbar
    /// goes, the width is back and the controls with it. On the notifications
    /// page at some window widths that took the whole window thread, and with
    /// it the mouse of the whole system (owner, 29.11). More than a
    /// scrollbar's width, so the width a flip gives back never flips it again.
    /// </summary>
    internal const double FlipBack = 40;

    public static UIElement SettingLine(string title, string? line, UIElement control, bool first = false, UIElement? below = null) =>
        SettingLine(title, line is null ? null : new TextBlock { Text = line }, control, first, below);

    public static UIElement SettingLine(string title, TextBlock? line, UIElement control, bool first = false, UIElement? below = null)
    {
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(new TextBlock { Text = title, Foreground = Ink, FontSize = BodySize, TextWrapping = TextWrapping.Wrap });
        if (line is not null)
        {
            line.Foreground = Sub;
            line.FontSize = CaptionSize;
            line.TextWrapping = TextWrapping.Wrap;
            line.Margin = new Thickness(0, 2, 0, 0);
            words.Children.Add(line);
        }

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.Children.Add(words);
        if (control is FrameworkElement placed)
        {
            placed.VerticalAlignment = VerticalAlignment.Center;
            placed.Margin = new Thickness(Gap4, 0, 0, 0);
        }
        Grid.SetColumn(control, 1);
        grid.Children.Add(control);

        // The controls beside the words while the words keep WordsAtLeast; under
        // them otherwise. A wide control - a row of chips and a colour - left
        // the words no width at all, and they stood one letter a line (16.11,
        // the readings at the window's narrowest).
        var under = false;
        grid.SizeChanged += (_, e) =>
        {
            control.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var room = e.NewSize.Width - control.DesiredSize.Width;
            var narrow = room < WordsAtLeast + (under ? FlipBack : 0);
            if (narrow == under) return;
            under = narrow;
            Grid.SetRow(control, narrow ? 1 : 0);
            Grid.SetColumn(control, narrow ? 0 : 1);
            Grid.SetColumnSpan(words, narrow ? 2 : 1);
            if (control is FrameworkElement moved)
            {
                moved.Margin = narrow ? new Thickness(0, Gap2, 0, 0) : new Thickness(Gap4, 0, 0, 0);
                moved.HorizontalAlignment = narrow ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
            }
        };

        var stack = new StackPanel();
        stack.Children.Add(grid);
        if (below is not null) stack.Children.Add(below);

        return new Border
        {
            Child = stack,
            BorderBrush = BlockEdge,
            BorderThickness = new Thickness(0, first ? 0 : 1, 0, 0),
            Padding = new Thickness(0, Gap2 + 2, 0, Gap2 + 2),
        };
    }
}
