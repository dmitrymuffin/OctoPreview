using System.Windows;
using OctoPreview.Preview;
using Xunit;

namespace OctoPreview.Tests.Preview;

/// <summary>
/// 02.12, owner: a window taken out of the rotation wears a thick see-through
/// cross across the middle of its picture - the dim alone was easy to miss.
/// </summary>
public sealed class SittingOutCrossTests
{
    [Fact]
    public void TheCrossCoversMostOfThePictureAndGoesWhenThePilotIsBack()
    {
        Sta.Run(() =>
        {
            var owner = new Window { Left = -20000, Top = -20000, Width = 10, Height = 10, ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None };
            owner.Show();
            try
            {
                var overlay = new TileOverlay(owner);
                var wash = (FrameworkElement)overlay.Content;
                wash.Measure(new Size(266, 150));
                wash.Arrange(new Rect(0, 0, 266, 150));

                overlay.SetSittingOut(true);
                var (shown, side, stroke) = overlay.Cross;
                Assert.True(shown);
                Assert.InRange(side, 150 * 0.5, 150 * 0.8);    // big enough to see from across the screen
                Assert.InRange(stroke, side * 0.1, side * 0.25); // thick

                overlay.SetSittingOut(false);
                Assert.False(overlay.Cross.Shown);
                overlay.Close();
            }
            finally { owner.Close(); }
        });
    }
}
