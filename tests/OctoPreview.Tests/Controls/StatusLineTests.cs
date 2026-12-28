using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using OctoPreview.Clients;
using OctoPreview.Controls;
using OctoPreview.Logs;
using OctoPreview.Diagnostics;
using OctoPreview.Localization;
using Xunit;
using static OctoPreview.Tests.Page;

namespace OctoPreview.Tests.Controls;

/// <summary>
/// The status at the foot of the menu says what it is given and nothing else:
/// the resting facts - clients, logs - and, only while it is true, whatever
/// is wrong; in the strip of icons, the lamps alone.
/// </summary>
public sealed class StatusLineTests
{
    /// <summary>A quiet desk: logs found and tailed, nothing wrong.</summary>
    private static StatusFacts Quiet() => new()
    {
        Clients = 3,
        LogsWanted = true,
        LogsFound = true,
        LogsRunning = true,
        LogsRoot = @"C:\logs",
        GamelogsFolder = @"C:\logs\Gamelogs",
    };

    private static string Said(StatusLine line) => string.Join("", Texts(line));

    /// <summary>
    /// A quiet desk says nothing: not the clients, not the logs being read, no
    /// report, no rotation, no build, no load while the load is fine.
    /// </summary>
    [Fact]
    public void AQuietDeskSaysNothing()
    {
        Sta.Run(() =>
        {
            var line = new StatusLine();
            line.Show(Quiet() with { Resources = Sample(), ReportLines = 10 });

            Assert.Empty(Texts(line));

            if (PictureWanted("OCTOPREVIEW_SHOT_STATUS") is { } picture) Picture(line, picture, 200, 80);
        });
    }

    /// <summary>
    /// Memory on its last tenth: a light warning (owner 06.12) - one plain line
    /// with a yellow lamp while it lasts, and gone when it is over.
    /// </summary>
    [Fact]
    public void LowMemoryIsOneQuietLineWhileItLasts()
    {
        Sta.Run(() =>
        {
            var line = new StatusLine();
            var low = new MemoryLimit.Episode(DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow, 59_392, 64_614);
            line.Show(Quiet() with { MemoryLowNow = low });

            Assert.Equal(L.T("StatusMemoryLow", "58", "63"), Said(line));
            Assert.Same(Ui.Sub, All<TextBlock>(line).Single().Foreground);

            line.Show(Quiet());
            Assert.Empty(Texts(line));
        });
    }

    /// <summary>In the strip of icons the words go and the lamps stay, one under another.</summary>
    [Fact]
    public void TheStripKeepsTheLampsOnly()
    {
        Sta.Run(() =>
        {
            var line = new StatusLine();
            line.Show(Quiet() with { SwitchesStuck = true });
            line.Compact = true;

            Assert.Empty(Texts(line));
            Assert.Single(All<System.Windows.Shapes.Ellipse>(line));

            line.Compact = false;
            Assert.Contains(L.T("StatusSwitchStuck"), Said(line));
        });
    }

    /// <summary>
    /// When the tool put the previews away, the line says so and why - with
    /// the way back in the tooltip - and says nothing about it otherwise.
    /// </summary>
    [Fact]
    public void WherePreviewsWentIsSaidOnlyWhenTheyWentAway()
    {
        Sta.Run(() =>
        {
            var line = new StatusLine();
            line.Show(Quiet());
            Assert.DoesNotContain(L.T("StatusAwayEveNotInFront"), Said(line));

            line.Show(Quiet() with { PreviewsAway = OctoPreview.Preview.PreviewsAway.EveNotInFront });
            var said = All<TextBlock>(line).Single(t => System.Windows.Automation.AutomationProperties.GetAutomationId(t) == "status.away");
            Assert.Equal(L.T("StatusAwayEveNotInFront"), said.Text);

            line.Show(Quiet() with { PreviewsAway = OctoPreview.Preview.PreviewsAway.PutAway, OverlayKey = "Alt+F12" });
            said = All<TextBlock>(line).Single(t => System.Windows.Automation.AutomationProperties.GetAutomationId(t) == "status.away");
        });
    }

    [Fact]
    public void ShowingAgainReplacesWhatWasSaid()
    {
        Sta.Run(() =>
        {
            var line = new StatusLine();
            line.Show(Quiet());
            var once = Texts(line).Count;

            line.Show(Quiet());

            Assert.Equal(once, Texts(line).Count);
        });
    }

