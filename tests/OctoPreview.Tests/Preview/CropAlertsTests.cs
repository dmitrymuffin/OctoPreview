using System;
using System.Linq;
using System.Windows.Media;
using System.Windows.Threading;
using OctoPreview.Clients;
using OctoPreview.Config;
using OctoPreview.Diagnostics;
using OctoPreview.Preview;
using Xunit;

namespace OctoPreview.Tests.Preview;

/// <summary>
/// A crop that asked for its pilot's notifications shows them, by the same
/// rules and on the same beat as the pilot's preview - on real windows, with
/// a pretend client to crop.
/// </summary>
public sealed class CropAlertsTests
{
    [Fact]
    public void ACropOfTheOverviewShowsTheDecloakAndGoesOutWithIt()
    {
        Sta.Run(() =>
        {
            var config = new AppConfig { DeveloperMode = true };   // crops live in developer mode
            var fleet = FakeClients.Build(1);
            var tracker = new ClientTracker(config) { Source = () => fleet };

            var overview = new PinnedRegion { Name = "overview", Character = "Fake Pilot 01", Left = -7000, Top = -7000, ShowAlerts = true };
            var quiet = new PinnedRegion { Name = "cap", Character = "Fake Pilot 01", Left = -7000, Top = -6500 };
            config.PinnedRegions.Add(overview);
            config.PinnedRegions.Add(quiet);

            using var previews = new PreviewManager(config, tracker);
            tracker.Refresh();
            previews.Start();

            var look = new AlertLook { Overlay = true, Fill = true, FillStrength = 30, DurationMs = 600 };
            previews.Notify("Fake Pilot 01", "Decloak", look, Colors.SkyBlue, "DECLOAK", 50);
            Pump(TimeSpan.FromMilliseconds(250));

            Assert.Equal(new[] { "DECLOAK" }, previews.WindowOf(overview)!.OverlayWords.Select(w => w.Text));
            Assert.Empty(previews.WindowOf(quiet)!.OverlayWords);       // did not ask

            // Over with the notification, like the preview.
            Pump(TimeSpan.FromMilliseconds(900));
            Assert.Empty(previews.WindowOf(overview)!.OverlayWords);
        });
    }

    private static void Pump(TimeSpan time)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = time };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }
}
