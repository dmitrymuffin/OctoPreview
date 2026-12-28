using System;
using System.Linq;
using OctoPreview.Clients;
using OctoPreview.Config;
using OctoPreview.Preview;
using Xunit;

namespace OctoPreview.Tests.Config;

/// <summary>
/// Crops stay out of everyday builds: a piece of one client over another is
/// what CCP's 2016 statement calls against the rules. Ten quick clicks on the
/// author's portrait turn developer mode on, and it stays on.
/// </summary>
public sealed class DeveloperModeTests
{
    private static readonly DateTime T0 = new(2026, 10, 10, 20, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void TenQuickClicksAndOnlyTen()
    {
        var taps = new DeveloperTaps();
        for (var i = 0; i < 9; i++) Assert.False(taps.Tap(T0.AddMilliseconds(300 * i)));
        Assert.True(taps.Tap(T0.AddMilliseconds(300 * 9)));
    }

    [Fact]
    public void ASlowClickStartsTheCountAgain()
    {
        var taps = new DeveloperTaps();
        for (var i = 0; i < 9; i++) taps.Tap(T0.AddMilliseconds(300 * i));

        // A second's pause, then the tenth: not ten in a row.
        Assert.False(taps.Tap(T0.AddMilliseconds(300 * 8 + 1000)));
    }

    [Fact]
    public void ATypedSwitchOrATypedKeyDoesNotTurnItOn()
    {
        using var dir = new TempFolder("octo-dev");
        var path = dir.File("config.json");

        System.IO.File.WriteAllText(path, "{ \"DeveloperMode\": true }");
        Assert.False(AppConfig.Load(path).DeveloperMode);

        System.IO.File.WriteAllText(path, "{ \"DeveloperKey\": \"AQAAANCMnd8BFdERjHoAwE/Cl+sBAAAA\" }");
        Assert.False(AppConfig.Load(path).DeveloperMode);

        System.IO.File.WriteAllText(path, "{ \"DeveloperKey\": \"on\" }");
        Assert.False(AppConfig.Load(path).DeveloperMode);
    }

    [Fact]
    public void TurningItOffTakesTheKeyAway()
    {
        var config = new AppConfig { DeveloperMode = true };
        Assert.NotNull(config.DeveloperKey);
        config.DeveloperMode = false;
        Assert.Null(config.DeveloperKey);
        Assert.False(config.DeveloperMode);
    }

    [Fact]
    public void OffByDefaultAndKeptWhenSaved()
    {
        Assert.False(new AppConfig().DeveloperMode);

        using var dir = new TempFolder("octo-dev");
        var path = dir.File("config.json");
        var config = AppConfig.Load(path);
        config.DeveloperMode = true;
        config.Save(path);
        Assert.True(AppConfig.Load(path).DeveloperMode);
    }

    [Fact]
    public void WithoutItNoCropIsOpenedThoughItIsKept()
    {
        Sta.Run(() =>
        {
            var config = new AppConfig();
            config.PinnedRegions.Add(new PinnedRegion { Name = "overview", Character = "Alpha", SourceWidth = 200, SourceHeight = 300, Width = 200, Height = 300, Left = -6000, Top = -6000 });

            var windows = new[] { new WindowInfo { Handle = new IntPtr(701), ProcessId = 701, StartedAt = T0, Title = "EVE - Alpha", Character = "Alpha" } }.ToList();
            var tracker = new ClientTracker(config) { Source = () => windows, HealthSource = _ => ClientHealth.Ok };
            tracker.Refresh();
            var previews = new PreviewManager(config, tracker);
            previews.Sync();
            previews.RebuildPinnedRegions();

            var region = config.PinnedRegions.Single();
            Assert.Null(previews.WindowOf(region));          // not on screen
            Assert.Single(config.PinnedRegions);              // and not lost

            config.DeveloperMode = true;
            previews.RebuildPinnedRegions();
            Assert.NotNull(previews.WindowOf(region));

            previews.Dispose();
        });
    }
}
