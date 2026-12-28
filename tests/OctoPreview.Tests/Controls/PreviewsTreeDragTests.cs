using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using OctoPreview.Config;
using OctoPreview.Controls;
using Xunit;
using static OctoPreview.Tests.Page;

namespace OctoPreview.Tests.Controls;

/// <summary>
/// A drag over the group tree and a group folding, on the real page laid out
/// at a window's size - the drag's own steps without OLE (DragOverTree).
/// Motion is off: a test does not wait for a glide.
/// </summary>
public sealed class PreviewsTreeDragTests
{
    private const string Dragged = "Fake Pilot 24";

    private static void Laid(PreviewsPanel panel)
    {
        panel.Measure(new Size(1100, 700));
        panel.Arrange(new Rect(0, 0, 1100, 700));
        panel.UpdateLayout();
    }

    private static StackPanel Stack(PreviewsPanel panel) =>
        (StackPanel)ById<ScrollViewer>(panel, "previews.tree").Content;

    private static Border Member(PreviewsPanel panel, string name) =>
        All<Border>(panel).Single(b => AutomationProperties.GetAutomationId(b) == "tree.member" && AutomationProperties.GetName(b) == name);

    private static Border Head(PreviewsPanel panel, string name) =>
        All<Border>(panel).Single(b => AutomationProperties.GetAutomationId(b) == "tree.group" && AutomationProperties.GetName(b) == name);

    private static Border[] Gaps(PreviewsPanel panel) =>
        All<Border>(panel).Where(b => AutomationProperties.GetAutomationId(b) == "tree.landing").ToArray();

    /// <summary>A height inside a row, as a part of the way down it, in the tree's own coordinates.</summary>
    private static double Y(PreviewsPanel panel, FrameworkElement row, double part) =>
        row.TranslatePoint(new Point(0, row.ActualHeight * part), Stack(panel)).Y;

    private static void Run(Action<AppConfig, PreviewsPanel> test)
    {
        Sta.Run(() =>
        {
            var motion = Shell.Motion;
            Shell.Motion = false;
            try
            {
                var (config, previews, panel) = PreviewsPanelTests.Build();
                using (previews)
                {
                    Laid(panel);
                    test(config, panel);
                }
            }
            finally { Shell.Motion = motion; }
        });
    }

    [Fact]
    public void TheGroupOpensAPlaceWhereThePilotWillStandAndCrossingToTheNextRowChangesNothing()
    {
        Run((config, panel) =>
        {
            var logi = config.CharacterGroups.Single(g => g.Name == "Logi");
            var first = Member(panel, "Fake Pilot 17");
            var second = Member(panel, "Fake Pilot 14");

            // The lower half of the first member: the place after it.
            Assert.Equal(DragDropEffects.Copy, panel.DragOverTree(Y(panel, first, 0.8), new[] { Dragged }, null, library: true));
            Assert.Equal((logi, 1, TreeSlotKind.Member), panel.Landing);
            Laid(panel);

            // One place, in the group, between the two - with the number the pilot will have.
            var gap = Assert.Single(Gaps(panel));
            var body = (StackPanel)gap.Parent;
            Assert.Equal(new UIElement[] { first, gap, second }, body.Children.Cast<UIElement>());
            Assert.Contains("2", Texts(gap));
            Assert.Contains(Dragged, Texts(gap));

            // The pointer held where it was is now on the place itself: nothing changes.
            var held = Y(panel, first, 0.8) + 0;   // the first row has not moved
            panel.DragOverTree(held, new[] { Dragged }, null, library: true);
            Assert.Equal((logi, 1, TreeSlotKind.Member), panel.Landing);

            // Down through the place and into the upper half of the next row - which the
            // place has pushed down: still the same landing, still one place. No blink.
            foreach (var part in new[] { 0.1, 0.5, 0.9 })
            {
                panel.DragOverTree(Y(panel, gap, part), new[] { Dragged }, null, library: true);
                Assert.Equal((logi, 1, TreeSlotKind.Member), panel.Landing);
            }
            panel.DragOverTree(Y(panel, second, 0.3), new[] { Dragged }, null, library: true);
            Assert.Equal((logi, 1, TreeSlotKind.Member), panel.Landing);
            Assert.Single(Gaps(panel));

            // Past the middle of the next row: the place after that one.
            panel.DragOverTree(Y(panel, second, 0.8), new[] { Dragged }, null, library: true);
            Assert.Equal((logi, 2, TreeSlotKind.Member), panel.Landing);
            Laid(panel);
            gap = Assert.Single(Gaps(panel));
            Assert.Equal(new UIElement[] { first, second, gap }, ((StackPanel)gap.Parent).Children.Cast<UIElement>());

            // The drag leaves: the tree is as it was.
            panel.DragLeftTree();
            Assert.Null(panel.Landing);
            Assert.Empty(Gaps(panel));
        });
    }

