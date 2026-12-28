using System;
using System.Linq;
using System.Windows.Media;
using OctoPreview.Alerts;
using OctoPreview.Config;
using Xunit;

namespace OctoPreview.Tests.Alerts;

/// <summary>
/// The arithmetic of a notification on a tile: when it starts, how it moves,
/// when it goes out, and what it says. A clock of numbers rather than a
/// screen, because a blink that is wrong by a phase is invisible to an eye
/// and obvious to a test.
/// </summary>
public sealed class TileEffectsTests
{
    private static readonly DateTime T0 = new(2026, 9, 13, 20, 0, 0, DateTimeKind.Utc);
    private static readonly Color Red = Color.FromRgb(255, 0, 0);

    private static AlertLook Fixed(int ms, Blink blink = Blink.Steady, int period = 500) =>
        new() { DurationMs = ms, Blink = blink, PeriodMs = period };

    private static AlertLook Lasting(Blink blink = Blink.Blink, int period = 500) =>
        new() { DurationMs = 0, Blink = blink, PeriodMs = period };

    [Fact]
    public void AFixedNotificationRunsForItsDurationAndNotASecondMore()
    {
        var track = new EffectTrack();
        track.Note("PvE", Fixed(3000), Red, "PVE", 30, T0);

        Assert.NotNull(track.Top(T0.AddMilliseconds(2999)));
        Assert.Null(track.Top(T0.AddMilliseconds(3000)));

        Assert.True(track.Prune(T0.AddSeconds(4)));
        Assert.False(track.Any);
    }

    [Fact]
    public void AnEventOfTheSameRuleExtendsTheNotificationRatherThanRestartingIt()
    {
        // "While it lasts": every new line moves the end out by the grace,
        // and the start - which the blink counts from - stays where it was.
        var track = new EffectTrack();
        track.Note("Pvp", Lasting(), Red, "PVP", 80, T0);
        track.Note("Pvp", Lasting(), Red, "PVP", 80, T0.AddSeconds(2));

        var only = Assert.Single(track.Effects);
        Assert.Equal(T0.AddSeconds(2), only.LastSeen);

        Assert.NotNull(track.Top(T0.AddSeconds(4.9)));      // 2 s + 3 s grace
        Assert.Null(track.Top(T0.AddSeconds(5)));
    }

    [Fact]
    public void AFixedNotificationRunsFromItsLastLineNotItsFirst()
    {
        // A scram is logged once per cycle, every few seconds. Five seconds
        // from the first line went dark between two cycles; five seconds from
        // the last line stays lit as long as the cycles keep coming.
        var track = new EffectTrack();
        track.Note("Scram", Fixed(5000), Red, "SCRAM", 90, T0);
        track.Note("Scram", Fixed(5000), Red, "SCRAM", 90, T0.AddSeconds(4));

        var only = Assert.Single(track.Effects);
        Assert.Equal(T0.AddSeconds(4), only.StartedAt);
        Assert.NotNull(track.Top(T0.AddSeconds(8.9)));
        Assert.Null(track.Top(T0.AddSeconds(9)));
    }

    [Fact]
    public void ARuleCanBeToldToStayOffTheList()
    {
        // The five places a notification can appear are separate switches, and
        // the list is the one that did not exist when the other four were
        // written. A rule kept to the previews has to be skipped when the group
        // is a list rather than quietly shouting from a line instead.
        var track = new EffectTrack();

        var tileOnly = Fixed(5000);
        tileOnly.Row = false;
        track.Note("DamageInPve", tileOnly, Red, "PVE", 30, T0);

        var anywhere = Fixed(5000);
        track.Note("TackleScram", anywhere, Red, "SCRAM", 90, T0);

        // The top of everything is the scram, and so is the top of what may
        // show in a list.
        Assert.Equal("TackleScram", track.Top(T0.AddSeconds(1))!.Key);
        Assert.Equal("TackleScram", track.Live(T0.AddSeconds(1)).First(e => e.Look.Row).Key);

        // With the scram gone, the tile still has the PvE rule and the list has
        // nothing at all.
        var later = T0.AddSeconds(6);
        track.Note("DamageInPve", tileOnly, Red, "PVE", 30, later);

        Assert.Equal("DamageInPve", track.Top(later)!.Key);
        Assert.DoesNotContain(track.Live(later), e => e.Look.Row);
    }

