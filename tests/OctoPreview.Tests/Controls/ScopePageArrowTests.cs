using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OctoPreview.Controls;
using Xunit;

namespace OctoPreview.Tests.Controls;

/// <summary>
/// Narrow the window, and the settings column became a closed drawer with no
/// sign it was there. Now a strip with an arrow stands at the right edge, and a
/// click widens the window until the column is back.
/// </summary>
public sealed class ScopePageArrowTests
{
    private sealed class Page3 : ScopePage
    {
        public Page3() : base(220, new Border { Background = Brushes.DimGray }) { Blocks.Children.Add(new TextBlock { Text = "settings" }); }
    }

    private static Border? Strip(DependencyObject node)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            if (child is Border { Width: 18, Child: TextBlock { Text: "‹" } } strip) return strip;
            if (Strip(child) is { } found) return found;
        }
        return null;
    }

    private static void Settle(Window window)
    {
        window.UpdateLayout();
        window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
        window.UpdateLayout();
    }

    [Fact]
    public void ANarrowWindowShowsTheArrowAndTheArrowWidensIt()
    {
        Sta.Run(() =>
        {
            var page = new Page3();
            var window = new Window
            {
                Content = page, Width = 900, Height = 500, Left = 100, Top = 100,
                ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None,
            };
            window.Show();
            Settle(window);

            var strip = Strip(window)!;
            Assert.NotNull(strip);
            Assert.Equal(Visibility.Visible, strip.Visibility);

            strip.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
            Settle(window);

            Assert.True(page.ActualWidth >= 1100, $"page {page.ActualWidth:0} wide after the click");
            Assert.Equal(Visibility.Collapsed, strip.Visibility);
            Assert.Equal(3, page.ColumnDefinitions.Count);
            Assert.True(page.ColumnDefinitions[2].ActualWidth > 100, "the settings column is back");

            window.Close();
        });
    }

    [Fact]
    public void AWideWindowHasNoArrow()
    {
        Sta.Run(() =>
        {
            var window = new Window
            {
                Content = new Page3(), Width = 1300, Height = 500, Left = 100, Top = 100,
                ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None,
            };
            window.Show();
            Settle(window);

            Assert.Equal(Visibility.Collapsed, Strip(window)!.Visibility);
            window.Close();
        });
    }
}
