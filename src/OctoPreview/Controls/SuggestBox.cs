using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace OctoPreview.Controls;

/// <summary>
/// A text field that completes what you are typing, and holds several values.
///
/// The values live as a comma list in the field itself rather than as removable
/// tokens: the query it writes into is a comma list too, so there is exactly one
/// representation and nothing to keep in step. Completion applies to the piece
/// after the last comma, which is the piece the caret is in.
/// </summary>
public sealed class SuggestBox : Grid
{
    private static Brush Picked => _picked ??= Ui.AccentTint(60);
    private static Brush? _picked;

    /// <summary>How many characters before it is worth suggesting anything.</summary>
    private const int Threshold = 2;

    private const int MaxSuggestions = 10;

    private readonly Border _frame = new();
    private readonly TextBox _box = new();
    private readonly TextBlock _hint = new();
    private readonly Popup _popup = new();
    private readonly ListBox _list = new();

    private Func<string, IEnumerable<string>> _source = _ => Array.Empty<string>();
    private bool _updating;

    /// <summary>Raised when the value settles: focus left, Enter, or a pick.</summary>
    public event Action? Committed;

    public SuggestBox(string hint, string label, double width)
    {
        _hint.Text = hint;
        _hint.Foreground = Ui.FieldHint;
        _hint.FontSize = Ui.BodySize;
        _hint.Margin = new Thickness(8, 0, 0, 0);
        _hint.VerticalAlignment = VerticalAlignment.Center;
        _hint.IsHitTestVisible = false;

        _box.Background = Brushes.Transparent;
        _box.Foreground = Ui.FieldInk;
        _box.BorderThickness = new Thickness(0);
        _box.FontSize = Ui.BodySize;
        _box.Padding = new Thickness(8, 0, 4, 0);
        _box.VerticalContentAlignment = VerticalAlignment.Center;
        _box.CaretBrush = Ui.FieldInk;
        _box.SelectionBrush = Ui.Selection;
        AutomationProperties.SetName(_box, label);
        AutomationProperties.SetHelpText(_box, hint);

        _box.TextChanged += (_, _) => { ShowHint(); if (!_updating) Offer(); };
        _box.LostFocus += (_, _) => { Close(); Committed?.Invoke(); };
        _box.PreviewKeyDown += OnKey;
        _box.GotKeyboardFocus += (_, _) => _frame.BorderBrush = Ui.Accent;
        _box.LostKeyboardFocus += (_, _) => _frame.BorderBrush = Ui.CardEdge;

        var field = new Grid();
        field.Children.Add(_hint);
        field.Children.Add(_box);

        _frame.Child = field;
        _frame.Background = Ui.FieldFill;
        _frame.BorderBrush = Ui.CardEdge;
        _frame.BorderThickness = new Thickness(1);
        _frame.CornerRadius = new CornerRadius(6);

        BuildPopup(label);

        Width = width;
        Height = 26;
        Children.Add(_frame);
        Children.Add(_popup);
    }

    public string Text
    {
        get => _box.Text;
        set
        {
            if (_box.Text == value) return;
            _updating = true;
            try { _box.Text = value; }
            finally { _updating = false; }
            ShowHint();
        }
    }

    /// <summary>Where completions come from. Given the fragment, returns candidates.</summary>
    public Func<string, IEnumerable<string>> Source
    {
        set => _source = value ?? (_ => Array.Empty<string>());
    }

    // ---- popup --------------------------------------------------------------

