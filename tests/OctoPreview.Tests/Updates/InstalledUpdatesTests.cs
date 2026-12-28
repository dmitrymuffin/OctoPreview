using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using OctoPreview.Updates;
using Xunit;

namespace OctoPreview.Tests.Updates;

/// <summary>
/// The installed copy's side: telling an installed copy from a zip one without
/// starting Velopack, and the downloader that will not go anywhere but GitHub.
/// </summary>
public sealed class InstalledUpdatesTests
{
    [Theory]
    [InlineData("https://api.github.com/repos/someone/OctoPreview/releases?per_page=10&page=1", true)]
    [InlineData("https://github.com/someone/OctoPreview/releases/download/0.2.0-beta.137/releases.win.json", true)]
    [InlineData("https://GitHub.com/someone/OctoPreview/releases/download/0.2.0-beta.137/OctoPreview-0.2.0-beta.137-full.nupkg", true)]
    [InlineData("http://github.com/someone/OctoPreview/releases", false)]
    [InlineData("https://github.com.example.net/x", false)]
    [InlineData("https://example.com/releases.win.json", false)]
    [InlineData("https://api.velopack.io/v1/releases", false)]
    [InlineData("not a url", false)]
    public void OnlyGitHubIsAsked(string url, bool allowed) =>
        Assert.Equal(allowed, InstalledUpdates.GitHubOnly.Allowed(url));

    [Fact]
    public async Task AnAddressThatIsNotGitHubIsRefusedBeforeAnythingIsSent()
    {
        var downloader = new InstalledUpdates.GitHubOnly();
        await Assert.ThrowsAsync<HttpRequestException>(() => downloader.DownloadString("https://example.com/feed", null, 1));
        await Assert.ThrowsAsync<HttpRequestException>(() => downloader.DownloadBytes("http://github.com/x", null, 1));
    }

    [Fact]
    public void AZipCopyIsNotAnInstalledOne()
    {
        using var folder = new TempFolder("octo-installed");
        var exe = folder.File("OctoPreview.exe");
        File.WriteAllText(exe, "");

        Assert.False(InstalledUpdates.LooksInstalled(exe));
        Assert.False(InstalledUpdates.LooksInstalled(null));
        Assert.False(InstalledUpdates.LooksInstalled(""));
    }

    [Fact]
    public void WhereTheInstallerPutsItIsAnInstalledOne()
    {
        using var root = new TempFolder("octo-installed");
        var current = Directory.CreateDirectory(Path.Combine(root.Path, "current")).FullName;
        var exe = Path.Combine(current, "OctoPreview.exe");
        File.WriteAllText(exe, "");
        File.WriteAllText(Path.Combine(current, "sq.version"), "<package/>");
        Assert.False(InstalledUpdates.LooksInstalled(exe));      // no Update.exe one folder up yet

        File.WriteAllText(root.File("Update.exe"), "");
        Assert.True(InstalledUpdates.LooksInstalled(exe));
    }

    [Fact]
    public void TheTestHostIsNotAnInstalledCopy() =>
        Assert.Null(InstalledUpdates.TryCreate(Branding.RepoUrl, prerelease: true));
}
