using System.Linq;
using OctoPreview.Config;
using Xunit;

namespace OctoPreview.Tests.Config;

/// <summary>
/// The hot group: a rotation built on the fly with a gesture, for the two or
/// three pilots that matter in the next minute.
///
/// The rule it has to obey is the one the player asked for out loud: a pilot in
/// the hot group is stepped over by every other rotation, so the hot keys are
/// the only keys that reach them. It has to undo itself exactly when they leave,
/// and it must never eat a skip the player set by hand.
/// </summary>
public sealed class HotGroupTests
{
    /// <summary>A new setup shows every group as previews, the hot one too; a list is chosen on the card.</summary>
    [Fact]
    public void ANewSetupShowsEveryGroupAsPreviews()
    {
        using var dir = new TempFolder("octo-hot");
        var c = AppConfig.Load(dir.File("config.json"));
        c.EnsureHotGroup("Hot");
        c.AddCharacterGroup("Main");

        Assert.All(c.CharacterGroups, g => Assert.False(c.GroupCompact(g), g.Name));
    }

    [Fact]
    public void ItIsMadeOnFirstUseAndAdoptedByTheNextProfileNeverDuplicated()
    {
        using var dir = new TempFolder("octo-hot");
        var c = AppConfig.Load(dir.File("config.json"));
        var other = c.AddProfile("Other");

        var hot = c.EnsureHotGroup("Hot");
        Assert.True(hot.Hot);
        Assert.Contains(hot, c.CharacterGroups);
        Assert.True(c.Active.Uses(hot));

        // A setup that never used the gesture has no business gaining a rotation.
        Assert.False(other.Uses(hot));

        c.SwitchTo(other.Id);
        var again = c.EnsureHotGroup("Hot");

        Assert.Same(hot, again);
        Assert.True(other.Uses(hot));
        Assert.Equal(1, c.CharacterGroups.Count(g => g.Hot));
    }

    [Fact]
    public void ItStaysLastEvenAfterAnotherGroupIsAdded()
    {
        using var dir = new TempFolder("octo-hot");
        var c = AppConfig.Load(dir.File("config.json"));

        c.EnsureHotGroup("Hot");
        c.AddCharacterGroup("DPS");
        c.AddCharacterGroup("Logi");

        // Last in the global list and last in the profile, so it always reads
        // as the empty rotation waiting at the bottom.
        Assert.True(c.CharacterGroups[^1].Hot);
        var hotId = c.CharacterGroups[^1].Id;
        Assert.Equal(hotId, c.Active.Groups[^1]);
    }

    [Fact]
    public void JoiningMutesThePilotEverywhereElseAndLeavingGivesThemBack()
    {
        using var dir = new TempFolder("octo-hot");
        var c = AppConfig.Load(dir.File("config.json"));

        var dps = new HotkeyGroup { Name = "dps", Members = { "A", "B", "C" } };
        var logi = new HotkeyGroup { Name = "logi", Members = { "A", "D" } };
        logi.SetSkipped("A", true);                    // benched by hand, before any fight
        c.CharacterGroups.Add(dps);
        c.CharacterGroups.Add(logi);

        var hot = c.EnsureHotGroup("Hot");
        hot.Members.Add("A");
        hot.Members.Add("B");

        // No rotation key needed: a pilot in the hot group is muted in every other
        // rotation the moment they join it - that is what pulling them in is for.
        Assert.True(c.ReconcileHotGroup());
        Assert.True(dps.IsSkipped("A"));
        Assert.True(dps.IsSkipped("B"));
        Assert.False(dps.IsSkipped("C"));
        Assert.True(logi.IsSkipped("A"));
        Assert.False(logi.IsSkipped("D"));

        // Only the skips joining added are remembered as automatic; the manual
        // one in logi was already there and is not ours to lift.
        Assert.Equal(2, dps.AutoSkipped.Count);
        Assert.Empty(logi.AutoSkipped);

        Assert.False(c.ReconcileHotGroup());           // idempotent

        hot.Members.Remove("B");
        Assert.True(c.ReconcileHotGroup());
        Assert.False(dps.IsSkipped("B"));
        Assert.Single(dps.AutoSkipped);

        hot.Members.Remove("A");
        c.ReconcileHotGroup();
        Assert.False(dps.IsSkipped("A"));
        Assert.True(logi.IsSkipped("A"));              // the manual skip survives
        Assert.Empty(hot.Benched);
        Assert.Empty(dps.AutoSkipped);
    }

    [Fact]
    public void DisablingTheHotGroupGivesEveryMemberBack()
    {
        using var dir = new TempFolder("octo-hot");
        var c = AppConfig.Load(dir.File("config.json"));

        var dps = new HotkeyGroup { Name = "dps", Members = { "A", "B", "C" } };
        c.CharacterGroups.Add(dps);

        var hot = c.EnsureHotGroup("Hot");
        hot.Members.Add("C");
        c.ReconcileHotGroup();
        Assert.True(dps.IsSkipped("C"));               // muted with no key at all

        hot.Enabled = false;
        Assert.True(c.ReconcileHotGroup());
        Assert.False(dps.IsSkipped("C"));
        Assert.Empty(hot.Benched);
    }

    [Fact]
    public void ResetOnRestartEmptiesItAndSendsEveryoneHome()
    {
        using var dir = new TempFolder("octo-hot");
        var c = AppConfig.Load(dir.File("config.json"));

        var dps = new HotkeyGroup { Name = "dps", Members = { "A", "B", "C" } };
        c.CharacterGroups.Add(dps);

        var hot = c.EnsureHotGroup("Hot");
        hot.Members.Add("A");
        hot.Members.Add("B");
        c.ReconcileHotGroup();
        Assert.True(dps.IsSkipped("A"));

        // What a restart does: the hot group is emptied and the mutes it set are
        // lifted, so A and B are back in DPS as if the fight had never happened.
        Assert.True(c.ResetHotGroup());
        Assert.Empty(hot.Members);
        Assert.False(dps.IsSkipped("A"));
        Assert.False(dps.IsSkipped("B"));
        Assert.Empty(dps.AutoSkipped);
        Assert.Empty(hot.Benched);
    }
}
