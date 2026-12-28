using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using OctoPreview.Alerts;
using OctoPreview.Localization;

namespace OctoPreview.Controls;

/// <summary>
/// What the tool has told the player, newest first: when, about whom, what.
///
/// A glance surface, not a combat log - it keeps the last two hundred lines
/// and lets the rest go.
/// </summary>
public sealed class AlertFeed : ListView
{
    private const int Kept = 200;

    private sealed record Row(string Time, string Character, string Message)
    {
        public string Head => Time + "  ·  " + Character;
    }

    private readonly ObservableCollection<Row> _rows = new();

    public AlertFeed()
    {
        ItemsSource = _rows;
        Background = Ui.FieldFill;
        Foreground = Ui.Ink;
        BorderBrush = Ui.FieldEdge;
        BorderThickness = new Thickness(1);
        FontSize = Ui.BodySize;

        // Two lines a notification - when and who, faint, and what under it -
        // so the feed fits a panel at the side instead of a table across the page.
        BorderThickness = new Thickness(0);
        Background = System.Windows.Media.Brushes.Transparent;
        ScrollViewer.SetHorizontalScrollBarVisibility(this, ScrollBarVisibility.Disabled);

        var stack = new FrameworkElementFactory(typeof(StackPanel));
        stack.SetValue(MarginProperty, new Thickness(0, 4, 0, 4));
        var head = new FrameworkElementFactory(typeof(TextBlock));
        head.SetBinding(TextBlock.TextProperty, new Binding(nameof(Row.Head)));
        head.SetValue(TextBlock.ForegroundProperty, Ui.Faint);
        head.SetValue(TextBlock.FontSizeProperty, Ui.CaptionSize);
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding(nameof(Row.Message)));
        text.SetValue(TextBlock.ForegroundProperty, Ui.Ink);
        text.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        stack.AppendChild(head);
        stack.AppendChild(text);
        ItemTemplate = new DataTemplate { VisualTree = stack };
    }

    public void Append(Alert alert)
    {
        _rows.Insert(0, new Row(alert.When.ToString("HH:mm:ss"), alert.Character, alert.Message));

        while (_rows.Count > Kept) _rows.RemoveAt(_rows.Count - 1);
    }


}
