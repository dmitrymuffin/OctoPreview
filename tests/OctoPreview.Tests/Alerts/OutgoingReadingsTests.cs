using System;
using System.Linq;
using OctoPreview.Alerts;
using OctoPreview.Logs;
using OctoPreview.Preview;
using Xunit;

namespace OctoPreview.Tests.Alerts;

/// <summary>
/// The meter's other direction: the pilot's own damage and the reps they give.
/// The Cenotaph evening - 426 590 of breacher ticks over eighteen minutes, about
/// 510 a second while they ran - is what DMG is for. It is written after what
/// is coming in, in its own colours, and it never moves the wash or the scales:
/// those say whether the pilot is holding, and shooting is not being shot.
/// </summary>
public sealed class OutgoingReadingsTests
{
    private static readonly DateTime T0 = new(2026, 10, 6, 16, 32, 51, DateTimeKind.Utc);

    private static LogEvent Ev(EventKind kind, int amount, bool player = false) => new()
    {
        Timestamp = T0, Character = "Fake Pilot 24", Kind = kind, Text = "", Amount = amount, FromPlayer = player,
    };

    [Fact]
    public void OwnDamageAndRepsGivenAreTheirOwnNumbers()
    {
        var stats = new LiveStats { Window = TimeSpan.FromSeconds(2) };
        var t = T0;

        // Four breacher pods ticking: 4 x 131 a second, for a minute.
        for (var i = 0; i < 60; i++)
        {
            for (var pod = 0; pod < 4; pod++) stats.Note(Ev(EventKind.DamageOut, 131), t);
            stats.Note(Ev(EventKind.RemoteRepairGiven, 300), t);
            t = t.AddSeconds(1);
        }

        // Read half way between two ticks: once a second the figure is a saw,
        // and its middle is the honest rate.
        var rates = stats.Rates("Fake Pilot 24", t.AddSeconds(-0.5));
        Assert.InRange(rates.DamageOut, 480, 580);
        Assert.InRange(rates.RepsOut, 270, 330);

        // Nothing of it is incoming.
        Assert.Equal(0, rates.Dps);
        Assert.Equal(0, rates.HealPs);
        Assert.True(rates.InQuiet);
        Assert.False(rates.Quiet);
    }

    [Fact]
    public void WrittenAfterWhatIsComingIn()
    {
        var words = ReadingText.Words(new IncomingRates(820, 310, 410, 510, 300)).Select(w => w.Text).ToList();

        Assert.Equal(new[] { "PVP 820", "PVE 310", "LOGI 410", "DMG 510", "REP 300" },
                     words.Select(w => w.Replace(" ", "").Replace(",", "").Replace(" ", " ")));
    }

    [Fact]
    public void ItsColoursAreNotTheColoursOfBeingHit()
    {
        var incoming = new[] { IncomingColours.Pvp, IncomingColours.Pve, IncomingColours.Heal };

        foreach (var own in new[] { IncomingColours.DamageOut, IncomingColours.RepsOut })
        foreach (var other in incoming)
        {
            var distance = Math.Abs(own.R - other.R) + Math.Abs(own.G - other.G) + Math.Abs(own.B - other.B);
            Assert.True(distance > 150, $"{own} is too close to {other}");
        }
    }
}
