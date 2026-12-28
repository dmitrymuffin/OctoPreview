using System.Linq;
using System.Windows.Automation;
using System.Windows.Controls;
using OctoPreview.Config;
using OctoPreview.Controls;
using OctoPreview.Logs.Index;
using OctoPreview.Logs.Report;
using Xunit;
using static OctoPreview.Tests.Page;

namespace OctoPreview.Tests.Controls;

/// <summary>
/// The report builder: one set of pilots and period on the left for
/// everything on it, the quick reports as tiles that carry their answer and
/// the lines behind a switch on the right, and the query language folded
/// away until it is asked for.
/// </summary>
public sealed class LogToolPanelTests
{
    private static T ById<T>(LogToolPanel panel, string id) where T : System.Windows.FrameworkElement =>
        All<T>(panel).Single(e => AutomationProperties.GetAutomationId(e) == id);

    [Fact]
    public void OneLineOfFiltersCardsAndTheSearchFolded()
    {
        Sta.Run(() =>
        {
            var settings = new ReportSettings();
            var saves = 0;
            var asked = new System.Collections.Generic.List<ReportRequest>();
            var panel = new LogToolPanel(() => new LogIndex(), settings, () => new[] { "Fake Pilot 24", "Fake Pilot 14" }, () => saves++);
            panel.BuildRequested += asked.Add;

            // A new page starts on the last fight, and there is one period on it.
            Assert.Equal(ReportPeriod.LastFight, settings.Period);
            Assert.Single(All<RadioButton>(panel), r => AutomationProperties.GetAutomationId(r) == "period.LastFight");
            Assert.Empty(All<ComboBox>(panel));

            // A card per quick report; pressing one reads combat for the page's filters.
            foreach (var kind in System.Enum.GetValues<QuickReport>())
                Assert.True(Shown(ById<Button>(panel, "quick." + kind)));

            ById<RadioButton>(panel, "period.Week").IsChecked = true;
            Assert.Equal(ReportPeriod.Week, settings.Period);
            Assert.True(saves > 0);

            Click(ById<Button>(panel, "quick.DamageIn"));
            var request = Assert.Single(asked);
            Assert.Equal(ReportKinds.Combat, request.Kinds);
            Assert.Equal(ReportPeriod.Week.Range(System.DateTime.UtcNow)!.Value.From, request.From);
            Assert.Null(request.Pilots);                                 // none lit: everyone

            // The totals are open, the lines behind the switch in the right pane's head.
            Assert.True(ById<RadioButton>(panel, "report.totals").IsChecked);
            ById<RadioButton>(panel, "report.lines").IsChecked = true;
            Assert.True(Shown(All<ListBox>(panel).First(l => l.SelectionMode == SelectionMode.Extended)));

            // The query box is behind "advanced search".
            Assert.False(Shown(All<QueryBox>(panel).Single()));
            Click(ById<Button>(panel, "log.advanced"));
            Assert.True(Shown(All<QueryBox>(panel).Single()));

            // A tile asked for brings the totals back.
            Click(ById<Button>(panel, "quick.DamageOut"));
            Assert.True(ById<RadioButton>(panel, "report.totals").IsChecked);
        });
    }

    [Theory]
    [InlineData("char:\"Fake Pilot 24\"", "pilot: Fake Pilot 24")]
    [InlineData("-sys:Jita", "not system: Jita")]
    [InlineData("\"heavy missile\"", "heavy missile")]
    [InlineData("scram", "scram")]
    public void ATermReadsAsATag(string term, string shown)
    {
        var language = OctoPreview.Localization.L.Current;
        OctoPreview.Localization.L.Current = OctoPreview.Localization.Language.English;
        try { Assert.Equal(shown, LogToolPanel.Caption(term)); }
        finally { OctoPreview.Localization.L.Current = language; }
    }

    [Fact]
    public void TermsKeepQuotesAndBracketsWholeAndOneCanBeTakenOut()
    {
        var query = "char:\"Fake Pilot 24\" kind:damage-in (scram or point) \"two words\"";
        Assert.Equal(new[] { "char:\"Fake Pilot 24\"", "kind:damage-in", "(scram or point)", "\"two words\"" }, LogToolPanel.Terms(query));
        Assert.Equal("kind:damage-in (scram or point) \"two words\"", LogToolPanel.Without(query, "char:\"Fake Pilot 24\""));
    }

    /// <summary>The period's own dates are two clicks on a month, written into the query as the span.</summary>
    [Fact]
    public void TwoClicksOnTheMonthAreTheSpan()
    {
        Sta.Run(() =>
        {
            var settings = new ReportSettings();
            var panel = new LogToolPanel(() => new LogIndex(), settings, () => new[] { "Fake Pilot 24" }, () => { });
            ById<RadioButton>(panel, "period.Custom").IsChecked = true;

            var range = All<RangePicker>(panel).Single();
            range.Click(new System.DateTime(2026, 10, 19));
            range.Click(new System.DateTime(2026, 10, 12));            // backwards: still the 12th to the 19th
            Assert.Equal(new System.DateTime(2026, 10, 12), range.From);
            Assert.Equal(new System.DateTime(2026, 10, 19), range.To);
            Assert.True(panel.HeaderAction.IsEnabled);                  // both ends set: the report can be built
        });
    }
}