    [Fact]
    public void TheLogsAreDescribedByWhatIsWrongWithThem()
    {
        Sta.Run(() =>
        {
            var line = new StatusLine();

            line.Show(Quiet() with { LogsFound = false });
            Assert.Contains(L.T("StatusLogsNone"), Said(line));
            Assert.Contains(L.T("StatusLogsBad", @"C:\logs\Gamelogs"), Said(line));   // and where they were looked for

            line.Show(Quiet() with { LogsWanted = false });
            Assert.DoesNotContain(L.T("StatusLogsOff"), Said(line));                // switched off is a choice, not news

            line.Show(Quiet() with { LogsWanted = false, LogsFound = false });     // off, and no folder: nothing is wrong
            Assert.Empty(Said(line));

            line.Show(Quiet() with { LogsRunning = false });
            Assert.Contains(L.T("StatusWatchOff"), Said(line));

            // Who has no log, by name. A pilot with no game log is said once, on
            // that line; one whose game log is read and Local is not, on the second.
            line.Show(Quiet() with
            {
                PilotLogs = new[]
                {
                    new PilotLogs("Fake Pilot 24", LogState.Missing, LogState.Missing),
                    new PilotLogs("Fake Pilot 23", LogState.Read, LogState.Missing),
                    new PilotLogs("Fake Pilot 19", LogState.Read, LogState.Read),
                },
            });
            Assert.Contains(L.T("StatusLogsSilent", "Fake Pilot 24"), Said(line));
            Assert.Contains(L.T("StatusLocalSilent", "Fake Pilot 23"), Said(line));
            Assert.DoesNotContain("Fake Pilot 19", Said(line));

            // Read is not news.
            line.Show(Quiet() with { PilotLogs = new[] { new PilotLogs("Fake Pilot 19", LogState.Read, LogState.Waiting) } });
            Assert.DoesNotContain("Fake Pilot 19", Said(line));
        });
    }

    [Fact]
    public void ALongListOfNamesStopsAtThree()
    {
        Assert.Equal("A, B, C", StatusLine.Names(new[] { "A", "B", "C" }));
        Assert.Equal("A, B, C " + L.T("StatusAndMore", 2), StatusLine.Names(new[] { "A", "B", "C", "D", "E" }));
    }

    [Fact]
    public void AStuckSwitchNamesElevationWhenThatIsTheCause()
    {
        Sta.Run(() =>
        {
            var line = new StatusLine();

            line.Show(Quiet() with { SwitchesStuck = true });
            Assert.Contains(L.T("StatusSwitchStuck"), Said(line));

            line.Show(Quiet() with { SwitchesStuck = true, BlockedByElevation = true });
            Assert.Contains(L.T("StatusElevation"), Said(line));
            Assert.DoesNotContain(L.T("StatusSwitchStuck"), Said(line));
        });
    }

    [Fact]
    public void TheLostTheDroppedAndABroadcasterAreSaidWhenThereIsSomethingToSay()
    {
        Sta.Run(() =>
        {
            var noon = new DateTime(2026, 9, 30, 12, 0, 0);
            var line = new StatusLine();

            line.Show(Quiet() with
            {
                Lost = new[]
                {
                    new LostClients.Entry("One", noon), new LostClients.Entry("Two", noon.AddMinutes(1)),
                    new LostClients.Entry("Three", noon.AddMinutes(2)), new LostClients.Entry("Four", noon.AddMinutes(3)),
                },
                Dropped = new[] { "Fake Pilot 17" },
                Broadcasters = new[] { "ISBoxer" },
            });

            var said = Said(line);
            Assert.Contains(L.T("StatusDropped", "Fake Pilot 17"), said);
            Assert.Contains(L.T("StatusBroadcaster", "ISBoxer"), said);

            // The three that went last, newest first; the fourth has scrolled off.
            Assert.Contains(L.T("StatusLost", "Four 12:03, Three 12:02, Two 12:01"), said);
            Assert.DoesNotContain("One 12:00", said);
        });
    }

    [Fact]
    public void WhatNeedsDoingIsListedAndGoesAwayAgain()
    {
        Sta.Run(() =>
        {
            var line = new StatusLine();

            var hot = Sample(ownCpu: 50);
            Assert.Equal(ResourceMeter.Health.Hot, ResourceMeter.Judge(hot));

            line.Show(Quiet() with { FailedHotkeys = new[] { "Alt+F1" }, AnyClientMinimised = true, Resources = hot });

            var said = Texts(line);
            Assert.Contains(L.T("StatusMinimised"), said);
            Assert.Contains(L.T("StatusHotkeys", "Alt+F1"), said);
            Assert.Contains(L.T("StatusResourcesHigh", ResourceMeter.LogPath), said);
            Assert.Contains(L.T("StatusLoad"), said);       // too much is news, even as one word

            line.Show(Quiet());
            Assert.Empty(Texts(line));
        });
    }
    private static ResourceMeter.Sample Sample(double ownCpu = 0.3, double ownMb = 66, double dwmCpu = 1.2, int clients = 3, bool gpu = true) =>
        new(DateTime.Now, OwnCpu: ownCpu, OwnMemoryMb: ownMb, OwnCommitMb: 154, HeapMb: 10, Gen2: 0,
            DwmCpu: dwmCpu, DwmMemoryMb: 111, Clients: clients, EveCpu: 13, EveMemoryMb: 3200, EveWorkingSetMb: 5100, Minimised: 1,
            OwnGpu: 0, DwmGpu: 4.5, EveGpu: 35, GpuKnown: gpu);

