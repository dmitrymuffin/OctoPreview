using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using OctoPreview.Controls;
using Xunit;
using static OctoPreview.Tests.Page;

namespace OctoPreview.Tests.Controls;

/// <summary>
/// The window's frame: the side menu opens pages, says which page it is, and
/// flips between the wide list and the strip of icons - keeping the choice.
/// </summary>
public sealed class ShellTests
{
    private static (Shell Shell, bool[] Collapsed) Build(bool collapsed = false)
    {
        Shell.Motion = false;     // the end state, not the frames on the way
        var kept = new[] { collapsed };
        var sections = new[]
        {
            new Shell.Section("a", "", "Page A", new TextBlock { Text = "A body" }),
            new Shell.Section("b", "", "Page B", new TextBlock { Text = "B body" }, GroupStart: true),
            new Shell.Section("s", "", "Settings", new TextBlock { Text = "S body" }, Bottom: true),
        };
        var shell = new Shell(sections, collapsed, c => kept[0] = c, new StatusLine());
        shell.Select("a");
        return (shell, kept);
    }

    private static void Press(Shell shell, string id) =>
        Click(All<Button>(shell).Single(b => AutomationProperties.GetAutomationId(b) == id));

    [Fact]
    public void AMenuItemOpensItsPageWithItsTitle()
    {
        Sta.Run(() =>
        {
            var (shell, _) = Build();
            Assert.Contains("A body", Texts(shell));
            Assert.Contains("Page A", Texts(shell));

            Press(shell, "nav.s");
            Assert.Equal("s", shell.Current);
            Assert.Contains("S body", Texts(shell));
            Assert.Contains("Settings", Texts(shell));
            Assert.DoesNotContain("A body", Texts(shell));
        });
    }

    [Fact]
    public void APageStillBeingShapedSaysSoBesideItsNameInTheMenuAndOnItsHead()
    {
        Sta.Run(() =>
        {
            Shell.Motion = false;
            var sections = new[]
            {
                new Shell.Section("a", "", "Page A", new TextBlock { Text = "A body" }),
                new Shell.Section("b", "", "Page B", new TextBlock { Text = "B body" }, Tag: "beta"),
            };
            var shell = new Shell(sections, false, _ => { }, new StatusLine());
            shell.Select("a");

            // In the menu at once, in the accent; not on the head of a page that has none.
            var inMenu = Assert.Single(All<TextBlock>(shell).Where(Shown), t => t.Text == "beta");
            Assert.Same(Ui.Accent, inMenu.Foreground);
            var head = ById<TextBlock>(shell, "shell.tag");
            Assert.False(Shown(head));

            Press(shell, "nav.b");
            Assert.True(Shown(head));
            Assert.Equal("beta", head.Text);
            Assert.Equal("Page B", ById<TextBlock>(shell, "shell.title").Text);   // the name itself stays the name

            Press(shell, "nav.a");
            Assert.False(Shown(head));

            // OCTOPREVIEW_SHOT_SHELL gets the menu with the real names and a row of segments, as a picture.
            if (PictureWanted("OCTOPREVIEW_SHOT_SHELL") is { } folder)
            {
                System.IO.Directory.CreateDirectory(folder);
                var language = OctoPreview.Localization.L.Current;
                OctoPreview.Localization.L.Current = OctoPreview.Localization.Language.Russian;
                try
                {
                    string T(string key) => OctoPreview.Localization.L.T(key);
                    var (plate, _) = Ui.Segments("shot.segments", ("PvE", false), ("PvP", true));
                    var real = new Shell(new[]
                    {
                        new Shell.Section("previews", "\uE8A9", T("TabPreviews"), new TextBlock()),
                        new Shell.Section("alerts", "\uEA8F", T("TabAlerts"), new TextBlock(), GroupStart: true, Tag: T("TagBeta")),
                        new Shell.Section("logs", "\uE9F9", T("TabLogs"), new TextBlock(), Action: plate, Tag: T("TagBeta")),
                        new Shell.Section("transfer", "\uE8C8", T("TabClientSettings"), new TextBlock(), Tag: T("TagBeta")),
                        new Shell.Section("settings", "\uE713", T("TabGlobal"), new TextBlock(), Bottom: true),
                    }, false, _ => { }, new StatusLine());
                    real.Select("logs");
                    Picture(real, System.IO.Path.Combine(folder, "shell.png"), 1100, 420);
                }
                finally { OctoPreview.Localization.L.Current = language; }
            }
        });
    }