    private void BuildPopup(string label)
    {
        _list.Background = Ui.PopupFill;
        _list.Foreground = Ui.FieldInk;
        _list.BorderThickness = new Thickness(0);
        _list.FontSize = Ui.BodySize;
        _list.MaxHeight = 220;
        AutomationProperties.SetName(_list, label);

        var item = new Style(typeof(ListBoxItem));
        item.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8, 4, 8, 4)));
        item.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
        item.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
        item.Setters.Add(new Setter(Control.ForegroundProperty, Ui.FieldInk));

        var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Control.BackgroundProperty, Picked));
        item.Triggers.Add(hover);

        var chosen = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
        chosen.Setters.Add(new Setter(Control.BackgroundProperty, Picked));
        item.Triggers.Add(chosen);

        _list.ItemContainerStyle = item;
        // Taken on the press, and the press kept from the list: a ListBoxItem
        // takes the focus on mouse-down, the box lost it, and its LostFocus
        // closed the popup and committed the fragment typed so far - "Ji"
        // became the tag, not the "Jita" under the pointer.
        _list.PreviewMouseLeftButtonDown += (_, e) =>
        {
            var at = e.OriginalSource as DependencyObject;
            while (at is not null and not ListBoxItem) at = VisualTreeHelper.GetParent(at);
            if (at is not ListBoxItem row) return;
            _list.SelectedItem = row.Content;
            e.Handled = true;
            Accept();
        };

        _popup.Child = new Border
        {
            Child = _list,
            Background = Ui.PopupFill,
            BorderBrush = Ui.CardEdge,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(2),
            MinWidth = 180,
        };
        _popup.PlacementTarget = _frame;
        _popup.Placement = PlacementMode.Bottom;
        _popup.StaysOpen = false;
        _popup.AllowsTransparency = true;
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (_popup.IsOpen)
        {
            switch (e.Key)
            {
                case Key.Down:
                    Step(1);
                    e.Handled = true;
                    return;
                case Key.Up:
                    Step(-1);
                    e.Handled = true;
                    return;
                case Key.Enter:
                case Key.Tab:
                    Accept();
                    e.Handled = true;
                    return;
                case Key.Escape:
                    Close();
                    e.Handled = true;
                    return;
            }
        }

        if (e.Key != Key.Enter) return;
        Committed?.Invoke();
        e.Handled = true;
    }

    private void Step(int delta)
    {
        if (_list.Items.Count == 0) return;

        var at = _list.SelectedIndex + delta;
        if (at < 0) at = _list.Items.Count - 1;
        if (at >= _list.Items.Count) at = 0;

        _list.SelectedIndex = at;
        _list.ScrollIntoView(_list.Items[at]);
    }

    /// <summary>
    /// Offers completions for the piece after the last comma - the one the caret is
    /// in. Below the threshold the popup stays shut: on a corpus of fifteen hundred
    /// systems, one letter is not a question.
    /// </summary>
    private void Offer()
    {
        var fragment = CurrentPiece(out _, out _);
        if (fragment.Length < Threshold) { Close(); return; }

        var matches = _source(fragment).Take(MaxSuggestions).ToList();
        if (matches.Count == 0 ||
            (matches.Count == 1 && matches[0].Equals(fragment, StringComparison.OrdinalIgnoreCase)))
        {
            Close();
            return;
        }

        _list.ItemsSource = matches;
        _list.SelectedIndex = 0;
        _popup.IsOpen = true;
    }

    private void Accept()
    {
        if (_list.SelectedItem is not string picked) { Close(); return; }

        CurrentPiece(out var start, out var end);

        var head = _box.Text[..start];
        var tail = _box.Text[end..];
        var text = head + picked + tail;

        _updating = true;
        try
        {
            _box.Text = text;
            _box.CaretIndex = (head + picked).Length;
        }
        finally { _updating = false; }

        ShowHint();
        Close();
        Committed?.Invoke();
    }

    /// <summary>The piece of the list the caret sits in, and where it starts and ends.</summary>
    private string CurrentPiece(out int start, out int end)
    {
        var text = _box.Text;
        var caret = Math.Clamp(_box.CaretIndex, 0, text.Length);

        start = text.LastIndexOf(',', Math.Max(0, caret - 1)) + 1;
        end = text.IndexOf(',', caret);
        if (end < 0) end = text.Length;

        // Leading space after the comma belongs to the separator, not the name.
        while (start < end && text[start] == ' ') start++;

        return text[start..end].Trim();
    }

    private void Close()
    {
        _popup.IsOpen = false;
        _list.ItemsSource = null;
    }

    private void ShowHint() =>
        _hint.Visibility = _box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
}
