using System.Linq;
using OctoPreview.Config;
using Xunit;

namespace OctoPreview.Tests.Alerts;

/// <summary>
/// What a fresh settings file shows for every notification: the word in the
/// stack on the picture and on a compact line, nothing on the name strip.
/// The intel rule shows nothing anywhere as it comes: its line is the same in
/// every client's log, and every preview would light at once.
/// </summary>
public sealed class DefaultRulesTests
{
    [Fact]
    public void EveryDefaultRuleShowsEverywhereButTheNameLine()
    {
        Assert.All(AppConfig.DefaultAlerts().Where(r => r.Kind != "Intel"), rule =>
        {
            Assert.True(rule.Look.Overlay, rule.Kind);
            Assert.True(rule.Look.Row, rule.Kind);
            Assert.False(rule.Look.Caption, rule.Kind);
        });
    }

    [Fact]
    public void TheIntelRulePaintsNothingAsItComes()
    {
        var look = AppConfig.DefaultAlerts().Single(r => r.Kind == "Intel").Look;
        Assert.False(look.Fill || look.Overlay || look.Row || look.Caption);
    }
}
