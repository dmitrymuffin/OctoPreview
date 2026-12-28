using System.Windows.Input;
using OctoPreview.Input;
using OctoPreview.Localization;
using Xunit;

namespace OctoPreview.Tests.Input;

/// <summary>
/// A gesture on the screen reads the way a player names the key - "Alt+~", not
/// "Alt+Oem3" - while what is written into the settings stays as it was.
/// </summary>
public sealed class GestureDisplayTests
{
    [Theory]
    [InlineData("Alt+Oem3", "Alt+~")]
    [InlineData("Alt+Shift+Oem3", "Alt+Shift+~")]
    [InlineData("Ctrl+D1", "Ctrl+1")]
    [InlineData("NumPad5", "Num 5")]
    [InlineData("Shift+OemPlus", "Shift+=")]
    [InlineData("Next", "Page Down")]
    [InlineData("F1", "F1")]
    public void KeysReadByTheirMark(string stored, string shown) => Assert.Equal(shown, Gesture.Display(stored));

    [Fact]
    public void MouseButtonsReadInTheLanguageOfTheWindow()
    {
        Assert.Equal("Shift+" + L.T("Mouse1"), Gesture.Display("Shift+Mouse1"));
        Assert.Equal(L.T("Mouse3"), Gesture.Display("Mouse3"));
    }

    [Fact]
    public void TheStoredFormIsUntouched()
    {
        var gesture = Gesture.FromKey(ModifierKeys.Alt, Key.Oem3);
        Assert.Equal("Alt+Oem3", gesture.ToString());
        Assert.Equal(gesture, Gesture.Parse(gesture.ToString()));
    }

    /// <summary>
    /// "Alt+1" as EVE-O Preview and a hand write it is the key with a one on
    /// it. Read as a number it was the enum's own value - Key.Cancel, a key
    /// that registers and never fires.
    /// </summary>
    [Fact]
    public void ADigitIsTheKeyWithThatDigitOnIt()
    {
        Assert.Equal(Gesture.FromKey(ModifierKeys.Alt, Key.D1), Gesture.Parse("Alt+1"));
        Assert.Equal(Gesture.FromKey(ModifierKeys.None, Key.D0), Gesture.Parse("0"));
        Assert.Equal(Gesture.None, Gesture.Parse("Alt+13"));
        Assert.Equal(Gesture.None, Gesture.Parse("-1"));
    }
}
