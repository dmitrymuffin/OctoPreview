using System.Windows;
using Xunit;

namespace OctoPreview.Tests;

/// <summary>The smallest the window goes: 960 x 600, and never more than the screen has.</summary>
public sealed class SmallestWindowTests
{
    [Theory]
    [InlineData(1920, 1040, 960, 600)]   // an ordinary screen: the size chosen by eye
    [InlineData(1093, 574, 960, 574)]    // 1366 x 768 at 125 % with the taskbar: as tall as the screen allows
    [InlineData(800, 560, 800, 560)]     // smaller than the smallest: the screen itself
    [InlineData(0, 0, 960, 600)]         // no screen to ask: the size chosen
    public void TheSmallestSizeFitsTheScreen(double workWidth, double workHeight, double width, double height) =>
        Assert.Equal((width, height), MainWindow.SmallestFor(new Size(workWidth, workHeight)));
}
