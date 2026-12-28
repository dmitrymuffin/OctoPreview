using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using OctoPreview.Controls;
using OctoPreview.Diagnostics;
using OctoPreview.Input;
using OctoPreview.Interop;
using OctoPreview.Localization;
using Xunit;

namespace OctoPreview.Tests.Diagnostics;

/// <summary>
/// Living through what Windows does: a freeze written down with what the thread
/// was doing, a burst of desk events handed on as one, the mouse hook put back,
/// and the way back from a settings file the tool will not start with.
/// </summary>
public sealed class LivenessTests
{
    /// <summary>A window thread of its own, with a dispatcher running on it, for as long as the test needs.</summary>
    private sealed class UiThread : IDisposable
    {
        public Dispatcher Dispatcher { get; }
        private readonly Thread _thread;

        public UiThread()
        {
            Dispatcher? made = null;
            using var ready = new ManualResetEventSlim();
            _thread = new Thread(() =>
            {
                made = Dispatcher.CurrentDispatcher;
                ready.Set();
                Dispatcher.Run();
            }) { IsBackground = true };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
            ready.Wait();
            Dispatcher = made!;
        }

        public void Dispose()
        {
            Dispatcher.InvokeShutdown();
            _thread.Join(TimeSpan.FromSeconds(2));
        }
    }

    [Fact]
    public void AFreezeIsWrittenDownWithWhatTheThreadWasDoingAndHowLongItLasted()
    {
        using var ui = new UiThread();
        using var watch = new HangWatch(ui.Dispatcher);

        string? froze = null;
        var thawed = TimeSpan.MinValue;
        using var back = new ManualResetEventSlim();
        watch.Froze += doing => froze = doing;
        watch.Thawed += took => { thawed = took; back.Set(); };
        watch.Start();

        Thread.Sleep(600);   // a few answered knocks first: a thread that answers is not frozen
        Assert.Null(froze);

        ui.Dispatcher.BeginInvoke(() =>
        {
            HangWatch.Doing("a test holding the thread");
            Thread.Sleep(3000);
        });

        Assert.True(back.Wait(TimeSpan.FromSeconds(8)), "the thaw was never reported");
        Assert.NotNull(froze);
        Assert.Contains("a test holding the thread", froze);
        Assert.InRange(thawed.TotalSeconds, 2.0, 5.0);
    }

    /// <summary>
    /// 02.12: clicks on two previews acted on 23-98 ms apart, the first
    /// overtaken - held behind the window's thread. A stall that short is no
    /// freeze, but it is written down, with what the thread was doing; an
    /// answering thread writes nothing.
    /// </summary>
    [Fact]
    public void AShortStallIsWrittenDownButAnAnsweringThreadIsNot()
    {
        using var ui = new UiThread();
        using var watch = new HangWatch(ui.Dispatcher);

        var lates = new System.Collections.Concurrent.ConcurrentQueue<(TimeSpan Late, string Doing)>();
        using var seen = new ManualResetEventSlim();
        string? froze = null;
        watch.Late += (late, doing) => { lates.Enqueue((late, doing)); seen.Set(); };
        watch.Froze += doing => froze = doing;
        watch.Start();

        Thread.Sleep(1000);
        Assert.Empty(lates);

        ui.Dispatcher.BeginInvoke(() =>
        {
            HangWatch.Doing("a test holding the thread a moment");
            Thread.Sleep(600);
        });

        Assert.True(seen.Wait(TimeSpan.FromSeconds(4)), "the stall was never reported");
        Assert.Null(froze);
        Assert.True(lates.TryDequeue(out var first));
        Assert.InRange(first.Late.TotalMilliseconds, 300, 1000);
        Assert.Contains("a test holding the thread a moment", first.Doing);
    }

    [Fact]
    public void InputLagIsTheDistanceFromTheInputsOwnStamp()
    {
        Assert.InRange(InputLag.Since(Environment.TickCount - 40), 40, 1000);

        // A stamp from just before the tick wrapped is a few milliseconds old, not 49 days.
        Assert.InRange(InputLag.Since(unchecked(Environment.TickCount - 5)), 5, 1000);

        // A stamp from the future (clock read before the message) is no lag at all.
        Assert.Equal(0, InputLag.Since(Environment.TickCount + 1000));
    }

    [Fact]
    public void ABurstOfDeskEventsIsHandedOnOnceWithEveryReason()
    {
        using var ui = new UiThread();
        var watch = ui.Dispatcher.Invoke(() => new DeskWatch(ui.Dispatcher));

        var calls = 0;
        string? said = null;
        using var done = new ManualResetEventSlim();
        watch.Changed += why => { calls++; said = why; done.Set(); };

        // A wake, as Windows sends it: a power event, then the screens, then the power again.
        watch.Post("resume");
        watch.Post("display");
        watch.Post("resume");

        Assert.True(done.Wait(TimeSpan.FromSeconds(5)));
        Thread.Sleep(300);
        Assert.Equal(1, calls);
        Assert.Equal("resume, display", said);

        ui.Dispatcher.Invoke(watch.Dispose);
    }

    [Fact]
    public void TheMouseHookCanBePutBack()
    {
        Sta.Run(() =>
        {
            using var hook = new MouseHook();
            Assert.True(hook.IsActive);
            Assert.True(hook.Renew());
            Assert.True(hook.IsActive);
        });
    }

    [Fact]
    public void PuttingTheSettingsAsideKeepsThemUnderADatedName()
    {
        using var dir = new TempFolder("octo-safe");
        var config = dir.File("config.json");
        File.WriteAllText(config, "{ \"Language\": \"ru\", \"Broken\": [ }");

        // Read for the question before the file is loaded - and a broken one still
        // answers: in the system's language, the best guess there is.
        Assert.Equal(OctoPreview.Localization.L.SystemCode(), SafeStart.LanguageIn(config));
        File.WriteAllText(config, "{ \"Language\": \"ru\" }");
        Assert.Equal("ru", SafeStart.LanguageIn(config));

        var aside = SafeStart.PutAside(config, new DateTime(2026, 10, 2, 9, 30, 0));

        Assert.False(File.Exists(config));
        Assert.NotNull(aside);
        Assert.True(File.Exists(aside));
        Assert.EndsWith("config.put-aside-20261002-093000.json", aside);
        Assert.Equal("{ \"Language\": \"ru\" }", File.ReadAllText(aside));

        // Nothing to put aside is not an error.
        Assert.Null(SafeStart.PutAside(config, DateTime.Now));
    }

    [Fact]
    public void TheSafeStartQuestionIsAskedInThePlayersLanguage()
    {
        var path = Page.PictureWanted("OCTOPREVIEW_SHOT_SAFE");

        Sta.Run(() =>
        {
            var language = L.Current;
            L.Current = L.Parse("ru");
            try
            {
                var ask = new SafeStartWindow(@"C:\Users\pilot\AppData\Roaming\OctoPreview\config.json");
                var content = (FrameworkElement)ask.Content;
                var buttons = System.Linq.Enumerable.ToList(System.Linq.Enumerable.Select(
                    Page.All<System.Windows.Controls.Button>(content), b => b.Content as string));
                Assert.Equal(new[] { L.T("SafeStartNormal"), L.T("SafeStartNoOverlays"), L.T("SafeStartFresh") }, buttons);

                if (path is not null)
                {
                    ask.Content = null;
                    Page.Picture(content, path, 480, 420);
                }
            }
            finally { L.Current = language; }
        });
    }
}
