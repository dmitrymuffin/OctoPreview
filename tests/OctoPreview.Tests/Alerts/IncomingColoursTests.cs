using System.Linq;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using OctoPreview.Alerts;
using OctoPreview.Config;
using OctoPreview.Controls;
using OctoPreview.Preview;
using Xunit;

namespace OctoPreview.Tests.Alerts;

/// <summary>
/// What is coming in has three colours, and they are the same wherever it is
/// said: orange for rats, red for capsuleers, green for repair.
/// </summary>
public sealed class IncomingColoursTests
{
    [Fact]
    public void EachReadingIsWrittenInItsOwnColour()
    {
        var inks = System.Array.Empty<Color>();
        Sta.Run(() =>
        {
            var block = new TextBlock();
            ReadingText.Write(block, new IncomingRates(PvpDps: 820, PveDps: 310, HealPs: 410), "\n");

            inks = block.Inlines.OfType<Run>()
                .Where(r => r.Text != "\n")
                .Select(r => ((SolidColorBrush)r.Foreground).Color)
                .ToArray();
        });

        Assert.Equal(new[] { IncomingColours.Pvp, IncomingColours.Pve, IncomingColours.Heal }, inks);
    }

    [Fact]
    public void AQuietPilotHasNothingWritten()
    {
        var runs = -1;
        Sta.Run(() =>
        {
            var block = new TextBlock();
            ReadingText.Write(block, new IncomingRates(820, 0, 0), "\n");
            ReadingText.Write(block, default, "\n");
            runs = block.Inlines.Count;
        });

        Assert.Equal(0, runs);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheMetersDamageIsOrangeFromRatsAndRedFromCapsuleers(bool pvp)
    {
        Color fill = default;
        Sta.Run(() =>
        {
            var meter = new MiniMeter { Width = 100, Height = 12 };
            meter.Set(new MeterReading(MeterModel.Balance, Dps: 750, Heal: 0, Net: -750, FullScale: 1500, Pvp: pvp));

            // Track, the fill, the zero hairline - in that order.
            fill = ((SolidColorBrush)meter.Children.OfType<Rectangle>().ElementAt(1).Fill).Color;
        });

        Assert.Equal(pvp ? IncomingColours.Pvp : IncomingColours.Pve, fill);
    }
}
