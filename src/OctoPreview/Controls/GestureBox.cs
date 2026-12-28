using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OctoPreview.Input;
using OctoPreview.Localization;

namespace OctoPreview.Controls;

/// <summary>
/// Click it, then press the key or mouse button you want.
///
/// Left click focuses the field rather than being captured, otherwise there would
/// be no way to put the caret in it. Middle and the two side buttons ARE captured,
/// which is the point: switching clients belongs on a thumb button.
///
/// A key that is set shows a small cross under the pointer that clears it. While
/// the field listens, Delete or Backspace clears the key and Esc leaves it as it
/// was: Esc used to clear it too, and a press meant to dismiss something else
/// took the key with it.
/// </summary>
public sealed class GestureBox : Border
{
    private readonly TextBlock _text = new();
    private readonly TextBlock _clear = new()
    {
        Text = "\uE711",
        FontFamily = Ui.IconFont,
        FontSize = 9,
        Foreground = Ui.Faint,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(Ui.Gap2, 0, -2, 0),
        Padding = new Thickness(3),
        Background = Brushes.Transparent,
        Visibility = Visibility.Collapsed,
        Cursor = Cursors.Hand,
    };
    private Gesture _gesture = Gesture.None;
    private bool _capturing;

    public event Action<Gesture>? GestureChanged;

    /// <summary>
    /// True while any field anywhere is waiting for a press. The hotkey manager
    /// listens: a press meant for a field must reach the field, not the binding
    /// that already owns it - otherwise Mouse4 can never be given to a second
    /// rotation, because the first one swallows it on the way.
    /// </summary>
    public static event Action<bool>? CaptureChanged;

    private static int _armed;

    private void SetCapturing(bool on)
    {
        if (_capturing == on) return;
        _capturing = on;
        _armed += on ? 1 : -1;
        CaptureChanged?.Invoke(_armed > 0);
    }

    public GestureBox()
    {
        Focusable = true;
        Background = Ui.FieldFill;
        BorderBrush = Ui.FieldEdge;
        BorderThickness = new Thickness(1);
        Padding = new Thickness(8, 4, 8, 4);
        MinWidth = 110;
        Cursor = Cursors.Hand;

        _text.Foreground = Ui.FieldInk;
        _text.FontSize = Ui.CaptionSize;
        _text.VerticalAlignment = VerticalAlignment.Center;
        _text.TextTrimming = TextTrimming.CharacterEllipsis;
        System.Windows.Automation.AutomationProperties.SetAutomationId(_clear, "key.clear");
        System.Windows.Automation.AutomationProperties.SetName(_clear, L.T("KeyClear"));
        _clear.MouseEnter += (_, _) => _clear.Foreground = Ui.Danger;
        _clear.MouseLeave += (_, _) => _clear.Foreground = Ui.Faint;
        var face = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_clear, Dock.Right);
        face.Children.Add(_clear);
        face.Children.Add(_text);
        Child = face;

        MouseEnter += (_, _) => Render();
        MouseLeave += (_, _) => Render();

        Render();

        GotKeyboardFocus  += (_, _) => { SetCapturing(true);  Render(); };
        LostKeyboardFocus += (_, _) => { SetCapturing(false); Render(); };

        // A bare left click is how the field is armed, so it can never be a gesture
        // itself. Held with a modifier it can be, and Shift+LMB is a natural one.
        PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (!_capturing && ReferenceEquals(e.OriginalSource, _clear))
            {
                Clear();
                e.Handled = true;
                return;
            }
            if (Keyboard.Modifiers != ModifierKeys.None) return;
            Focus();
            e.Handled = true;
        };
        PreviewMouseDown += OnPreviewMouseDown;
        PreviewKeyDown   += OnPreviewKeyDown;
    }

    public Gesture Gesture
    {
        get => _gesture;
        set { _gesture = value; Render(); }
    }

    /// <summary>The cross, or Delete while listening: the key is cleared and the change said.</summary>
    public void Clear()
    {
        if (_gesture.IsEmpty && !_capturing) return;
        Commit(Gesture.None);
    }

    /// <summary>Esc while listening: the field stops listening and the key stays what it was.</summary>
    private void Cancel()
    {
        SetCapturing(false);
        Keyboard.ClearFocus();
        Render();
    }

    private void Commit(Gesture gesture)
    {
        _gesture = gesture;

        // One press sets one gesture, and capture ends there.
        //
        // Staying armed while the field keeps keyboard focus means the very next
        // key pressed anywhere silently rebinds what was just set - and Escape,
        // pressed to dismiss something else entirely, wipes it. Releasing focus on
        // commit makes the field inert again until it is deliberately clicked.
        SetCapturing(false);
        Keyboard.ClearFocus();

        Render();
        GestureChanged?.Invoke(gesture);
    }

    private void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!_capturing) return;

        // Left and right are only gestures with a modifier held: bare left has to be
        // able to focus the field, and swallowing bare right would break context
        // menus everywhere.
        var bare = e.ChangedButton is MouseButton.Left or MouseButton.Right;
        if (bare && Keyboard.Modifiers == ModifierKeys.None) return;

        if (e.ChangedButton is MouseButton.XButton1 or MouseButton.XButton2
                or MouseButton.Middle or MouseButton.Left or MouseButton.Right)
        {
            Commit(Gesture.FromButton(Keyboard.Modifiers, e.ChangedButton));
            e.Handled = true;
        }

        return;
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!_capturing) return;

        // Alt arrives as Key.System with the real key parked in SystemKey.
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key is Key.Escape)
        {
            Cancel();
            e.Handled = true;
            return;
        }

        if (key is Key.Back or Key.Delete)
        {
            Commit(Gesture.None);
            e.Handled = true;
            return;
        }

        // A modifier on its own is not a gesture, it is the player still reaching
        // for the second key.
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
                or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.System)
            return;

        Commit(Gesture.FromKey(Keyboard.Modifiers, key));
        e.Handled = true;
    }

    private void Render()
    {
        if (_capturing)
        {
            _text.Text = _gesture.IsEmpty ? L.T("PressKey") : _gesture.Display();
            _text.Foreground = Ui.Accent;
            BorderBrush = Ui.Accent;
            _clear.Visibility = Visibility.Collapsed;
            return;
        }

        _text.Text = _gesture.IsEmpty ? L.T("Unbound") : _gesture.Display();
        _text.Foreground = _gesture.IsEmpty ? Ui.Faint : Ui.FieldInk;
        BorderBrush = Ui.FieldEdge;
        // Room kept for the cross while a key is set, so the field does not
        // change width under the pointer; it shows only under the pointer.
        _clear.Visibility = _gesture.IsEmpty ? Visibility.Collapsed : IsMouseOver ? Visibility.Visible : Visibility.Hidden;
    }
}
