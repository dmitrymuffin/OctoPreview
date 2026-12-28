using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace OctoPreview.Updates;

/// <summary>
/// The releases of the repository, read from GitHub's public API - for a copy
/// run from a zip, which cannot install anything itself: it says a newer build
/// is out and opens its page.
///
/// One request, GET api.github.com/repos/{owner}/{repo}/releases, with no
/// login, no cookie and nothing in it but the address and the User-Agent
/// (<see cref="Branding.UserAgent"/>: the build and the repository). The
/// owner's word on the network (docs/plan.md B): a request to GitHub
/// Releases, behind a switch, nothing about the person.
///
/// Pre-releases count while this build is one itself: a beta is offered the
/// next beta, a release only the next release.
/// </summary>
public sealed class GitHubReleases : IReleaseFeed
{
    /// <summary>A release as the API lists it, with what is needed of it.</summary>
    public sealed record Release(string Tag, string Name, string Page, bool Draft, bool Prerelease)
    {
        /// <summary>Its version from the tag, or from the name when the tag is not one; null when neither is.</summary>
        public ReleaseVersion? Version => ReleaseVersion.Parse(Tag) ?? ReleaseVersion.Parse(Name);
    }

    private static readonly HttpClient Shared = MakeClient(null);

    private readonly HttpClient _http;
    private readonly string _repo;

    /// <param name="repo">The repository's address, https://github.com/owner/name.</param>
    /// <param name="handler">For a test: answers instead of the network.</param>
    public GitHubReleases(string repo, HttpMessageHandler? handler = null)
    {
        _repo = repo.TrimEnd('/');
        _http = handler is null ? Shared : MakeClient(handler);
    }

    private static HttpClient MakeClient(HttpMessageHandler? handler)
    {
        var http = handler is null ? new HttpClient() : new HttpClient(handler);
        http.Timeout = TimeSpan.FromSeconds(20);
        http.DefaultRequestHeaders.UserAgent.ParseAdd(Branding.UserAgent);
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return http;
    }

    public bool CanInstall => false;

    /// <summary>The API's list of releases for a repository address; null when the address is not a GitHub repository.</summary>
    public static string? ApiUrl(string repo)
    {
        if (!Uri.TryCreate(repo.TrimEnd('/'), UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme != Uri.UriSchemeHttps || !uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)) return null;

        var parts = uri.AbsolutePath.Trim('/').Split('/');
        if (parts.Length != 2 || parts.Any(p => p.Length == 0)) return null;
        return $"https://api.github.com/repos/{parts[0]}/{parts[1]}/releases?per_page=20";
    }

    public async Task<Found?> Newer(ReleaseVersion current, CancellationToken cancel)
    {
        var url = ApiUrl(_repo) ?? throw new FormatException($"not a GitHub repository: {_repo}");
        Diagnostics.DevLog.Note("update", $"asking GitHub: {url}");

        using var answer = await _http.GetAsync(url, cancel).ConfigureAwait(false);
        if (!answer.IsSuccessStatusCode)
            throw new HttpRequestException($"GitHub answered {(int)answer.StatusCode} {answer.ReasonPhrase} for {url}", null, answer.StatusCode);

        var json = await answer.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
        var releases = Parse(json);
        var found = Pick(releases, current, _repo);
        Diagnostics.DevLog.Note("update", $"{releases.Count} release(s) listed; newest for {current}: {found?.Version.ToString() ?? "none newer"}");
        return found;
    }

    /// <summary>The releases in the API's answer. Throws <see cref="JsonException"/> when it is not the list it should be.</summary>
    public static IReadOnlyList<Release> Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
            throw new JsonException($"expected a list of releases, got {doc.RootElement.ValueKind}");

        var releases = new List<Release>();
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            releases.Add(new Release(
                Text(item, "tag_name"),
                Text(item, "name"),
                Text(item, "html_url"),
                Flag(item, "draft"),
                Flag(item, "prerelease")));
        }
        return releases;
    }

    /// <summary>
    /// The newest release newer than <paramref name="current"/>: no drafts, no
    /// tags that are not versions, and no pre-releases unless this build is one.
    /// </summary>
    public static Found? Pick(IEnumerable<Release> releases, ReleaseVersion current, string repo = Branding.RepoUrl)
    {
        Release? best = null;
        ReleaseVersion? bestVersion = null;
        foreach (var release in releases)
        {
            if (release.Draft || release.Version is not { } version) continue;
            if (!current.IsPrerelease && (release.Prerelease || version.IsPrerelease)) continue;
            if (!ReleaseVersion.IsNewer(version, current)) continue;
            if (bestVersion is not null && version.CompareTo(bestVersion) <= 0) continue;
            best = release;
            bestVersion = version;
        }

        return best is null || bestVersion is null ? null : new Found(bestVersion, PageOf(best.Page, repo));
    }

    /// <summary>The release's page when it is one on GitHub; the repository's releases otherwise.</summary>
    internal static string PageOf(string page, string repo) =>
        page.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase) ? page : repo.TrimEnd('/') + "/releases";

    public Task Download(Found found, Action<int> progress, CancellationToken cancel) =>
        throw new NotSupportedException("a copy run from a zip does not install releases");

    public void ApplyOnExit(Found found, bool restart) =>
        throw new NotSupportedException("a copy run from a zip does not install releases");

    private static string Text(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    private static bool Flag(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
}