    [Fact]
    public void NothingBlinksFasterThanTwiceASecond()
    {
        // A config from the build whose field accepted a hundred milliseconds -
        // ten flashes a second, on a window that can be the whole picture
        // filled with colour, on a dozen tiles at once. It is read as the floor
        // instead, which is two flashes a second and inside every guideline.
        var look = Fixed(5000);
        look.Blink = Blink.Blink;
        look.PeriodMs = 100;

        var track = new EffectTrack();
        track.Note("TackleScram", look, Red, "SCRAM", 90, T0);
        var effect = track.Effects[0];

        // A tenth of a second apart: at the asked-for period these two moments
        // are a whole cycle apart and identical; at the floor they are not.
        var lit = EffectTrack.Phase(effect, T0);
        var later = EffectTrack.Phase(effect, T0.AddMilliseconds(100));
        var half = EffectTrack.Phase(effect, T0.AddMilliseconds(AlertLook.MinPeriodMs / 2));

        Assert.NotEqual(lit, later);
        Assert.NotEqual(lit, half);

        // And the floor is where the presets already were, so nobody's
        // notifications change speed because the floor arrived.
        Assert.Equal(500, AlertLook.MinPeriodMs);
    }

    [Fact]
    public void TheBeatIsTheWallClocksSoAChangeOfOwnerDoesNotJumpIt()
    {
        // Two rules with the same period, begun a quarter-period apart, are
        // at the same phase at any moment: the ring changing hands between
        // them cannot jump.
        var a = new Effect { Key = "a", Look = Fixed(9000, Blink.Blink, 500), Colour = Red, Label = "A", Rank = 1, StartedAt = T0, LastSeen = T0 };
        var b = new Effect { Key = "b", Look = Fixed(9000, Blink.Blink, 500), Colour = Red, Label = "B", Rank = 2, StartedAt = T0.AddMilliseconds(125), LastSeen = T0 };

        foreach (var ms in new[] { 130, 300, 480 })
            Assert.Equal(EffectTrack.Phase(a, T0.AddMilliseconds(ms)), EffectTrack.Phase(b, T0.AddMilliseconds(ms)), precision: 9);
    }

    [Theory]
    [InlineData(Blink.Steady, 0, 1.0)]
    [InlineData(Blink.Steady, 400, 1.0)]
    [InlineData(Blink.Blink, 125, 1.0)]     // the middle of "on"
    [InlineData(Blink.Blink, 250, 0.5)]     // halfway down the eased edge
    [InlineData(Blink.Blink, 375, 0.0)]     // the middle of "off"
    [InlineData(Blink.Blink, 625, 1.0)]     // the next period, on again
    [InlineData(Blink.Pulse, 0, 0.0)]
    [InlineData(Blink.Pulse, 250, 1.0)]
    [InlineData(Blink.Pulse, 500, 0.0)]
    [InlineData(Blink.Pulse, 125, 0.5)]     // a cosine: halfway up at a quarter
    public void ThePhaseFollowsTheMotionAndThePeriod(Blink blink, int ms, double expected)
    {
        var effect = new Effect
        {
            Key = "x", Look = Fixed(10_000, blink, 500), Colour = Red, Label = "X", Rank = 1,
            StartedAt = T0, LastSeen = T0,
        };

        Assert.Equal(expected, EffectTrack.Phase(effect, T0.AddMilliseconds(ms)), precision: 6);
    }

    [Fact]
    public void TheHighestRankOwnsTheRingAndTheNameLineAndEveryWordIsOnThePicture()
    {
        // A scram outranks rat damage however recent the damage is. In a real
        // fight the damage line is newer every second; the ring flipping to it
        // and back on every line was a flicker of colour and words.
        var track = new EffectTrack();
        var word = new AlertLook { DurationMs = 0, Overlay = true, Caption = true };
        var quiet = new AlertLook { DurationMs = 0, Overlay = false, Caption = true };

        track.Note("Scram", word, Red, "SCRAM", 90, T0);
        track.Note("PvE", quiet, Color.FromRgb(255, 140, 60), "PVE", 30, T0.AddSeconds(1));

        var now = T0.AddSeconds(1.5);
        Assert.Equal("Scram", track.Top(now)!.Key);
        Assert.Equal("SCRAM", track.OverlayText(now));     // only the one that asked for a word
        Assert.Equal("SCRAM", track.CaptionText(now));     // one word on the name line, the top one
    }

    [Fact]
    public void AnOverlayWordOfItsOwnBeatsTheLabel()
    {
        var track = new EffectTrack();
        track.Note("Pvp", new AlertLook { Overlay = true, OverlayText = "RUN" }, Red, "PVP", 80, T0);

        Assert.Equal("RUN", track.OverlayText(T0));
    }

    [Fact]
    public void AnOldSettingsFileThatAskedForARingStillLoads()
    {
        // "Frame" was a channel once. A file written then still carries it; it is
        // read past, and the rule keeps everything else it said.
        var rule = System.Text.Json.JsonSerializer.Deserialize<AlertRule>(
            """{ "Kind": "TackleScram", "Look": { "Frame": true, "Fill": true, "FillStrength": 55 } }""")!;

        Assert.True(rule.Look.Fill);
        Assert.Equal(55, rule.Look.FillStrength);
    }
}
