using System;
using System.IO;
using System.Linq;
using System.Windows.Controls;
using OctoPreview.ClientSettings;
using OctoPreview.Config;
using OctoPreview.Controls;
using OctoPreview.Localization;
using OctoPreview.Logs;
using Xunit;
using static OctoPreview.Tests.Page;

namespace OctoPreview.Tests.ClientSettings;

/// <summary>
/// Sets of pilots, owner 16.12: three groups of characters on the same seven
/// accounts that must share settings apart from each other, and now and then a
/// plain copy from one pilot to another. And what started it: a transfer by
/// hand undone five seconds later by the one standing order, the pilot copied
/// from included.
/// </summary>
public sealed class LayoutSetsTests
{
    private static readonly DateTime At = new(2026, 12, 16, 13, 37, 0);

    /// <summary>Two sets - A: 1 to 2, 3, 4, automatic; B: 11 to 12, 13, automatic - and 5, in neither.</summary>
    private static (Desk Desk, AppConfig Config, ClientSettingsPanel Panel, LayoutSyncRule A, LayoutSyncRule B) Evening()
    {
        var desk = new Desk();
        foreach (var id in new[] { 1, 2, 3, 4, 5, 11, 12, 13 })
            desk.Put($"core_char_{id}.dat", Stream.Character("pilot " + id), At.AddMinutes(-id));

        var config = new AppConfig();
        config.ClientSettings.WithAccount = false;
        foreach (var id in new[] { 1, 2, 3, 4, 5, 11, 12, 13 }) config.ClientSettings.Names[id.ToString()] = "Fake Pilot " + id;
        var key = desk.Found().Key;
        var a = LayoutSets.Create(config.ClientSettings, "A", key, key, 1, new long[] { 2, 3, 4 }, out _);
        var b = LayoutSets.Create(config.ClientSettings, "B", key, key, 11, new long[] { 12, 13 }, out _);
        a.Enabled = b.Enabled = true;

        var panel = new ClientSettingsPanel(config, () => { }, LogFolders.Resolve(Path.Combine(desk.Root, "no-logs")), () => { },
            desk.Root, Path.Combine(desk.Backups, "packs"), desk.Backups) { ClientsRunning = () => 0 };
        panel.Listed(SettingsCatalog.Find(desk.Root), new());
        return (desk, config, panel, a, b);
    }

    private static byte[] Of(Desk desk, int pilot) => File.ReadAllBytes(Path.Combine(desk.Profile, $"core_char_{pilot}.dat"));

    private static void Choose(ClientSettingsPanel panel, int from, params int[] to)
    {
        panel.MakeReference(from);
        ById<CheckBox>(panel, "cs.all").IsChecked = true;
        ById<CheckBox>(panel, "cs.all").IsChecked = false;
        foreach (var pilot in to) ById<CheckBox>(panel, "cs.tick.pilot." + pilot).IsChecked = true;
    }

    private static string Summary(ClientSettingsPanel panel) => string.Join("\n", Texts(ById<StackPanel>(panel, "cs.summary")));

    private static SyncResult Automatic(LayoutSyncRule set, Desk desk) =>
        LayoutSync.Run(set, SettingsCatalog.Find(desk.Root), desk.Root, desk.Backups, () => 0);

    // ---- the lists -------------------------------------------------------------------

