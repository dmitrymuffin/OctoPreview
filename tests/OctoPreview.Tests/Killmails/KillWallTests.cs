using System;
using System.Linq;
using OctoPreview.Killmails;
using Xunit;

namespace OctoPreview.Tests.Killmails;

/// <summary>The wall: which killmails are kills, which are losses, and what a period came to.</summary>
public sealed class KillWallTests
{
    private static readonly DateTime Now = new(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);
    private static readonly long[] Own = { 90000001, 90000002 };

    private static Killmail Kill(long id, double daysAgo, long victim, double value, params (long Pilot, long Damage)[] attackers) => new()
    {
        Id = id,
        Time = Now.AddDays(-daysAgo),
        Victim = new KillParty(victim, 0, 0, 29990, 0, attackers.Sum(a => a.Damage), false),
        Attackers = attackers.Select(a => new KillParty(a.Pilot, 0, 0, 29986, 0, a.Damage, false)).ToList(),
        Value = value,
    };

    private static readonly Killmail[] Kept =
    {
        Kill(1, 0.5, victim: 91000001, value: 1.4e9, (90000001, 300), (90000002, 900), (92000005, 50)),
        Kill(2, 2, victim: 90000002, value: 0.6e9, (91000001, 700)),
        Kill(3, 6, victim: 91000002, value: 0.1e9, (90000001, 100)),
        Kill(4, 20, victim: 91000003, value: 5e9, (90000002, 100)),
        Kill(5, 1, victim: 93000001, value: 9e9, (93000002, 100)),                 // nobody of the player's in it
    };

    [Fact]
    public void AKillHasOurPilotAmongTheAttackersAndALossHasHimAsTheVictim()
    {
        var wall = Wall.Build(Kept, Own, Now.AddDays(-7), Now.AddDays(1));

        Assert.Equal(new long[] { 1, 2, 3 }, wall.Rows.Select(r => r.Kill.Id));
        Assert.False(wall.Rows[0].Loss);
        Assert.Equal(new long[] { 90000002, 90000001 }, wall.Rows[0].Ours);          // most damage first
        Assert.True(wall.Rows[1].Loss);
        Assert.Empty(wall.Rows[1].Ours);
        Assert.Equal(2, wall.Kills);
        Assert.Equal(1.5e9, wall.Killed);
        Assert.Equal(1, wall.Losses);
        Assert.Equal(0.6e9, wall.Lost);
    }

    [Fact]
    public void TheFilterNarrowsTheLinesAndNotTheTotals()
    {
        var kills = Wall.Build(Kept, Own, Now.AddDays(-7), Now.AddDays(1), WallShow.Kills);
        var losses = Wall.Build(Kept, Own, Now.AddDays(-7), Now.AddDays(1), WallShow.Losses);

        Assert.Equal(new long[] { 1, 3 }, kills.Rows.Select(r => r.Kill.Id));
        Assert.Equal(new long[] { 2 }, losses.Rows.Select(r => r.Kill.Id));
        Assert.Equal(2, losses.Kills);
        Assert.Equal(1, kills.Losses);
    }

    [Fact]
    public void ThePeriodIsWhatIsListed()
    {
        Assert.Equal(new long[] { 1 }, Wall.Build(Kept, Own, Now.AddDays(-1), Now.AddDays(1)).Rows.Select(r => r.Kill.Id));
        Assert.Equal(4, Wall.Build(Kept, Own, Now.AddDays(-30), Now.AddDays(1)).Rows.Count);
    }

    [Fact]
    public void WithNoPilotsKnownTheWallIsEmpty()
    {
        var wall = Wall.Build(Kept, Array.Empty<long>(), Now.AddDays(-30), Now.AddDays(1));
        Assert.Empty(wall.Rows);
        Assert.Equal(0, wall.Kills + wall.Losses);
    }
}