    [Fact]
    public void ThePickedSegmentIsFilledAndTheOthersAreNot()
    {
        Sta.Run(() =>
        {
            var (_, segments) = Ui.Segments("test.segments", ("PvE", true), ("PvP", false));
            Assert.NotSame(System.Windows.Media.Brushes.Transparent, segments[0].Background);
            Assert.Same(Ui.Accent, segments[0].BorderBrush);
            Assert.Same(System.Windows.Media.Brushes.White, segments[0].Foreground);
            Assert.Same(System.Windows.Media.Brushes.Transparent, segments[1].Background);
            Assert.Same(Ui.Sub, segments[1].Foreground);

            segments[1].IsChecked = true;
            Assert.Same(System.Windows.Media.Brushes.Transparent, segments[0].Background);
            Assert.Same(Ui.Accent, segments[1].BorderBrush);
        });
    }

    [Fact]
    public void TheBurgerFlipsTheMenuAndTheChoiceIsKept()
    {
        Sta.Run(() =>
        {
            var (shell, kept) = Build();
            Assert.Contains("Page B", Texts(shell));                // wide: names in the menu

            Press(shell, "shell.toggle");
            Assert.True(shell.Collapsed);
            Assert.True(kept[0]);
            Assert.Equal(Shell.NarrowWidth, All<Border>(shell).First().Width);

            // Narrow, the page stays and the items are still there to press.
            Press(shell, "nav.b");
            Assert.Equal("b", shell.Current);

            // The burger on the strip brings the names out over the page...
            Press(shell, "shell.toggle");
            Assert.True(shell.Peeking);
            Assert.True(kept[0]);                                    // the choice is still the strip

            // ...and the burger in that menu pins it wide.
            shell.Toggle();
            Assert.False(shell.Peeking);
            Assert.False(kept[0]);
        });
    }

    [Fact]
    public void FromTheStripTheWideMenuComesOutOverThePageAndGoesWhenAPageIsPicked()
    {
        Sta.Run(() =>
        {
            var (shell, _) = Build(collapsed: true);
            Assert.True(shell.Strip);
            Assert.DoesNotContain("Page B", Texts(shell));           // the strip: icons only

            shell.OpenPeek();
            Assert.True(shell.Peeking);
            Assert.Contains("Page B", Texts(shell));                // names, over the page
            Assert.Equal(Shell.NarrowWidth, All<Border>(shell).First().Width);   // the page did not move

            shell.Select("b");
            Assert.False(shell.Peeking);
            Assert.Equal("b", shell.Current);
        });
    }

    [Fact]
    public void APagePickedInTheMenuOverThePageOpensAndTheMenuStaysAWhile()
    {
        Sta.Run(() =>
        {
            var (shell, _) = Build(collapsed: true);
            Press(shell, "shell.toggle");

            // The item in the menu over the page: the one without an automation id of the strip's.
            Click(All<Button>(shell).Single(b => AutomationProperties.GetName(b) == "Page B"
                                               && AutomationProperties.GetAutomationId(b) == ""));
            Assert.Equal("b", shell.Current);
            Assert.True(shell.Peeking);                              // still out; it goes on its own a little later
        });
    }

    [Fact]
    public void OnlyTheBurgerOpensItAndAClickElsewhereOrEscPutsItAway()
    {
        Sta.Run(() =>
        {
            var (shell, _) = Build(collapsed: true);

            // A pointer passing over the strip leaves it a strip.
            var strip = All<Border>(shell).First();
            strip.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseEnterEvent });
            Assert.False(shell.Peeking);

            // A click inside the open menu keeps it; one on the page puts it away.
            Press(shell, "shell.toggle");
            Assert.True(shell.Peeking);
            Down(All<TextBlock>(shell).Last(t => t.Text == "Page B"));
            Assert.True(shell.Peeking);
            Down(All<TextBlock>(shell).Single(t => t.Text == "A body"));
            Assert.False(shell.Peeking);

            Press(shell, "shell.toggle");
            using var source = new HwndSource(new HwndSourceParameters());
            shell.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Escape)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            Assert.False(shell.Peeking);
            Assert.Equal("a", shell.Current);                          // nothing was picked on the way
        });
    }

    private static void Down(UIElement on) =>
        on.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseDownEvent });

    [Fact]
    public void ANarrowWindowGetsTheStripAndTheChoiceComesBackWithTheWidth()
    {
        Sta.Run(() =>
        {
            var (shell, kept) = Build(collapsed: false);
            shell.NoteWidth(Shell.NarrowBelow - 100);
            Assert.True(shell.Strip);
            Assert.False(shell.Collapsed);                           // the choice is still wide

            // The burger there brings the names out instead of changing the choice.
            Press(shell, "shell.toggle");
            Assert.True(shell.Peeking);
            Assert.False(kept[0]);

            shell.NoteWidth(Shell.NarrowBelow + 300);
            Assert.False(shell.Strip);
            Assert.False(shell.Peeking);
        });
    }
}
