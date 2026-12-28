using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using OctoPreview.Controls;
using OctoPreview.Input;
using Xunit;
using static OctoPreview.Tests.Page;

namespace OctoPreview.Tests.Controls;

/// <summary>A key that is set can be cleared with one press on its cross, and says so.</summary>
public sealed class GestureBoxTests
{
    [Fact]
    public void TheCrossClearsASetKeyAndSaysSo()
    {
        Sta.Run(() =>
        {
            var box = new GestureBox { Gesture = Gesture.Parse("Alt+F1") };
            Gesture? said = null;
            box.GestureChanged += g => said = g;

            var cross = All<TextBlock>(box).Single(t => AutomationProperties.GetAutomationId(t) == "key.clear");
            // The press arrives at the box, from the cross, as WPF hands it on.
            var press = new MouseButtonEventArgs(InputManager.Current.PrimaryMouseDevice, 0, MouseButton.Left)
            {
                RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent,
                Source = cross,
            };
            box.RaiseEvent(press);

            Assert.NotNull(said);
            Assert.True(said!.IsEmpty);
            Assert.True(box.Gesture.IsEmpty);
            Assert.Equal(Visibility.Collapsed, cross.Visibility);   // nothing left to clear
        });
    }

    [Fact]
    public void ClearingAnEmptyKeySaysNothing()
    {
        Sta.Run(() =>
        {
            var box = new GestureBox();
            var said = 0;
            box.GestureChanged += _ => said++;
            box.Clear();
            Assert.Equal(0, said);
        });
    }
}
