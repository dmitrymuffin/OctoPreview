using System.Linq;
using OctoPreview.Config;
using Xunit;

namespace OctoPreview.Tests.Config;

/// <summary>
/// Every notification starts silent: the player turns a rule's sound on when
/// they want it. Except the intel rule, which does nothing at all until a
/// channel and systems have been chosen - and a sound is what it is chosen for.
/// </summary>
public sealed class AlertDefaultsTests
{
    [Fact]
    public void EveryDefaultRuleStartsWithoutSound() =>
        Assert.All(AppConfig.DefaultAlerts().Where(r => r.Kind != "Intel"), rule => Assert.False(rule.Sound));

    [Fact]
    public void ANewConfigsRulesAreSilentToo() =>
        Assert.DoesNotContain(new AppConfig().Alerts, rule => rule.Sound && rule.Kind != "Intel");

    [Fact]
    public void TheIntelRuleIsHeardOnceItIsSetUpAndListensToNothingUntilThen()
    {
        var rule = AppConfig.DefaultAlerts().Single(r => r.Kind == "Intel");
        Assert.False(rule.Enabled);
        Assert.True(rule.Sound);
        Assert.Null(rule.Channels);
        Assert.Null(rule.Systems);
        Assert.Empty(OctoPreview.Alerts.IntelWatch.ChannelsOf(AppConfig.DefaultAlerts()));
    }
}
