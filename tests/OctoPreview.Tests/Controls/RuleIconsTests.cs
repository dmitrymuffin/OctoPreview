using System.Linq;
using System.Windows.Controls;
using OctoPreview.Config;
using OctoPreview.Controls;
using Xunit;
using static OctoPreview.Tests.Page;

namespace OctoPreview.Tests.Controls;

/// <summary>
/// The rules in the notifications list wear the module they are about, with
/// the way it goes; and a switch at the end of the row turns a rule on and off
/// without opening it.
/// </summary>
public sealed class RuleIconsTests
{
    [Theory]
    [InlineData("TackleScram", 448, RuleIcons.Way.AtUs)]
    [InlineData("TacklePoint", 3244, RuleIcons.Way.AtUs)]
    [InlineData("Jammed", 2567, RuleIcons.Way.AtUs)]
    [InlineData("JamByUs", 2567, RuleIcons.Way.FromUs)]
    [InlineData("CapDrainedFromUs", 12271, RuleIcons.Way.AtUs)]
    [InlineData("Decloak", 11578, RuleIcons.Way.None)]
    [InlineData("DamageInPvp", 0, RuleIcons.Way.AtUs)]
    [InlineData("Disconnect", 0, RuleIcons.Way.None)]
    public void EachRuleHasItsModuleAndItsWay(string kind, long typeId, RuleIcons.Way way)
    {
        var look = RuleIcons.For(kind);
        Assert.Equal(typeId, look.TypeId);
        Assert.Equal(way, look.Way);
        Assert.False(string.IsNullOrEmpty(look.Glyph));     // something to draw while the picture is not here
    }

    [Fact]
    public void WithoutPicturesTheDrawnIconStandsIn()
    {
        Sta.Run(() =>
        {
            var icon = RuleIcons.Build("TackleScram", images: null);
            Assert.Contains(All<TextBlock>(icon), t => Shown(t) && t.FontFamily == Ui.IconFont);
            Assert.Contains(All<TextBlock>(icon), t => t.Text == RuleIcons.ArrowDown);   // at us
        });
    }

    [Fact]
    public void TheSwitchInTheRowTurnsTheRuleOnAndOff()
    {
        Sta.Run(() =>
        {
            var config = new AppConfig();
            var scram = config.Alerts.First(r => r.Kind == "TackleScram");
            Assert.False(scram.Enabled);   // a fresh setup: every rule is off

            var saved = 0;
            var panel = new AlertsPanel(config, () => saved++, () => { }, _ => { }, new Grid());
            var flip = All<CheckBox>(panel).Single(c => System.Windows.Automation.AutomationProperties.GetAutomationId(c) == "alert.switch.TackleScram");

            Assert.False(flip.IsChecked);
            flip.IsChecked = true;
            flip.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Assert.True(scram.Enabled);
            Assert.Equal(1, saved);

            flip.IsChecked = false;
            flip.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Assert.False(scram.Enabled);
            Assert.True(saved > 1);
        });
    }
}
