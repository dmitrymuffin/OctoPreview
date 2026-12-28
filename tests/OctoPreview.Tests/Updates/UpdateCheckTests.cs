using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using OctoPreview.Diagnostics;
using OctoPreview.Updates;
using Xunit;
using static OctoPreview.Tests.Updates.GitHubReleasesTests;

namespace OctoPreview.Tests.Updates;

/// <summary>
/// The update check: off means not one request; a failed look is quiet and
/// coded; a newer build is offered and nothing more until the player clicks;
/// the click downloads, saves, starts the updater and only then closes.
/// </summary>
public sealed class UpdateCheckTests
{
    private const string Repo = "https://github.com/someone/OctoPreview";
    private static readonly ReleaseVersion Current = ReleaseVersion.Parse("0.2.0-beta.135")!;
    private static readonly DateTime Noon = new(2026, 12, 6, 12, 5, 0);

    private static Found Build137 => new(ReleaseVersion.Parse("0.2.0-beta.137")!, Repo + "/releases/tag/0.2.0-beta.137");

    [Fact]
    public async Task OffMeansNotOneRequest()
    {
        var github = new FakeGitHub { Body = Sample };
        using var check = new UpdateCheck(() => false, new GitHubReleases(Repo, github), Current);

        Assert.Equal(UpdateStage.Off, check.State.Stage);
        await check.CheckNow();
        await check.CheckNow();
        check.WantedChanged();

        Assert.Empty(github.Asked);
        Assert.Equal(UpdateStage.Off, check.State.Stage);
    }

    [Fact]
    public async Task OffOnTheTimerToo()
    {
        var github = new FakeGitHub { Body = Sample };
        using var check = new UpdateCheck(() => false, new GitHubReleases(Repo, github), Current);

        check.Start(TimeSpan.Zero, TimeSpan.FromMilliseconds(20));
        await Task.Delay(300);

        Assert.Empty(github.Asked);
    }

    [Fact]
    public async Task TurnedOffItStopsAsking()
    {
        var wanted = true;
        var github = new FakeGitHub { Body = Sample };
        using var check = new UpdateCheck(() => wanted, new GitHubReleases(Repo, github), Current);

        await check.CheckNow();
        Assert.Single(github.Asked);

        wanted = false;
        check.WantedChanged();
        await check.CheckNow();

        Assert.Single(github.Asked);
        Assert.Equal(UpdateStage.Off, check.State.Stage);
    }

    [Fact]
    public async Task TurnedOnItLooksAtOnce()
    {
        var wanted = false;
        var feed = new FakeFeed { Answer = Build137 };
        using var check = new UpdateCheck(() => wanted, feed, Current);
        var changed = new TaskCompletionSource<UpdateState>();
        check.Changed += s => { if (s.Stage == UpdateStage.Available) changed.TrySetResult(s); };

        wanted = true;
        check.WantedChanged();

        var state = await changed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("0.2.0-beta.137", state.Found!.Version.Shown);
        Assert.Equal(1, feed.Asked);
    }

    [Fact]
    public async Task ANewerBuildIsOfferedAndNothingElseHappens()
    {
        var github = new FakeGitHub { Body = Sample };
        using var check = new UpdateCheck(() => true, new GitHubReleases(Repo, github), Current, () => Noon);

        await check.CheckNow();

        Assert.Equal(UpdateStage.Available, check.State.Stage);
        Assert.Equal("0.2.0-beta.137", check.State.Found!.Version.ToString());
        Assert.False(check.State.CanInstall);
        Assert.Equal(Noon, check.State.At);
        Assert.Single(github.Asked);
    }

    [Fact]
    public async Task TheNewestIsSaidToBeTheNewest()
    {
        using var check = new UpdateCheck(() => true, new FakeFeed { Answer = null }, Current, () => Noon);
        await check.CheckNow();

        Assert.Equal(UpdateStage.Latest, check.State.Stage);
        Assert.Null(check.State.Code);
    }

