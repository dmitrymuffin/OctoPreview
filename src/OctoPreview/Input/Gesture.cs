using System;
using System.Collections.Generic;
using System.Windows.Input;

namespace OctoPreview.Input;

/// <summary>
/// A hotkey: modifiers plus either a keyboard key or a mouse button.
///
/// Mouse buttons are first-class here because the side buttons are where
/// multiboxers actually put client switching - a thumb button is reachable
/// without leaving the mouse, which a function key is not.
/// </summary>
public sealed record Gesture(ModifierKeys Modifiers, Key Key, MouseButton? Button)
{
    public static readonly Gesture None = new(ModifierKeys.None, Key.None, null);

    public bool IsEmpty => Key == Key.None && Button is null;

    /// <summary>Mouse gestures cannot go through RegisterHotKey and need the mouse hook.</summary>
    public bool IsMouse => Button is not null;

    /// <summary>
    /// Whether a press is this gesture. One implementation rather than one per
    /// window: a preview and a compact list answer to the same two gestures, and
    /// the two copies of this comparison were already drifting - the list's knew
    /// only about Shift.
    ///
    /// Modifiers must match exactly. Shift+click is not a click, and a gesture
    /// on the plain button must not fire while a modifier is down, or the
    /// gesture bound to that modifier could never be reached.
    /// </summary>
    public bool Matches(MouseButton button, ModifierKeys modifiers) =>
        IsMouse && Button == button && Modifiers == modifiers;

    public static Gesture FromKey(ModifierKeys modifiers, Key key) => new(modifiers, key, null);

    public static Gesture FromButton(ModifierKeys modifiers, MouseButton button) =>
        new(modifiers, Key.None, button);

    public override string ToString()
    {
        if (IsEmpty) return "";

        var parts = new List<string>();
        if (Modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(ModifierKeys.Alt))     parts.Add("Alt");
        if (Modifiers.HasFlag(ModifierKeys.Shift))   parts.Add("Shift");
        if (Modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");

        parts.Add(Button is { } button ? NameOfButton(button) : Key.ToString());
        return string.Join("+", parts);
    }

    /// <summary>
    /// The gesture as a player reads it: "Alt+~" rather than "Alt+Oem3", "MMB"
    /// rather than "Mouse3". <see cref="ToString"/> stays the stored form - the
    /// one written into config.json and read back - and this is only what is
    /// put on the screen.
    /// </summary>
    public string Display()
    {
        if (IsEmpty) return "";

        var parts = new List<string>();
        if (Modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(ModifierKeys.Alt))     parts.Add("Alt");
        if (Modifiers.HasFlag(ModifierKeys.Shift))   parts.Add("Shift");
        if (Modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");

        parts.Add(Button is { } button ? Localization.L.T("Mouse" + NameOfButton(button)[5..]) : NameOfKey(Key));
        return string.Join("+", parts);
    }

    /// <summary>A stored gesture ("Alt+Oem3") as a player reads it ("Alt+~"); anything unreadable is shown as it is.</summary>
    public static string Display(string? stored) =>
        TryParse(stored, out var gesture) ? gesture.Display() : stored ?? "";

    /// <summary>
    /// A key by the mark on it. Windows names the punctuation keys after their
    /// slot on a US board - Oem3 is the key left of 1 - which no one reads; the
    /// mark of the US layout is what the key is called everywhere a game lists
    /// its binds.
    /// </summary>
    public static string NameOfKey(Key key) => key switch
    {
        >= Key.D0 and <= Key.D9 => ((char)('0' + (key - Key.D0))).ToString(),
        >= Key.NumPad0 and <= Key.NumPad9 => "Num " + (char)('0' + (key - Key.NumPad0)),
        Key.Oem3 => "~",
        Key.OemMinus => "-",
        Key.OemPlus => "=",
        Key.Oem4 => "[",
        Key.Oem6 => "]",
        Key.Oem5 => "\\",
        Key.Oem102 => "\\",
        Key.Oem1 => ";",
        Key.Oem7 => "'",
        Key.OemComma => ",",
        Key.OemPeriod => ".",
        Key.Oem2 => "/",
        Key.Multiply => "Num *",
        Key.Add => "Num +",
        Key.Subtract => "Num -",
        Key.Divide => "Num /",
        Key.Decimal => "Num .",
        Key.Return => "Enter",
        Key.Escape => "Esc",
        Key.Back => "Backspace",
        Key.Capital => "Caps Lock",
        Key.Prior => "Page Up",
        Key.Next => "Page Down",
        Key.Scroll => "Scroll Lock",
        Key.Snapshot => "Print Screen",
        Key.Insert => "Ins",
        Key.Delete => "Del",
        _ => key.ToString(),
    };

    /// <summary>Mouse4 and Mouse5 are what the buttons are called on every mouse box.</summary>
    public static string NameOfButton(MouseButton button) => button switch
    {
        // Numbered rather than named, because "Left" is also the name of a key and
        // "Shift+Left" would then mean two different things depending on the reader.
        MouseButton.Left     => "Mouse1",
        MouseButton.Right    => "Mouse2",
        MouseButton.Middle   => "Mouse3",
        MouseButton.XButton1 => "Mouse4",
        MouseButton.XButton2 => "Mouse5",
        _ => button.ToString(),
    };

    public static bool TryParse(string? text, out Gesture gesture)
    {
        gesture = None;
        if (string.IsNullOrWhiteSpace(text)) return false;

        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return false;

        var modifiers = ModifierKeys.None;
        for (int i = 0; i < parts.Length - 1; i++)
        {
            switch (parts[i].ToLowerInvariant())
            {
                case "ctrl": case "control": modifiers |= ModifierKeys.Control; break;
                case "alt":                  modifiers |= ModifierKeys.Alt; break;
                case "shift":                modifiers |= ModifierKeys.Shift; break;
                case "win": case "windows":  modifiers |= ModifierKeys.Windows; break;
                default: return false;
            }
        }

        var last = parts[^1];

        switch (last.ToLowerInvariant())
        {
            case "mouse1": gesture = FromButton(modifiers, MouseButton.Left);     return true;
            case "mouse2": gesture = FromButton(modifiers, MouseButton.Right);    return true;
            case "mouse3": gesture = FromButton(modifiers, MouseButton.Middle);   return true;
            case "mouse4": gesture = FromButton(modifiers, MouseButton.XButton1); return true;
            case "mouse5": gesture = FromButton(modifiers, MouseButton.XButton2); return true;
        }

        // A digit is the key with that digit on it - EVE-O Preview and a hand
        // write "Alt+1". Enum.TryParse takes a number for the enum's own value:
        // "1" came out as Key.Cancel, a key that registers and never fires.
        if (last.Length == 1 && last[0] is >= '0' and <= '9')
        {
            gesture = FromKey(modifiers, Key.D0 + (last[0] - '0'));
            return true;
        }
        if (last.Length > 0 && (char.IsAsciiDigit(last[0]) || last[0] is '-' or '+')) return false;

        if (Enum.TryParse<Key>(last, ignoreCase: true, out var key) && key != Key.None)
        {
            gesture = FromKey(modifiers, key);
            return true;
        }

        return false;
    }

    /// <summary>Parses, or returns <see cref="None"/> for anything unusable.</summary>
    public static Gesture Parse(string? text) => TryParse(text, out var g) ? g : None;
}
