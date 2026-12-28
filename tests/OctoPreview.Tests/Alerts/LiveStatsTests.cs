using System;
using OctoPreview.Alerts;
using OctoPreview.Config;
using OctoPreview.Logs;
using Xunit;

namespace OctoPreview.Tests.Alerts;

/// <summary>
/// The readings: damage and repair per second, per pilot - what the volleys
/// in the window carried, over the time they took. These pin what the meter
/// is for: a weapon that fires every few seconds reads as its true rate in
/// whichever second it is read (owner 14.12: "as a rule it shows neither the
/// damage coming in nor the damage going out"), a steady stream reads as its
/// rate, and a stream that stops goes out instead of lingering.
/// </summary>
public sealed class LiveStatsTests
{
    private static readonly DateTime T0 = new(2026, 9, 13, 20, 0, 0, DateTimeKind.Utc);

    private static LiveStats WithWindow(double seconds) => new() { Window = TimeSpan.FromSeconds(seconds) };

    private static LogEvent Shot(string pilot, int amount) => new()
    {
        Timestamp = T0, Character = pilot, Kind = EventKind.DamageOut, Text = "", Amount = amount,
    };

    private static LogEvent Hit(string pilot, int amount, bool player) => new()
    {
        Timestamp = T0, Character = pilot, Kind = EventKind.DamageIn, Text = "",
        Amount = amount, FromPlayer = player,
    };

    private static LogEvent Rep(string pilot, int amount) => new()
    {
        Timestamp = T0, Character = pilot, Kind = EventKind.RemoteRepairReceived, Text = "", Amount = amount,
    };

    [Fact]
    public void ASteadyStreamSettlesAtItsTrueRate()
    {
        // 100 every tenth of a second is 1000 a second.
        var stats = WithWindow(12);
        var t = T0;
        for (var i = 0; i < 300; i++)
        {
            stats.Note(Hit("A", 100, player: false), t);
            t = t.AddSeconds(0.1);
        }

        Assert.InRange(stats.Rates("A", t).PveDps, 950, 1050);
    }

    [Theory]
    [InlineData(3, 1200)]     // a rack of small guns
    [InlineData(7, 6000)]     // a battleship's volley
    [InlineData(13, 20000)]   // a capital's, slower than the window is long
    public void VolleysReadAsTheirRateInWhicheverSecondTheyAreRead(int everySeconds, int volley)
    {
        // The leaky figure this replaces read three times the rate just after a
        // volley and nothing just before the next. Between two volleys the
        // reading now stands still, on the truth.
        var stats = WithWindow(12);
        var last = T0;
        for (var s = 0; s <= 90; s += everySeconds)
        {
            last = T0.AddSeconds(s);
            stats.Note(Shot("A", volley), last);
        }

        var truth = volley / (double)everySeconds;
        for (var after = 0.0; after <= everySeconds; after += 0.5)
        {
            var read = stats.Rates("A", last.AddSeconds(after)).DamageOut;
            Assert.InRange(read, truth * 0.97, truth * 1.03);
        }
    }

    [Fact]
    public void ALateVolleySinksTheReadingAndASilenceEndsIt()
    {
        var stats = WithWindow(12);
        var last = T0;
        for (var s = 0; s <= 70; s += 7) stats.Note(Shot("A", 7000), last = T0.AddSeconds(s));

        var onTime = stats.Rates("A", last.AddSeconds(7)).DamageOut;
        var late = stats.Rates("A", last.AddSeconds(14)).DamageOut;
        var over = stats.Rates("A", last.AddSeconds(35)).DamageOut;

        Assert.InRange(onTime, 970, 1030);                      // the next one could still be on time
        Assert.InRange(late, 450, 550);                         // it is not: one volley over twice the gap
        Assert.Equal(0, over);                                  // three gaps and a little: it has stopped
    }

    [Fact]
    public void AShorterWindowFollowsAChangeSooner()
    {
        // 1000 a second for half a minute, then 200: six seconds on, the sharp
        // end of the dial has mostly arrived and the smooth end is still on its way.
        var sharp = WithWindow(6);
        var smooth = WithWindow(20);
        var t = T0;
        for (var s = 0; s < 36; s++, t = t.AddSeconds(1))
        {
            var amount = s < 30 ? 1000 : 200;
            sharp.Note(Hit("A", amount, player: false), t);
            smooth.Note(Hit("A", amount, player: false), t);
        }

        var quick = sharp.Rates("A", t).PveDps;
        var slow = smooth.Rates("A", t).PveDps;
        Assert.InRange(quick, 180, 400);
        Assert.InRange(slow, 600, 900);
    }