    [Fact]
    public void AHeadTakesThePilotAtTheEndOfItsGroupAndItsEdgeMovesNothing()
    {
        Run((config, panel) =>
        {
            var logi = config.CharacterGroups.Single(g => g.Name == "Logi");
            var head = Head(panel, "Logi");
            var size = head.RenderSize;
            var inside = ((FrameworkElement)head.Child).RenderSize;

            panel.DragOverTree(Y(panel, head, 0.5), new[] { Dragged }, null, library: true);
            Assert.Equal((logi, 2, TreeSlotKind.Head), panel.Landing);
            Laid(panel);

            // Edged, and the place is at the end of the group under it.
            var gap = Assert.Single(Gaps(panel));
            Assert.Same(gap, ((StackPanel)gap.Parent).Children.Cast<UIElement>().Last());
            Assert.Equal(new Thickness(0), head.BorderThickness);
            Assert.Equal(size, head.RenderSize);
            Assert.Equal(inside, ((FrameworkElement)head.Child).RenderSize);
        });
    }

    [Fact]
    public void AFoldedGroupShowsOnlyItsHeadAndOpensWhenTheDragRestsOnIt()
    {
        Run((config, panel) =>
        {
            var logi = config.CharacterGroups.Single(g => g.Name == "Logi");
            panel.Fold(logi, collapse: true);
            Laid(panel);
            Assert.True(logi.Collapsed);
            Assert.DoesNotContain(All<Border>(panel), b => AutomationProperties.GetAutomationId(b) == "tree.member");

            panel.DragOverTree(Y(panel, Head(panel, "Logi"), 0.5), new[] { Dragged }, null, library: true);
            Assert.Equal((logi, 2, TreeSlotKind.Head), panel.Landing);
            Assert.Empty(Gaps(panel));

            // The spring's time is up: the group is open, its members are back.
            panel.SpringOpen();
            Laid(panel);
            Assert.False(logi.Collapsed);
            Assert.Equal(2, All<Border>(panel).Count(b => AutomationProperties.GetAutomationId(b) == "tree.member"));

            // And the drag, still on the head, now has its place at the end.
            panel.DragOverTree(Y(panel, Head(panel, "Logi"), 0.5), new[] { Dragged }, null, library: true);
            Assert.Single(Gaps(panel));
        });
    }

