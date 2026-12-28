using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using OctoPreview.Controls;
using Xunit;

namespace OctoPreview.Tests.Controls;

/// <summary>
/// The colour as one button: it says what is in force - the inherited colour
/// by the name of where it comes from, or the colour itself - and a pick on its
/// card closes the card and is passed on, as does a typed colour.
/// </summary>
public sealed class ColourButtonTests
{
    private static T Field<T>(ColourButton button, string name) =>
        (T)typeof(ColourButton).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(button)!;

    private static FrameworkElement[] Choices(ColourButton button, string id) =>
        Descendants(Field<Border>(button, "_card")).OfType<FrameworkElement>()
            .Where(e => AutomationProperties.GetAutomationId(e) == id).ToArray();

    private static System.Collections.Generic.IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var deeper in Descendants(child)) yield return deeper;
        }
    }

    private static void Activate(FrameworkElement choice) =>
        choice.GetType().GetMethod("Activate")!.Invoke(choice, null);

    [Fact]
    public void ItSaysWhatIsInForceAndAPickClosesTheCard()
    {
        Sta.Run(() =>
        {
            var lavender = Color.FromRgb(167, 139, 250);
            var button = new ColourButton(inheritable: true, "Фон");
            button.ShowInherited(lavender, "как у группы");
            button.Show(null);

            Assert.Equal("как у группы", AutomationProperties.GetName(button));
            Assert.Equal(lavender, ((SolidColorBrush)Field<Border>(button, "_dot").Background).Color);

            Color? got = Colors.Black;
            button.Picked += c => got = c;
            var popup = Field<Popup>(button, "_popup");

            popup.IsOpen = true;
            var swatches = Choices(button, "colour.swatch");
            Assert.Equal(5, swatches.Length);
            Activate(swatches[0]);
            Assert.False(popup.IsOpen);
            Assert.NotNull(got);
            Assert.StartsWith("#", AutomationProperties.GetName(button));

            popup.IsOpen = true;
            Activate(Choices(button, "colour.inherit").Single());
            Assert.Null(got);
            Assert.Equal("как у группы", AutomationProperties.GetName(button));

            popup.IsOpen = true;
            Activate(Choices(button, "colour.none").Single());
            Assert.Equal(Colors.Transparent, got);
        });
    }

    [Theory]
    [InlineData("#ffb03c", 255, 176, 60)]
    [InlineData("FFB03C", 255, 176, 60)]
    [InlineData("#fb3", 255, 187, 51)]
    public void ATypedColourIsRead(string text, byte r, byte g, byte b) =>
        Assert.Equal(Color.FromRgb(r, g, b), ColourButton.ParseHex(text));

    [Theory]
    [InlineData("")]
    [InlineData("#12345")]
    [InlineData("orange")]
    public void ANonColourIsNot(string text) => Assert.Null(ColourButton.ParseHex(text));
}
