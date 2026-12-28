using System.IO;
using System.Linq;
using OctoPreview.Config;
using OctoPreview.Alerts;
using Xunit;

namespace OctoPreview.Tests.Config;

/// <summary>
/// Nothing on the name strip unless asked: no notification word, no figure.
/// It flickered. A file from before is quietened once; after that a tick the
/// player puts back stays.
/// </summary>
public sealed class NameBarQuietTests
{
    [Fact]
    public void ANewConfigPutsNothingOnTheNameBar()
    {
        var config = new AppConfig();
        Assert.All(AppConfig.DefaultAlerts(), rule => Assert.False(rule.Look.Caption));
        Assert.All(System.Enum.GetValues<ReadingKind>(), kind => Assert.False(config.Readings.Row(kind).Caption));
        Assert.All(LookPreset.All, preset =>
        {
            var look = new AlertLook();
            preset.ApplyTo(look);
            Assert.False(look.Caption);
            Assert.Same(preset, LookPreset.Of(look));
        });
    }

    [Fact]
    public void AnOldFilesNameBarIsQuietenedOnceAndALaterTickStays()
    {
        using var dir = new TempFolder("octo-namebar");
        var path = dir.File("config.json");

        File.WriteAllText(path, """
            { "Alerts": [ { "Kind": "TackleScram", "Look": { "Caption": true } } ],
              "Readings": { "Rows": { "Pvp": { "Tile": true, "Caption": true, "Compact": true } } } }
            """);
        var old = AppConfig.Load(path);
        Assert.False(old.Alerts.Single(r => r.Kind == "TackleScram").Look.Caption);
        Assert.False(old.Readings.Row(ReadingKind.Pvp).Caption);
        Assert.True(old.Readings.Row(ReadingKind.Pvp).Tile);      // only the name bar goes
        Assert.True(old.NameBarQuiet);

        File.WriteAllText(path, """
            { "NameBarQuiet": true, "Alerts": [ { "Kind": "TackleScram", "Look": { "Caption": true } } ] }
            """);
        Assert.True(AppConfig.Load(path).Alerts.Single(r => r.Kind == "TackleScram").Look.Caption);
    }
}