    [Fact]
    public void WhoIsInTheGroupAlreadyHasNoPlaceToDropOnAndAnEmptyGroupLightsItsOwn()
    {
        Run((config, panel) =>
        {
            var logi = config.CharacterGroups.Single(g => g.Name == "Logi");
            var row = Member(panel, "Fake Pilot 14");

            // From the library, a pilot the group holds: nothing would be added - no drop.
            Assert.Equal(DragDropEffects.None, panel.DragOverTree(Y(panel, row, 0.2), new[] { "Fake Pilot 17" }, null, library: true));
            Assert.Null(panel.Landing);
            Assert.Empty(Gaps(panel));

            // Moved within the group it is a reorder, and the number is the one after the move:
            // the first member dragged under the second will be the second.
            Assert.Equal(DragDropEffects.Move, panel.DragOverTree(Y(panel, row, 0.8), new[] { "Fake Pilot 17" }, logi));
            Assert.Equal((logi, 2, TreeSlotKind.Member), panel.Landing);
            Assert.Contains("2", Texts(Assert.Single(Gaps(panel))));
            panel.DragLeftTree();

            // The hot group is empty: its dashed place is the landing, and no second place opens.
            var hot = config.CharacterGroups.Single(g => g.Hot);
            var empty = All<Grid>(panel).First(g => AutomationProperties.GetAutomationId(g) == "group.empty-drop");
            panel.DragOverTree(Y(panel, empty, 0.5), new[] { Dragged }, null, library: true);
            Assert.Equal(hot, panel.Landing!.Value.Group);
            Assert.Equal(TreeSlotKind.Empty, panel.Landing!.Value.On);
            Assert.Empty(Gaps(panel));

            // Far under the last row is nowhere.
            Assert.Equal(DragDropEffects.None, panel.DragOverTree(Y(panel, empty, 1) + 200, new[] { Dragged }, null, library: true));
            Assert.Null(panel.Landing);
        });
    }

    /// <summary>The landing for an eye: OCTOPREVIEW_SHOT_DRAG names a folder for the pictures, in Russian.</summary>
    [Fact]
    public void Pictures()
    {
        if (PictureWanted("OCTOPREVIEW_SHOT_DRAG") is not { } folder) return;
        System.IO.Directory.CreateDirectory(folder);
        var language = OctoPreview.Localization.L.Current;
        OctoPreview.Localization.L.Current = OctoPreview.Localization.Language.Russian;
        try
        {
            Run((config, panel) =>
            {
                var dps = config.AddCharacterGroup("DPS");
                dps.Members.Add("Fake Pilot 24");
                var scouts = config.AddCharacterGroup("Scouts");
                scouts.Collapsed = true;
                panel.Rebuild();
                Laid(panel);

                void Shot(string name) => Picture(panel, System.IO.Path.Combine(folder, name + ".png"), 1100, 700);
                Shot("0-before");
                panel.DragOverTree(Y(panel, Member(panel, "Fake Pilot 17"), 0.8), new[] { Dragged }, null, library: true);
                Shot("1-between");
                panel.DragOverTree(Y(panel, Head(panel, "DPS"), 0.5), new[] { "Fake Pilot 14" }, null, library: true);
                Shot("2-on-a-head");
                panel.DragOverTree(Y(panel, Head(panel, "Scouts"), 0.5), new[] { Dragged }, null, library: true);
                Shot("3-folded");
                panel.DragLeftTree();
            });
        }
        finally { OctoPreview.Localization.L.Current = language; }
    }

    [Fact]
    public void AGroupFoldsAndOpensAndTheStripsBetweenRowsBelongToTheTree()
    {
        Run((config, panel) =>
        {
            var logi = config.CharacterGroups.Single(g => g.Name == "Logi");
            Click(All<Button>(Head(panel, "Logi")).Single(b => AutomationProperties.GetAutomationId(b) == "group.fold"));
            Assert.True(logi.Collapsed);
            Click(All<Button>(Head(panel, "Logi")).Single(b => AutomationProperties.GetAutomationId(b) == "group.fold"));
            Assert.False(logi.Collapsed);
            Laid(panel);
            Assert.Equal(2, All<Border>(panel).Count(b => AutomationProperties.GetAutomationId(b) == "tree.member"));

            // A drag crossing the strip between two groups stays in the tree: the strip takes the pointer.
            Assert.NotNull(Stack(panel).Background);
            Assert.NotNull(ById<ScrollViewer>(panel, "previews.tree").Background);
        });
    }
}
