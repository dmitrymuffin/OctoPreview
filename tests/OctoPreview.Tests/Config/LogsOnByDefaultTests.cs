using System.IO;
using OctoPreview.Config;
using Xunit;

namespace OctoPreview.Tests.Config;

/// <summary>
/// Both logs start on. A file from the builds that forced them on says "off"
/// for both only because the switches were locked, so it is turned on once;
/// after that an "off" is the player's and stays.
/// </summary>
public sealed class LogsOnByDefaultTests
{
    [Fact]
    public void ANewConfigHasBothLogsOn()
    {
        var config = new AppConfig();
        Assert.True(config.LogEvents);
        Assert.True(config.DevLog);
    }

    [Fact]
    public void AnOldFilesOffIsTurnedOnOnceAndALaterOffStays()
    {
        using var dir = new TempFolder("octo-logs");
        var path = dir.File("config.json");

        File.WriteAllText(path, """{ "LogEvents": false, "DevLog": false }""");
        var old = AppConfig.Load(path);
        Assert.True(old.LogEvents);
        Assert.True(old.DevLog);

        File.WriteAllText(path, """{ "LogEvents": false, "DevLog": false, "LogsOnByDefault": true }""");
        var chosen = AppConfig.Load(path);
        Assert.False(chosen.LogEvents);
        Assert.False(chosen.DevLog);
    }
}
