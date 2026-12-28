using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OctoPreview.Controls;
using Xunit;

namespace OctoPreview.Tests.Controls;

/// <summary>
/// The chip that says a colour is inherited.
///
/// "Как общий" on its own answers the wrong question: the player wants to know
/// which colour they are getting, not only where it came from. So the chip
/// carries a filled dot in the colour it would use, and the dot has to actually
/// be painted - a Background set on a Border that never gets a size shows
/// nothing, and the first version of this looked hollow on screen while every
/// property read back correctly.
/// </summary>
public sealed class ColourPickerTests
{
    [Fact]
    public void TheInheritChipShowsTheColourItWouldUse()
    {
        Sta.Run(() =>
        {
            var lavender = Color.FromRgb(167, 139, 250);

            var picker = new ColourPicker(inheritable: true);
            picker.ShowInherited(lavender, "как общий");
            picker.Show(null);

            var dot = (Border?)typeof(ColourPicker)
                .GetField("_inheritDot", BindingFlags.NonPublic | BindingFlags.Instance)!
                .GetValue(picker);

            Assert.NotNull(dot);
            Assert.Equal(Visibility.Visible, dot!.Visibility);
            Assert.Equal(lavender, ((SolidColorBrush)dot.Background).Color);

            // Laid out and rendered, because "the property is right" is exactly
            // what was true while the dot was invisible.
            picker.Measure(new Size(600, 40));
            picker.Arrange(new Rect(0, 0, 600, 40));
            picker.UpdateLayout();

            Assert.True(dot.ActualWidth > 0);
            Assert.True(dot.ActualHeight > 0);

            var centre = dot.TransformToAncestor(picker).Transform(new Point(dot.ActualWidth / 2, dot.ActualHeight / 2));
            var bitmap = new RenderTargetBitmap(600, 40, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(picker);

            var pixel = new byte[4];
            bitmap.CopyPixels(new Int32Rect((int)centre.X, (int)centre.Y, 1, 1), pixel, 4, 0);

            Assert.Equal(lavender.B, pixel[0]);
            Assert.Equal(lavender.G, pixel[1]);
            Assert.Equal(lavender.R, pixel[2]);
            Assert.Equal(255, pixel[3]);
        });
    }
}
