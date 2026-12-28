using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using OctoPreview.Config;
using OctoPreview.Controls;
using Xunit;
using static OctoPreview.Tests.Page;

namespace OctoPreview.Tests.Controls;

/// <summary>
/// What counts as a click on the background, asked of a real window: the
/// previews page over the tentacles, and WPF's own hit test at points on it.
/// Every empty bit of the page used to count as "not background", because the
/// walk up ran on into the window's frame, which is filled.
/// </summary>
public sealed class KrakenClickTests
{
    [Fact]
    public void EmptyPageAndGlassAreBackgroundButtonsAreNot()
    {
        Sta.Run(() =>
        {
            var kraken = new Kraken(new AppConfig(), () => { });
            var panel = PreviewsPanelTests.BuildForPicture();
            var grid = new Grid();
            grid.Children.Add(kraken);
            grid.Children.Add(panel);
            var window = new Window
            {
                Content = grid, Width = 1400, Height = 900, Left = -20000, Top = -20000,
                ShowActivated = false, WindowStyle = WindowStyle.None, Background = Ui.Window,
            };
            window.Show();
            try
            {
                window.UpdateLayout();
                bool BareAt(double x, double y) => kraken.Bare(window.InputHitTest(new Point(x, y)) as DependencyObject);

                // The inspector's head beside the window's buttons, and low in the navigator's tree.
                Assert.True(BareAt(1250, 25));
                Assert.True(BareAt(150, 800));

                // A button is not background.
                var button = All<ButtonBase>(panel).First(b => b.IsVisible && b.ActualWidth > 10);
                var middle = button.TranslatePoint(new Point(button.ActualWidth / 2, button.ActualHeight / 2), window);
                Assert.False(BareAt(middle.X, middle.Y));
            }
            finally { window.Close(); }
        });
    }
}