    /// <summary>A repository that is not there yet (404), the hourly limit (403), a server error: quiet, coded UPD-02, not thrown.</summary>
    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.BadGateway)]
    public async Task AnErrorFromGitHubIsQuietAndCoded(HttpStatusCode status)
    {
        var github = new FakeGitHub { Status = status, Body = "{\"message\":\"Not Found\"}" };
        using var check = new UpdateCheck(() => true, new GitHubReleases(Repo, github), Current, () => Noon);

        await check.CheckNow();

        Assert.Equal(UpdateStage.CheckFailed, check.State.Stage);
        Assert.Equal(Problems.UpdateServer.Code, check.State.Code);
        Assert.Equal(Noon, check.State.At);
    }

    [Fact]
    public async Task NoNetworkIsQuietAndCoded()
    {
        var github = new FakeGitHub { Throw = new HttpRequestException("No such host is known. (api.github.com:443)") };
        using var check = new UpdateCheck(() => true, new GitHubReleases(Repo, github), Current);

        await check.CheckNow();

        Assert.Equal(UpdateStage.CheckFailed, check.State.Stage);
        Assert.Equal(Problems.UpdateNetwork.Code, check.State.Code);
    }

    [Fact]
    public async Task AnAnswerThatDoesNotReadIsQuietAndCoded()
    {
        var github = new FakeGitHub { Body = "<html>rate limited</html>" };
        using var check = new UpdateCheck(() => true, new GitHubReleases(Repo, github), Current);

        await check.CheckNow();

        Assert.Equal(UpdateStage.CheckFailed, check.State.Stage);
        Assert.Equal(Problems.UpdateUnreadable.Code, check.State.Code);
    }

    [Fact]
    public async Task ALaterFailedLookDoesNotTakeTheOfferAway()
    {
        var feed = new FakeFeed { Answer = Build137 };
        using var check = new UpdateCheck(() => true, feed, Current);

        await check.CheckNow();
        feed.Fail = new HttpRequestException("offline");
        await check.CheckNow();

        Assert.Equal(UpdateStage.Available, check.State.Stage);
        Assert.Equal("0.2.0-beta.137", check.State.Found!.Version.Shown);
    }

    [Fact]
    public async Task ABuildWhoseVersionDoesNotReadAsksNothing()
    {
        var feed = new FakeFeed { Answer = Build137 };
        using var check = new UpdateCheck(() => true, feed, current: null);

        await check.CheckNow();

        Assert.Equal(0, feed.Asked);
    }

    [Fact]
    public async Task TheClickDownloadsSavesStartsTheUpdaterAndOnlyThenCloses()
    {
        var feed = new FakeFeed { Answer = Build137 };
        using var check = new UpdateCheck(() => true, feed, Current);
        var seen = new List<UpdateState>();
        check.Changed += s => { lock (seen) seen.Add(s); };
        await check.CheckNow();

        var ok = await check.Download(
            prepare: f => feed.Done.Add("save"),
            close: f => feed.Done.Add("close"));

        Assert.True(ok);
        Assert.Equal(new[] { "download 0.2.0-beta.137", "save", "apply 0.2.0-beta.137", "close" }, feed.Done);
        Assert.Equal(UpdateStage.Restarting, check.State.Stage);
        Assert.Contains(seen, s => s.Stage == UpdateStage.Downloading && s.Percent == 50);
    }

    [Fact]
    public async Task TheUpdateOnTheWayOutPutsTheBuildInWithoutStartingIt()
    {
        var feed = new FakeFeed { Answer = Build137 };
        using var check = new UpdateCheck(() => true, feed, Current);
        await check.CheckNow();

        var ok = await check.Download(prepare: _ => feed.Done.Add("save"), close: _ => feed.Done.Add("close"), restart: false);

        Assert.True(ok);
        Assert.Equal(new[] { "download 0.2.0-beta.137", "save", "apply, no restart 0.2.0-beta.137", "close" }, feed.Done);
        Assert.Equal(UpdateStage.Restarting, check.State.Stage);
        Assert.False(check.State.Restarts);
    }

    [Fact]
    public async Task ADownloadThePlayerStopsLeavesTheBuildOnOfferAndSaysNoFailure()
    {
        // A stalled connection: the screen's X stops it. It left no way out.
        var feed = new FakeFeed { Answer = Build137, DownloadStalls = true };
        using var check = new UpdateCheck(() => true, feed, Current);
        await check.CheckNow();
        var closed = false;

        var download = check.Download(_ => { }, _ => closed = true);
        Assert.Equal(UpdateStage.Downloading, check.State.Stage);
        check.CancelDownload();

        Assert.False(await download);
        Assert.False(closed);
        Assert.Equal(UpdateStage.Available, check.State.Stage);
        Assert.Null(check.State.Code);
        Assert.NotNull(check.State.Found);
        Assert.DoesNotContain(feed.Done, d => d.StartsWith("apply"));

        check.CancelDownload();   // nothing under way: nothing happens
        Assert.Equal(UpdateStage.Available, check.State.Stage);
    }

    [Fact]
    public async Task ADownloadThatFailsIsSaidWithItsCodeAndCanBeTriedAgain()
    {
        var feed = new FakeFeed { Answer = Build137, DownloadFails = new HttpRequestException("reset") };
        using var check = new UpdateCheck(() => true, feed, Current);
        await check.CheckNow();
        var closed = false;

        Assert.False(await check.Download(_ => { }, _ => closed = true));

        Assert.False(closed);
        Assert.Equal(UpdateStage.DownloadFailed, check.State.Stage);
        Assert.Equal(Problems.UpdateDownload.Code, check.State.Code);
        Assert.NotNull(check.State.Found);
    }

    [Fact]
    public async Task AnUpdaterThatWillNotStartLeavesTheProgramAsItIs()
    {
        var feed = new FakeFeed { Answer = Build137, ApplyFails = new System.ComponentModel.Win32Exception(2) };
        using var check = new UpdateCheck(() => true, feed, Current);
        await check.CheckNow();
        var closed = false;

        Assert.False(await check.Download(_ => { }, _ => closed = true));

        Assert.False(closed);
        Assert.Equal(UpdateStage.ApplyFailed, check.State.Stage);
        Assert.Equal(Problems.UpdateApply.Code, check.State.Code);
    }

    [Fact]
    public async Task AZipCopyDownloadsNothing()
    {
        var feed = new FakeFeed { Answer = Build137, CanInstall = false };
        using var check = new UpdateCheck(() => true, feed, Current);
        await check.CheckNow();

        Assert.False(await check.Download(_ => { }, _ => { }));
        Assert.Empty(feed.Done);
    }

    [Fact]
    public async Task NothingFoundNothingToDownload()
    {
        var feed = new FakeFeed { Answer = null };
        using var check = new UpdateCheck(() => true, feed, Current);
        await check.CheckNow();

        Assert.False(await check.Download(_ => { }, _ => { }));
        Assert.Empty(feed.Done);
    }
}
