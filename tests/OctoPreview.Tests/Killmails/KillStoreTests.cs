using System;
using System.IO;
using System.Linq;
using OctoPreview.Killmails;
using Xunit;

namespace OctoPreview.Tests.Killmails;

/// <summary>
/// The killmails kept beside the settings: a killmail is asked for once, the
/// file survives a restart, and one that does not read is a cache lost, not
/// a start refused.
/// </summary>
public sealed class KillStoreTests
{
    private static readonly DateTime Now = new(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);

    private static Killmail Kill(long id, DateTime time, long victim = 91000001, params long[] attackers) => new()
    {
        Id = id,
        Time = time,
        SolarSystem = 31000001,
        Victim = new KillParty(victim, 98000001, 0, 29990, 0, 1000, false),
        Attackers = attackers.Select((a, i) => new KillParty(a, 98000002, 0, 29986, 3001, 500, i == 0)).ToList(),
        Value = 1e9,
    };

    [Fact]
    public void WhatWasKeptIsThereAfterARestart()
    {
        using var folder = new TempFolder("octo-kills");
        var path = folder.File("killmails.json");
        var store = new KillStore(path);
        Assert.Equal(1, store.Add(new[] { Kill(7, Now.AddDays(-1), attackers: 90000001) }));
        store.Name(new[] { new UniverseNames.Named(91000001, "Fake Hostile 1", "character"), new UniverseNames.Named(29990, "Loki", "inventory_type") });
        store.Asked(90000001, new PilotAsked("Test Pilot", Now, Now.AddMinutes(30), Now.AddDays(-30)));
        Assert.True(store.Save(Now));

        var again = new KillStore(path);

        var kill = Assert.Single(again.Kills);
        Assert.Equal(7, kill.Id);
        Assert.Equal(Now.AddDays(-1), kill.Time);
        Assert.Equal(90000001, kill.Attackers[0].Character);
        Assert.True(kill.Attackers[0].FinalBlow);
        Assert.Equal("Loki", again.NameOf(29990));
        Assert.Equal("Test Pilot", again.AskedOf(90000001)!.Name);
        Assert.Equal(Now.AddMinutes(30), again.AskedOf(90000001)!.FreshUntil);
        Assert.False(File.Exists(path + ".new"));
    }

    [Fact]
    public void AKillmailIsKeptOnceAndTheNewestIsFirst()
    {
        using var folder = new TempFolder("octo-kills");
        var store = new KillStore(folder.File("killmails.json"));
        store.Add(new[] { Kill(1, Now.AddDays(-3)), Kill(2, Now.AddDays(-1)) });

        Assert.Equal(1, store.Add(new[] { Kill(2, Now.AddDays(-1)), Kill(3, Now.AddDays(-2)) }));
        Assert.Equal(new long[] { 2, 3, 1 }, store.Kills.Select(k => k.Id));
    }

    [Fact]
    public void OldKillmailsGoOnSaveAndTheNamesOnlyTheyUsedGoWithThem()
    {
        using var folder = new TempFolder("octo-kills");
        var store = new KillStore(folder.File("killmails.json"));
        store.Add(new[] { Kill(1, Now - KillStore.Keep - TimeSpan.FromDays(1), victim: 91000009), Kill(2, Now.AddDays(-2)) });
        store.Name(new[] { new UniverseNames.Named(91000009, "Fake Hostile 9", "character"), new UniverseNames.Named(91000001, "Fake Hostile 1", "character") });

        store.Save(Now);

        Assert.Equal(new long[] { 2 }, store.Kills.Select(k => k.Id));
        Assert.Null(store.NameOf(91000009));
        Assert.Equal("Fake Hostile 1", store.NameOf(91000001));
    }

    [Fact]
    public void EveryNumberOfAKillmailWithoutANameIsListedOnce()
    {
        using var folder = new TempFolder("octo-kills");
        var store = new KillStore(folder.File("killmails.json"));
        store.Add(new[] { Kill(1, Now, 91000001, 90000001, 90000002) });
        store.Name(new[] { new UniverseNames.Named(29990, "Loki", "inventory_type") });

        var unnamed = store.Unnamed();

        Assert.Equal(new long[] { 3001, 29986, 31000001, 90000001, 90000002, 91000001, 98000001, 98000002 }, unnamed);
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("{\"Kills\":[{\"Id\":1}]}")]                              // a killmail with no victim
    [InlineData("")]
    public void AFileThatDoesNotReadIsAnEmptyStore(string text)
    {
        using var folder = new TempFolder("octo-kills");
        var path = folder.File("killmails.json");
        File.WriteAllText(path, text);

        var store = new KillStore(path);

        Assert.Empty(store.Kills);
        Assert.Equal(1, store.Add(new[] { Kill(5, Now) }));
        Assert.True(store.Save(Now));
        Assert.Single(new KillStore(path).Kills);
    }

    [Fact]
    public void NothingIsReadUntilTheStoreIsAskedForSomething()
    {
        using var folder = new TempFolder("octo-kills");
        var path = Path.Combine(folder.Path, "no-such-folder", "killmails.json");

        var store = new KillStore(path);                                 // the start of the program: no disk touched
        Assert.False(Directory.Exists(Path.GetDirectoryName(path)));

        store.Add(new[] { Kill(5, Now) });
        Assert.True(store.Save(Now));                                    // the folder is made when there is something to keep
        Assert.True(File.Exists(path));
    }
}
