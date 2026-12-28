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
/// No event is drawn over a client's picture - the name and the system are not
/// events and stand over it. A notification lives on a tile
/// without one: a tile that never shows it, or one whose picture the
/// notification puts away - and brings back once it is over and a few seconds
/// have passed since its last line, so a fight cannot turn the preview into a
/// strobe and a long notification does not hold the picture past its own end.
/// </summary>
public sealed class PictureGateTests
{
    private static readonly DateTime T0 = new(2026, 10, 27, 20, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSpan Four = TimeSpan.FromSeconds(4);

    [Fact]
    public void AlwaysAndNeverDoNotListenToEvents()
    {
        var gate = new PictureGate();
        Assert.False(gate.Hidden(PreviewPicture.Always, lit: true, T0, Four));
        Assert.True(gate.Hidden(PreviewPicture.Never, lit: false, T0, Four));

        // A tile that never shows its picture is not waiting for it.
        Assert.False(gate.Returning);
    }

    [Fact]
    public void TheFirstEventPutsThePictureAwayAndTheQuietBringsItBack()
    {
        var gate = new PictureGate();
        Assert.False(gate.Hidden(PreviewPicture.HideOnEvent, lit: false, T0, Four));
        Assert.True(gate.Hidden(PreviewPicture.HideOnEvent, lit: true, T0, Four));

        Assert.False(gate.Returning);

        // The notification is over, but the quiet has not lasted yet: the gate
        // says it is waiting, so the caller keeps asking.
        Assert.True(gate.Hidden(PreviewPicture.HideOnEvent, lit: false, T0.AddSeconds(3.9), Four));
        Assert.True(gate.Returning);
        Assert.False(gate.Hidden(PreviewPicture.HideOnEvent, lit: false, T0.AddSeconds(4), Four));
        Assert.False(gate.Returning);
    }

    [Fact]
    public void AFightIsOneLongAbsenceNotAStrobe()
    {
        // A line every 1.5 s for a minute: the picture goes once and stays away.
        var gate = new PictureGate();
        var flips = 0;
        var was = false;
        for (var tenth = 0; tenth < 700; tenth++)
        {
            var lit = tenth < 600 && tenth % 15 == 0;
            var away = gate.Hidden(PreviewPicture.HideOnEvent, lit, T0.AddSeconds(tenth / 10.0), Four);
            if (away != was) { flips++; was = away; }
        }
        Assert.Equal(2, flips);   // away, and back once it is over
    }

    [Fact]
    public void ALongNotificationCostsItsOwnLengthAndNoMore()
    {
        // One decloak, lit for ten seconds. The quiet runs from the line, so it
        // has long lasted when the notification ends: the picture is back at
        // ten, not at fourteen.
        var gate = new PictureGate();
        for (var s = 0.0; s < 10; s += 0.5)
            Assert.True(gate.Hidden(PreviewPicture.HideOnEvent, lit: true, T0.AddSeconds(s), Four, lastEvent: T0));

        Assert.False(gate.Hidden(PreviewPicture.HideOnEvent, lit: false, T0.AddSeconds(10), Four));
    }

    [Fact]
    public void AFlowComesBackItsQuietAfterTheLastLine()
    {
        // A line every 1.5 s, the last at 18 s. Held "while it lasts", the
        // notification stays lit three seconds past it, to 21; the picture then
        // waits out the rest of the four, to 22.
        var gate = new PictureGate();
        for (var s = 0.0; s < 21; s += 0.5)
        {
            var line = Math.Min(Math.Floor(s / 1.5) * 1.5, 18);
            Assert.True(gate.Hidden(PreviewPicture.HideOnEvent, lit: true, T0.AddSeconds(s), Four, lastEvent: T0.AddSeconds(line)));
        }

        Assert.True(gate.Hidden(PreviewPicture.HideOnEvent, lit: false, T0.AddSeconds(21.9), Four));
        Assert.False(gate.Hidden(PreviewPicture.HideOnEvent, lit: false, T0.AddSeconds(22), Four));
    }

    [Fact]
    public void AnOlderLineDoesNotWindTheQuietBack()
    {
        // Two notifications on one tile: the newer line counts, whichever
        // reported last.
        var gate = new PictureGate();
        gate.Hidden(PreviewPicture.HideOnEvent, lit: true, T0.AddSeconds(5), Four, lastEvent: T0.AddSeconds(5));
        gate.Hidden(PreviewPicture.HideOnEvent, lit: true, T0.AddSeconds(6), Four, lastEvent: T0);

        Assert.True(gate.Hidden(PreviewPicture.HideOnEvent, lit: false, T0.AddSeconds(8.9), Four));
        Assert.False(gate.Hidden(PreviewPicture.HideOnEvent, lit: false, T0.AddSeconds(9), Four));
    }

    [Fact]
    public void TheQuietIsNeverShorterThanTwoSeconds()
    {
        var gate = new PictureGate();
        gate.Hidden(PreviewPicture.HideOnEvent, lit: true, T0, TimeSpan.Zero);
        Assert.True(gate.Hidden(PreviewPicture.HideOnEvent, lit: false, T0.AddSeconds(1.9), TimeSpan.Zero));
        Assert.False(gate.Hidden(PreviewPicture.HideOnEvent, lit: false, T0.AddSeconds(2), TimeSpan.Zero));
    }

    [Fact]
    public void TheReadingsHoldWhileTheMeterHasSomethingToShow()
    {
        // One per cent of the full bar, and never less than one a second.
        Assert.False(PictureGate.ReadingHolds(0, 1500));
        Assert.False(PictureGate.ReadingHolds(14, 1500));
        Assert.True(PictureGate.ReadingHolds(15, 1500));
        Assert.True(PictureGate.ReadingHolds(1, 0));
        Assert.False(PictureGate.ReadingHolds(0, 0));
    }

    [Fact]
    public void TheReadingsKeepAnAbsenceGoingButNeverBeginOne()
    {
        var gate = new PictureGate();

        // Nothing lit: the readings alone do not put the picture away.
        Assert.False(gate.Hidden(PreviewPicture.HideOnEvent, lit: false, T0, Four, held: true));

        // Once away, they keep it away past the quiet...
        gate.Hidden(PreviewPicture.HideOnEvent, lit: true, T0.AddSeconds(1), Four, lastEvent: T0.AddSeconds(1));
        Assert.True(gate.Hidden(PreviewPicture.HideOnEvent, lit: false, T0.AddSeconds(8), Four, held: true));
        Assert.True(gate.Returning);
        Assert.True(gate.Held);

        // ...and the picture is back the moment they have nothing left to show.
        Assert.False(gate.Hidden(PreviewPicture.HideOnEvent, lit: false, T0.AddSeconds(9), Four, held: false));
        Assert.False(gate.Held);
    }

    [Fact]
    public void TheReadingsHoldNoLongerThanTheLongestQuiet()
    {
        var gate = new PictureGate();
        gate.Hidden(PreviewPicture.HideOnEvent, lit: true, T0, Four, lastEvent: T0);
        Assert.True(gate.Hidden(PreviewPicture.HideOnEvent, lit: false, T0.AddSeconds(29.9), Four, held: true));
        Assert.False(gate.Hidden(PreviewPicture.HideOnEvent, lit: false, T0.AddSeconds(30), Four, held: true));
    }

    [Fact]
    public void RatVolleysFurtherApartThanTheQuietAreOneAbsence()
    {
        // The owner's desk, 06.12: a rat volley of 600 every seven seconds for a
        // minute, four seconds of quiet asked, reaction 45. The notification
        // holds three seconds past each line, so the picture used to come back
        // between every two volleys - and the meter with it. Now the readings
        // bridge the gap, and the picture goes once and comes back once.
        // Without the hold: back and away again with every volley.
        Assert.True(Volleys(readingsHold: false).Flips > 2);

        var (flips, awayAtEnd) = Volleys(readingsHold: true);
        Assert.Equal(2, flips);
        Assert.False(awayAtEnd);   // and it did come back, once the meter wound down
    }

    private static (int Flips, bool AwayAtEnd) Volleys(bool readingsHold)
    {
        var settings = new ReadingsSettings { Reaction = 45, FullScale = 1500 };
        var stats = new OctoPreview.Alerts.LiveStats { Window = settings.Reactivity };
        var gate = new PictureGate();
        var flips = 0;
        var was = false;
        DateTime? last = null;

        for (var tenth = 0; tenth < 1200; tenth++)
        {
            var now = T0.AddSeconds(tenth / 10.0);
            if (tenth < 600 && tenth % 70 == 0)
            {
                stats.Note(new OctoPreview.Logs.LogEvent { Timestamp = now, Character = "P", Kind = OctoPreview.Logs.EventKind.DamageIn, Text = "", Amount = 600 }, now);
                last = now;
            }

            var lit = last is { } at && now < at + OctoPreview.Alerts.EffectTrack.Grace;
            var rates = stats.Rates("P", now);
            var held = readingsHold && PictureGate.ReadingHolds(rates.Dps + rates.HealPs, settings.FullScale);
            var away = gate.Hidden(PreviewPicture.HideOnEvent, lit, now, Four, lit ? last : null, held);
            if (away != was) { flips++; was = away; }
        }

        return (flips, was);
    }

    [Fact]
    public void OnARealTileTheWordWaitsForThePictureToGo()
    {
        Sta.Run(() =>
        {
            var config = new AppConfig();
            config.Preview.HideWhenEveInactive = false;
            var fleet = FakeClients.Build(1);
            var tracker = new ClientTracker(config) { Source = () => fleet };

            using var previews = new PreviewManager(config, tracker);
            tracker.Refresh();
            previews.Start();
            var tile = previews.TileOf("Fake Pilot 01")!;
            Assert.False(tile.PictureGone);

            var look = new AlertLook { Overlay = true, Fill = true, FillStrength = 40, DurationMs = 600 };
            previews.Notify("Fake Pilot 01", "TackleScram", look, Colors.Red, "SCRAM", 90);
            Pump(TimeSpan.FromMilliseconds(400));

            Assert.True(tile.PictureGone);
            Assert.Equal(new[] { "SCRAM" }, tile.OverlayWords.Select(w => w.Text));
        });
    }

    [Fact]
    public void OnARealTileThePictureIsBackWhenTheNotificationEnds()
    {
        Sta.Run(() =>
        {
            var config = new AppConfig();
            config.Preview.HideWhenEveInactive = false;
            config.Preview.PictureReturnSeconds = 2;
            var fleet = FakeClients.Build(1);
            var tracker = new ClientTracker(config) { Source = () => fleet };

            using var previews = new PreviewManager(config, tracker);
            tracker.Refresh();
            previews.Start();
            var tile = previews.TileOf("Fake Pilot 01")!;

            // Lit for 1.5 s, two seconds of quiet asked: back at two, on the
            // pulse's beat. Counted from the end, as before, it would still be
            // away at 2.6 (1.5 + 2); left to the once-a-second tick, it came
            // back anywhere up to three.
            var look = new AlertLook { Overlay = true, Fill = true, FillStrength = 40, DurationMs = 1500 };
            previews.Notify("Fake Pilot 01", "Decloak", look, Colors.Orange, "DECLOAK", 50);
            Pump(TimeSpan.FromMilliseconds(400));
            Assert.True(tile.PictureGone);

            Pump(TimeSpan.FromMilliseconds(2200));
            Assert.False(tile.PictureGone);
        });
    }

    [Fact]
    public void OnARealTileTheReadingsKeepThePictureAwayPastTheQuiet()
    {
        Sta.Run(() =>
        {
            var config = new AppConfig();
            config.Preview.HideWhenEveInactive = false;
            config.Preview.PictureReturnSeconds = 2;
            var fleet = FakeClients.Build(1);
            var tracker = new ClientTracker(config) { Source = () => fleet };

            using var previews = new PreviewManager(config, tracker);
            previews.Stats = new OctoPreview.Alerts.LiveStats();
            tracker.Refresh();
            previews.Start();
            var tile = previews.TileOf("Fake Pilot 01")!;

            // A heavy volley and its notification, over in 0.6 s. Two seconds of
            // quiet asked - but the meter still reads hundreds a second at 2.6,
            // so the picture is still away and the meter not cut off.
            var now = DateTime.UtcNow;
            previews.Stats.Note(new OctoPreview.Logs.LogEvent
                { Timestamp = now, Character = "Fake Pilot 01", Kind = OctoPreview.Logs.EventKind.DamageIn, Text = "", Amount = 3000 }, now);
            var look = new AlertLook { Overlay = true, Fill = true, FillStrength = 40, DurationMs = 600 };
            previews.Notify("Fake Pilot 01", "DamageInPve", look, Colors.Orange, "", 10);
            Pump(TimeSpan.FromMilliseconds(2600));

            Assert.True(tile.PictureGone);
        });
    }

    [Fact]
    public void WithThePictureAlwaysOnNothingIsDrawnOverIt()
    {
        Sta.Run(() =>
        {
            var config = new AppConfig();
            config.Preview.HideWhenEveInactive = false;
            config.Preview.Picture = PreviewPicture.Always;
            var fleet = FakeClients.Build(1);
            var tracker = new ClientTracker(config) { Source = () => fleet };

            using var previews = new PreviewManager(config, tracker);
            tracker.Refresh();
            previews.Start();
            var tile = previews.TileOf("Fake Pilot 01")!;

            var look = new AlertLook { Overlay = true, Fill = true, FillStrength = 40, DurationMs = 600 };
            previews.Notify("Fake Pilot 01", "TackleScram", look, Colors.Red, "SCRAM", 90);
            Pump(TimeSpan.FromMilliseconds(400));

            Assert.False(tile.PictureGone);
            Assert.Empty(tile.OverlayWords);
        });
    }

    [Fact]
    public void TheSystemStandsOverThePictureLikeTheName()
    {
        Sta.Run(() =>
        {
            var config = new AppConfig();
            config.Preview.HideWhenEveInactive = false;
            config.Preview.Picture = PreviewPicture.Always;
            var fleet = FakeClients.Build(1);
            var tracker = new ClientTracker(config) { Source = () => fleet };

            using var previews = new PreviewManager(config, tracker);
            previews.Location = new LocationTracker();
            previews.Location.Note("Fake Pilot 01", "J900404", DateTime.UtcNow);
            tracker.Refresh();
            previews.Start();
            var tile = previews.TileOf("Fake Pilot 01")!;
            Pump(TimeSpan.FromMilliseconds(1500));

            Assert.False(tile.PictureGone);
            Assert.Equal("J900404", tile.SystemShown);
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
