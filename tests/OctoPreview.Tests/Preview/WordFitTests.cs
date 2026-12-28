using System.Linq;
using System.Windows.Media;
using OctoPreview.Alerts;
using OctoPreview.Config;
using OctoPreview.Preview;
using Xunit;

namespace OctoPreview.Tests.Preview;

/// <summary>
/// The words of the notifications on a tile: sized so that all of them fit,
/// never smaller than a word, and the flows left to the numbers.
/// </summary>
public sealed class WordFitTests
{
    /// <summary>Five letters to a word, bar and gap included - near enough to "SCRAM" in bold.</summary>
    private static double Width(int lines) => 3.6;

    [Fact]
    public void OneWordIsLargeAndMoreWordsAreSmaller()
    {
        var one = WordFit.For(178, 95, footTaken: 0, cornerTaken: 0, lines: 1, scale: 1, Width);
        var three = WordFit.For(178, 95, footTaken: 0, cornerTaken: 0, lines: 3, scale: 1, Width);
        var five = WordFit.For(178, 95, footTaken: 0, cornerTaken: 0, lines: 5, scale: 1, Width);

        Assert.True(one.Size > three.Size && three.Size > five.Size, $"{one.Size} / {three.Size} / {five.Size}");
        Assert.Equal(5, five.Lines);
    }

    [Fact]
    public void EveryLineFitsAboveTheFoot()
    {
        for (var lines = 1; lines <= 8; lines++)
        {
            var fit = WordFit.For(178, 95, footTaken: 36, cornerTaken: 60, lines, scale: 1, Width);

            Assert.True(fit.Lines * fit.Size * WordFit.Pitch <= 95 - WordFit.Top - fit.Foot + 0.01, $"{lines} lines at {fit.Size}");
            Assert.True(fit.Size >= WordFit.Smallest);
        }
    }

    [Fact]
    public void WhatDoesNotFitAtTheSmallestSizeIsCutShort()
    {
        var fit = WordFit.For(178, 95, footTaken: 36, cornerTaken: 0, lines: 9, scale: 1, Width);

        // Four lines is what fifty-one pixels hold at the smallest size; the
        // four that stay are then as large as that height allows.
        Assert.Equal(4, fit.Lines);
        Assert.True(fit.Lines * fit.Size * WordFit.Pitch <= 95 - WordFit.Top - fit.Foot + 0.01);
    }

    [Fact]
    public void ALongWordIsAsLargeAsItsLengthAllows()
    {
        var shortWord = WordFit.For(178, 95, 0, 0, lines: 1, scale: 1, _ => 3.6);
        var longWord = WordFit.For(178, 95, 0, 0, lines: 1, scale: 1, _ => 16);

        Assert.True(longWord.Size < shortWord.Size);
        Assert.True(longWord.Size * 16 <= longWord.Wide + 0.01);
    }

    [Fact]
    public void TheRulesOwnSizeIsACeilingNotAPromise()
    {
        var small = WordFit.For(178, 95, 0, 0, lines: 1, scale: 0.5, Width);
        var huge = WordFit.For(178, 95, 0, 0, lines: 1, scale: 3, Width);

        Assert.True(small.Size < huge.Size);
        Assert.True(huge.Size * 3.6 <= huge.Wide + 0.01);       // still inside the tile
    }

    [Fact]
    public void AFlowLightsTheTileButIsNotSpelledOut()
    {
        Assert.True(AlertEngine.IsFlow("DamageInPvp"));
        Assert.True(AlertEngine.IsFlow("DamageInPve"));
        Assert.True(AlertEngine.IsFlow("RemoteRepairReceived"));
        Assert.False(AlertEngine.IsFlow("TackleScram"));
        Assert.False(AlertEngine.IsFlow("Jammed"));

        // The engine hands a flow over with no word; the track then has a wash
        // to paint and nothing to write, on the picture or on the name line.
        var now = new System.DateTime(2026, 10, 1, 12, 0, 0, System.DateTimeKind.Utc);
        var track = new EffectTrack();
        var look = new AlertLook { DurationMs = 0, Overlay = true, Caption = true, Fill = true };
        track.Note("DamageInPvp", look, IncomingColours.Pvp, "", 80, now);
        track.Note("Jammed", look, Colors.Violet, "JAM", 70, now);

        Assert.Equal("DamageInPvp", track.Top(now)!.Key);
        Assert.Equal(new[] { "JAM" }, track.OverlayWords(now).Select(w => w.Text));
        Assert.Equal("JAM", track.CaptionText(now));
    }

    [Fact]
    public void EveryWordKeepsItsRulesColourBesideIt()
    {
        var now = new System.DateTime(2026, 10, 1, 12, 0, 0, System.DateTimeKind.Utc);
        var track = new EffectTrack();
        var look = new AlertLook { DurationMs = 0, Overlay = true };
        track.Note("Jammed", look, Colors.Violet, "JAM", 70, now);
        track.Note("TackleScram", look, Colors.Red, "SCRAM", 90, now);

        var words = track.OverlayWords(now);

        Assert.Equal(new[] { "SCRAM", "JAM" }, words.Select(w => w.Text));
        Assert.Equal(new[] { Colors.Red, Colors.Violet }, words.Select(w => w.Bar));
        Assert.All(words, w => Assert.Equal(Colors.White, w.Ink));
    }
}
