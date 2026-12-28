using OctoPreview.Config;
using Xunit;

namespace OctoPreview.Tests.Config;

/// <summary>
/// The cross on a preview, owner 07.12: two pilots rotated past without one.
/// The account rotation still held a skip left by another pilot of the same
/// account, the named rotations did not, and the cross asked for "out of every
/// rotation". Now any skip made by hand shows.
/// </summary>
public sealed class SittingOutTests
{
    private const string Pilot = "Fake Pilot 1";
    private const string Other = "Fake Pilot 2";
    private const string Account = "account:42";

    private static (AppConfig Config, HotkeyGroup Main, HotkeyGroup Dps) Setup(TempFolder dir)
    {
        var config = AppConfig.Load(dir.File("config.json"));
        config.PilotAccounts[Pilot] = Account;

        var main = new HotkeyGroup { Name = "Main", Members = { Account, Other } };
        var dps = new HotkeyGroup { Name = "DPS", Members = { Pilot, Other } };
        config.CharacterGroups.Add(main);
        config.CharacterGroups.Add(dps);
        return (config, main, dps);
    }

    [Fact]
    public void A_skip_the_account_kept_crosses_the_pilot_now_on_it()
    {
        using var dir = new TempFolder("octo-sitting-out");
        var (config, main, dps) = Setup(dir);

        // Skipped while somebody else was on the account; the named rotation never was.
        main.SetSkipped(Account, true);

        Assert.True(config.SittingOut(Pilot));
        Assert.False(config.SittingOut(Other));
        Assert.False(dps.IsSkipped(Pilot));
    }

    [Fact]
    public void One_gesture_on_a_crossed_pilot_brings_them_back_everywhere()
    {
        using var dir = new TempFolder("octo-sitting-out");
        var (config, main, dps) = Setup(dir);
        main.SetSkipped(Account, true);

        var (groups, isOut) = config.ToggleSkipEverywhere(Pilot);

        Assert.False(isOut);
        Assert.Equal(new[] { "Main", "DPS" }, groups);
        Assert.False(main.IsSkipped(Account));
        Assert.False(config.SittingOut(Pilot));

        // And the next one steps over them in both, by the key each group knows them by.
        Assert.True(config.ToggleSkipEverywhere(Pilot).Out);
        Assert.True(main.IsSkipped(Account));
        Assert.True(dps.IsSkipped(Pilot));
        Assert.True(config.SittingOut(Pilot));
    }

    [Fact]
    public void The_hot_groups_own_skips_do_not_cross_and_its_pilots_are_never_crossed()
    {
        using var dir = new TempFolder("octo-sitting-out");
        var (config, _, dps) = Setup(dir);
        dps.SetSkipped(Other, true);                    // benched by hand before the fight

        var hot = config.EnsureHotGroup("Hot");
        hot.Members.Add(Pilot);
        hot.Members.Add(Other);
        config.ReconcileHotGroup();

        // Pilot: stepped over in DPS only because the hot group did it.
        Assert.True(dps.IsSkipped(Pilot));
        Assert.False(config.SittingOut(Pilot));

        // Other: an old manual skip, but the hot group lands on them.
        Assert.False(config.SittingOut(Other));

        // Skipped in the hot group itself: out of the fight, crossed.
        hot.SetSkipped(Other, true);
        Assert.True(config.SittingOut(Other));
    }

    [Fact]
    public void Nobody_holding_the_pilot_means_nothing_to_toggle()
    {
        using var dir = new TempFolder("octo-sitting-out");
        var (config, _, _) = Setup(dir);

        var (groups, _) = config.ToggleSkipEverywhere("Fake Pilot 9");

        Assert.Empty(groups);
        Assert.False(config.SittingOut("Fake Pilot 9"));
    }
}
