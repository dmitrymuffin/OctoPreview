using System.IO;
using System.Linq;
using OctoPreview.Alerts;
using OctoPreview.Config;
using Xunit;

namespace OctoPreview.Tests.Config;

/// <summary>
/// Owner 14.12: the notifications as they come must not be a garland at the
/// worst moment. Only what a pilot drops everything for moves, and that
/// breathes; nothing blinks; a fight is a wash that stands still. A file from
/// before gets the same, once, on the rules nobody touched.
/// </summary>
public sealed class CalmLooksTests
{
    private static AlertRule Rule(string kind) => AppConfig.DefaultAlerts().Single(r => r.Kind == kind);

    [Fact]
    public void NothingBlinksAsItComes() =>
        Assert.DoesNotContain(AppConfig.DefaultAlerts(), rule => rule.Look.Blink == Blink.Blink);

    [Fact]
    public void OnlyWhatGetsYouKilledMovesAndItBreathes()
    {
        var moving = AppConfig.DefaultAlerts().Where(r => r.Look.Blink != Blink.Steady).Select(r => r.Kind).OrderBy(k => k);
        Assert.Equal(new[] { "Disconnect", "TacklePoint", "TackleScram" }, moving);

        Assert.All(new[] { "Disconnect", "TacklePoint", "TackleScram" }, kind =>
        {
            Assert.Same(LookPreset.Alarm, LookPreset.Of(Rule(kind).Look));
            Assert.Equal(5000, Rule(kind).Look.DurationMs);
        });
    }

    [Fact]
    public void AFightIsAWashThatStandsStillForAsLongAsItLasts()
    {
        var pvp = Rule(AlertEngine.DamageInPvp).Look;
        Assert.Same(LookPreset.Noticeable, LookPreset.Of(pvp));
        Assert.True(pvp.WhileItLasts);
        Assert.Equal(Blink.Steady, pvp.Blink);
    }

    [Theory]
    [InlineData("Decloak")]
    [InlineData("Jammed")]
    [InlineData("HoldFull")]
    [InlineData("Depleted")]
    [InlineData("WormholeCollapsed")]
    public void AMomentWorthAGlanceIsAWashAndAWordForThreeSeconds(string kind)
    {
        Assert.Same(LookPreset.Noticeable, LookPreset.Of(Rule(kind).Look));
        Assert.Equal(3000, Rule(kind).Look.DurationMs);
    }

    [Fact]
    public void AnOldFilesUntouchedRulesAreCalmedOnceAndWhatIsTheRulesOwnStays()
    {
        using var dir = new TempFolder("octo-calm");
        var path = dir.File("config.json");

        // The defaults of before, as a file holds them: the blinking alarm on
        // PvP damage with the player's own word and on a point with the
        // player's own ten seconds, the pulse on a decloak - and a scram the
        // player made their own.
        File.WriteAllText(path, """
            { "Alerts": [
              { "Kind": "DamageInPvp", "Look": { "Fill": true, "FillStrength": 40, "Overlay": true, "OverlayText": "pvp", "Blink": "Blink", "PeriodMs": 500, "DurationMs": 0 } },
              { "Kind": "TacklePoint", "Look": { "Fill": true, "FillStrength": 40, "Overlay": true, "Blink": "Blink", "PeriodMs": 500, "DurationMs": 10000 } },
              { "Kind": "Decloak",     "Look": { "Fill": true, "FillStrength": 30, "Overlay": true, "Blink": "Pulse", "PeriodMs": 1000, "DurationMs": 3000 } },
              { "Kind": "TackleScram", "Look": { "Fill": true, "FillStrength": 70, "Overlay": true, "Blink": "Blink", "PeriodMs": 500, "DurationMs": 5000 } }
            ] }
            """);
        var config = AppConfig.Load(path);
        AlertLook Of(string kind) => config.Alerts.Single(r => r.Kind == kind).Look;

        Assert.True(config.CalmLooks);
        Assert.Same(LookPreset.Noticeable, LookPreset.Of(Of("DamageInPvp")));
        Assert.Equal("pvp", Of("DamageInPvp").OverlayText);
        Assert.True(Of("DamageInPvp").WhileItLasts);

        Assert.Same(LookPreset.Alarm, LookPreset.Of(Of("TacklePoint")));
        Assert.Equal(10000, Of("TacklePoint").DurationMs);

        Assert.Same(LookPreset.Noticeable, LookPreset.Of(Of("Decloak")));

        Assert.Equal(Blink.Blink, Of("TackleScram").Blink);     // set by hand: the player's
        Assert.Equal(70, Of("TackleScram").FillStrength);

        // Once: a blink the player puts back afterwards stays.
        File.WriteAllText(path, """
            { "CalmLooks": true, "Alerts": [
              { "Kind": "DamageInPvp", "Look": { "Fill": true, "FillStrength": 40, "Overlay": true, "Blink": "Blink", "PeriodMs": 500, "DurationMs": 0 } }
            ] }
            """);
        Assert.Equal(Blink.Blink, AppConfig.Load(path).Alerts.Single(r => r.Kind == "DamageInPvp").Look.Blink);
    }

    [Fact]
    public void WindowNotShootingHoldsWhileItLastsInAFileToo()
    {
        // Every load used to turn it into five seconds: the rule was not on
        // the list of those that may last, and the word outstayed the silence.
        using var dir = new TempFolder("octo-calm-fire");
        var path = dir.File("config.json");
        AlertLook Loaded() => AppConfig.Load(path).Alerts.Single(r => r.Kind == "NotShooting").Look;

        File.WriteAllText(path, "{ }");
        Assert.True(Loaded().WhileItLasts);

        File.WriteAllText(path, """
            { "Alerts": [ { "Kind": "NotShooting", "Enabled": false, "Look": { "Fill": false, "Overlay": true, "DurationMs": 5000 } } ] }
            """);
        Assert.True(Loaded().WhileItLasts);
        Assert.False(AppConfig.Load(path).Alerts.Single(r => r.Kind == "NotShooting").Enabled);   // off stays off

        Assert.True(AlertLook.CanLast("NotShooting"));
    }

    [Fact]
    public void ANewConfigHasNothingToCalm()
    {
        var config = new AppConfig();
        Assert.DoesNotContain(config.Alerts, rule => rule.Look.Blink == Blink.Blink);
    }
}
