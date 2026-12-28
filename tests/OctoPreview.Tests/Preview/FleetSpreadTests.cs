using System;
using System.Collections.Generic;
using OctoPreview.Preview;
using Xunit;

namespace OctoPreview.Tests.Preview;

/// <summary>The yellow system line, owner 20.11: a window not where most of its fleet is.</summary>
public sealed class FleetSpreadTests
{
    private static HashSet<string> Astray(Dictionary<string, string?> where, params string[][] fleets) =>
        FleetSpread.Astray(fleets, p => where.TryGetValue(p, out var s) ? s : null);

    [Fact]
    public void The_one_who_is_not_with_the_majority_is_astray()
    {
        var where = new Dictionary<string, string?> { ["A"] = "J1", ["B"] = "J1", ["C"] = "J1", ["D"] = "Amarr" };
        Assert.Equal(new HashSet<string> { "D" }, Astray(where, new[] { "A", "B", "C", "D" }));
    }

    [Fact]
    public void An_even_split_marks_everybody()
    {
        var where = new Dictionary<string, string?> { ["A"] = "J1", ["B"] = "J2" };
        Assert.Equal(new HashSet<string> { "A", "B" }, Astray(where, new[] { "A", "B" }));
    }

    [Fact]
    public void Together_or_unknown_is_nobody()
    {
        var where = new Dictionary<string, string?> { ["A"] = "J1", ["B"] = "J1", ["C"] = null };
        Assert.Empty(Astray(where, new[] { "A", "B", "C" }));
    }

    [Fact]
    public void Fleets_are_judged_apart()
    {
        // A miner alone in highsec is its own business, not the wormhole fleet's.
        var where = new Dictionary<string, string?> { ["A"] = "J1", ["B"] = "J1", ["M1"] = "Jita", ["M2"] = "Jita" };
        Assert.Empty(Astray(where, new[] { "A", "B" }, new[] { "M1", "M2" }));
    }

    // ---- owner 20.11: only the one who fell behind the running fleet, not the one far away

    private static HashSet<string> Astray(Dictionary<string, string?> where, (string, string)[] together, params string[][] fleets) =>
        FleetSpread.Astray(fleets, p => where.TryGetValue(p, out var s) ? s : null,
            (a, b) => Array.Exists(together, t => (t.Item1 == a && t.Item2 == b) || (t.Item1 == b && t.Item2 == a)));

    [Fact]
    public void The_one_left_behind_is_marked_the_one_far_away_is_not()
    {
        // A, B, C ran on to J2; D stayed in J1, where they all were a minute ago;
        // E has been sitting in Jita all evening.
        var where = new Dictionary<string, string?> { ["A"] = "J2", ["B"] = "J2", ["C"] = "J2", ["D"] = "J1", ["E"] = "Jita" };
        var together = new[] { ("D", "A"), ("D", "B"), ("D", "C") };
        Assert.Equal(new HashSet<string> { "D" }, Astray(where, together, new[] { "A", "B", "C", "D", "E" }));
    }

    [Fact]
    public void An_even_split_of_strangers_marks_nobody()
    {
        var where = new Dictionary<string, string?> { ["A"] = "J1", ["B"] = "Jita" };
        Assert.Empty(Astray(where, System.Array.Empty<(string, string)>(), new[] { "A", "B" }));
    }

    [Fact]
    public void An_even_split_of_a_fleet_that_just_ran_marks_both_sides()
    {
        var where = new Dictionary<string, string?> { ["A"] = "J1", ["B"] = "J2" };
        Assert.Equal(new HashSet<string> { "A", "B" }, Astray(where, new[] { ("A", "B") }, new[] { "A", "B" }));
    }

    // ---- the fleets are who travels together, not the groups (owner 20.11)

    [Fact]
    public void Three_rolling_a_hole_together_wear_one_colour()
    {
        // All five at home; Fake Pilot 21, Fake Pilot 14 and Fake Pilot 16 roll a hole and stand in
        // J900101 together, Fake Pilot 13 and fake pilot 22 stay home. The DPS group split two
        // and two used to paint Fake Pilot 21 and Fake Pilot 14 yellow and leave Fake Pilot 16 white.
        var t0 = new DateTime(2026, 11, 20, 16, 40, 0, DateTimeKind.Utc);
        var loc = new OctoPreview.Clients.LocationTracker();
        foreach (var p in new[] { "Fake Pilot 13", "Fake Pilot 21", "Fake Pilot 14", "Fake Pilot 16", "fake pilot 22" }) loc.Note(p, "J900303", t0);
        foreach (var p in new[] { "Fake Pilot 21", "Fake Pilot 14", "Fake Pilot 16" }) loc.Note(p, "J900101", t0.AddMinutes(5));

        var now = t0.AddMinutes(7);
        bool Lately(string a, string b) => loc.LastTogether(a, b, now) is { } at && now - at <= FleetSpread.TogetherLately;
        var pilots = new[] { "Fake Pilot 13", "Fake Pilot 21", "Fake Pilot 14", "Fake Pilot 16", "fake pilot 22" };

        var fleets = FleetSpread.Together(pilots, Lately);
        Assert.Single(fleets);
        Assert.Equal(new HashSet<string> { "Fake Pilot 13", "fake pilot 22" }, FleetSpread.Astray(fleets, loc.SystemOf, Lately));

        // Ten minutes on, home and the hole are two fleets and nobody is behind.
        now = t0.AddMinutes(16);
        fleets = FleetSpread.Together(pilots, Lately);
        Assert.Equal(2, fleets.Count);
        Assert.Empty(FleetSpread.Astray(fleets, loc.SystemOf, Lately));
    }

    [Fact]
    public void A_crowd_elsewhere_does_not_hide_the_one_who_fell_behind()
    {
        // Three miners in Jita all evening, two PvP pilots one jump apart a
        // minute after they were together: the miners are a fleet of their own.
        var where = new Dictionary<string, string?> { ["M1"] = "Jita", ["M2"] = "Jita", ["M3"] = "Jita", ["A"] = "J1", ["B"] = "J2" };
        bool Lately(string a, string b) => (a, b) is ("A", "B") or ("B", "A") || (a.StartsWith("M") && b.StartsWith("M"));

        var fleets = FleetSpread.Together(where.Keys, Lately);
        Assert.Equal(new HashSet<string> { "A", "B" }, FleetSpread.Astray(fleets, p => where[p], Lately));
    }
}