    /// <summary>
    /// The readout says three costs apart, each with what it counts in its tip:
    /// the tool, the compositor that draws its previews, the clients.
    /// </summary>
    [Fact]
    public void TheReadoutShowsTheToolTheCompositorAndTheClientsApart()
    {
        Sta.Run(() =>
        {
            var line = new StatusLine();
            line.Show(Quiet() with { Resources = Sample(), LoadNumbers = true });

            // Every figure says what it is.
            var said = All<TextBlock>(line).Select(t => t.Text).ToList();
            var own = $"{L.T("StatusResourcesOwn")} {L.T("MeterCpu", 0.3.ToString("F1"))}  {L.T("MeterGpu", "0")}  {L.T("MeterRamMb", "66")}";
            var dwmText = $"{L.T("StatusResourcesDwm")} {L.T("MeterCpu", 1.2.ToString("F1"))}  {L.T("MeterGpu", 4.5.ToString("F1"))}";
            var eve = $"{L.T("StatusResourcesEve", 3)} {L.T("MeterCpu", 13.0.ToString("F0"))}  {L.T("MeterGpu", 35.0.ToString("F0"))}  {L.T("MeterRamGb", (3200 / 1024.0).ToString("F1"))}";
            Assert.Contains(own, said);
            Assert.Contains(dwmText, said);
            Assert.Contains(eve, said);


            // Where the GPU counters are not there, no GPU figure rather than a false zero.
            line.Show(Quiet() with { Resources = Sample(gpu: false), LoadNumbers = true });
            Assert.DoesNotContain(All<TextBlock>(line), t => t.Text.Contains(L.T("MeterGpu", "").Trim().TrimEnd('%').Trim()));

            if (PictureWanted("OCTOPREVIEW_SHOT_STATUS") is { } picture)
            {
                var language = L.Current;
                L.Current = Language.Russian;
                try
                {
                    var ru = new StatusLine();
                    ru.Show(Quiet() with { Resources = Sample(), LoadNumbers = true });
                    Picture(ru, picture.Replace(".png", "-meter.png"), 1100, 80);
                }
                finally { L.Current = language; }
            }

            // No clients, no EVE part: "EVE 0% · 0 GB" says nothing.
            line.Show(Quiet() with { Resources = Sample(clients: 0), LoadNumbers = true });
            Assert.DoesNotContain(All<TextBlock>(line), t => t.Text.StartsWith("EVE", StringComparison.Ordinal));
        });
    }

    /// <summary>By default a load that is fine is not said at all; a warm one is one word.</summary>
    [Fact]
    public void ByDefaultTheLoadIsSaidOnlyWhenItIsTooMuch()
    {
        Sta.Run(() =>
        {
            var line = new StatusLine();
            line.Show(Quiet() with { Resources = Sample() });
            Assert.DoesNotContain(L.T("StatusLoad"), Texts(line));

            line.Show(Quiet() with { Resources = Sample(ownMb: 450) });
            var said = All<TextBlock>(line).Select(t => t.Text).ToList();
            Assert.Contains(L.T("StatusLoad"), said);
            Assert.DoesNotContain(said, t => t.StartsWith(L.T("StatusResourcesOwn"), StringComparison.Ordinal));
        });
    }

    [Fact]
    public void TheLampJudgesTheToolByTaskManagersMemory()
    {
        Assert.Equal(ResourceMeter.Health.Fine, ResourceMeter.Judge(Sample(ownMb: 66)));
        Assert.Equal(ResourceMeter.Health.Warm, ResourceMeter.Judge(Sample(ownMb: 450)));
        Assert.Equal(ResourceMeter.Health.Hot, ResourceMeter.Judge(Sample(ownMb: 1200)));

        // The compositor is not the tool: a busy desktop does not turn its lamp.
        Assert.Equal(ResourceMeter.Health.Fine, ResourceMeter.Judge(Sample(dwmCpu: 40)));
    }
}
