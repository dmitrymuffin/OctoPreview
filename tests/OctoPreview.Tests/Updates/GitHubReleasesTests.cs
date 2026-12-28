using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OctoPreview.Updates;
using Xunit;

namespace OctoPreview.Tests.Updates;

/// <summary>
/// The releases of the repository from GitHub's API, against a server that
/// answers as GitHub does - no network.
/// </summary>
public sealed class GitHubReleasesTests
{
    private const string Repo = "https://github.com/someone/OctoPreview";

    /// <summary>The shape of GET /repos/{owner}/{repo}/releases, cut to what matters and a little that does not.</summary>
    internal const string Sample = """
    [
      {
        "url": "https://api.github.com/repos/someone/OctoPreview/releases/3",
        "html_url": "https://github.com/someone/OctoPreview/releases/tag/v0.2.0-beta.140",
        "id": 3,
        "tag_name": "v0.2.0-beta.140",
        "name": "Build 140",
        "draft": true,
        "prerelease": true,
        "assets": []
      },
      {
        "html_url": "https://github.com/someone/OctoPreview/releases/tag/0.2.0-beta.137",
        "id": 2,
        "tag_name": "0.2.0-beta.137",
        "name": "Build 137",
        "draft": false,
        "prerelease": true,
        "published_at": "2026-12-01T10:00:00Z",
        "assets": [ { "name": "releases.win.json", "browser_download_url": "https://github.com/someone/OctoPreview/releases/download/0.2.0-beta.137/releases.win.json" } ]
      },
      {
        "html_url": "https://github.com/someone/OctoPreview/releases/tag/0.2.0-beta.136",
        "id": 1,
        "tag_name": "0.2.0-beta.136",
        "name": "Build 136",
        "draft": false,
        "prerelease": true,
        "assets": []
      },
      {
        "html_url": "https://github.com/someone/OctoPreview/releases/tag/notes",
        "tag_name": "notes",
        "name": "Not a build",
        "draft": false,
        "prerelease": false
      }
    ]
    """;

