using System.Linq;
using OctoPreview.Config;
using OctoPreview.Preview;
using Xunit;

namespace OctoPreview.Tests.Config;

/// <summary>
/// What a fresh setup starts with, as the owner set it for the first release
/// (28.12): nothing reads the game's logs and no rule is on until the player
/// says so, the frame of the client in front is plain white and still, a
/// preview has no backdrop, the hot group is bright red, and closing the
/// window sends the program to the tray.
/// </summary>
public sealed class FirstStartDefaultsTests
{
    [Fact]
    public void TheGamesLogsAreNotReadUntilThePlayerTurnsItOn() =>
        Assert.False(new AppConfig().WatchGameLogs);

    [Fact]
    public void EveryRuleStartsOff()
    {
        Assert.All(AppConfig.DefaultAlerts(), rule => Assert.False(rule.Enabled));
        Assert.All(new AppConfig().Alerts, rule => Assert.False(rule.Enabled));
    }

    [Fact]
    public void AFileThatSaysOtherwiseKeepsItsAnswer()
    {
        using var dir = new TempFolder("octo-defaults");
        var path = dir.File("config.json");
        System.IO.File.WriteAllText(path, """
            { "WatchGameLogs": true, "Alerts": [ { "Kind": "TackleScram", "Enabled": true } ], "Preview": { "ActiveStyle": "Pulse" } }
            """);

        var config = AppConfig.Load(path);

        Assert.True(config.WatchGameLogs);
        Assert.True(config.Alerts.Single(r => r.Kind == "TackleScram").Enabled);
        Assert.Equal(ActiveFrameStyle.Pulse, config.Preview.ActiveStyle);
    }

    [Fact]
    public void TheActiveFrameIsPlainWhiteAndStill()
    {
        var preview = new AppConfig().Preview;

        Assert.Equal("#FFFFFFFF", preview.ActiveColour);
        Assert.Equal(ActiveFrameStyle.Static, preview.ActiveStyle);
    }

    [Fact]
    public void ClosingTheWindowGoesToTheTray()
    {
        Assert.True(new AppConfig().CloseToTray);

        using var dir = new TempFolder("octo-defaults");
        var path = dir.File("config.json");
        System.IO.File.WriteAllText(path, """{ "CloseToTray": false }""");
        Assert.False(AppConfig.Load(path).CloseToTray);   // a file that chose to quit still quits
    }

    [Theory]
    [InlineData("ru-RU", "ru")]
    [InlineData("ru-KZ", "ru")]
    [InlineData("en-US", "en")]
    [InlineData("uk-UA", "en")]   // the same letters are not the same language
    [InlineData("kk-KZ", "en")]
    [InlineData("de-DE", "en")]
    [InlineData("zh-CN", "en")]
    public void TheLanguageIsRussianOnlyOnARussianWindows(string windows, string language) =>
        Assert.Equal(language, OctoPreview.Localization.L.SystemCode(new System.Globalization.CultureInfo(windows)));

    [Fact]
    public void TheFirstStartSpeaksTheSystemsLanguageAndAFileKeepsItsOwn()
    {
        using var dir = new TempFolder("octo-defaults");

        Assert.Equal(OctoPreview.Localization.L.SystemCode(), AppConfig.Load(dir.File("none.json")).Language);

        foreach (var chosen in new[] { "ru", "en" })
        {
            var path = dir.File(chosen + ".json");
            System.IO.File.WriteAllText(path, $$"""{ "Language": "{{chosen}}" }""");
            Assert.Equal(chosen, AppConfig.Load(path).Language);
        }
    }

    [Fact]
    public void APreviewHasNoBackdrop() =>
        Assert.Equal("#00000000", new AppConfig().Preview.FrameColour);

    [Fact]
    public void TheHotGroupIsBrightRed()
    {
        var group = new AppConfig().EnsureHotGroup("Hot");

        Assert.Equal("#FFFF2020", group.Colour);
    }
}