    [Fact]
    public void APilotIsInOneSetAndASetWithoutItsSourceIsOff()
    {
        var memory = new ClientSettingsMemory();
        var a = LayoutSets.Create(memory, "A", "p", "p", 1, new long[] { 2, 3 }, out _);
        a.Enabled = true;
        a.Own.Add("3");

        // Two of A's pilots, its source among them, go into a new set.
        var b = LayoutSets.Create(memory, "B", "p", "p", 1, new long[] { 3, 4 }, out var left);
        Assert.Equal(new[] { a }, left);
        Assert.Equal(new long[] { 2 }, LayoutSets.Members(a));
        Assert.Equal("", a.Reference);
        Assert.Empty(a.Own);
        Assert.False(a.Enabled);
        Assert.Equal(new long[] { 1, 3, 4 }, LayoutSets.Members(b));
        Assert.False(b.Enabled);                                         // automatic is the player's to switch on

        LayoutSets.Assign(memory, "p", 2, b);
        Assert.Empty(LayoutSets.Members(a));
        Assert.Same(b, LayoutSets.Of(memory, "p", 2));
        LayoutSets.Assign(memory, "p", 2, null);
        Assert.Null(LayoutSets.Of(memory, "p", 2));

        // Another settings profile is other files: the same pilot may be in a set there too.
        var c = LayoutSets.Create(memory, "C", "q", "q", 1, new long[] { 3 }, out left);
        Assert.Empty(left);
        Assert.Same(b, LayoutSets.Of(memory, "p", 3));
        Assert.Same(c, LayoutSets.Of(memory, "q", 3));
    }

    [Fact]
    public void ANewSourceLeavesTheOldOneInTheSet()
    {
        var set = new LayoutSyncRule { SourceProfile = "p", Reference = "1", Receivers = new() { "2", "3" }, Own = new() { "2" } };
        LayoutSets.Lead(set, 2);
        Assert.Equal("2", set.Reference);
        Assert.Equal(new[] { "1", "3" }, set.Receivers.OrderBy(r => r));
        Assert.Empty(set.Own);
    }

    [Fact]
    public void TheOneOrderOfAnOlderBuildBecomesTheFirstSetOnce()
    {
        var memory = new ClientSettingsMemory
        {
            Sync = new() { Enabled = true, SourceProfile = "p", TargetProfile = "p", Reference = "1", Receivers = new() { "2", "3" }, LastRun = "15.12" },
        };
        LayoutSets.TakeInTheOldOrder(memory);
        LayoutSets.TakeInTheOldOrder(memory);
        LayoutSets.NameTheNameless(memory);

        var set = Assert.Single(memory.Sets);
        Assert.True(set.Enabled);
        Assert.Equal("1", set.Reference);
        Assert.Equal(2, set.Receivers.Count);
        Assert.Equal(L.T("ClientSettingsSetName", 1), set.Name);
        Assert.Empty(memory.Sync.Receivers);
    }

    // ---- the page ----------------------------------------------------------------------

    [Fact]
    public void AnOpenSetShowsAndCopiesToItsOwnPilotsOnly()
    {
        Sta.Run(() =>
        {
            var (desk, _, panel, a, b) = Evening();
            using var _1 = desk;
            var others = new[] { 5, 11, 12, 13 }.Select(p => Of(desk, p)).ToList();

            Click(ById<CheckBox>(panel, "cs.set." + a.Id));
            foreach (var pilot in new[] { 2, 3, 4 }) Assert.True(ById<CheckBox>(panel, "cs.tick.pilot." + pilot).IsChecked);
            foreach (var pilot in new[] { 5, 11, 12, 13 })
            {
                Assert.False(Has<CheckBox>(panel, "cs.tick.pilot." + pilot));
                Assert.False(Has<Button>(panel, "cs.from." + pilot));
            }

            panel.Carry();
            foreach (var pilot in new[] { 2, 3, 4 }) Assert.Equal(Of(desk, 1), Of(desk, pilot));
            Assert.Equal(others, new[] { 5, 11, 12, 13 }.Select(p => Of(desk, p)));
            Assert.Equal("11", b.Reference);
            Assert.Equal(2, b.Receivers.Count);
        });
    }

    [Fact]
    public void CopyingInsideASetFromAnotherPilotMakesThemItsSource()
    {
        Sta.Run(() =>
        {
            var (desk, _, panel, a, _) = Evening();
            using var _1 = desk;
            var mine = Of(desk, 2);

            panel.OpenSet(a.Id);
            panel.MakeReference(2);
            Assert.Contains(L.T("ClientSettingsSumSetLead", "A", "Fake Pilot 2"), Summary(panel));
            Assert.True(panel.ContradictsOrder);                         // and the set's own order waits meanwhile
            panel.Carry();

            Assert.Equal("2", a.Reference);
            Assert.True(a.Enabled);
            Assert.False(panel.ContradictsOrder);
            Assert.Equal(SyncOutcome.NothingToDo, Automatic(a, desk).Outcome);
            foreach (var pilot in new[] { 1, 2, 3, 4 }) Assert.Equal(mine, Of(desk, pilot));
        });
    }

