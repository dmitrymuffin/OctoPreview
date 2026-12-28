using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using OctoPreview.Config;
using OctoPreview.Controls;
using OctoPreview.Localization;
using OctoPreview.Preview;
using Xunit;
using static OctoPreview.Tests.Page;

namespace OctoPreview.Tests.Controls;

/// <summary>
/// The look at four levels, said one way (28.12): a row's control is always
/// live and shows what the preview has; changing it makes it one's own, and
/// the row then offers the way back; a colour a group forces is shut, with the
/// way to that group. And one list on the page of all previews names everybody
/// who departs from it.
/// </summary>
public sealed class PreviewsOwnSettingsTests
{
    private static void Run(Action<AppConfig, PreviewManager, PreviewsPanel> test) => Sta.Run(() =>
    {
        var (config, previews, panel) = PreviewsPanelTests.Build();
        using (previews) test(config, previews, panel);
    });

    private static string? Said(DependencyObject root, string id) =>
        All<TextBlock>(root).FirstOrDefault(t => AutomationProperties.GetAutomationId(t) == id) is { } text
            ? string.Concat(text.Inlines.OfType<Run>().Select(r => r.Text))
            : null;

    private static Slider Dial(DependencyObject root, string row) => All<Slider>(ById<Grid>(root, row)).Single();

    [Fact]
    public void APilotWithNothingOfTheirOwnShowsWhatEverybodyHasAndWhereItComesFrom() => Run((config, previews, panel) =>
    {
        ClickRow(panel, "Fake Pilot 24");

        Assert.Equal(L.T("LabelFromGame"), Said(panel, "pilot.label-row.from"));
        Assert.Equal(L.T("ColourFromGlobal"), Said(panel, "pilot.size.from"));
        Assert.Equal(L.T("ColourFromGlobal"), Said(panel, "pilot.backdrop.from"));
        Assert.Equal(L.T("ColourFromGlobal"), Said(panel, "pilot.ring.from"));
        Assert.Contains(L.T("PlaceAutomatic"), Texts(ById<Grid>(panel, "pilot.place")));

        // The dial is there without asking for it, and stands at everybody's size.
        Assert.Equal(config.Preview.Scale, Dial(panel, "pilot.size").Value);
        Assert.False(Has<Button>(panel, "pilot.size.reset"));
        Assert.False(Has<RadioButton>(panel, "pilot.size"));
    });

    [Fact]
    public void MovingTheDialMakesTheSizeTheirOwnAndThePressGivesItBack() => Run((config, previews, panel) =>
    {
        ClickRow(panel, "Fake Pilot 24");
        var all = config.Preview.Scale;

        Dial(panel, "pilot.size").Value = all + 9;
        Assert.Equal(all + 9, config.Placements["Fake Pilot 24"].Scale);
        Assert.Equal(all + 9, previews.EffectiveScale("Fake Pilot 24"));
        Assert.Null(Said(panel, "pilot.size.from"));
        var back = ById<Button>(panel, "pilot.size.reset");
        Assert.Equal(L.T("ColourFromGlobal"), AutomationProperties.GetName(back));

        Click(back);
        Assert.Null(config.Placements["Fake Pilot 24"].Scale);
        Assert.Equal(all, Dial(panel, "pilot.size").Value);
        Assert.Equal(L.T("ColourFromGlobal"), Said(panel, "pilot.size.from"));
        Assert.False(Has<Button>(panel, "pilot.size.reset"));
    });

    [Fact]
    public void ALabelOfTheirOwnIsGivenBackByItsPress() => Run((config, previews, panel) =>
    {
        // The seeded pilot: a label and a size of their own.
        ClickRow(panel, "Fake Pilot 17");
        Assert.Equal("logi", ById<TextBox>(panel, "pilot.label").Text);
        Assert.True(Has<Button>(panel, "pilot.size.reset"));

        Click(ById<Button>(panel, "pilot.label-row.reset"));
        Assert.Null(config.Placements["Fake Pilot 17"].Label);
        Assert.Equal("", ById<TextBox>(panel, "pilot.label").Text);
        Assert.Equal(L.T("LabelFromGame"), Said(panel, "pilot.label-row.from"));
    });

    [Fact]
    public void AColourOfTheirOwnIsMarkedAndOneAGroupForcesIsShutWithTheWayToThatGroup() => Run((config, previews, panel) =>
    {
        var logi = config.CharacterGroups.First(g => g.Name == "Logi");
        previews.SetClientFrameColour("Fake Pilot 17", Color.FromRgb(0xE2, 0x4B, 0x4B));
        ClickRow(panel, "Fake Pilot 17");

        // Their own: the button says it, the row offers the way back.
        var button = All<ColourButton>(ById<Grid>(panel, "pilot.backdrop")).Single();
        Assert.Equal("#E24B4B", AutomationProperties.GetName(button));
        Assert.True(button.IsEnabled);
        Assert.True(Has<Button>(panel, "pilot.backdrop.reset"));

        // The group's colours win: the row shows the group's colour, shut, and says who sets it.
        config.SetGroupFrameColour(logi, "#FF3FA7FF");
        logi.ColourOverridesMembers = true;
        panel.Rebuild();
        ClickRow(panel, "Fake Pilot 24");
        ClickRow(panel, "Fake Pilot 17");

        button = All<ColourButton>(ById<Grid>(panel, "pilot.backdrop")).Single();
        Assert.Equal("#3FA7FF", AutomationProperties.GetName(button));
        Assert.False(button.IsEnabled);
        Assert.False(Has<Button>(panel, "pilot.backdrop.reset"));
        var locked = ById<StackPanel>(panel, "pilot.backdrop.locked");
        var link = All<TextBlock>(locked).SelectMany(t => t.Inlines.OfType<Hyperlink>()).Single();
        Assert.Equal(L.T("OwnGroupNamed", "Logi"), string.Concat(link.Inlines.OfType<Run>().Select(r => r.Text)));

        // The choice is kept and waits: nothing of the pilot's was thrown away by being overruled.
        Assert.Equal(Color.FromRgb(0xE2, 0x4B, 0x4B), previews.Colours.OwnFrame("Fake Pilot 17"));

        // The other colour is nobody's but everybody's, and open.
        Assert.True(All<ColourButton>(ById<Grid>(panel, "pilot.ring")).Single().IsEnabled);
    });

