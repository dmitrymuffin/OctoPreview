using System;
using System.Collections.Generic;
using System.Linq;
using OctoPreview.Alerts;
using OctoPreview.Config;
using OctoPreview.Logs;
using Xunit;

namespace OctoPreview.Tests.Alerts;

/// <summary>
/// "Window not shooting", owner 20.11: on its own, no settings, and quiet
/// about everybody it is not about - five shooters and three logi must not
/// set it off by being logi. And owner 14.12: not a garland - it does not
/// light for what shooting rats looks like, and it does not follow the
/// fleet's volleys on and off.
/// </summary>
public sealed class FireWatchTests
{
    private static readonly DateTime T0 = new(2026, 11, 20, 20, 0, 0, DateTimeKind.Utc);

    private static LogEvent Ev(string pilot, EventKind kind, string? weapon = null) =>
        new() { Timestamp = T0, Character = pilot, Kind = kind, Text = "", Module = weapon };

    private static readonly IReadOnlyCollection<string>[] Fleet =
        { new[] { "Dps1", "Dps2", "Dps3", "Logi1", "Logi2" } };

    private static string? Here(string _) => "J123456";

    [Fact]
    public void A_shooter_that_went_quiet_while_the_others_shoot_is_silent()
    {
        var watch = new FireWatch();
        watch.Note(Ev("Dps1", EventKind.DamageOut), T0);
        watch.Note(Ev("Dps2", EventKind.DamageOut), T0.AddSeconds(33));

        var (silent, fresh) = watch.Check(T0.AddSeconds(35), Fleet, Here);

        Assert.Equal(new[] { "Dps1" }, silent);
        Assert.Equal(new[] { "Dps1" }, fresh);
    }

    [Fact]
    public void A_change_of_target_is_not_silence()
    {
        // Twenty seconds without a shot is a rat dying and the next one being
        // locked. The first rule lit at fifteen, 68 times an hour on a window.
        var watch = new FireWatch();
        watch.Note(Ev("Dps1", EventKind.DamageOut), T0);
        watch.Note(Ev("Dps2", EventKind.DamageOut), T0.AddSeconds(19));

        Assert.Empty(watch.Check(T0.AddSeconds(20), Fleet, Here).Silent);
    }

    [Fact]
    public void Logi_that_only_repair_are_never_silent()
    {
        var watch = new FireWatch();
        watch.Note(Ev("Logi1", EventKind.RemoteRepairGiven), T0);
        watch.Note(Ev("Dps2", EventKind.DamageOut), T0.AddSeconds(59));

        Assert.Empty(watch.Check(T0.AddSeconds(60), Fleet, Here).Silent);
    }

    [Fact]
    public void A_pilot_who_switched_to_reps_is_working()
    {
        var watch = new FireWatch();
        watch.Note(Ev("Dps1", EventKind.DamageOut), T0);
        watch.Note(Ev("Dps1", EventKind.RemoteRepairGiven), T0.AddSeconds(26));
        watch.Note(Ev("Dps2", EventKind.DamageOut), T0.AddSeconds(34));

        Assert.Empty(watch.Check(T0.AddSeconds(35), Fleet, Here).Silent);
    }

    [Fact]
    public void A_reload_is_not_silence()
    {
        var watch = new FireWatch();
        watch.Note(Ev("Dps1", EventKind.MissOut), T0);
        watch.Note(Ev("Dps2", EventKind.DamageOut), T0.AddSeconds(9));

        Assert.Empty(watch.Check(T0.AddSeconds(10), Fleet, Here).Silent);
    }

    [Fact]
    public void Nobody_is_silent_when_the_whole_fleet_stopped()
    {
        var watch = new FireWatch();
        watch.Note(Ev("Dps1", EventKind.DamageOut), T0);
        watch.Note(Ev("Dps2", EventKind.DamageOut), T0);

        Assert.Empty(watch.Check(T0.AddSeconds(40), Fleet, Here).Silent);
    }

    [Fact]
    public void A_shooter_in_another_system_does_not_count()
    {
        var watch = new FireWatch();
        watch.Note(Ev("Dps1", EventKind.DamageOut), T0);
        watch.Note(Ev("Dps2", EventKind.DamageOut), T0.AddSeconds(34));

        var (silent, _) = watch.Check(T0.AddSeconds(35), Fleet, p => p == "Dps2" ? "J999999" : "J123456");

        Assert.Empty(silent);
    }

