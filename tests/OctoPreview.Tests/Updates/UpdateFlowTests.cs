using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using OctoPreview.Updates;
using Xunit;

namespace OctoPreview.Tests.Updates;

/// <summary>
/// When the update screen comes up: at the start, for a build the player has
/// not skipped; on the way out, only when they asked for that; never because
/// of a look made later in the session.
/// </summary>
public sealed class UpdateFlowTests
{
    private const string Repo = "https://github.com/someone/OctoPreview";
    private static readonly ReleaseVersion Current = ReleaseVersion.Parse("0.2.0-beta.135")!;

    private static Found Build(int n) => new(ReleaseVersion.Parse($"0.2.0-beta.{n}")!, $"{Repo}/releases/tag/0.2.0-beta.{n}");

    /// <summary>A flow over a fake feed, with the settings' skipped build in a field and the screens it showed in a list.</summary>
    private sealed class Rig : IDisposable
    {
        public readonly FakeFeed Feed;
        public readonly UpdateCheck Check;
        public readonly UpdateFlow Flow;
        public readonly List<(Found Found, UpdateMoment Moment)> Shown = new();
        public string? Skipped;
        public bool Wanted = true;

        public readonly List<TimeSpan> Waited = new();

        public Rig(Found? answer, string? skipped = null, bool canInstall = true)
        {
            Feed = new FakeFeed { Answer = answer, CanInstall = canInstall };
            Skipped = skipped;
            Check = new UpdateCheck(() => Wanted, Feed, Current);
            Flow = new UpdateFlow(Check, () => Skipped, build => Skipped = build, (found, moment) => Shown.Add((found, moment)),
                wait: pause => { Waited.Add(pause); return Task.CompletedTask; });
        }

        public void Dispose() => Check.Dispose();
    }

    [Fact]
    public async Task TheStartLooksAtOnceAndShowsTheScreenForANewerBuild()
    {
        using var rig = new Rig(Build(137));

        await rig.Flow.Launch();

        Assert.Equal(1, rig.Feed.Asked);
        var (found, moment) = Assert.Single(rig.Shown);
        Assert.Equal("0.2.0-beta.137", found.Version.ToString());
        Assert.Equal(UpdateMoment.Launch, moment);
    }

    [Fact]
    public async Task ALookWithNoAnswerAtTheStartIsMadeAgainWithinTwoMinutes()
    {
        // Started with Windows, ahead of the network: the first look got no
        // answer and the screen never came up in that run.
        using (var late = new Rig(Build(137)))
        {
            late.Feed.FailFirst = 1;
            await late.Flow.Launch();

            Assert.Equal(2, late.Feed.Asked);
            Assert.Equal(new[] { TimeSpan.FromSeconds(20) }, late.Waited);
            Assert.Equal(UpdateMoment.Launch, Assert.Single(late.Shown).Moment);
        }

        // Never an answer: two more looks, two minutes in all, and that is the start over.
        using (var never = new Rig(Build(137)))
        {
            never.Feed.Fail = new HttpRequestException("no network");
            await never.Flow.Launch();

            Assert.Equal(3, never.Feed.Asked);
            Assert.Equal(TimeSpan.FromMinutes(2), never.Waited.Aggregate(TimeSpan.Zero, (sum, pause) => sum + pause));
            Assert.Empty(never.Shown);
        }

        // An answer the first time: nothing is waited for.
        using (var prompt = new Rig(null))
        {
            await prompt.Flow.Launch();
            Assert.Equal(1, prompt.Feed.Asked);
            Assert.Empty(prompt.Waited);
        }
    }

    [Fact]
    public async Task NoScreenWhenThisIsTheNewestTheLookFailsOrTheSwitchIsOff()
    {
        using (var latest = new Rig(null))
        {
            await latest.Flow.Launch();
            Assert.Equal(1, latest.Feed.Asked);
            Assert.Empty(latest.Shown);
        }

        using (var failed = new Rig(Build(137)))
        {
            failed.Feed.Fail = new HttpRequestException("no network");
            await failed.Flow.Launch();
            Assert.Empty(failed.Shown);
            Assert.Equal(UpdateStage.CheckFailed, failed.Check.State.Stage);
        }

        using (var off = new Rig(Build(137)) { Wanted = false })
        {
            await off.Flow.Launch();
            Assert.Equal(0, off.Feed.Asked);
            Assert.Empty(off.Shown);
        }
    }