    [Fact]
    public void AGroupsColourIsItsOwnUntilGivenBackAndThenReallyIsEverybodys() => Run((config, previews, panel) =>
    {
        var logi = config.CharacterGroups.First(g => g.Name == "Logi");
        logi.Colour = "#FFFFB03C";               // the colour a group is made with
        config.SetGroupFrameColour(logi, "#FF3FA7FF");
        panel.Rebuild();
        ClickRow(panel, "Logi");

        Assert.Equal("#3FA7FF", AutomationProperties.GetName(All<ColourButton>(ById<Grid>(panel, "group.backdrop")).Single()));
        Assert.Equal(L.T("ColourFromGlobal"), Said(panel, "group.ring.from"));

        Click(ById<Button>(panel, "group.backdrop.reset"));
        Assert.Equal("", config.GroupFrameColour(logi));
        Assert.Equal(L.T("ColourFromGlobal"), Said(panel, "group.backdrop.from"));
        Assert.False(Has<Button>(panel, "group.backdrop.reset"));
    });

    [Fact]
    public void ThePageOfAllPreviewsNamesEverybodyWithSomethingOfTheirOwnAndGivesItBack() => Run((config, previews, panel) =>
    {
        var logi = config.CharacterGroups.First(g => g.Name == "Logi");
        config.SetGroupFrameColour(logi, "#FF3FA7FF");
        previews.SetClientActiveColour("Fake Pilot 14", Color.FromRgb(0x3F, 0xC8, 0x5A));
        foreach (var group in config.CharacterGroups.Where(g => g.Hot)) { config.SetGroupFrameColour(group, ""); config.SetGroupActiveColour(group, ""); }

        var entries = panel.OwnEntries();
        Assert.Equal(new[] { "group:Logi", "pilot:Fake Pilot 14", "pilot:Fake Pilot 17" }, entries.Select(e => e.Kind + ":" + e.Title));
        Assert.Equal(new[] { L.T("OwnLabel", "logi"), L.T("OwnSize", "30") }, entries[2].Has.Select(t => t.Text));
        Assert.Equal(Color.FromRgb(0x3F, 0xC8, 0x5A), entries[1].Has.Single().Dot);

        panel.ShowPlacement();
        var block = ById<Border>(panel, "block.own");
        var rows = All<Border>(block).Where(b => AutomationProperties.GetAutomationId(b) == "own.row").ToList();
        Assert.Equal(3, rows.Count);
        Assert.Equal("Fake Pilot 17: " + L.T("OwnLabel", "logi") + ", " + L.T("OwnSize", "30"), AutomationProperties.GetName(rows[2]));

        // The cross asks first, in the row; "Cancel" leaves everything as it was.
        Click(ById<Button>(rows[2], "own.drop"));
        Assert.Equal("logi", config.Placements["Fake Pilot 17"].Label);
        Assert.True(Shown(ById<Button>(rows[2], "own.drop-yes")));
        Assert.Contains(L.T("OwnDropAsk"), Texts(rows[2]));
        Assert.False(Shown(ById<Button>(rows[2], "own.drop")));
        Click(ById<Button>(rows[2], "own.drop-no"));
        Assert.True(Shown(ById<Button>(rows[2], "own.drop")));
        Assert.False(Shown(ById<Button>(rows[2], "own.drop-yes")));
        Assert.Equal("logi", config.Placements["Fake Pilot 17"].Label);

        // A yes gives everything of theirs back, and the row goes.
        Click(ById<Button>(rows[2], "own.drop"));
        Click(ById<Button>(rows[2], "own.drop-yes"));
        Assert.Null(config.Placements["Fake Pilot 17"].Label);
        Assert.Null(config.Placements["Fake Pilot 17"].Scale);
        Assert.Equal(config.Preview.Scale, previews.EffectiveScale("Fake Pilot 17"));
        rows = All<Border>(ById<Border>(panel, "block.own")).Where(b => AutomationProperties.GetAutomationId(b) == "own.row").ToList();
        Assert.Equal(2, rows.Count);

        // A name opens their page.
        Click(ById<Button>(rows[0], "own.open"));
        Assert.True(Has<Grid>(panel, "group.backdrop"));

        // Nobody left: the block says so instead of standing empty.
        panel.ShowPlacement();
        foreach (var row in All<Border>(ById<Border>(panel, "block.own")).Where(b => AutomationProperties.GetAutomationId(b) == "own.row").ToList())
        {
            var again = All<Border>(ById<Border>(panel, "block.own")).First(b => AutomationProperties.GetAutomationId(b) == "own.row");
            Click(ById<Button>(again, "own.drop"));
            Click(ById<Button>(again, "own.drop-yes"));
        }
        Assert.Empty(panel.OwnEntries());
        Assert.True(Has<TextBlock>(panel, "own.none"));
        Assert.Equal("", config.GroupFrameColour(logi));
        Assert.Null(previews.Colours.OwnActive("Fake Pilot 14"));
    });
}
