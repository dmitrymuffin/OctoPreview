using System.Windows.Input;
using OctoPreview.Input;
using Xunit;

namespace OctoPreview.Tests.Input;

/// <summary>
/// A gesture the player set has to mean the same thing wherever a pilot is
/// shown. A group as tiles and the same group as a compact list are the same
/// group, and a hand that learned one thing must not find it works on half the
/// screen - so the comparison lives once, here, rather than once per window.
/// </summary>
public sealed class GestureMatchTests
{
    private static readonly Gesture Middle = Gesture.FromButton(ModifierKeys.None, MouseButton.Middle);
    private static readonly Gesture ShiftLeft = Gesture.FromButton(ModifierKeys.Shift, MouseButton.Left);

    [Fact]
    public void TheButtonAndTheModifiersBothHaveToAgree()
    {
        Assert.True(Middle.Matches(MouseButton.Middle, ModifierKeys.None));
        Assert.False(Middle.Matches(MouseButton.Left, ModifierKeys.None));

        // Exactly, not loosely: a gesture on the plain button firing while
        // Shift is down would make the Shift gesture unreachable.
        Assert.False(Middle.Matches(MouseButton.Middle, ModifierKeys.Shift));

        Assert.True(ShiftLeft.Matches(MouseButton.Left, ModifierKeys.Shift));
        Assert.False(ShiftLeft.Matches(MouseButton.Left, ModifierKeys.None));
    }

    [Fact]
    public void AnUnboundOrKeyboardGestureNeverMatchesAClick()
    {
        Assert.False(Gesture.None.Matches(MouseButton.Left, ModifierKeys.None));

        // A key is not a click, however it was written down.
        Assert.False(Gesture.FromKey(ModifierKeys.Alt, Key.F9).Matches(MouseButton.Left, ModifierKeys.Alt));
    }
}
