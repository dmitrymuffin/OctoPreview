using System;
using System.Windows.Threading;
using OctoPreview.Clients;
using OctoPreview.Config;
using OctoPreview.Hotkeys;
using OctoPreview.Preview;
using Xunit;

namespace OctoPreview.Tests.Hotkeys;

/// <summary>
/// 02.12, a tester's build 145, rotation key held: half the steps were overtaken
/// before their window came forward - windows skipped - and every switch ran
/// the whole previews' tick twice, which on his desk stood the roll still for
/// up to a second and a half.
/// </summary>
public sealed class HeldRollTests
{
    [Theory]
    [InlineData(true,  true,  30,  true,  "Dropped")]  // the last press still waits for the thread
    [InlineData(false, true,  33,  true,  "Held")]     // a repeat waits for the window on its way
    [InlineData(false, true,  33,  false, "Acted")]    // ...and goes once it is there
    [InlineData(false, true,  400, true,  "Acted")]    // a fresh press never waits
    [InlineData(false, false, 33,  true,  "Acted")]    // nor does a key that does not repeat
    public void ARepeatWaitsForTheWindowItAskedForAndAPressNever(bool queued, bool repeats, long sinceLast, bool onItsWay, string fate)
    {
        Assert.Equal(fate, HotkeyManager.Fate(queued, repeats, sinceLast, () => onItsWay).ToString());
    }

    [Fact]
    public void AStreamOfForegroundChangesIsLookedAtOnceAGap()
    {
        Sta.Run(() =>
        {
            var previews = new PreviewManager(new AppConfig(), new ClientTracker());
            var looks = 0;
            previews.ForegroundChanged += () => looks++;

            void Pump(int ms)
            {
                var frame = new DispatcherFrame();
                var stop = new DispatcherTimer(TimeSpan.FromMilliseconds(ms), DispatcherPriority.Background,
                    (s, _) => { ((DispatcherTimer)s!).Stop(); frame.Continue = false; }, Dispatcher.CurrentDispatcher);
                stop.Start();
                Dispatcher.PushFrame(frame);
            }

            for (var i = 0; i < 20; i++) previews.RecheckForeground();
            Pump(30);
            Assert.Equal(1, looks);                 // at once, for all twenty

            for (var i = 0; i < 20; i++) previews.RecheckForeground();
            Pump(30);
            Assert.Equal(1, looks);                 // inside the gap: waits
            Pump(200);
            Assert.Equal(2, looks);                 // and the last one is never lost
        });
    }

    [Theory]
    [InlineData(true,  10, true)]   // a repeat before the step is due waits for it
    [InlineData(true,  46, true)]
    [InlineData(true,  47, false)]  // ...and acts once it is
    [InlineData(false, 10, false)]  // a fresh press never waits for the pace
    public void AHeldRollStepsAtItsOwnPace(bool repeat, long sinceActed, bool tooSoon)
    {
        Assert.Equal(tooSoon, HotkeyManager.TooSoon(repeat, sinceActed));
    }
}
