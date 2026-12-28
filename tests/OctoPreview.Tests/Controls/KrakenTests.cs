using System.Windows;
using OctoPreview.Config;
using OctoPreview.Controls;
using Xunit;

namespace OctoPreview.Tests.Controls;

/// <summary>
/// The crab comes on every fifteenth click on the bare background - not the
/// fourteenth, and not while one is already being dragged off.
/// </summary>
public sealed class KrakenTests
{
    [Fact]
    public void EveryFifteenthClickBringsTheCrab()
    {
        Sta.Run(() =>
        {
            var motion = Shell.Motion;
            Shell.Motion = true;
            try
            {
                var kraken = new Kraken(new AppConfig { Backdrop = BackdropMode.Live }, () => { }) { Width = 800, Height = 600 };
                kraken.Measure(new Size(800, 600));
                kraken.Arrange(new Rect(0, 0, 800, 600));
                kraken.UpdateLayout();

                for (var i = 1; i < Kraken.CrabClicks; i++) Assert.False(kraken.Tap());
                Assert.False(kraken.CrabOnScreen);

                Assert.True(kraken.Tap());
                Assert.True(kraken.CrabOnScreen);

                // Clicks while it is on screen do not count towards the next one.
                for (var i = 0; i < Kraken.CrabClicks * 2; i++) Assert.False(kraken.Tap());
            }
            finally { Shell.Motion = motion; }
        });
    }

    [Fact]
    public void NoCrabWhenTheTentaclesAreStillOrOff()
    {
        Sta.Run(() =>
        {
            var motion = Shell.Motion;
            Shell.Motion = true;
            try
            {
                foreach (var mode in new[] { BackdropMode.Still, BackdropMode.Off })
                {
                    var kraken = new Kraken(new AppConfig { Backdrop = mode }, () => { }) { Width = 800, Height = 600 };
                    kraken.Measure(new Size(800, 600));
                    kraken.Arrange(new Rect(0, 0, 800, 600));
                    kraken.UpdateLayout();

                    for (var i = 0; i < Kraken.CrabClicks * 2; i++) Assert.False(kraken.Tap());
                }
            }
            finally { Shell.Motion = motion; }
        });
    }
}