    [Fact]
    public void TheSourceOfASetCanBeNamedWithoutCopyingAnything()
    {
        Sta.Run(() =>
        {
            var (desk, _, panel, a, _) = Evening();
            using var _1 = desk;
            var before = Of(desk, 3);

            panel.OpenSet(a.Id);
            Assert.False(Has<Button>(panel, "cs.set.lead"));
            panel.MakeReference(3);
            Click(ById<Button>(panel, "cs.set.lead"));
            Assert.Equal("3", a.Reference);
            Assert.Equal(before, Of(desk, 3));
            Assert.False(Has<Button>(panel, "cs.set.lead"));
        });
    }

    /// <summary>The evening of 16.12, with sets: from 2 to 3, 4 and 5, where 2, 3 and 4 are in an automatic set of 1.</summary>
    [Fact]
    public void APlainCopyIsStillThereAfterTheAutomaticSetHasRun()
    {
        Sta.Run(() =>
        {
            var (desk, config, panel, a, _) = Evening();
            using var _1 = desk;
            var mine = Of(desk, 2);

            Choose(panel, 2, 3, 5);
            Assert.True(panel.ContradictsOrder);
            Assert.Contains(L.T("ClientSettingsSumSetOwn", "A", "Fake Pilot 2, Fake Pilot 3"), Summary(panel));
            panel.Carry();
            Assert.False(panel.ContradictsOrder);

            // They stay in the set and keep what they were given; 4 goes on as it was.
            Assert.Equal(3, a.Receivers.Count);
            Assert.Equal(new[] { "2", "3" }, a.Own.OrderBy(o => o));
            Assert.Equal(SyncOutcome.Done, Automatic(a, desk).Outcome);
            foreach (var pilot in new[] { 2, 3, 5 }) Assert.Equal(mine, Of(desk, pilot));
            Assert.Equal(Of(desk, 1), Of(desk, 4));

            // Given the set's layout by hand again, they follow it again.
            panel.OpenSet(a.Id);
            Assert.False(ById<CheckBox>(panel, "cs.tick.pilot.3").IsChecked);   // not by the way: only when ticked
            ById<CheckBox>(panel, "cs.all").IsChecked = true;
            panel.Carry();
            Assert.Empty(a.Own);
            Assert.Equal(Of(desk, 1), Of(desk, 3));
        });
    }

    [Fact]
    public void WritingOverTheSourceOfAnAutomaticSetIsSaidToReachItsPilots()
    {
        Sta.Run(() =>
        {
            var (desk, _, panel, _, b) = Evening();
            using var _1 = desk;

            Choose(panel, 5, 11);
            Assert.Contains(L.T("ClientSettingsSumSetSource", "Fake Pilot 11", "B"), Summary(panel));
            b.Enabled = false;
            Choose(panel, 5, 11);
            Assert.DoesNotContain(L.T("ClientSettingsSumSetSource", "Fake Pilot 11", "B"), Summary(panel));
        });
    }

    [Fact]
    public void ASetIsMadeOfTheSelectionRenamedAndDeletedAndNoFileIsTouched()
    {
        Sta.Run(() =>
        {
            var (desk, config, panel, a, _) = Evening();
            using var _1 = desk;
            var before = Enumerable.Range(1, 5).Select(p => Of(desk, p)).ToList();

            Choose(panel, 5, 4);
            Click(ById<Button>(panel, "cs.set.new"));
            var made = config.ClientSettings.Sets.Last();
            Assert.Equal(3, config.ClientSettings.Sets.Count);
            Assert.Equal(new long[] { 5, 4 }, LayoutSets.Members(made));
            Assert.DoesNotContain("4", a.Receivers);                     // it was in A
            Assert.False(made.Enabled);

            ById<TextBox>(panel, "cs.set.name").Text = "Logistics";
            Assert.Equal("Logistics", made.Name);

            panel.DeleteSet(made);
            Assert.Equal(2, config.ClientSettings.Sets.Count);
            Assert.True(Has<CheckBox>(panel, "cs.tick.pilot.12"));       // back to everybody
            Assert.Equal(before, Enumerable.Range(1, 5).Select(p => Of(desk, p)));
        });
    }