    [Fact]
    public void OneVolleyAloneIsSpreadOutAndThenForgotten()
    {
        // One volley says how much and not how often: it reads as if the next
        // were five seconds away, sinks as none comes, and is gone.
        var stats = WithWindow(12);
        stats.Note(Hit("A", 900, player: false), T0);

        var r0 = stats.Rates("A", T0).PveDps;
        var r5 = stats.Rates("A", T0.AddSeconds(5)).PveDps;
        var r10 = stats.Rates("A", T0.AddSeconds(10)).PveDps;

        Assert.Equal(180, r0);
        Assert.True(r0 > r5 && r5 > r10 && r10 > 0);
        Assert.Equal(0, stats.Rates("A", T0.AddSeconds(25)).PveDps);
    }

    [Fact]
    public void AFightAfterALongQuietStartsFromNothing()
    {
        var stats = WithWindow(12);
        for (var s = 0; s <= 20; s += 2) stats.Note(Shot("A", 2000), T0.AddSeconds(s));

        // Ten minutes on, one volley of another fight: the old ones are not in it.
        var later = T0.AddMinutes(10);
        stats.Note(Shot("A", 500), later);
        Assert.Equal(100, stats.Rates("A", later).DamageOut);
    }

    [Fact]
    public void ReadingTheSameInstantTwiceGivesTheSameAnswer()
    {
        // A reading must not spend the memory it reads, or three surfaces asking
        // for one pilot on one frame would each decay it a little more.
        var stats = WithWindow(2);
        stats.Note(Hit("A", 1000, player: false), T0);

        var once = stats.Rates("A", T0.AddSeconds(1)).PveDps;
        var twice = stats.Rates("A", T0.AddSeconds(1)).PveDps;

        Assert.Equal(once, twice);
    }

    [Fact]
    public void NetIsRepairMinusDamage()
    {
        var stats = WithWindow(2);
        stats.Note(Hit("A", 1000, player: false), T0);
        stats.Note(Rep("A", 600), T0);

        var r = stats.Rates("A", T0);
        Assert.Equal(r.HealPs - r.Dps, r.Net);
        Assert.True(r.Net < 0, "damage outweighs the reps here");
    }

    [Fact]
    public void PilotsAreKeptApartAndAmountlessLinesAreIgnored()
    {
        var stats = WithWindow(5);
        stats.Note(Hit("A", 500, player: false), T0);
        stats.Note(Hit("B", 0, player: false), T0);
        stats.Note(new LogEvent { Timestamp = T0, Character = "B", Kind = EventKind.Decloak, Text = "" }, T0);

        Assert.True(stats.Rates("A", T0).PveDps > 0);
        Assert.True(stats.Rates("B", T0).Quiet);
        Assert.True(stats.Rates("nobody", T0).Quiet);
    }

    [Fact]
    public void PvpAndPveAreKeptApart()
    {
        var stats = WithWindow(3);
        stats.Note(Hit("A", 600, player: true), T0);
        stats.Note(Hit("A", 900, player: false), T0);

        var r = stats.Rates("A", T0);
        Assert.True(r.PvpDps > 0 && r.PveDps > 0);
        Assert.True(r.PveDps > r.PvpDps);
    }

    [Fact]
    public void TheReactionDialIsMonotonicAndInHumanRange()
    {
        var slow = new ReadingsSettings { Reaction = 1 };
        var mid = new ReadingsSettings { Reaction = 50 };
        var fast = new ReadingsSettings { Reaction = 100 };

        Assert.True(fast.Reactivity < mid.Reactivity && mid.Reactivity < slow.Reactivity);
        Assert.InRange(slow.Reactivity.TotalSeconds, 19, 21);
        Assert.InRange(fast.Reactivity.TotalSeconds, 5.5, 6.5);

        // Where the dial starts: a few volleys of most weapons.
        Assert.InRange(new ReadingsSettings().Reactivity.TotalSeconds, 10, 13);
    }
}
