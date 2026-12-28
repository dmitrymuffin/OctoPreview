using System.IO;
using OctoPreview.Config;
using Xunit;

namespace OctoPreview.Tests.Alerts;

/// <summary>
/// Volume, per rule and altogether.
///
/// The rules are not equally important and a pack of twenty makes that
/// unmissable: losing the server has to be heard over everything, a rat chewing
/// on a mining barge does not. Before this there was one control - mute - so
/// making the rats bearable meant turning the scram down with them.
/// </summary>
public sealed class VolumeTests
{
    [Fact]
    public void EveryRuleStartsAtFullAndSoDoesTheMaster()
    {
        var config = new AppConfig();

        Assert.Equal(100, config.AlertVolume);
        Assert.All(AppConfig.DefaultAlerts(), r => Assert.Equal(100, r.Volume));
    }

    [Fact]
    public void VolumesSurviveARestart()
    {
        using var dir = new TempFolder("octo-volume");
        var path = dir.File("config.json");

        var config = AppConfig.Load(path);
        config.AlertVolume = 40;
        config.Alerts.Find(r => r.Kind == "Disconnect")!.Volume = 100;
        config.Alerts.Find(r => r.Kind == "DamageInPve")!.Volume = 15;
        config.Save(path);

        var back = AppConfig.Load(path);

        Assert.Equal(40, back.AlertVolume);
        Assert.Equal(100, back.Alerts.Find(r => r.Kind == "Disconnect")!.Volume);
        Assert.Equal(15, back.Alerts.Find(r => r.Kind == "DamageInPve")!.Volume);
    }

    [Fact]
    public void AConfigFromBeforeVolumesIsLoudRatherThanSilent()
    {
        using var dir = new TempFolder("octo-volume");
        var path = dir.File("config.json");

        // The field is simply absent, which in JSON is zero - and zero would
        // mean every alert this player has is silent from the day they update.
        File.WriteAllText(path, """
            { "Alerts": [ { "Kind": "Disconnect", "Enabled": true } ] }
            """);

        var back = AppConfig.Load(path);

        Assert.Equal(100, back.AlertVolume);
        Assert.Equal(100, back.Alerts.Find(r => r.Kind == "Disconnect")!.Volume);
    }
}
