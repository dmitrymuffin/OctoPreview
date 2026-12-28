using OctoPreview.Diagnostics;
using Xunit;

namespace OctoPreview.Tests.Diagnostics;

/// <summary>
/// The tool refuses to broadcast input; a broadcaster running beside it is the
/// one thing that can get an account banned while OctoPreview is on screen, so
/// it is named. Detection is by process name from the system list - no
/// injection, no reading a foreign process - and the matching is what is tested,
/// case-insensitively and without false alarms on ordinary programs.
/// </summary>
public sealed class BroadcasterWatchTests
{
    [Fact]
    public void InnerSpaceIsNamedHoweverItIsCased()
    {
        var found = BroadcasterWatch.Detect(new[] { "exefile", "InnerSpace", "chrome" });
        Assert.Contains("Inner Space / ISBoxer", found);
    }

    [Fact]
    public void AnOrdinaryDesktopRaisesNothing()
    {
        var found = BroadcasterWatch.Detect(new[] { "exefile", "chrome", "discord", "explorer", "steam" });
        Assert.Empty(found);
    }

    [Fact]
    public void EachBroadcasterIsNamedOnce()
    {
        var found = BroadcasterWatch.Detect(new[] { "innerspace", "INNERSPACE", "hotkeynet" });
        Assert.Equal(2, found.Count);
    }

    /// <summary>
    /// The miss that started this: an elevated tester could see every process and
    /// still got no warning, because the runtime does not present under the bare
    /// name "innerspace". The family is caught as a substring, whatever the suffix.
    /// </summary>
    [Theory]
    [InlineData("ISBoxer Toolkit")]
    [InlineData("InnerSpace64")]
    [InlineData("LavishScript")]
    public void TheISBoxerFamilyIsCaughtByAnySuffix(string processName)
    {
        var found = BroadcasterWatch.Detect(new[] { "exefile", processName, "explorer" });
        Assert.Contains("Inner Space / ISBoxer", found);
    }

    /// <summary>
    /// Substring matching must not turn ordinary names into false alarms: a needle
    /// is only counted when it really is inside a running name.
    /// </summary>
    [Fact]
    public void ASubstringThatIsNotThereRaisesNothing()
    {
        var found = BroadcasterWatch.Detect(new[] { "spacedesk", "boxercise", "innertube" });
        Assert.Empty(found);
    }
}
