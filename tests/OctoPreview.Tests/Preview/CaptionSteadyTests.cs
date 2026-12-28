using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Interop;
using OctoPreview.Clients;
using OctoPreview.Config;
using OctoPreview.Interop;
using OctoPreview.Localization;
using OctoPreview.Preview;
using Xunit;

namespace OctoPreview.Tests.Preview;

/// <summary>
/// The name line of a preview is written by the tick: the name, and after it
/// what the window is worth knowing about. The once-a-second look at the
/// clients wrote the bare name over it each time, so "(not responding)", the
/// system or the readings went and came back every second.
/// </summary>
public sealed class CaptionSteadyTests
{
    private const BindingFlags Inside = BindingFlags.NonPublic | BindingFlags.Instance;

    [Fact]
    public void LookingAtTheClientsAgainLeavesTheNameLineAsTheTickWroteIt()
    {
        Sta.Run(() =>
        {
            var window = new Window { Left = -20000, Top = -20000, Width = 200, Height = 100, ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None };
            window.Show();
            var handle = new WindowInteropHelper(window).Handle;
            var pilot = "Fake Pilot 7";

            try
            {
                var config = new AppConfig();
                config.Preview.HideWhenEveInactive = false;
                var tracker = new ClientTracker(config)
                {
                    Source = () => new List<WindowInfo>
                    {
                        new() { Handle = handle, ProcessId = 1, Title = "EVE - " + pilot, Character = pilot, StartedAt = DateTime.Now },
                    },
                    HealthSource = _ => ClientHealth.Hung,
                    ConnectionSource = () => new HashSet<uint>(),
                };
                tracker.Refresh();

                using var previews = new PreviewManager(config, tracker) { ForegroundSource = () => IntPtr.Zero };
                typeof(PreviewManager).GetField("_active", Inside)!.SetValue(previews,
                    new ActiveClient(() => IntPtr.Zero, h => h == handle, _ => false, () => DateTime.UtcNow));
                void Tick() => typeof(PreviewManager).GetMethod("Tick", Inside)!.Invoke(previews, null);
                string Caption()
                {
                    var tile = ((IDictionary)typeof(PreviewManager).GetField("_tiles", Inside)!.GetValue(previews)!).Values.Cast<object>().Single();
                    return ((ThumbnailWindow)tile.GetType().GetProperty("Thumb")!.GetValue(tile)!).Caption;
                }

                previews.Sync();
                Tick();
                var written = Caption();
                Assert.Equal($"{pilot} ({L.T("HealthHung")})", written);

                tracker.Refresh();
                previews.Sync();
                Assert.Equal(written, Caption());
            }
            finally { window.Close(); }
        });
    }
}
