using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using OctoPreview.Clients;
using OctoPreview.Config;
using OctoPreview.Controls;
using OctoPreview.Localization;
using OctoPreview.Preview;
using Xunit;
using static OctoPreview.Tests.Page;

namespace OctoPreview.Tests.Controls;

/// <summary>
/// "Previews &amp; groups", driven the way a hand drives it: the navigator on the
/// left - the profile switcher, all previews, the tree of groups and pilots -
/// and the inspector on the right showing whatever was picked last.
/// </summary>
public sealed class PreviewsPanelTests
{
    internal static PreviewsPanel BuildForPicture() => Build().Panel;

    internal static (AppConfig Config, PreviewManager Previews, PreviewsPanel Panel) BuildForAudit() => Build();

    /// <summary>Settings as a start reads them - with the base profile - from a file that is never there.</summary>
    private static AppConfig Fresh() =>
        AppConfig.Load(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "octo-none-" + Guid.NewGuid().ToString("N"), "config.json"));

    internal static (AppConfig Config, PreviewManager Previews, PreviewsPanel Panel) Build()
    {
        var config = Fresh();
        config.KnownCharacters.AddRange(new[] { "Fake Pilot 24", "Fake Pilot 17", "Fake Pilot 14" });
        config.Placements["Fake Pilot 17"] = new PreviewPlacement { Label = "logi", Scale = 30 };

        var logi = config.AddCharacterGroup("Logi");
        logi.Members.Add("Fake Pilot 17");
        logi.Members.Add("Fake Pilot 14");
        logi.Next = "Alt+Oem3";
        config.EnsureHotGroup("Hot");

        var tracker = new ClientTracker(config);
        var previews = new PreviewManager(config, tracker);
        var groups = new GroupService(tracker, config);
        var panel = new PreviewsPanel(config, previews, groups, () => { });
        return (config, previews, panel);
    }

    private static T Id<T>(DependencyObject root, string id) where T : DependencyObject =>
        All<T>(root).First(e => AutomationProperties.GetAutomationId(e) == id);

    private static string? Title(DependencyObject root, string id) =>
        All<TextBlock>(root).FirstOrDefault(t => AutomationProperties.GetAutomationId(t) == id && Shown(t))?.Text;

    private static void Up(UIElement on) =>
        on.RaiseEvent(new MouseButtonEventArgs(InputManager.Current.PrimaryMouseDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });

    /// <summary>Flips a switch the way a press does: the new state, then the click.</summary>
    private static void Flip(CheckBox box)
    {
        box.IsChecked = box.IsChecked != true;
        Click(box);
    }

    [Fact]
    public void AnAccountsRowKeepsItsCrossInReachAndLeavesTheGroupWhenDraggedOut()
    {
        Sta.Run(() =>
        {
            var (config, previews, panel) = Build();
            using (previews)
            {
                // An account of three pilots in a group: three faces, the widest row there is.
                var account = AppConfig.NewAccount();
                config.AccountNames[account] = "Fleet account with a long name";
                foreach (var pilot in config.KnownCharacters) config.PilotAccounts[pilot] = account;
                var group = config.CharacterGroups.Single(g => g.Name == "Logi");
                config.JoinMembers(group, new[] { account }, 0);
                panel.Rebuild();

                void Layout()
                {
                    panel.Measure(new Size(1000, 600));
                    panel.Arrange(new Rect(0, 0, 1000, 600));
                    panel.UpdateLayout();
                }
                Layout();
                var row = All<Border>(panel).Single(b => AutomationProperties.GetAutomationId(b) == "tree.member" &&
                    AutomationProperties.GetName(b) == "Fleet account with a long name");
                var cross = All<FrameworkElement>(row).Single(e => AutomationProperties.GetAutomationId(e) == "member.remove");

                // The tools as the pointer shows them: the cross ends inside the row.
                ((FrameworkElement)cross.Parent).Visibility = Visibility.Visible;
                Layout();
                var right = cross.TranslatePoint(new Point(cross.ActualWidth, 0), row).X;
                Assert.InRange(right, 1, row.ActualWidth);

                // Dragged onto the library - a drop with no group - it leaves the group.
                panel.TransferPilots(new[] { account }, group, null, 0, copy: false);
                Assert.DoesNotContain(account, group.Members);
            }
        });
    }

    [Fact]
    public void ThePilotLibraryKeepsGroupedAndOfflinePilotsAfterAddingThemElsewhere()
    {
        Sta.Run(() =>
        {
            var (config, previews, panel) = Build();
            using (previews)
            {
                string[] Library() => All<Border>(panel)
                    .Where(row => AutomationProperties.GetAutomationId(row) == "pilots.library.row")
                    .Select(AutomationProperties.GetName).ToArray();
                var original = Library();
                Assert.Equal(3, original.Length);
                var source = config.CharacterGroups.Single(g => g.Name == "Logi");
                var before = source.Members.ToArray();
                var target = config.AddCharacterGroup("Other");
                panel.TransferPilots(original, null, target, 0, copy: true);
                Assert.Equal(original, Library());
                Assert.Equal(before, source.Members);
                Assert.Equal(original, target.Members);

                Assert.DoesNotContain(All<TextBox>(panel), box => AutomationProperties.GetAutomationId(box) == "pilots.search");
                string Arrow() => ((TextBlock)((Border)Id<Button>(panel, "pilots.toggle").Content).Child).Text;
                Assert.Equal("\uE76B", Arrow());   // open: the arrow folds it to the left
                Click(Id<Button>(panel, "pilots.toggle"));
                Assert.True(config.PilotLibraryCollapsed);
                Assert.True(Shown(Id<Border>(panel, "pilots.library")));
                Assert.Equal("\uE76C", Arrow());   // folded: the arrow points to where the column opens
                Assert.Equal(original, Library());
                foreach (var row in All<Border>(panel).Where(row => AutomationProperties.GetAutomationId(row) == "pilots.library.row"))
                {
                    Assert.DoesNotContain(AutomationProperties.GetName(row), Texts(row));
                    Assert.Equal(40, row.Height);   // folded: portraits alone, larger
                }
                var compactTarget = config.AddCharacterGroup("From portraits");
                panel.SelectDragPilot(original[0], null, ModifierKeys.None, library: true);
                panel.SelectDragPilot(original[^1], null, ModifierKeys.Shift, library: true);
                panel.TransferPilots(original, null, compactTarget, 0, copy: true);
                Assert.Equal(original, compactTarget.Members);
                Assert.Equal(original, Library());
                Assert.Equal(L.T("PilotLibraryShow"), AutomationProperties.GetName(Id<Button>(panel, "pilots.toggle")));
                Click(Id<Button>(panel, "pilots.toggle"));
                Assert.False(config.PilotLibraryCollapsed);
                Assert.True(Shown(Id<Border>(panel, "pilots.library")));
                Assert.Equal("\uE76B", Arrow());
                Assert.Equal(L.T("PilotLibraryHide"), AutomationProperties.GetName(Id<Button>(panel, "pilots.toggle")));
                Assert.Equal(original, Library());
            }
        });
    }

    [Fact]
    public void LibraryPortraitsGrowCentredWhenTheColumnFoldsAndComeBackWhenItOpens()
    {
        Sta.Run(() =>
        {
            var (config, previews, panel) = Build();
            using (previews)
            {
                config.KnownCharacters.AddRange(Enumerable.Range(1, 40).Select(i => $"Pilot {i:00}"));
                panel.Rebuild();
                void Layout()
                {
                    panel.Measure(new Size(1200, 600));
                    panel.Arrange(new Rect(0, 0, 1200, 600));
                    panel.UpdateLayout();
                }
                Layout();
                var scroll = Id<ScrollViewer>(panel, "pilots.scroll");
                scroll.ScrollToVerticalOffset(210);
                Layout();
                var portraits = All<Grid>(panel).Where(p => AutomationProperties.GetAutomationId(p) == "pilots.library.portrait").ToArray();
                var positions = portraits.Select(p => p.TranslatePoint(new Point(), panel)).ToArray();
                var offset = scroll.VerticalOffset;
                Assert.True(offset > 0);
                var library = Id<Border>(panel, "pilots.library");
                Assert.Contains(Id<Button>(panel, "pilots.toggle"), All<Button>(library));
                // The portrait as it is drawn, after the fold's scale.
                Rect Drawn(FrameworkElement p) => p.TransformToAncestor(panel).TransformBounds(new Rect(p.RenderSize));
                for (var i = 0; i < 2; i++)
                {
                    Click(Id<Button>(panel, "pilots.toggle"));
                    Layout();
                    Assert.Equal(offset, scroll.VerticalOffset);
                    var size = config.PilotLibraryCollapsed ? 32 : 22;
                    Assert.All(portraits, p => { Assert.Equal(size, Drawn(p).Width, 3); Assert.Equal(size, Drawn(p).Height, 3); });
                    if (!config.PilotLibraryCollapsed)
                        Assert.Equal(positions, portraits.Select(p => p.TranslatePoint(new Point(), panel)).ToArray());
                    if (config.PilotLibraryCollapsed)
                    {
                        var folded = portraits.Select(p => p.TranslatePoint(new Point(), panel)).ToArray();
                        Assert.All(portraits, p => Assert.Equal(library.ActualWidth / 2, p.TranslatePoint(new Point(p.ActualWidth / 2, 0), library).X, 3));
                        var toggle = Id<Button>(panel, "pilots.toggle");
                        Assert.Equal(library.ActualWidth / 2, toggle.TranslatePoint(new Point(toggle.ActualWidth / 2, 0), library).X, 3);
                        var bar = (ScrollBar)scroll.Template.FindName("PART_VerticalScrollBar", scroll);
                        Assert.Equal(0, bar.Opacity);
                        library.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseEnterEvent });
                        Assert.Equal(1, bar.Opacity);
                        Layout();
                        Assert.Equal(folded, portraits.Select(p => p.TranslatePoint(new Point(), panel)).ToArray());   // the bar does not push them
                        library.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseLeaveEvent });
                        Assert.Equal(0, bar.Opacity);
                    }
                }
            }
        });
    }

    [Fact]
    public void ReversingTheLibraryAnimationRestoresItsHeaderAndKeepsPortraitsFixed()
    {
        Sta.Run(() =>
        {
            var (config, previews, panel) = Build();
            using (previews)
            {
                void Layout()
                {
                    panel.Measure(new Size(1200, 600));
                    panel.Arrange(new Rect(0, 0, 1200, 600));
                    panel.UpdateLayout();
                }
                void Pump(int milliseconds)
                {
                    var frame = new System.Windows.Threading.DispatcherFrame();
                    var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
                    timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
                    timer.Start();
                    System.Windows.Threading.Dispatcher.PushFrame(frame);
                    Layout();
                }
                var resize = typeof(PreviewsPanel).GetMethod("SetLibraryWidth", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
                Layout();
                var portrait = All<Grid>(panel).First(p => AutomationProperties.GetAutomationId(p) == "pilots.library.portrait");
                var at = portrait.TranslatePoint(new Point(), panel);
                var library = Id<Border>(panel, "pilots.library");
                var fullWidth = library.Width;
                config.PilotLibraryCollapsed = true;
                resize.Invoke(panel, new object[] { 1200.0, true });
                Pump(80);
                Assert.InRange(library.Width, 63, fullWidth - 1);
                Assert.Equal(at, portrait.TranslatePoint(new Point(), panel));
                config.PilotLibraryCollapsed = false;
                resize.Invoke(panel, new object[] { 1200.0, true });
                Pump(300);
                Assert.Equal(fullWidth, library.Width);
                Assert.Equal(at, portrait.TranslatePoint(new Point(), panel));
                Assert.True(Shown(Id<RadioButton>(library, "pilots.mode-pilots")));   // the head is the pilots / accounts switch
            }
        });
    }

    [Fact]
    public void LibrarySelectionUsesItsOwnRangeAndDoesNotMixWithTreeRows()
    {
        Sta.Run(() =>
        {
            var (config, previews, panel) = Build();
            using (previews)
            {
                var rows = All<Border>(panel).Where(row => AutomationProperties.GetAutomationId(row) == "pilots.library.row").ToArray();
                var keys = rows.Select(AutomationProperties.GetName).ToArray();
                panel.SelectDragPilot(keys[0], null, ModifierKeys.None, library: true);
                panel.SelectDragPilot(keys[2], null, ModifierKeys.Shift, library: true);
                Assert.All(rows, row => Assert.Same(Ui.RowPickedWash, row.Background));
                panel.SelectDragPilot(keys[1], null, ModifierKeys.Control, library: true);
                Assert.NotSame(Ui.RowPickedWash, rows[1].Background);
                var source = config.CharacterGroups.Single(g => g.Name == "Logi");
                panel.SelectDragPilot(source.Members[0], source, ModifierKeys.Control);
                Assert.All(rows, row => Assert.NotSame(Ui.RowPickedWash, row.Background));
            }
        });
    }

    [Fact]
    public void ForgetPilotTakesThemOutOfTheGroupsAndOffThePage()
    {
        Sta.Run(() =>
        {
            var (config, previews, panel) = Build();
            using (previews)
            {
                // A member of a group, not in the game: the foot of their page offers to forget them.
                ClickRow(panel, "Fake Pilot 17");
                Assert.Equal("Fake Pilot 17", Title(panel, "pilot.title"));
                Assert.Contains(config.CharacterGroups, g => g.Holds("Fake Pilot 17"));

                Click(Id<Button>(panel, "pilot.forget-button"));

                Assert.DoesNotContain("Fake Pilot 17", config.KnownCharacters);
                Assert.DoesNotContain(config.CharacterGroups, g => g.Holds("Fake Pilot 17"));
                Assert.DoesNotContain("Fake Pilot 17", Texts(panel));
                Assert.NotEqual("Fake Pilot 17", Title(panel, "pilot.title"));
            }
        });
    }

    [Fact]
    public void TheTreeHoldsTheGroupsThenThePilotsAndOnePickIsOpen()
    {
        Sta.Run(() =>
        {
            var (_, previews, panel) = Build();
            using (previews)
            {
                var texts = Texts(panel);
                Assert.Contains(L.T("Groups"), texts);
                Assert.Contains("Logi", texts);

                // Nobody is playing: the inspector opens on the first pilot, alphabetically.
                Assert.Equal("Fake Pilot 14", Title(panel, "pilot.title"));

                // Picking a member of a group opens that pilot, and both of their rows light.
                ClickRow(panel, "Fake Pilot 17");
                Assert.Equal("Fake Pilot 17", Title(panel, "pilot.title"));

                Click(Id<Button>(panel.HeaderAction, "previews.all"));
                Assert.Equal(L.T("AllPreviews"), Title(panel, "all.title"));
                Assert.Null(Title(panel, "pilot.title"));

                panel.Select("Fake Pilot 14");
                Assert.Equal("Fake Pilot 14", Title(panel, "pilot.title"));
            }
        });
    }

    [Fact]
    public void AddGroupSitsInTheSharedPageHeaderAndCreatesAGroup()
    {
        Sta.Run(() =>
        {
            Shell.Motion = false;
            var (config, previews, panel) = Build();
            using (previews)
            {
                var alerts = new Grid();
                var shell = new Shell(new[]
                {
                    new Shell.Section("previews", "\uE8A9", L.T("TabPreviews"), panel, Action: panel.HeaderAction),
                    new Shell.Section("alerts", "\uEA8F", L.T("TabAlerts"), alerts),
                }, false, _ => { }, new StatusLine());

                double PageTop(string key, UIElement page)
                {
                    shell.Select(key);
                    shell.Measure(new Size(1320, 760));
                    shell.Arrange(new Rect(0, 0, 1320, 760));
                    shell.UpdateLayout();
                    return page.TranslatePoint(new Point(), shell).Y;
                }

                var alertsTop = PageTop("alerts", alerts);
                var previewsTop = PageTop("previews", panel);
                var add = Id<Button>(shell, "group.add");
                Assert.Equal(alertsTop, previewsTop);
                Assert.Equal(L.T("TabPreviews"), Title(shell, "shell.title"));
                Assert.False(Has<Button>(panel, "group.add"));
                Assert.True(add.TranslatePoint(new Point(0, add.ActualHeight), shell).Y < previewsTop);
                Assert.Equal(panel.TranslatePoint(new Point(panel.ActualWidth, 0), shell).X,
                    add.TranslatePoint(new Point(add.ActualWidth, 0), shell).X);

                var before = config.CharacterGroups.ToArray();
                Click(add);
                var group = Assert.Single(config.CharacterGroups.Except(before));
                Assert.True(config.Active.Uses(group));
            }
        });
    }

    [Fact]
    public void TheSwitchBesideAGroupIsWhetherItWorksInTheActiveProfile()
    {
        Sta.Run(() =>
        {
            var (config, previews, panel) = Build();
            using (previews)
            {
                var changed = 0;
                panel.GroupsChanged += () => changed++;
                var logi = config.CharacterGroups.Single(g => g.Name == "Logi");

                var head = All<Border>(panel).First(b => AutomationProperties.GetAutomationId(b) == "tree.group" && AutomationProperties.GetName(b) == "Logi");
                var works = Id<CheckBox>(head, "group.inprofile");
                Assert.True(works.IsChecked);

                Flip(works);
                Assert.False(config.Active.Uses(logi));
                Assert.Contains(logi, config.CharacterGroups);             // the group stays, only quieter
                Assert.True(logi.Enabled);
                Assert.Equal(1, changed);

                // Still in the tree, in its place; the switch brings it back.
                head = All<Border>(panel).First(b => AutomationProperties.GetAutomationId(b) == "tree.group" && AutomationProperties.GetName(b) == "Logi");
                Flip(Id<CheckBox>(head, "group.inprofile"));
                Assert.True(config.Active.Uses(logi));
            }
        });
    }

    [Fact]
    public void AProfileRowActivatesItAndItsGearOpensItWithoutActivating()
    {
        Sta.Run(() =>
        {
            var (config, previews, panel) = Build();
            using (previews)
            {
                var start = config.Active;
                var roam = config.CopyProfile(start, "Roam");
                string? switched = null;
                panel.ProfileSwitched += id => switched = id;
                panel.FillProfileMenu();

                Button Row(string name) => All<Button>(panel.ProfileMenuCard).First(b =>
                    AutomationProperties.GetAutomationId(b) == "profile.row" && AutomationProperties.GetName(b) == name);
                Button Gear(string name) => All<DockPanel>(panel.ProfileMenuCard)
                    .First(d => AutomationProperties.GetName(d) == name).Children.OfType<Button>()
                    .First(b => AutomationProperties.GetAutomationId(b) == "profile.gear");

                Click(Gear("Roam"));
                Assert.Same(start, config.Active);
                Assert.Null(switched);
                Assert.Equal("Roam", Title(panel, "profile.title"));
                Assert.Equal(L.T("ProfileNotActive"), Title(panel, "profile.state"));

                panel.FillProfileMenu();
                Click(Row("Roam"));
                Assert.Same(roam, config.Active);
                Assert.Equal(roam.Id, switched);
            }
        });
    }

    [Fact]
    public void ANewProfileIsACopyOpenedWithItsNameReadyAndNotSwitchedTo()
    {
        Sta.Run(() =>
        {
            var (config, previews, panel) = Build();
            using (previews)
            {
                var start = config.Active;
                Click(Id<Button>(panel.ProfileMenuCard, "profile.new"));

                Assert.Equal(2, config.Profiles.Count);
                Assert.Same(start, config.Active);
                Assert.Contains(All<TextBox>(panel), t => AutomationProperties.GetAutomationId(t) == "inspector.rename" && Shown(t));
            }
        });
    }

    [Fact]
    public void AllPreviewsHoldsTheClientsBlockAndTheOneHomeOfThePicture()
    {
        Sta.Run(() =>
        {
            var (config, previews, panel) = Build();
            using (previews)
            {
                var minimised = 0;
                bool? scope = null;
                panel.MinimizeInactiveChanged += () => minimised++;
                panel.HotkeyScopeChanged += onlyInEve => scope = onlyInEve;

                panel.ShowVisibility();
                var texts = Texts(panel);
                Assert.Contains(L.T("ClientsBlock"), texts);

                // Where the keys work is with the keys (28.12), not with the clients.
                Assert.Contains(L.T("HotkeyScopeLower"), Texts(Id<Border>(panel, "block.keys")));
                Assert.DoesNotContain(L.T("HotkeyScopeLower"), Texts(Id<Border>(panel, "block.clients")));

                var minimise = Id<CheckBox>(panel, "all.minimize");
                minimise.IsChecked = true;
                Assert.True(config.MinimizeInactive);
                Assert.Equal(1, minimised);

                Id<RadioButton>(panel, "scope.everywhere").IsChecked = true;
                Assert.False(scope);

                Id<RadioButton>(panel, "picture.Never").IsChecked = true;
                Assert.Equal(PreviewPicture.Never, config.Preview.Picture);
            }
        });
    }

    [Fact]
    public void APilotsClientSwitchStandsInItsOwnBlockAndTheLookCarriesNoMark()
    {
        // 20.11: "Preview" is "Look" now and the square profile's mark left the
        // heading. 28.12: "do not minimize the client" is about the game's
        // window, not the preview, and is a block of its own again.
        Sta.Run(() =>
        {
            var (_, previews, panel) = Build();
            using (previews)
            {
                ClickRow(panel, "Fake Pilot 14");
                var look = Id<Border>(panel, "block.preview");

                Assert.Equal(L.T("PreviewLookSection"), AutomationProperties.GetName(look));
                Assert.DoesNotContain(All<TextBlock>(look), t => AutomationProperties.GetAutomationId(t) == "scope.profile");
                Assert.DoesNotContain(All<CheckBox>(look), c => AutomationProperties.GetAutomationId(c) == "pilot.keep");
                var client = Id<Border>(panel, "block.client");
                Assert.Equal(L.T("ClientBlockTitle"), AutomationProperties.GetName(client));
                Assert.Contains(All<CheckBox>(client), c => AutomationProperties.GetAutomationId(c) == "pilot.keep");
            }
        });
    }

    [Fact]
    public void AGroupsBehaviourStandsWithWhatItIsAboutWithNoBeadsAndNoTile()
    {
        Sta.Run(() =>
        {
            var (_, previews, panel) = Build();
            using (previews)
            {
                ClickRow(panel, "Logi");
                var look = Id<Border>(panel, "block.group-look");

                // 28.12: where the keys go on from is the keys' own; the colours' rule stays with the look.
                Assert.DoesNotContain(All<CheckBox>(look), c => AutomationProperties.GetAutomationId(c) == "group.resume");
                Assert.Contains(All<CheckBox>(Id<Border>(panel, "block.group-keys")), c => AutomationProperties.GetAutomationId(c) == "group.resume");
                Assert.Contains(All<CheckBox>(look), c => AutomationProperties.GetAutomationId(c) == "group.wins");
                Assert.DoesNotContain(All<Border>(panel), b => AutomationProperties.GetAutomationId(b) == "block.group-behaviour");
            }
        });
    }

    [Fact]
    public void AMembersCrossTakesThemOutOfTheGroup()
    {
        Sta.Run(() =>
        {
            var (config, previews, panel) = Build();
            using (previews)
            {
                var logi = config.CharacterGroups.Single(g => g.Name == "Logi");
                var row = All<Border>(panel).First(b => AutomationProperties.GetAutomationId(b) == "tree.member" && AutomationProperties.GetName(b) == "Fake Pilot 14");
                Up(Id<TextBlock>(row, "member.remove"));

                Assert.Equal(new[] { "Fake Pilot 17" }, logi.Members);
                Assert.DoesNotContain(All<Border>(panel), b => AutomationProperties.GetAutomationId(b) == "tree.member" && AutomationProperties.GetName(b) == "Fake Pilot 14");
            }
        });
    }

    [Fact]
    public void ControlClickTogglesIndividualsAndShiftClickSelectsFromTheAnchor()
    {
        Sta.Run(() =>
        {
            var (config, previews, panel) = Build();
            using (previews)
            {
                var group = config.CharacterGroups.Single(g => g.Name == "Logi");
                group.Members.AddRange(new[] { "Fake Pilot 24", "Hek Pilot", "Jita Pilot" });
                panel.Rebuild();

                string[] Selected() => All<Border>(panel)
                    .Where(row => AutomationProperties.GetAutomationId(row) == "tree.member" && row.Background == Ui.RowPickedWash)
                    .Select(AutomationProperties.GetName).ToArray();

                var members = group.Members.ToArray();
                Up(All<Border>(panel).First(row => AutomationProperties.GetAutomationId(row) == "tree.member" && AutomationProperties.GetName(row) == members[0]));
                panel.SelectDragPilot(members[3], group, ModifierKeys.Control);
                Assert.Equal(new[] { members[0], members[3] }, Selected());
                panel.SelectDragPilot(members[0], group, ModifierKeys.Control);
                Assert.Equal(new[] { members[3] }, Selected());

                Up(All<Border>(panel).First(row => AutomationProperties.GetAutomationId(row) == "tree.member" && AutomationProperties.GetName(row) == members[4]));
                panel.SelectDragPilot(members[1], group, ModifierKeys.Shift);
                Assert.Equal(members[1..], Selected());
                panel.SelectDragPilot(members[3], group, ModifierKeys.Shift);
                Assert.Equal(members[3..], Selected());
            }
        });
    }

    [Fact]
    public void DragPreviewShowsMultipleRowsAndTheFullSelectionCount()
    {
        Sta.Run(() =>
        {
            var rows = Enumerable.Range(1, 5).Select(i => new Border
            {
                Child = new TextBlock { Text = $"Pilot {i}" },
            }).ToArray();
            foreach (var row in rows)
            {
                row.Measure(new Size(250, 30));
                row.Arrange(new Rect(0, 0, 250, 30));
            }
            var ghost = new GhostAdorner(new Grid(), rows);
            var card = Assert.IsType<Border>(System.Windows.Media.VisualTreeHelper.GetChild(ghost, 0));
            var stack = Assert.IsType<StackPanel>(card.Child);

            Assert.Equal(L.T("PilotsCount", 5), Assert.IsType<TextBlock>(stack.Children[0]).Text);
            Assert.Equal(3, stack.Children.OfType<System.Windows.Shapes.Rectangle>().Count());
            Assert.False(ghost.IsHitTestVisible);
        });
    }

    [Fact]
    public void RemovingSelectedMembersRequiresConfirmationAndAffectsOnlyTheirGroup()
    {
        Sta.Run(() =>
        {
            var (config, previews, panel) = Build();
            using (previews)
            {
                var source = config.CharacterGroups.Single(g => g.Name == "Logi");
                var selected = source.Members.ToArray();
                source.Members.Add("Fake Pilot 24");
                source.SetHotkey(selected[0], "Alt+F3");
                source.SetSkipped(selected[1], true);
                var other = config.AddCharacterGroup("Other");
                other.Members.AddRange(selected);
                var edits = 0;
                panel.GroupsChanged += () => edits++;
                panel.Rebuild();
                panel.SelectDragPilot(selected[0], source, ModifierKeys.None);
                panel.SelectDragPilot(selected[1], source, ModifierKeys.Control);

                bool Confirm(HotkeyGroup group, System.Collections.Generic.IReadOnlyList<string> pilots, bool yes)
                {
                    Assert.Same(source, group);
                    Assert.Equal(selected, pilots);
                    return yes;
                }

                panel.RemoveSelectedMembers((group, pilots) => Confirm(group, pilots, false));
                Assert.Equal(selected.Append("Fake Pilot 24"), source.Members);
                Assert.Equal(0, edits);

                panel.RemoveSelectedMembers((group, pilots) => Confirm(group, pilots, true));
                Assert.Equal(new[] { "Fake Pilot 24" }, source.Members);
                Assert.Equal(selected, other.Members);
                Assert.All(selected, pilot => Assert.Contains(pilot, config.KnownCharacters));
                Assert.Empty(source.MemberHotkeys);
                Assert.Empty(source.Skipped);
                Assert.Equal(1, edits);
            }
        });
    }

    [Fact]
    public void AGroupHasNoModeAndTakesAnAccountAsItself()
    {
        Sta.Run(() =>
        {
            var (config, previews, panel) = Build();
            using (previews)
            {
                var group = config.CharacterGroups.Single(g => g.Name == "Logi");
                panel.Rebuild();
                ClickRow(panel, group.Name);
                Assert.False(Has<RadioButton>(panel, "group.by-account"));   // no mode to choose

                // An account dropped into a group of pilots goes in as the account, in its pilots' place.
                var account = AppConfig.NewAccount();
                config.AccountNames[account] = "Fleet account";
                foreach (var pilot in group.Members.ToArray()) config.PilotAccounts[pilot] = account;
                panel.TransferPilots(new[] { account }, null, group, group.Members.Count, copy: true);
                Assert.Equal(new[] { account }, group.Members);
                Assert.Contains("Fleet account", All<Border>(panel)
                    .Where(b => AutomationProperties.GetAutomationId(b) == "tree.member").Select(AutomationProperties.GetName));
            }
        });
    }

    [Fact]
    public void SelectingAnAccountShowsItsPortraitStackAndAllLinkedPilots()
    {
        Sta.Run(() =>
        {
            var (config, previews, panel) = Build();
            using (previews)
            {
                var account = AppConfig.NewAccount();
                config.AccountNames[account] = "Fleet account";
                foreach (var pilot in config.KnownCharacters) config.PilotAccounts[pilot] = account;
                config.Active.AccountPlacements[account] = new PreviewPlacement { Positioned = true, Left = 30, Scale = 26 };
                var group = config.CharacterGroups.Single(g => g.Name == "Logi");
                config.JoinMembers(group, new[] { account }, 0);
                panel.Rebuild();

                var row = All<Border>(panel).Single(b => AutomationProperties.GetAutomationId(b) == "tree.member" &&
                    AutomationProperties.GetName(b) == "Fleet account");
                Assert.Equal(3, ((Grid)Id<Border>(row, "account.card").Child).Children.Count);   // an account is its card, here as everywhere
                Assert.False(Has<Button>(row, "account.fold"));
                ClickRow(panel, "Fleet account");

                Assert.Equal("Fleet account", Title(panel, "account.title"));
                Assert.Null(Title(panel, "pilot.title"));
                Assert.True(Has<TextBox>(panel, "account.label"));
                Assert.True(Has<Grid>(panel, "account.size"));
                Assert.Equal(2, All<ColourButton>(Id<Border>(panel, "block.account-preview")).Count());
                var members = Id<Border>(panel, "block.account-pilots");
                Assert.All(config.KnownCharacters, pilot => Assert.Contains(pilot, Texts(members)));
                Assert.False(Has<Button>(panel, "member.account"));
                Click(Id<Button>(panel, "account.place.reset"));
                Assert.False(config.Active.AccountPlacements[account].Positioned);

                Click(Id<Button>(Id<Border>(panel, "block.account-pilots"), "account.open-pilot"));
                Assert.Contains(Title(panel, "pilot.title"), config.KnownCharacters);
            }
        });
    }

    [Fact]
    public void LinkedPilotsCanOverrideAndResumeTheirAccountsPreviewSettings()
    {
        Sta.Run(() =>
        {
            var (config, previews, _) = Build();
            using (previews)
            {
                var account = AppConfig.NewAccount();
                var group = config.CharacterGroups.Single(g => g.Name == "Logi");
                var first = group.Members[0];
                var second = group.Members[1];
                config.PilotAccounts[first] = config.PilotAccounts[second] = account;
                config.JoinMembers(group, new[] { account }, 0);
                config.Active.AccountPlacements[account] = new PreviewPlacement { Left = 40, Positioned = true };
                previews.SetEditorScale(account, config.Preview.Scale);
                Assert.True(previews.HasOwnEditorScale(account));
                previews.SetEditorScale(account, 24);
                previews.SetClientLabel(account, "Shared");
                previews.SetClientFrameColour(account, System.Windows.Media.Colors.Red);
                previews.SetClientActiveColour(account, System.Windows.Media.Colors.Gold);
                Assert.Equal(24, previews.EffectiveScale(second));
                Assert.Equal("Shared", previews.EffectiveLabel(second, second));
                Assert.Equal(System.Windows.Media.Colors.Red, previews.Colours.FrameFor(second));
                Assert.Equal(System.Windows.Media.Colors.Gold, previews.Colours.ActiveFor(second));

                previews.SetEditorScale(first, 30);
                previews.SetClientLabel(first, "Personal");
                previews.SetClientFrameColour(first, System.Windows.Media.Colors.Blue);
                previews.SetPilotPositionOverride(first, true);
                config.Placements[first].Left = 80;
                Assert.Equal(30, previews.EffectiveScale(first));
                Assert.Equal(24, previews.EffectiveScale(second));
                Assert.Equal("Personal", previews.EffectiveLabel(first, first));
                Assert.Equal(System.Windows.Media.Colors.Blue, previews.Colours.FrameFor(first));
                Assert.Equal(80, config.SavedGeometry(first)!.Left);
                Assert.Equal(40, config.SavedGeometry(second)!.Left);

                previews.SetEditorScale(first, null);
                previews.SetClientLabel(first, null);
                previews.SetClientFrameColour(first, null);
                previews.SetPilotPositionOverride(first, false);
                Assert.Equal(24, previews.EffectiveScale(first));
                Assert.Equal("Shared", previews.EffectiveLabel(first, first));
                Assert.Equal(System.Windows.Media.Colors.Red, previews.Colours.FrameFor(first));
                Assert.Equal(40, config.SavedGeometry(first)!.Left);
            }
        });
    }

    [Fact]
    public void AccountsAreSetUpFromTheHeadAndDraggedIntoGroupsFromTheLibrary()
    {
        Sta.Run(() =>
        {
            var (config, previews, panel) = Build();
            using (previews)
            {
                string[] Rows(string id) => All<Border>(panel)
                    .Where(row => AutomationProperties.GetAutomationId(row) == id)
                    .Select(AutomationProperties.GetName).ToArray();

                // "Accounts" in the head is a toggle: the list of every account, none yet...
                var pilot = Title(panel, "pilot.title");
                Assert.NotNull(pilot);
                Click(Id<Button>(panel.HeaderAction, "previews.accounts"));
                Assert.Equal(L.T("GroupByAccounts"), Title(panel, "accounts.title"));
                Assert.Contains(L.T("AccountsNone"), Texts(panel));
                // ...and pressed again, back to what was open before.
                Click(Id<Button>(panel.HeaderAction, "previews.accounts"));
                Assert.Null(Title(panel, "accounts.title"));
                Assert.Equal(pilot, Title(panel, "pilot.title"));

                // "Preview settings" is the same toggle (owner 20.11), and from
                // one toggle to the other the way back stays the pilot.
                Click(Id<Button>(panel.HeaderAction, "previews.all"));
                Assert.Equal(L.T("AllPreviews"), Title(panel, "all.title"));
                Click(Id<Button>(panel.HeaderAction, "previews.accounts"));
                Click(Id<Button>(panel.HeaderAction, "previews.all"));
                Assert.Equal(L.T("AllPreviews"), Title(panel, "all.title"));
                Click(Id<Button>(panel.HeaderAction, "previews.all"));
                Assert.Null(Title(panel, "all.title"));
                Assert.Equal(pilot, Title(panel, "pilot.title"));

                Click(Id<Button>(panel.HeaderAction, "previews.accounts"));

                // Added, it is named and pilots dropped on it are linked.
                panel.AddAccount();
                var account = Assert.Single(config.AccountNames.Keys);
                Assert.Equal(L.T("NewAccountName", 1), config.AccountNames[account]);
                panel.AssignPilots(new[] { "Fake Pilot 14", "Fake Pilot 17" }, account);
                Assert.Equal(account, config.AccountKey("Fake Pilot 14"));
                Assert.Equal(new[] { L.T("NewAccountName", 1) }, Rows("block.account"));

                // The library in accounts: the account as one row, the pilot on none below it.
                Id<RadioButton>(panel, "pilots.mode-accounts").IsChecked = true;
                Assert.True(config.PilotLibraryShowsAccounts);
                Assert.Equal(new[] { L.T("NewAccountName", 1) }, Rows("pilots.library.account"));
                Assert.Equal(new[] { "Fake Pilot 24" }, Rows("pilots.library.row"));

                // Dragged into any group, an account goes in as itself, beside pilots.
                var mixed = config.AddCharacterGroup("Rotation");
                panel.TransferPilots(new[] { "Fake Pilot 24" }, null, mixed, 0, copy: true);
                panel.TransferPilots(new[] { account }, null, mixed, 1, copy: true);
                Assert.Equal(new[] { "Fake Pilot 24", account }, mixed.Members);

                // The cross takes a pilot off it.
                panel.UnlinkPilots(new[] { "Fake Pilot 14" });
                Assert.Null(config.AccountKey("Fake Pilot 14"));

                // Back to pilots: every pilot, one row each.
                Id<RadioButton>(panel, "pilots.mode-pilots").IsChecked = true;
                Assert.Equal(3, Rows("pilots.library.row").Length);
                Assert.Empty(Rows("pilots.library.account"));
            }
        });
    }

    [Fact]
    public void AGroupDropCopiesOrMovesTheWholeSelectionInOrder()
    {
        Sta.Run(() =>
        {
            var (config, previews, panel) = Build();
            using (previews)
            {
                var source = config.CharacterGroups.Single(g => g.Name == "Logi");
                var target = config.AddCharacterGroup("Target");
                target.Members.Add("Fake Pilot 24");
                var selected = source.Members.ToArray();
                source.SetHotkey(selected[0], "Alt+F3");
                source.SetSkipped(selected[1], true);
                var edits = 0;
                panel.GroupsChanged += () => edits++;

                panel.TransferPilots(selected, source, target, 0, copy: true);
                Assert.Equal(selected, source.Members);
                Assert.Equal(selected.Append("Fake Pilot 24"), target.Members);
                Assert.Equal("Alt+F3", source.HotkeyFor(selected[0]));
                Assert.True(source.IsSkipped(selected[1]));
                Assert.Empty(target.MemberHotkeys);
                Assert.Empty(target.Skipped);
                Assert.Equal(1, edits);

                panel.TransferPilots(selected, source, target, 0, copy: true);
                Assert.Equal(1, edits);

                panel.TransferPilots(selected, source, target, target.Members.Count, copy: false);
                Assert.Empty(source.Members);
                Assert.Empty(source.MemberHotkeys);
                Assert.Empty(source.Skipped);
                Assert.Equal(selected.Append("Fake Pilot 24"), target.Members);
                Assert.Equal(2, edits);
            }
        });
    }

    [Fact]
    public void ReorderingSeveralPilotsAdjustsTheDropIndexAndKeepsTheirSettings()
    {
        Sta.Run(() =>
        {
            var (config, previews, panel) = Build();
            using (previews)
            {
                var group = config.CharacterGroups.Single(g => g.Name == "Logi");
                group.Members.Insert(1, "Fake Pilot 24");
                var first = group.Members[0];
                var last = group.Members[2];
                group.SetHotkey(first, "Alt+F3");
                group.SetSkipped(last, true);

                panel.TransferPilots(new[] { first, last }, group, group, 2, copy: false);

                Assert.Equal(new[] { "Fake Pilot 24", first, last }, group.Members);
                Assert.Equal("Alt+F3", group.HotkeyFor(first));
                Assert.True(group.IsSkipped(last));
            }
        });
    }

    [Fact]
    public void AGroupsKeysAreInItsInspectorAndItIsDeletedAfterAQuestion()
    {
        Sta.Run(() =>
        {
            var (config, previews, panel) = Build();
            using (previews)
            {
                var logi = config.CharacterGroups.Single(g => g.Name == "Logi");
                ClickRow(panel, "Logi");
                Assert.Equal("Logi", Title(panel, "group.title"));
                Assert.Contains("Alt+~", Texts(Id<GestureBox>(panel, "group.next")));
                // Whether it works in the profile is the switch on its row; the inspector does not say it again.
                Assert.Null(Title(panel, "group.state"));

                Click(Id<Button>(panel, "group.delete"));
                Click(Id<Button>(panel, "group.delete-no"));
                Assert.Contains(logi, config.CharacterGroups);

                Click(Id<Button>(panel, "group.delete"));
                Click(Id<Button>(panel, "group.delete-yes"));
                Assert.DoesNotContain(logi, config.CharacterGroups);
                Assert.All(config.Profiles, p => Assert.False(p.Uses(logi)));
                Assert.Equal(L.T("AllPreviews"), Title(panel, "all.title"));
            }
        });
    }

    [Fact]
    public void DuplicatingAGroupOpensAnIndependentCopyWithUnassignedHotkeys()
    {
        Sta.Run(() =>
        {
            var (config, previews, panel) = Build();
            using (previews)
            {
                var source = config.CharacterGroups.Single(g => g.Name == "Logi");
                source.Previous = "Alt+F2";
                source.SetHotkey(source.Members[0], "Alt+F3");
                source.SetSkipped(source.Members[1], true);
                source.ResumeWhereLeft = false;
                config.SetGroupFrameColour(source, "#FFFFB03C");
                config.SetGroupCompact(source, true);
                var otherProfile = config.CopyProfile(config.Active, "Other");
                var copyName = L.T("GroupCopyName", source.Name);
                config.AddCharacterGroup(copyName);
                panel.Rebuild();

                ClickRow(panel, source.Name);
                Click(Id<Button>(panel, "group.duplicate"));

                var copy = config.CharacterGroups.Single(g => g.Name == $"{copyName} 2");
                Assert.NotEqual(source.Id, copy.Id);
                Assert.Equal(source.Members, copy.Members);
                Assert.Equal(source.Skipped, copy.Skipped);
                Assert.False(copy.ResumeWhereLeft);
                Assert.Null(copy.Next);
                Assert.Null(copy.Previous);
                Assert.Empty(copy.MemberHotkeys);
                Assert.True(config.Active.Uses(copy));
                Assert.False(otherProfile.Uses(copy));
                Assert.Equal(copy.Name, Id<TextBox>(panel, "inspector.rename").Text);
                Assert.True(config.GroupCompact(copy));
                Assert.Equal(config.GroupFrameColour(source), config.GroupFrameColour(copy));

                copy.Members.Clear();
                copy.Skipped.Clear();
                config.SetGroupFrameColour(copy, "#FF000000");
                Assert.Equal(2, source.Members.Count);
                Assert.Single(source.Skipped);
                Assert.Equal("#FFFFB03C", config.GroupFrameColour(source));
            }
        });
    }

    [Fact]
    public void TheHotGroupIsClearedNotDeletedOrRenamed()
    {
        Sta.Run(() =>
        {
            var (config, previews, panel) = Build();
            using (previews)
            {
                var hot = config.CharacterGroups.Single(g => g.Hot);
                const string member = "Fake Pilot 24";
                hot.Members.Add(member);
                config.ReconcileHotGroup();
                panel.Rebuild();
                ClickRow(panel, L.Named(hot.Name));

                Assert.DoesNotContain(All<Button>(panel), b => AutomationProperties.GetAutomationId(b) is "group.delete" or "inspector.pencil");
                Click(Id<Button>(panel, "group.duplicate"));
                var copy = config.CharacterGroups.Single(g => g.Name == L.T("GroupCopyName", hot.Name));
                Assert.False(copy.Hot);
                Assert.Equal(new[] { member }, copy.Members);
                Assert.True(copy.IsSkipped(member));

                panel.GroupsChanged += () => config.ReconcileHotGroup();
                ClickRow(panel, hot.Name);
                Click(Id<Button>(panel, "group.empty"));
                Assert.Empty(hot.Members);
                Assert.Contains(hot, config.CharacterGroups);
                Assert.False(copy.IsSkipped(member));
            }
        });
    }

    /// <summary>
    /// A tester started the tool with every client minimised, then put them
    /// back: the lamps were painted once, amber, and stayed amber all session.
    /// </summary>
    [Fact]
    public void TheLampsFollowTheClientsAndMinimisedIsNotAmber()
    {
        Sta.Run(() =>
        {
            var config = Fresh();
            var health = ClientHealth.Minimised;
            var windows = new System.Collections.Generic.List<WindowInfo>
            {
                new() { Handle = new IntPtr(701), ProcessId = 701, StartedAt = DateTime.Now, Title = "EVE - Alpha", Character = "Alpha" },
            };
            var tracker = new ClientTracker(config) { Source = () => windows, HealthSource = _ => health };
            tracker.Refresh();

            using var previews = new PreviewManager(config, tracker);
            var groups = new GroupService(tracker, config);
            var panel = new PreviewsPanel(config, previews, groups, () => { });

            // The pilot's own lamp, in the inspector; the library's says only in the game or not.
            var library = Id<Border>(panel, "pilots.library");
            System.Windows.Media.Brush[] Lamps(bool inLibrary) => All<System.Windows.Shapes.Ellipse>(panel)
                .Where(e => AutomationProperties.GetAutomationId(e) == "lamp" && Within(e) == inLibrary)
                .Select(e => e.Fill).ToArray();
            bool Within(DependencyObject? part) { for (; part is not null; part = LogicalTreeHelper.GetParent(part)) if (part == library) return true; return false; }
            System.Windows.Media.Brush Lamp() => Lamps(inLibrary: false).First();

            Assert.Same(Ui.Live, Lamp());                 // minimised: nothing wrong with it

            health = ClientHealth.Hung;
            tracker.Refresh();
            panel.Refresh();
            Assert.Same(Ui.Ailing, Lamp());               // not answering: amber, and repainted
            Assert.Same(Ui.Live, Assert.Single(Lamps(inLibrary: true)));   // the library: in the game, green

            health = ClientHealth.Ok;
            tracker.Refresh();
            panel.Refresh();
            Assert.Same(Ui.Live, Lamp());                 // back: green again without a rebuild
        });
    }

    [Fact]
    public void TheLibraryPutsWhoIsInTheGameFirstWithAGreenLampAndTheRestBelowInGrey()
    {
        Sta.Run(() =>
        {
            var config = Fresh();
            config.KnownCharacters.AddRange(new[] { "Aaron Away", "Zed Online", "Bob Away", "Amy Online" });
            var windows = new System.Collections.Generic.List<WindowInfo>
            {
                new() { Handle = new IntPtr(801), ProcessId = 801, StartedAt = DateTime.Now, Title = "EVE - Zed Online", Character = "Zed Online" },
                new() { Handle = new IntPtr(802), ProcessId = 802, StartedAt = DateTime.Now, Title = "EVE - Amy Online", Character = "Amy Online" },
            };
            var tracker = new ClientTracker(config) { Source = () => windows };
            tracker.Refresh();
            using var previews = new PreviewManager(config, tracker);
            var panel = new PreviewsPanel(config, previews, new GroupService(tracker, config), () => { });

            var rows = All<Border>(panel).Where(row => AutomationProperties.GetAutomationId(row) == "pilots.library.row").ToArray();
            Assert.Equal(new[] { "Amy Online", "Zed Online", "Aaron Away", "Bob Away" }, rows.Select(AutomationProperties.GetName).ToArray());
            var lamps = rows.Select(row => All<System.Windows.Shapes.Ellipse>(row).Single(e => AutomationProperties.GetAutomationId(e) == "lamp")).ToArray();
            Assert.All(lamps, lamp => Assert.Equal(Visibility.Visible, lamp.Visibility));
            Assert.Equal(new[] { Ui.Live, Ui.Live, Ui.Sleeping, Ui.Sleeping }, lamps.Select(lamp => lamp.Fill).ToArray());

            // Zed leaves: he moves down among the rest, grey.
            windows.RemoveAt(0);
            tracker.Refresh();
            panel.Refresh();
            rows = All<Border>(panel).Where(row => AutomationProperties.GetAutomationId(row) == "pilots.library.row").ToArray();
            Assert.Equal(new[] { "Amy Online", "Aaron Away", "Bob Away", "Zed Online" }, rows.Select(AutomationProperties.GetName).ToArray());

            // In accounts: the account with a pilot in the game first, with one green lamp; the other below, grey.
            config.PilotAccounts["Aaron Away"] = "account:a";
            config.PilotAccounts["Amy Online"] = "account:z";
            config.AccountNames["account:a"] = "A first by name";
            config.AccountNames["account:z"] = "Z last by name";
            Id<RadioButton>(panel, "pilots.mode-accounts").IsChecked = true;
            var accounts = All<Border>(panel).Where(row => AutomationProperties.GetAutomationId(row) == "pilots.library.account").ToArray();
            Assert.Equal(new[] { "Z last by name", "A first by name" }, accounts.Select(AutomationProperties.GetName).ToArray());
            Assert.Equal(new[] { Ui.Live, Ui.Sleeping }, accounts.Select(row => All<System.Windows.Shapes.Ellipse>(row)
                .Single(e => AutomationProperties.GetAutomationId(e) == "lamp" && e.Visibility == Visibility.Visible).Fill).ToArray());
        });
    }

    [Fact]
    public void ACropThatSwitchesCannotLetClicksThroughAndTheOtherWayRound()
    {
        Sta.Run(() =>
        {
            var (config, previews, panel) = Build();
            using (previews)
            {
                config.DeveloperMode = true;
                var crop = new PinnedRegion { Name = "cap", Character = "Fake Pilot 17", Enabled = false };
                config.PinnedRegions.Add(crop);
                panel.Rebuild();
                ClickRow(panel, "Fake Pilot 17");
                Click(Id<Button>(panel, "pilot.crops"));

                CheckBox Box(string id) => Id<CheckBox>(panel, id);
                var switches = Box("crop.switch");
                var through = Box("crop.through");
                Assert.Equal(L.T("RegionClickToSwitch"), AutomationProperties.GetName(switches));
                Assert.True(switches.IsEnabled && through.IsEnabled);

                switches.IsChecked = true;
                Assert.True(crop.ClickToSwitch);
                Assert.False(through.IsEnabled);

                var alerts = Box("crop.alerts");
                alerts.IsChecked = true;
                Assert.True(crop.ShowAlerts);

                switches.IsChecked = false;
                through.IsChecked = true;
                Assert.True(crop.ClickThrough);
                Assert.False(switches.IsEnabled);
                config.DeveloperMode = false;
            }
        });
    }

    [Fact]
    public void AProfileIsRenamedInItsInspectorAndOnlyThere()
    {
        Sta.Run(() =>
        {
            var (config, previews, panel) = Build();
            using (previews)
            {
                Assert.DoesNotContain(All<Button>(panel), b => AutomationProperties.GetAutomationId(b) == "inspector.pencil" && Shown(b));

                panel.FillProfileMenu();
                var gear = All<Button>(panel.ProfileMenuCard).First(b => AutomationProperties.GetAutomationId(b) == "profile.gear");
                Click(gear);
                Assert.Contains(All<Button>(panel), b => AutomationProperties.GetAutomationId(b) == "inspector.pencil" && Shown(b));
                Assert.Equal(L.T("ProfileIsActive"), Title(panel, "profile.state"));
            }
        });
    }

    /// <summary>16.12: how a skipped pilot looks is three switches and, while fading is on, how faint.</summary>
    [Fact]
    public void TheLookOfASkippedPilotIsChosenOnThePageOfAllPreviews()
    {
        Sta.Run(() =>
        {
            var (config, previews, panel) = Build();
            using (previews)
            {
                Click(Id<Button>(panel.HeaderAction, "previews.all"));
                CheckBox Box(string id) => Id<CheckBox>(panel, id);
                bool Offered() => ((FrameworkElement)((FrameworkElement)Id<ScaleSlider>(panel, "skip.opacity")).Parent).Visibility == Visibility.Visible;

                // As it was before there was a choice.
                Assert.Equal((true, true, false), (Box("skip.fade").IsChecked, Box("skip.cross").IsChecked, Box("skip.strike").IsChecked));
                Assert.Equal(50, config.Preview.SkipOpacity);
                Assert.True(Offered());

                Flip(Box("skip.strike"));
                Flip(Box("skip.cross"));
                Assert.Equal((true, false, true), (config.Preview.SkipFade, config.Preview.SkipCross, config.Preview.SkipStrike));

                Flip(Box("skip.fade"));
                Assert.False(config.Preview.SkipFade);
                Assert.False(Offered());
                Flip(Box("skip.fade"));
                Assert.True(Offered());

                // 17.12: a block of its own, not the tail of another one.
                Assert.Same(Box("skip.fade"), Id<CheckBox>(Id<Border>(panel, "block.skipped"), "skip.fade"));
                Assert.DoesNotContain(All<CheckBox>(Id<Border>(panel, "block.look")), b => AutomationProperties.GetAutomationId(b).StartsWith("skip."));

                // One answer for every profile.
                config.SwitchTo(config.AddProfile("Second").Id);
                Assert.Equal((true, false, true), (config.Preview.SkipFade, config.Preview.SkipCross, config.Preview.SkipStrike));
            }
        });
    }

    /// <summary>
    /// The owner's reading of the settings, 28.12: the block is "Preview look",
    /// no pictogram stands for "kept in the profile", a caption does not repeat
    /// what the row's name has said, and the login screens' placement says in
    /// its name whose placement it is.
    /// </summary>
    [Fact]
    public void TheSettingsOfAllPreviewsSayThingsOnceAndInWords()
    {
        Sta.Run(() =>
        {
            var language = L.Current;
            L.Current = Language.Russian;
            try
            {
                var (config, previews, panel) = Build();
                using (previews)
                {
                    config.Preview.NewPreviewAnchor = PreviewAnchor.Custom;
                    panel.ShowPlacement();
                    Assert.Equal(L.T("AllPreviews"), Title(panel, "all.title"));

                    Assert.Equal("Вид превью", AutomationProperties.GetName(Id<Border>(panel, "block.look")));
                    Assert.DoesNotContain(All<TextBlock>(panel), t => AutomationProperties.GetAutomationId(t) == "scope.profile");

                    // Whose keys and whose placement is said once, by the block; its parts are named plainly.
                    Assert.Equal("Окна без пилота (логин)", AutomationProperties.GetName(Id<Border>(panel, "block.login")));
                    var login = Texts(Id<Border>(panel, "block.login"));
                    Assert.Contains("Клавиши", login);
                    Assert.Contains("Расположение", login);
                    Assert.Single(login, text => text == "своё расположение");

                    // Each sentence on the page is there once, and the captions that only explained a row are gone.
                    var all = Texts(panel);
                    Assert.DoesNotContain(all, text => text.StartsWith("Вернуть превью", StringComparison.Ordinal));
                    Assert.DoesNotContain(all, text => text.StartsWith("Одно нажатие", StringComparison.Ordinal));
                    Assert.DoesNotContain(all, text => text.Contains("компактного списка", StringComparison.Ordinal));
                    Assert.Contains("Компактный список", all);
                    Assert.Contains("размер превью", all);
                }
            }
            finally { L.Current = language; }
        });
    }

    /// <summary>The page for an eye: every view, one picture each, when the run asks for them.</summary>
    [Fact]
    public void Pictures()
    {
        var folder = PictureWanted("OCTOPREVIEW_SHOT_PAGE");
        if (folder is null) return;

        Sta.Run(() =>
        {
            var language = L.Current;
            if (Environment.GetEnvironmentVariable("OCTOPREVIEW_SHOT_RU") == "1") L.Current = Language.Russian;
            try
            {
                var (config, previews, panel) = Build();
                using (previews)
                {
                    var roam = config.CopyProfile(config.Active, "Roam");
                    config.SetGroupInProfile(roam, config.CharacterGroups.Single(g => g.Hot), false);
                    var dps = config.AddCharacterGroup("DPS");
                    dps.Members.AddRange(new[] { "Fake Pilot 24", "Fake Pilot 17" });
                    dps.SetSkipped("Fake Pilot 17", true);
                    dps.SetHotkey("Fake Pilot 24", "F1");
                    dps.Next = "Alt+D1";
                    var off = config.AddCharacterGroup("Scouts");
                    config.SetGroupInProfile(config.Active, off, false);
                    panel.Rebuild();

                    void Shot(string name, int width = 1320, int height = 820) =>
                        Picture(panel, System.IO.Path.Combine(folder, name + ".png"), width, height);

                    ClickRow(panel, "Fake Pilot 17");
                    Shot("pilot");
                    ClickRow(panel, "DPS");
                    Shot("group");
                    Click(Id<Button>(panel.HeaderAction, "previews.all"));
                    Shot("all");
                    Shot("all-tall", 1320, 2600);
                    Shot("all-narrow", 900, 620);
                    panel.FillProfileMenu();
                    Click(All<Button>(panel.ProfileMenuCard).Last(b => AutomationProperties.GetAutomationId(b) == "profile.gear"));
                    Shot("profile");

                    panel.FillProfileMenu();
                    var card = panel.ProfileMenuCard;
                    var holder = (System.Windows.Controls.Primitives.Popup)card.Parent;
                    holder.Child = null;
                    card.Width = 320;
                    Picture(card, System.IO.Path.Combine(folder, "profile-menu.png"), 360, 300);
                    holder.Child = card;
                }
            }
            finally { L.Current = language; }
        });
    }
}
