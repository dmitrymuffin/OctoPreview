using System;
using System.Linq;
using System.Windows.Shapes;
using OctoPreview.Alerts;
using OctoPreview.Config;
using OctoPreview.Controls;
using Xunit;

namespace OctoPreview.Tests.Alerts;

/// <summary>
/// The meter as a shape, and the feeder that lets it be tuned without a fight.
/// </summary>
public sealed class MeterTests
{
    /// <summary>What the meter drew, as plain numbers: the shapes belong to the thread that made them.</summary>
    private static (double Width, double Left)[] Drawn(MeterReading reading)
    {
        var shapes = Array.Empty<(double, double)>();
        Sta.Run(() =>
        {
            var meter = new MiniMeter { Width = 100, Height = 12 };
            meter.Set(reading);
            shapes = meter.Children.OfType<Rectangle>()
                .Select(r => (r.Width, System.Windows.Controls.Canvas.GetLeft(r)))
                .ToArray();
        });
        return shapes;
    }

    [Fact]
    public void TheBalanceTipsLeftUnderFireAndRightUnderReps()
    {
        // Track, the fill, the zero hairline - in that order.
        var hurt = Drawn(new MeterReading(MeterModel.Balance, Dps: 750, Heal: 0, Net: -750, FullScale: 1500));
        Assert.Equal(3, hurt.Length);
        Assert.Equal(25, hurt[1].Width, 3);                                     // half of the left half
        Assert.Equal(25, hurt[1].Left, 3);                                      // ending at the middle

        var held = Drawn(new MeterReading(MeterModel.Balance, Dps: 0, Heal: 3000, Net: 3000, FullScale: 1500));
        Assert.Equal(50, held[1].Width, 3);                                     // clipped at the full scale
        Assert.Equal(50, held[1].Left, 3);                                      // starting at the middle

        // Level: the track and the zero, nothing tipping either way.
        Assert.Equal(2, Drawn(new MeterReading(MeterModel.Balance, 500, 500, 0, 1500)).Length);
    }

    [Fact]
    public void TheTwoBarsFillAgainstThePlayersOwnScale()
    {
        var bars = Drawn(new MeterReading(MeterModel.Bars, Dps: 750, Heal: 1500, Net: 750, FullScale: 1500));

        // Damage track and fill, repair track and fill.
        Assert.Equal(4, bars.Length);
        Assert.Equal(50, bars[1].Width, 3);
        Assert.Equal(100, bars[3].Width, 3);
    }

    [Fact]
    public void TheFeederGoesInByTheSameDoorALogLineDoes()
    {
        Sta.Run(() =>
        {
            var stats = new LiveStats { Window = TimeSpan.FromSeconds(1) };
            var feeder = new MeterFeeder(stats) { Character = "Fake Pilot 24", Dps = 1000, Repair = 500 };

            // Five seconds of steps a fifth of a second apart, on a clock of our own.
            var at = DateTime.UtcNow;
            for (var i = 0; i < 25; i++) feeder.Feed(at = at.AddSeconds(0.2));

            var rates = stats.Rates("Fake Pilot 24", at);
            Assert.InRange(rates.PveDps, 900, 1150);
            Assert.InRange(rates.HealPs, 450, 575);
            Assert.Equal(0, rates.PvpDps);

            // Nobody chosen: nothing is fed.
            var idle = new LiveStats();
            new MeterFeeder(idle).Feed(at);
            Assert.True(idle.Rates("", at).Quiet);
        });
    }
}