    [Fact]
    public void GoingBackToACopySwitchesOffTheSetThatWouldUndoItAndNoOther()
    {
        Sta.Run(() =>
        {
            var (desk, _, panel, a, b) = Evening();
            using var _1 = desk;
            var mine = Of(desk, 2);

            var copy = Automatic(a, desk).Backup!;
            Assert.NotEqual(mine, Of(desk, 2));
            panel.GoBack(SettingsTransfer.Describe(copy));

            Assert.Equal(mine, Of(desk, 2));
            Assert.False(a.Enabled);
            Assert.Equal(3, a.Receivers.Count);
            Assert.True(b.Enabled);
        });
    }

    [Fact]
    public void AWriteOfOursIsNotTakenForAClientLeaving()
    {
        using var desk = new Desk();
        desk.Put("core_char_2.dat", Stream.Character("reference", "windows"), At);
        desk.Put("core_user_20.dat", Stream.Character("a", "b"), At.AddSeconds(2));
        desk.Put("core_char_3.dat", Stream.Character("three"), At.AddHours(-5));
        desk.Put("core_user_30.dat", Stream.Character("c"), At.AddHours(-9));

        var memory = new ClientSettingsMemory();
        AccountEvidence.Observe(memory, SettingsCatalog.Find(desk.Root));
        Assert.Null(AccountEvidence.Resolve(memory, 3).Account);         // saved hours apart: nobody knows

        var found = desk.Found();
        SettingsFile Pilot(long id) => found.Characters.Single(c => c.Id == id);
        SettingsFile Account(long id) => found.Accounts.Single(c => c.Id == id);
        var steps = SettingsTransfer.Plan(Pilot(2), new[] { Pilot(3) }, Account(20), new[] { Account(30) });
        var result = SettingsTransfer.Apply(steps, desk.Root, desk.Backups, () => 0);
        Assert.True(result.Ok, result.Detail);

        Assert.Equal(Of(desk, 2), Of(desk, 3));
        Assert.Equal(At.AddHours(-5), File.GetLastWriteTime(Path.Combine(desk.Profile, "core_char_3.dat")));
        Assert.False(AccountEvidence.Observe(memory, SettingsCatalog.Find(desk.Root)));
        Assert.Null(AccountEvidence.Resolve(memory, 3).Account);

        Assert.True(SettingsTransfer.Restore(result.Backup!, desk.Root, desk.Backups, () => 0).Ok);
        Assert.False(AccountEvidence.Observe(memory, SettingsCatalog.Find(desk.Root)));
    }

    /// <summary>OCTOPREVIEW_SHOT_SETS gets the page as pictures, in Russian: everybody, and an open set.</summary>
    [Fact]
    public void Pictures()
    {
        if (PictureWanted("OCTOPREVIEW_SHOT_SETS") is not { } shot) return;
        Sta.Run(() =>
        {
            var language = L.Current;
            L.Current = L.Parse("ru");
            try
            {
                var (desk, config, panel, a, b) = Evening();
                using var _1 = desk;
                (a.Name, b.Name) = ("Фарм", "Логистика");
                Choose(panel, 2, 3, 5);
                Picture(panel, shot.Replace(".png", "-all.png"), width: 1200, height: 900);
                LayoutSets.KeepOwn(a, new long[] { 3 });
                a.LastRun = "16.12 13:37 — Раскладка окон Fake Pilot 1 применена к пилотам: 3. Резервная копия сохранена.";
                panel.OpenSet(a.Id);
                Picture(panel, shot.Replace(".png", "-set.png"), width: 1200, height: 900);
            }
            finally { L.Current = language; }
        });
    }
}
