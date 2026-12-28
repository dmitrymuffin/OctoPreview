using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OctoPreview.Controls;
using OctoPreview.Import;
using OctoPreview.Localization;
using Xunit;
using static OctoPreview.Tests.Page;

namespace OctoPreview.Tests.Controls;

/// <summary>
/// The import's window (28.12): on the first start one question over the
/// whole program - import from EVE-O or EVE-X, or skip - and, once a file is
/// read, what it holds before anything is made of it. The same window, without
/// the welcome, is what the profile menu and Settings open with a file in hand.
/// </summary>
public sealed class ImportWindowTests
{
    private static ImportPlan Plan()
    {
        var plan = new ImportPlan { Source = "EVE-O Preview" };
        plan.Previews.Add(new ImportedPreview("Fake Pilot 24", 10, 20, null));
        plan.Previews.Add(new ImportedPreview("Fake Pilot 17", 300, 20, null));
        plan.Groups.Add(new ImportedGroup("Cycle 1", new List<string> { "Fake Pilot 24", "Fake Pilot 17" }, "F14", "Shift+F14"));
        plan.Width = 320;
        plan.NotCarried.Add(L.T("ImportMinimise"));
        return plan;
    }

    private sealed class Scene
    {
        public string? File = @"C:\tools\EVE-O Preview.json";
        public ImportPlan? Read = Plan();
        /// <summary>A file of OctoPreview's own settings in place of another tool's.</summary>
        public ImportOffer? Own;
        public string? Failure;
        public int Asked;
        public readonly List<ImportPlan> Taken = new();
        public readonly List<bool> Closed = new();
        public ImportWindow Window = null!;
    }

    private static Scene Make(bool welcome = true, string? file = null, Action<Scene>? before = null)
    {
        var scene = new Scene();
        before?.Invoke(scene);
        scene.Window = new ImportWindow(
            () => { scene.Asked++; return scene.File; },
            _ => scene.Own is { } own ? (own, null) : (scene.Read is { } plan
                ? new ImportOffer(plan.Source, ForeignImport.Describe(plan), "a plan", () => scene.Taken.Add(plan))
                : null, scene.Failure),
            welcome, file);
        scene.Window.Closed += imported => scene.Closed.Add(imported);
        return scene;
    }

