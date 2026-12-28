using System.Linq;
using OctoPreview.Updates;
using Xunit;

namespace OctoPreview.Tests.Updates;

/// <summary>
/// Versions as releases are named: SemVer 2. A public release is the version
/// alone; a working build has its number as the last part of the label, so it
/// sorts above the release it was built on and below the next one.
/// </summary>
public sealed class ReleaseVersionTests
{
    private static ReleaseVersion V(string text) => ReleaseVersion.Parse(text) ?? throw new Xunit.Sdk.XunitException("did not read: " + text);

    [Theory]
    [InlineData("0.2.0-beta.136", "0.2.0-beta.136")]
    [InlineData("v0.2.0-beta.136", "0.2.0-beta.136")]
    [InlineData("V1.0.0", "1.0.0")]
    [InlineData("0.2.136", "0.2.136")]
    [InlineData("0.2.0-beta.136+abc123", "0.2.0-beta.136")]
    [InlineData(" 1.2.3 ", "1.2.3")]
    public void ReadsWhatATagIsCalled(string text, string read) => Assert.Equal(read, V(text).ToString());

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("build/134")]
    [InlineData("OctoPreview build 135")]
    [InlineData("1.2")]
    [InlineData("1.2.3.4")]
    [InlineData("01.2.3")]
    [InlineData("1.2.3-")]
    [InlineData("1.2.3-beta..1")]
    [InlineData("latest")]
    public void WhatIsNotAVersionIsNotRead(string? text) => Assert.Null(ReleaseVersion.Parse(text));

    [Theory]
    [InlineData("0.2.0-beta.137", "0.2.0-beta.136")]
    [InlineData("0.2.0-beta.1000", "0.2.0-beta.999")]     // numbers, not text: 1000 is newer than 999
    [InlineData("0.2.0", "0.2.0-beta.999")]               // the release is newer than every beta of it
    [InlineData("0.2.1-beta.1", "0.2.0")]
    [InlineData("0.3.0-beta.1", "0.2.0-beta.500")]
    [InlineData("1.0.0", "0.9.9")]
    [InlineData("0.2.0-rc.1", "0.2.0-beta.200")]          // words compare as words
    [InlineData("0.2.0-beta.136.1", "0.2.0-beta.136")]    // more parts, otherwise equal: newer
    [InlineData("0.2.0-beta", "0.2.0-1")]                 // a word is newer than a number
    public void TheNewerIsNewer(string newer, string older)
    {
        Assert.True(ReleaseVersion.IsNewer(V(newer), V(older)));
        Assert.False(ReleaseVersion.IsNewer(V(older), V(newer)));
    }

    [Fact]
    public void TheSameIsNotNewer()
    {
        Assert.False(ReleaseVersion.IsNewer(V("v0.2.0-beta.136"), V("0.2.0-beta.136")));
        Assert.Equal(V("v0.2.0-beta.136"), V("0.2.0-beta.136+meta"));
    }

    [Fact]
    public void AListSortsByBuild()
    {
        var sorted = new[] { "0.2.0-beta.140", "0.2.0", "0.2.0-beta.9", "0.2.0-beta.136", "0.1.9" }
            .Select(V).OrderBy(v => v).Select(v => v.ToString());
        Assert.Equal(new[] { "0.1.9", "0.2.0-beta.9", "0.2.0-beta.136", "0.2.0-beta.140", "0.2.0" }, sorted);
    }

    [Theory]
    [InlineData("0.2.0-beta build 135", "0.2.0-beta.135")]
    [InlineData("0.1.0-alpha.1 build 12", "0.1.0-alpha.1.12")]
    [InlineData("0.2.0 build 140", "0.2.0")]               // a release is numbered by hand
    [InlineData("0.2.0-beta", "0.2.0-beta")]
    public void ThisBuildsVersionFollowsTheSchemeOfTheInstaller(string stamped, string version) =>
        Assert.Equal(version, ReleaseVersion.OfBuild(stamped)?.ToString());

    [Theory]
    [InlineData("1.0.0-beta build 167", "1.0.0-beta")]
    [InlineData("1.1.0 build 200", "1.1.0")]
    [InlineData("1.0.0-beta", "1.0.0-beta")]
    public void AReleasesVersionIsTheVersionAlone(string stamped, string version) =>
        Assert.Equal(version, ReleaseVersion.OfRelease(stamped)?.ToString());

    [Fact]
    public void TheRunningBuildHasAVersionAndItsBuildNumber()
    {
        // The tests run a working build, not a release: the version with the build at its end.
        Assert.False(Branding.IsRelease);
        var current = ReleaseVersion.Current;
        Assert.NotNull(current);
        Assert.True(current!.IsPrerelease);
        Assert.Equal(Branding.Build, current.Build?.ToString());
        Assert.Equal(Branding.Release + "." + Branding.Build, current.Shown);
        Assert.Equal(Branding.Version, Branding.Shown);
    }

    [Theory]
    [InlineData("1.0.1-beta", "1.0.1-beta")]
    [InlineData("1.0.0-beta.167", "1.0.0-beta.167")]
    [InlineData("v1.1.0", "1.1.0")]
    public void ThePlayerIsShownTheVersion(string version, string shown) => Assert.Equal(shown, V(version).Shown);

    /// <summary>
    /// The owner's rule: builds are the working count, versions are what the
    /// public updates by. Twenty builds on, it is still one step - from one
    /// version to the next.
    /// </summary>
    [Fact]
    public void BuildsSitBetweenTheVersionTheyWereBuiltOnAndTheNext()
    {
        var release = V("1.0.0-beta");
        var early = ReleaseVersion.OfBuild("1.0.0-beta build 168")!;
        var late = ReleaseVersion.OfBuild("1.0.0-beta build 188")!;
        var next = V("1.0.1-beta");

        Assert.True(ReleaseVersion.IsNewer(early, release));   // a build is not offered the release it has in it
        Assert.True(ReleaseVersion.IsNewer(late, early));
        Assert.True(ReleaseVersion.IsNewer(next, late));       // and is offered the next version, whatever its number
        Assert.True(ReleaseVersion.IsNewer(next, release));    // the public: one version to the next
        Assert.Null(next.Build);
        Assert.Equal(188, late.Build);

        // The last builds before the first release (0.2.0-beta build 167) are offered it too.
        Assert.True(ReleaseVersion.IsNewer(release, ReleaseVersion.OfBuild("0.2.0-beta build 167")!));
        // And the plain version, when the beta is over, is above every beta of its numbers.
        Assert.True(ReleaseVersion.IsNewer(V("1.1.0"), V("1.1.0-beta")));
    }
}