    /// <summary>Answers every request with one status and body, and remembers what it was asked and how.</summary>
    internal sealed class FakeGitHub : HttpMessageHandler
    {
        public HttpStatusCode Status { get; init; } = HttpStatusCode.OK;
        public string Body { get; init; } = "[]";
        public Exception? Throw { get; init; }
        public List<HttpRequestMessage> Asked { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            lock (Asked) Asked.Add(request);
            if (Throw is not null) throw Throw;
            return Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent(Body, Encoding.UTF8, "application/json") });
        }
    }

    private static ReleaseVersion V(string text) => ReleaseVersion.Parse(text)!;

    [Fact]
    public void ReadsTheListAsGitHubGivesIt()
    {
        var releases = GitHubReleases.Parse(Sample);

        Assert.Equal(4, releases.Count);
        Assert.Equal("v0.2.0-beta.140", releases[0].Tag);
        Assert.True(releases[0].Draft);
        Assert.Equal("0.2.0-beta.137", releases[1].Version!.ToString());
        Assert.Equal("https://github.com/someone/OctoPreview/releases/tag/0.2.0-beta.137", releases[1].Page);
        Assert.Null(releases[3].Version);
    }

    [Theory]
    [InlineData("{\"message\":\"Not Found\"}")]
    [InlineData("not json at all")]
    public void WhatIsNotAListDoesNotRead(string body) =>
        Assert.ThrowsAny<JsonException>(() => GitHubReleases.Parse(body));

    [Fact]
    public void TheNewestNewerBuildIsPickedAndDraftsAreNot()
    {
        var found = GitHubReleases.Pick(GitHubReleases.Parse(Sample), V("0.2.0-beta.135"), Repo);

        Assert.NotNull(found);
        Assert.Equal("0.2.0-beta.137", found!.Version.ToString());
        Assert.Equal("0.2.0-beta.137", found.Version.Shown);
        Assert.Equal("https://github.com/someone/OctoPreview/releases/tag/0.2.0-beta.137", found.Page);
    }

    [Theory]
    [InlineData("0.2.0-beta.137")]
    [InlineData("0.2.0-beta.150")]
    public void NothingWhenThisIsTheNewestOrNewer(string current) =>
        Assert.Null(GitHubReleases.Pick(GitHubReleases.Parse(Sample), V(current), Repo));

    [Fact]
    public void NoReleasesIsNothingNewer() =>
        Assert.Null(GitHubReleases.Pick(GitHubReleases.Parse("[]"), V("0.2.0-beta.135"), Repo));

    [Fact]
    public void AReleaseIsNotOfferedABeta()
    {
        var releases = new[]
        {
            new GitHubReleases.Release("v0.3.0-beta.1", "", "https://github.com/someone/OctoPreview/releases/tag/v0.3.0-beta.1", false, true),
            new GitHubReleases.Release("v0.2.1", "", "https://github.com/someone/OctoPreview/releases/tag/v0.2.1", false, false),
        };

        Assert.Equal("0.2.1", GitHubReleases.Pick(releases, V("0.2.0"), Repo)!.Version.ToString());
        Assert.Equal("0.3.0-beta.1", GitHubReleases.Pick(releases, V("0.2.0-beta.300"), Repo)!.Version.ToString());
    }

    [Fact]
    public void APageThatIsNotGitHubsIsNotOpened()
    {
        var odd = new[] { new GitHubReleases.Release("0.2.0-beta.200", "", "https://example.com/elsewhere", false, true) };
        Assert.Equal(Repo + "/releases", GitHubReleases.Pick(odd, V("0.2.0-beta.1"), Repo)!.Page);
    }

    [Theory]
    [InlineData("https://github.com/dmitrymuffin/OctoPreview", "https://api.github.com/repos/dmitrymuffin/OctoPreview/releases?per_page=20")]
    [InlineData("https://github.com/dmitrymuffin/OctoPreview/", "https://api.github.com/repos/dmitrymuffin/OctoPreview/releases?per_page=20")]
    [InlineData("http://github.com/a/b", null)]
    [InlineData("https://example.com/a/b", null)]
    [InlineData("https://github.com/only-owner", null)]
    public void OnlyAGitHubRepositoryIsAsked(string repo, string? api) => Assert.Equal(api, GitHubReleases.ApiUrl(repo));

    [Fact]
    public void TheRepositoryInBrandingIsOne() => Assert.NotNull(GitHubReleases.ApiUrl(Branding.RepoUrl));

    /// <summary>One GET to GitHub's API, with the tool's User-Agent - and nothing about the player: no cookie, no login, no query but the page size.</summary>
    [Fact]
    public async Task OneRequestToGitHubWithNothingAboutThePlayer()
    {
        var github = new FakeGitHub { Body = Sample };
        var found = await new GitHubReleases(Repo, github).Newer(V("0.2.0-beta.135"), CancellationToken.None);

        Assert.Equal("0.2.0-beta.137", found!.Version.ToString());
        var request = Assert.Single(github.Asked);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("https://api.github.com/repos/someone/OctoPreview/releases?per_page=20", request.RequestUri!.ToString());
        Assert.Null(request.Content);
        Assert.Equal(Branding.UserAgent, string.Join(" ", request.Headers.UserAgent.Select(p => p.ToString())));
        Assert.Equal(new[] { "User-Agent", "Accept" }.OrderBy(h => h), request.Headers.Select(h => h.Key).OrderBy(h => h));
        Assert.DoesNotContain(Environment.UserName, request.RequestUri.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Environment.MachineName, request.RequestUri.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task AnErrorAnswerIsAnErrorWithItsStatus(HttpStatusCode status)
    {
        var github = new FakeGitHub { Status = status, Body = "{\"message\":\"Not Found\"}" };
        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => new GitHubReleases(Repo, github).Newer(V("0.2.0-beta.135"), CancellationToken.None));
        Assert.Equal(status, ex.StatusCode);
    }
}
