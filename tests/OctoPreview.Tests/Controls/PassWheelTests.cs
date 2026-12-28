using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OctoPreview.Controls;
using Xunit;

namespace OctoPreview.Tests.Controls;

/// <summary>
/// A list inside a scrolling page that has nothing more to scroll hands the
/// wheel to the page: with the pointer on the transfer page's first column,
/// the page would not move.
/// </summary>
public sealed class PassWheelTests
{
    [Fact]
    public void AListWithNothingToScrollHandsTheWheelOn()
    {
        Sta.Run(() =>
        {
            var inner = Ui.PassWheel(new ScrollViewer { Content = new Border { Height = 10 }, Height = 100 });
            var page = new Border { Child = inner };
            var reached = 0;
            page.AddHandler(UIElement.MouseWheelEvent, new MouseWheelEventHandler((_, _) => reached++), handledEventsToo: false);

            page.Measure(new Size(200, 200));
            page.Arrange(new Rect(0, 0, 200, 200));

            var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, -120) { RoutedEvent = UIElement.PreviewMouseWheelEvent };
            inner.RaiseEvent(wheel);

            Assert.True(wheel.Handled);
            Assert.Equal(1, reached);
        });
    }
}