    [Fact]
    public void Long_out_of_the_fight_is_not_silent_in_it()
    {
        var watch = new FireWatch();
        watch.Note(Ev("Dps1", EventKind.DamageOut), T0);
        var later = T0 + FireWatch.FightMemory + TimeSpan.FromSeconds(1);
        watch.Note(Ev("Dps2", EventKind.DamageOut), later);

        Assert.Empty(watch.Check(later, Fleet, Here).Silent);
    }

    [Fact]
    public void A_silence_is_new_once_and_again_only_after_a_new_shot()
    {
        var watch = new FireWatch();
        watch.Note(Ev("Dps1", EventKind.DamageOut), T0);
        watch.Note(Ev("Dps2", EventKind.DamageOut), T0.AddSeconds(34));
        Assert.Single(watch.Check(T0.AddSeconds(35), Fleet, Here).New);

        watch.Note(Ev("Dps2", EventKind.DamageOut), T0.AddSeconds(35));
        var still = watch.Check(T0.AddSeconds(36), Fleet, Here);
        Assert.Single(still.Silent);
        Assert.Empty(still.New);

        // The guns are back: not silent; then quiet again - a new silence.
        watch.Note(Ev("Dps1", EventKind.DamageOut), T0.AddSeconds(37));
        Assert.Empty(watch.Check(T0.AddSeconds(38), Fleet, Here).Silent);

        watch.Note(Ev("Dps2", EventKind.DamageOut), T0.AddSeconds(69));
        Assert.Single(watch.Check(T0.AddSeconds(70), Fleet, Here).New);
    }

    // ---- not a garland, owner 14.12 ----------------------------------------------

    [Fact]
    public void A_lit_silence_does_not_follow_the_fleets_volleys()
    {
        // The other window fires every twenty seconds. "Shot in the last five"
        // was true for five seconds in twenty, and the light went with it.
        // Played the way it runs: a look every second, each shot as it comes.
        var watch = new FireWatch();
        watch.Note(Ev("Dps1", EventKind.DamageOut), T0);
        var lit = new List<int>();
        for (var s = 1; s <= 100; s++)
        {
            if (s % 20 == 0) watch.Note(Ev("Dps2", EventKind.DamageOut), T0.AddSeconds(s));
            if (watch.Check(T0.AddSeconds(s), Fleet, Here).Silent.Count > 0) lit.Add(s);
        }

        Assert.Equal(Enumerable.Range(30, 71), lit);   // on at thirty, and on without a gap to the end
    }

    [Fact]
    public void It_goes_out_once_the_fleet_has_stopped_too()
    {
        var watch = new FireWatch();
        watch.Note(Ev("Dps1", EventKind.DamageOut), T0);
        watch.Note(Ev("Dps2", EventKind.DamageOut), T0.AddSeconds(34));
        Assert.Single(watch.Check(T0.AddSeconds(35), Fleet, Here).Silent);

        // Dps2's last shot stops counting at 49; ten seconds of hold after that.
        Assert.Single(watch.Check(T0.AddSeconds(49), Fleet, Here).Silent);
        Assert.Single(watch.Check(T0.AddSeconds(59), Fleet, Here).Silent);
        Assert.Empty(watch.Check(T0.AddSeconds(60), Fleet, Here).Silent);
    }

