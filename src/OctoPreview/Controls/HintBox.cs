using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace OctoPreview.Controls;

/// <summary>
/// A small text box that shows the shape of what goes in it while it is empty.
///
/// The hint is a separate TextBlock behind the box, not placeholder text inside it.
/// Placeholder-as-text has to be recognised and stripped again on the way out, and
/// every place that forgets ends up parsing the hint as if a person had typed it.
/// </summary>
public sealed class HintBox : Grid
{

    private readonly Border _frame = new();
    private readonly TextBox _box = new();
    private readonly TextBlock _hint = new();

    /// <summary>Raised when the value settles: focus left, or Enter was pressed.</summary>
    public event Action? Committed;

    public HintBox(string hint, double width)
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
        _box.MaxLength = 5;

        _box.TextChanged += (_, _) => ShowHint();
        _box.LostFocus += (_, _) => Committed?.Invoke();
        _box.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            Committed?.Invoke();
            e.Handled = true;
        };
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

        Width = width;
        Height = 26;
        Children.Add(_frame);
    }

    public string Text
    {
        get => _box.Text;
        set { _box.Text = value; ShowHint(); }
    }

    private void ShowHint() =>
        _hint.Visibility = _box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
}
