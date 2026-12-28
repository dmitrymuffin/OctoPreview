using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows.Input;
using OctoPreview.Hotkeys;
using OctoPreview.Input;
using Xunit;

namespace OctoPreview.Tests.Hotkeys;

/// <summary>
/// One combination, several meanings.
///
/// The player put Mouse4 on the login-screen rotation and on a group, which is
/// reasonable: while windows have no names one thing is worth doing with that
/// button, and afterwards another. So a binding with nothing to do yields the
/// press to the next one, and only a press nobody wanted is passed through to
/// the rest of the machine.
/// </summary>
public sealed class HotkeyFallthroughTests
{
    [Fact]
    public void ABindingWithNothingToDoYieldsToTheNextOne()
    {
        Sta.Run(() =>
        {
            using var manager = new HotkeyManager();
            var log = new List<string>();
            var mouse4 = Gesture.FromButton(ModifierKeys.None, MouseButton.XButton1);

            // Bound in the order the window binds them: login screens first, group after.
            var blanksLeft = 2;
            manager.Register(mouse4, () =>
            {
                if (blanksLeft == 0) return false;
                blanksLeft--;
                log.Add("blank");
                return true;
            });
            manager.Register(mouse4, () => log.Add("group"));

            var pressed = typeof(HotkeyManager).GetMethod("OnMousePressed", BindingFlags.NonPublic | BindingFlags.Instance)!;
            bool Press() => (bool)pressed.Invoke(manager, new object[] { mouse4 })!;

            Assert.True(Press());
            Assert.True(Press());
            Assert.Equal(new[] { "blank", "blank" }, log);

            Assert.True(Press());
            Assert.Equal("group", log.Last());
            Assert.Equal(3, log.Count);

            Assert.True(Press());
            Assert.Equal(2, log.Count(l => l == "group"));
        });
    }

    [Fact]
    public void APressNothingIsBoundToPassesThrough()
    {
        Sta.Run(() =>
        {
            using var manager = new HotkeyManager();
            var mouse4 = Gesture.FromButton(ModifierKeys.None, MouseButton.XButton1);
            manager.Register(mouse4, () => { });

            var pressed = typeof(HotkeyManager).GetMethod("OnMousePressed", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var shifted = Gesture.FromButton(ModifierKeys.Shift, MouseButton.XButton1);

            Assert.False((bool)pressed.Invoke(manager, new object[] { shifted })!);
        });
    }

    [Fact]
    public void WhileAGestureFieldIsArmedEveryBindingStandsAside()
    {
        Sta.Run(() =>
        {
            using var manager = new HotkeyManager();
            var mouse4 = Gesture.FromButton(ModifierKeys.None, MouseButton.XButton1);
            manager.Register(mouse4, () => { });

            var pressed = typeof(HotkeyManager).GetMethod("OnMousePressed", BindingFlags.NonPublic | BindingFlags.Instance)!;
            bool Press() => (bool)pressed.Invoke(manager, new object[] { mouse4 })!;

            Assert.True(Press());

            // Otherwise the press that was meant to fill in the field would be
            // eaten by whatever rotation already owns that button.
            manager.Suspend(true);
            Assert.False(Press());

            manager.Suspend(false);
            Assert.True(Press());
        });
    }
}