    [Fact]
    public void One_quiet_neighbour_is_not_a_fight_the_window_is_missing()
    {
        // Seven shooters: one still firing does not make the other six silent.
        var fleet = new IReadOnlyCollection<string>[] { Enumerable.Range(1, 7).Select(i => "Dps" + i).ToArray() };
        var watch = new FireWatch();
        foreach (var pilot in fleet[0]) watch.Note(Ev(pilot, EventKind.DamageOut), T0);
        watch.Note(Ev("Dps7", EventKind.DamageOut), T0.AddSeconds(34));

        Assert.Empty(watch.Check(T0.AddSeconds(35), fleet, Here).Silent);

        // Five of the six others shooting: the quiet one is the odd one out.
        watch = new FireWatch();
        foreach (var pilot in fleet[0]) watch.Note(Ev(pilot, EventKind.DamageOut), T0);
        for (var i = 3; i <= 7; i++) watch.Note(Ev("Dps" + i, EventKind.DamageOut), T0.AddSeconds(34));

        Assert.Equal(new[] { "Dps1", "Dps2" }, watch.Check(T0.AddSeconds(35), fleet, Here).Silent);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 1)]    // two dry windows out of three both light
    [InlineData(3, 2)]
    [InlineData(4, 3)]
    [InlineData(6, 5)]
    [InlineData(10, 8)]
    public void Nearly_all_of_the_others_must_be_shooting(int others, int needed) =>
        Assert.Equal(needed, FireWatch.Needed(others));

    [Fact]
    public void A_window_that_pauses_long_between_targets_gets_a_longer_pause()
    {
        // A rapid launcher: a burst, forty seconds of reload, a burst. The
        // second reload is not news.
        var watch = new FireWatch();
        watch.Note(Ev("Dps1", EventKind.DamageOut), T0);
        watch.Note(Ev("Dps1", EventKind.DamageOut), T0.AddSeconds(25));   // a pause nobody was told about
        watch.Note(Ev("Dps2", EventKind.DamageOut), T0.AddSeconds(59));

        Assert.Empty(watch.Check(T0.AddSeconds(60), Fleet, Here).Silent);            // 35 s quiet, pause 37.5
        watch.Note(Ev("Dps2", EventKind.DamageOut), T0.AddSeconds(62));
        Assert.Single(watch.Check(T0.AddSeconds(63), Fleet, Here).Silent);           // 38 s
    }

    [Fact]
    public void A_silence_that_was_lit_does_not_teach_the_rule_that_silence_is_usual()
    {
        var watch = new FireWatch();
        watch.Note(Ev("Dps1", EventKind.DamageOut), T0);
        watch.Note(Ev("Dps2", EventKind.DamageOut), T0.AddSeconds(59));
        Assert.Single(watch.Check(T0.AddSeconds(60), Fleet, Here).Silent);

        // Back after a minute that was lit; the next silence still lights at thirty.
        watch.Note(Ev("Dps1", EventKind.DamageOut), T0.AddSeconds(61));
        watch.Note(Ev("Dps2", EventKind.DamageOut), T0.AddSeconds(92));
        Assert.Single(watch.Check(T0.AddSeconds(93), Fleet, Here).Silent);
    }

    [Fact]
    public void The_rule_is_there_quiet_by_default_and_holds_while_it_lasts()
    {
        var rule = AppConfig.DefaultAlerts().Single(r => r.Kind == nameof(EventKind.NotShooting));

        Assert.False(rule.Enabled);   // like every rule: off until the player turns it on
        Assert.False(rule.Sound);
        Assert.False(rule.Toast);
        Assert.True(rule.Look.WhileItLasts);
        Assert.Equal("NO DPS", AlertEngine.LabelFor(Ev("Dps1", EventKind.NotShooting)));
    }

    // ---- missiles and the pauses, owner 07.12 ------------------------------------

    [Theory]
    [InlineData("Mjolnir Rage Torpedo", true)]
    [InlineData("Scourge Cruise Missile", true)]
    [InlineData("Mjolnir Precision Heavy Missile", true)]
    [InlineData("Inferno Javelin Rocket", true)]
    [InlineData("Мьёлнир крылатая ракета", true)]
    [InlineData("Mega Pulse Laser II", false)]
    [InlineData("Quad 800mm Repeating Cannon II", false)]
    [InlineData("Wasp II", false)]
    [InlineData(null, false)]
    public void Missiles_are_told_by_the_weapon(string? weapon, bool missile) =>
        Assert.Equal(missile, FireWatch.IsMissile(weapon));

    [Fact]
    public void Torpedoes_in_flight_are_not_silence()
    {
        // New target at T0+5: the lock and a twenty-second flight. The lasers
        // beside it never stopped.
        var watch = new FireWatch();
        watch.Note(Ev("Dps1", EventKind.DamageOut, "Mjolnir Rage Torpedo"), T0);
        watch.Note(Ev("Dps2", EventKind.DamageOut, "Mega Pulse Laser II"), T0.AddSeconds(39));

        Assert.Empty(watch.Check(T0.AddSeconds(40), Fleet, Here).Silent);
    }

    [Fact]
    public void A_missile_window_still_counts_past_its_flight()
    {
        var watch = new FireWatch();
        watch.Note(Ev("Dps1", EventKind.DamageOut, "Mjolnir Rage Torpedo"), T0);
        watch.Note(Ev("Dps2", EventKind.DamageOut, "Mega Pulse Laser II"), T0.AddSeconds(45));

        Assert.Equal(new[] { "Dps1" }, watch.Check(T0.AddSeconds(46), Fleet, Here).Silent);
    }

    [Fact]
    public void A_turret_window_keeps_the_plain_pause()
    {
        var watch = new FireWatch();
        watch.Note(Ev("Dps1", EventKind.DamageOut, "Mega Pulse Laser II"), T0);
        watch.Note(Ev("Dps2", EventKind.DamageOut, "Mjolnir Rage Torpedo"), T0.AddSeconds(33));

        Assert.Equal(new[] { "Dps1" }, watch.Check(T0.AddSeconds(35), Fleet, Here).Silent);
    }

    [Fact]
    public void The_pauses_are_the_rules()
    {
        var limits = FireWatch.Limits.From(25, 30);
        var watch = new FireWatch();
        watch.Note(Ev("Dps1", EventKind.DamageOut, "Mega Pulse Laser II"), T0);
        watch.Note(Ev("Dps3", EventKind.DamageOut, "Scourge Cruise Missile"), T0);
        watch.Note(Ev("Dps2", EventKind.DamageOut, "Wasp II"), T0.AddSeconds(23));

        Assert.Empty(watch.Check(T0.AddSeconds(24), Fleet, Here, limits).Silent);

        watch.Note(Ev("Dps2", EventKind.DamageOut, "Wasp II"), T0.AddSeconds(29));
        Assert.Equal(new[] { "Dps1" }, watch.Check(T0.AddSeconds(30), Fleet, Here, limits).Silent);

        watch.Note(Ev("Dps2", EventKind.DamageOut, "Wasp II"), T0.AddSeconds(55));
        Assert.Equal(new[] { "Dps1", "Dps3" }, watch.Check(T0.AddSeconds(56), Fleet, Here, limits).Silent);
    }

    [Fact]
    public void A_rule_without_pauses_has_the_defaults_and_odd_numbers_are_held_in()
    {
        Assert.Equal(FireWatch.Limits.Default, FireWatch.Limits.From(null, null));
        Assert.Equal(TimeSpan.FromSeconds(5), FireWatch.Limits.From(0, null).Silence);
        Assert.Equal(TimeSpan.FromSeconds(60), FireWatch.Limits.From(null, 500).MissileFlight);
        Assert.Equal(TimeSpan.FromSeconds(30), FireWatch.Limits.Default.For(missiles: false));
        Assert.Equal(TimeSpan.FromSeconds(45), FireWatch.Limits.Default.For(missiles: true));
    }

    [Fact]
    public void The_log_says_how_long_against_what_and_who_kept_shooting()
    {
        var watch = new FireWatch();
        watch.Note(Ev("Dps1", EventKind.DamageOut, "Mjolnir Rage Torpedo"), T0);
        watch.Note(Ev("Dps2", EventKind.DamageOut, "Mega Pulse Laser II"), T0.AddSeconds(46));
        var at = T0.AddSeconds(47);
        Assert.Single(watch.Check(at, Fleet, Here).New);

        var line = watch.Explain("Dps1", at, Fleet[0], Here);
        Assert.Contains("quiet 47s", line);
        Assert.Contains("pause 45s (missiles: 30+15)", line);
        Assert.Contains("Mjolnir Rage Torpedo", line);
        Assert.Contains("shooting 1 of 1 in the fight, 1 needed", line);
        Assert.Contains("Dps2 1s ago", line);

        // The guns are back: the silence ends, once.
        watch.Note(Ev("Dps1", EventKind.DamageOut, "Mjolnir Rage Torpedo"), T0.AddSeconds(55));
        var ended = Assert.Single(watch.Ended());
        Assert.Equal(("Dps1", TimeSpan.FromSeconds(55), true), ended);
        Assert.Empty(watch.Ended());
    }

    [Fact]
    public void The_log_says_when_the_pause_is_the_windows_own_rhythm()
    {
        var watch = new FireWatch();
        watch.Note(Ev("Dps1", EventKind.DamageOut, "Mega Pulse Laser II"), T0);
        watch.Note(Ev("Dps1", EventKind.DamageOut, "Mega Pulse Laser II"), T0.AddSeconds(40));
        watch.Note(Ev("Dps2", EventKind.DamageOut, "Mega Pulse Laser II"), T0.AddSeconds(100));

        var line = watch.Explain("Dps1", T0.AddSeconds(101), Fleet[0], Here);
        Assert.Contains("pause 60s (no missiles; own rhythm: longest pause lately 40s)", line);
    }

    [Fact]
    public void A_quiet_spell_nobody_was_told_about_is_not_reported_as_ended()
    {
        var watch = new FireWatch();
        watch.Note(Ev("Dps1", EventKind.DamageOut, "Mega Pulse Laser II"), T0);
        watch.Note(Ev("Dps1", EventKind.DamageOut, "Mega Pulse Laser II"), T0.AddSeconds(40));

        Assert.Empty(watch.Ended());
    }
}