    [Fact]
    public async Task ASkippedBuildIsNotAskedAboutAgainButANewerOneIs()
    {
        using (var same = new Rig(Build(137), skipped: "0.2.0-beta.137"))
        {
            await same.Flow.Launch();
            Assert.Empty(same.Shown);
            Assert.Null(same.Flow.Offer());

            // Still found, and still offered in Settings: only the screen leaves it alone.
            Assert.Equal(UpdateStage.Available, same.Check.State.Stage);
            Assert.True(same.Flow.IsSkipped(same.Check.State.Found!));
        }

        using var newer = new Rig(Build(138), skipped: "0.2.0-beta.137");
        await newer.Flow.Launch();
        var (found, _) = Assert.Single(newer.Shown);
        Assert.Equal("0.2.0-beta.138", found.Version.ToString());
    }

    [Fact]
    public async Task SkippingWritesTheBuildDownAndAsksNothingOnTheWayOut()
    {
        using var rig = new Rig(Build(137));
        await rig.Flow.Launch();
        var found = rig.Shown[0].Found;

        rig.Flow.Chose(UpdateChoice.AskOnClose, found, UpdateMoment.Launch);
        rig.Flow.Chose(UpdateChoice.Skip, found, UpdateMoment.Launch);

        Assert.Equal("0.2.0-beta.137", rig.Skipped);
        Assert.Null(rig.Flow.AtExit());
    }

    [Fact]
    public async Task AskWhenIClosePutsTheScreenOnTheWayOut()
    {
        using var rig = new Rig(Build(137));
        await rig.Flow.Launch();
        var found = rig.Shown[0].Found;
        Assert.Null(rig.Flow.AtExit());

        rig.Flow.Chose(UpdateChoice.AskOnClose, found, UpdateMoment.Launch);

        Assert.True(rig.Flow.AskOnClose);
        Assert.Equal(found.Version, rig.Flow.AtExit()!.Version);

        // Answered on the way out: not asked a second time.
        rig.Flow.Chose(UpdateChoice.JustClose, found, UpdateMoment.Exit);
        Assert.Null(rig.Flow.AtExit());
    }

    [Fact]
    public async Task TheScreensXAtTheStartAsksNothingOnTheWayOut()
    {
        using var rig = new Rig(Build(137));
        await rig.Flow.Launch();

        rig.Flow.Chose(UpdateChoice.NotNow, rig.Shown[0].Found, UpdateMoment.Launch);

        Assert.False(rig.Flow.AskOnClose);
        Assert.Null(rig.Flow.AtExit());
        Assert.Null(rig.Skipped);
    }

    [Fact]
    public async Task OnlyTheStartBringsTheScreenUpNeverALaterLook()
    {
        // Nothing at the start; a build comes out during the session.
        using var rig = new Rig(null);
        await rig.Flow.Launch();
        Assert.Empty(rig.Shown);

        rig.Feed.Answer = Build(138);
        await rig.Check.CheckNow();
        await rig.Check.CheckNow();

        Assert.Equal(UpdateStage.Available, rig.Check.State.Stage);
        Assert.Empty(rig.Shown);

        // And the start is once a run.
        await rig.Flow.Launch();
        Assert.Empty(rig.Shown);
        Assert.Equal(3, rig.Feed.Asked);
    }

    [Fact]
    public async Task ABuildFoundLaterIsNotAskedAboutOnTheWayOutUnlessThePlayerAsked()
    {
        using var rig = new Rig(Build(137));
        await rig.Flow.Launch();
        rig.Feed.Answer = Build(138);
        await rig.Check.CheckNow();

        Assert.Single(rig.Shown);
        Assert.Null(rig.Flow.AtExit());
    }

    [Fact]
    public async Task OnTheWayOutTheNewestBuildIsTheOneAskedAbout()
    {
        using var rig = new Rig(Build(137));
        await rig.Flow.Launch();
        rig.Flow.Chose(UpdateChoice.AskOnClose, rig.Shown[0].Found, UpdateMoment.Launch);

        rig.Feed.Answer = Build(138);
        await rig.Check.CheckNow();

        Assert.Equal("0.2.0-beta.138", rig.Flow.AtExit()!.Version.ToString());
    }
}