    private static void Esc(UIElement on) => on.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, new FakeSource(), 0, Key.Escape) { RoutedEvent = UIElement.PreviewKeyDownEvent });

    private sealed class FakeSource : PresentationSource
    {
        public override Visual RootVisual { get => null!; set { } }
        public override bool IsDisposed => false;
        protected override CompositionTarget GetCompositionTargetCore() => null!;
    }

    [Fact]
    public void TheFirstStepHasOneImportButtonASkipAndThreeLinesOfWords() => Sta.Run(() =>
    {
        var scene = Make();

        // One button for both tools, and no more words than the owner gave (28.12).
        Assert.Equal(new[] { L.T("FirstRunImport"), L.T("FirstRunSkip") }, All<Button>(scene.Window).Select(b => b.Content));
        Assert.Equal(new[] { L.T("FirstRunTitle"), L.T("FirstRunText"), L.T("FirstRunLater") },
            All<TextBlock>(scene.Window).Where(Shown).Select(t => t.Text).Where(t => t.Length > 0 && t != L.T("FirstRunImport") && t != L.T("FirstRunSkip")));

        Click(ById<Button>(scene.Window, "import.skip"));
        Assert.Equal(new[] { false }, scene.Closed);
        Assert.Empty(scene.Taken);
    });

    [Fact]
    public void TheButtonAsksForTheFileAndALetGoChoiceChangesNothing() => Sta.Run(() =>
    {
        var scene = Make();
        scene.File = null;

        Click(ById<Button>(scene.Window, "import.choose"));

        Assert.Equal(1, scene.Asked);
        Assert.True(Has<Button>(scene.Window, "import.skip"));
        Assert.False(Shown(ById<TextBlock>(scene.Window, "import.failure")));
        Assert.Empty(scene.Closed);
    });

    [Fact]
    public void AFileThatCannotBeReadKeepsTheChoiceAndSaysWhy() => Sta.Run(() =>
    {
        var scene = Make();
        scene.Read = null;
        scene.Failure = OctoPreview.Diagnostics.Problems.ImportUnknown.Tell(L.T("ImportNotFit"));

        Click(ById<Button>(scene.Window, "import.choose"));

        var said = ById<TextBlock>(scene.Window, "import.failure");
        Assert.Equal(Visibility.Visible, said.Visibility);
        // The reader's words as they are: which file is wanted, and the code - nothing put before them.
        Assert.Equal(scene.Failure, said.Text);
        Assert.Contains("EVE-O Preview.json", said.Text);
        Assert.Contains("EVE-X-Preview.json", said.Text);
        Assert.Contains("IMP-01", said.Text);
        Assert.Empty(scene.Closed);

        // Another try clears what was said.
        scene.File = null;
        Click(ById<Button>(scene.Window, "import.choose"));
        Assert.Equal(Visibility.Collapsed, said.Visibility);
    });

    [Fact]
    public void AReadFileIsShownBeforeAnythingIsMadeAndBackReturnsToTheChoice() => Sta.Run(() =>
    {
        var scene = Make();
        Click(ById<Button>(scene.Window, "import.choose"));

        var texts = Texts(scene.Window);
        Assert.Contains(L.T("FirstRunPlanTitle", "EVE-O Preview"), texts);
        Assert.Contains("EVE-O Preview.json", texts);
        Assert.Contains(L.T("ImportWillMake", "EVE-O Preview"), texts);
        Assert.Contains(L.T("ImportPreviews", 2).Trim(), texts);
        Assert.Contains(L.T("ImportNotCarried"), texts);
        Assert.Contains(L.T("ImportMinimise"), texts);
        Assert.False(Has<Button>(scene.Window, "import.skip"));
        Assert.Empty(scene.Taken);

        Click(ById<Button>(scene.Window, "import.back"));
        Assert.True(Has<Button>(scene.Window, "import.choose"));
        Assert.Empty(scene.Taken);
        Assert.Empty(scene.Closed);
    });

    [Fact]
    public void ImportMakesTheProfileOnceAndTheWindowIsDone() => Sta.Run(() =>
    {
        var scene = Make();
        Click(ById<Button>(scene.Window, "import.choose"));
        Click(ById<Button>(scene.Window, "import.take"));

        Assert.Same(scene.Read, scene.Taken.Single());
        Assert.Equal(new[] { true }, scene.Closed);
    });

    [Fact]
    public void EscSkipsOnTheChoiceAndGoesBackOnThePlan() => Sta.Run(() =>
    {
        var scene = Make();
        Click(ById<Button>(scene.Window, "import.choose"));

        Esc(scene.Window);
        Assert.True(Has<Button>(scene.Window, "import.skip"));
        Assert.Empty(scene.Closed);

        Esc(scene.Window);
        Assert.Equal(new[] { false }, scene.Closed);
    });

    [Fact]
    public void AskedForWithAFileItOpensAtWhatTheFileHoldsWithoutTheWelcome() => Sta.Run(() =>
    {
        var scene = Make(welcome: false, file: @"C:\tools\EVE-O Preview.json");

        // Straight to the plan: the file was chosen before the window came up.
        var texts = Texts(scene.Window);
        Assert.Contains(L.T("FirstRunPlanTitle", "EVE-O Preview"), texts);
        Assert.DoesNotContain(L.T("FirstRunTitle"), texts);
        Assert.Equal(0, scene.Asked);

        // No step to go back to: the other button is "Cancel", and it closes - as Esc does.
        Assert.Equal(L.T("Cancel"), ById<Button>(scene.Window, "import.back").Content);
        Click(ById<Button>(scene.Window, "import.back"));
        Assert.Equal(new[] { false }, scene.Closed);
        Assert.Empty(scene.Taken);

        var again = Make(welcome: false, file: @"C:\tools\EVE-O Preview.json");
        Esc(again.Window);
        Assert.Equal(new[] { false }, again.Closed);

        var taken = Make(welcome: false, file: @"C:\tools\EVE-O Preview.json");
        Click(ById<Button>(taken.Window, "import.take"));
        Assert.Same(taken.Read, taken.Taken.Single());
        Assert.Equal(new[] { true }, taken.Closed);
    });

    [Fact]
    public void AskedForWithAFileThatDoesNotFitItSaysWhyAndOffersAnotherOrClose() => Sta.Run(() =>
    {
        var failure = OctoPreview.Diagnostics.Problems.ImportUnknown.Tell(L.T("ImportNotFit"));
        var scene = Make(welcome: false, file: @"C:\tools\notes.json", before: s => { s.Read = null; s.Failure = failure; });

        // The same line as on the first start, in the window - not in a system message box.
        var said = ById<TextBlock>(scene.Window, "import.failure");
        Assert.Equal(Visibility.Visible, said.Visibility);
        Assert.Equal(failure, said.Text);

        // No welcome and no "Skip": the heading is the import's, the way out is "Close".
        var texts = Texts(scene.Window);
        Assert.Contains(L.T("ImportSection"), texts);
        Assert.DoesNotContain(L.T("FirstRunTitle"), texts);
        Assert.DoesNotContain(L.T("FirstRunText"), texts);
        Assert.DoesNotContain(L.T("FirstRunLater"), texts);
        Assert.Equal(new[] { L.T("FirstRunImport"), L.T("Close") }, All<Button>(scene.Window).Select(b => b.Content));

        // Another file, chosen from the window, goes on to the plan.
        scene.Read = Plan();
        Click(ById<Button>(scene.Window, "import.choose"));
        Assert.Equal(1, scene.Asked);
        Assert.True(Has<Button>(scene.Window, "import.take"));
    });

    [Fact]
    public void AToolThatDoesNotRunIsLookedForInDownloads() => Sta.Run(() =>
    {
        var (folder, found) = new ForeignTool("No Such Tool", "none.json", "octopreview-no-such-process").Where();
        Assert.EndsWith("Downloads", folder);
        Assert.Null(found);
    });

    /// <summary>Both steps over a page, for an eye to check: set OCTOPREVIEW_SHOT_FIRSTRUN to a folder.</summary>
    private static ImportOffer Own(Action take) => new("OctoPreview",
        OctoPreview.Config.SettingsMove.Describe(new OctoPreview.Config.SettingsMove.Package(
            @"C:\kept\config.json", "{}", new DateTime(2026, 12, 28), "1.0.0-beta", 6, 8, 23, 5, 15, 0, new Dictionary<string, byte[]>())),
        "our own", take);

    [Fact]
    public void AFileOfOurOwnSettingsSaysWhatItHoldsAndThatItReplacesEverything() => Sta.Run(() =>
    {
        var taken = 0;
        var scene = Make(before: s => s.Own = Own(() => taken++));

        Click(ById<Button>(scene.Window, "import.choose"));

        var said = All<TextBlock>(ById<ScrollViewer>(scene.Window, "import.plan")).Select(t => t.Text).ToList();
        Assert.Equal(L.T("MoveWillReplace"), said[0]);
        Assert.Contains(L.T("MoveHoldsProfiles", 6), said);
        Assert.Contains(L.T("MoveHoldsGroups", 8), said);
        Assert.Equal(L.T("MoveKeepsCurrent"), said[^1]);
        Assert.Contains(All<TextBlock>(scene.Window), t => t.Text == L.T("FirstRunPlanTitle", "OctoPreview"));

        Click(ById<Button>(scene.Window, "import.take"));
        Assert.Equal(1, taken);
        Assert.Equal(new[] { true }, scene.Closed);
    });

    [Fact]
    public void Pictures() => Sta.Run(() =>
    {
        if (PictureWanted("OCTOPREVIEW_SHOT_FIRSTRUN") is not { } folder) return;

        var was = L.Current;
        L.Current = Language.Russian;
        var (_, previews, panel) = PreviewsPanelTests.Build();
        using (previews)
        try
        {
            var scene = Make();
            var window = new Grid();
            window.Children.Add(panel);
            window.Children.Add(scene.Window);

            Picture(window, Path.Combine(folder, "1-choice.png"), 1150, 720);
            scene.Read = null; scene.Failure = OctoPreview.Diagnostics.Problems.ImportUnknown.Tell(L.T("ImportNotFit"));
            Click(ById<Button>(scene.Window, "import.choose"));
            Picture(window, Path.Combine(folder, "2-failure.png"), 1150, 720);
            scene.Read = Plan();
            Click(ById<Button>(scene.Window, "import.choose"));
            Picture(window, Path.Combine(folder, "3-plan.png"), 1150, 720);
            Picture(window, Path.Combine(folder, "4-plan-smallest.png"), 960, 600);

            // Asked for from the menu or Settings: the plan at once, and a file that does not fit.
            window.Children.Remove(scene.Window);
            var asked = Make(welcome: false, file: scene.File);
            window.Children.Add(asked.Window);
            Picture(window, Path.Combine(folder, "5-asked-plan.png"), 1150, 720);
            window.Children.Remove(asked.Window);
            var unfit = Make(welcome: false, file: scene.File, before: s => { s.Read = null; s.Failure = scene.Failure; });
            window.Children.Add(unfit.Window);
            Picture(window, Path.Combine(folder, "6-asked-failure.png"), 1150, 720);
            window.Children.Remove(unfit.Window);
            var own = Make(welcome: false, file: scene.File, before: s => s.Own = Own(() => { }));
            window.Children.Add(own.Window);
            Picture(window, Path.Combine(folder, "7-own-settings.png"), 1150, 720);
        }
        finally { L.Current = was; }
    });
}
