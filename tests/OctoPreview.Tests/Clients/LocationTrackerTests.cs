using System;
using OctoPreview.Clients;
using OctoPreview.Logs;
using Xunit;

namespace OctoPreview.Tests.Clients;

/// <summary>
/// The system a pilot is in, learned from the two log lines that name it - a gate
/// jump and an undock - and nothing else. Known from the first move of a session,
/// updated on every one after, and blank before then.
/// </summary>
public sealed class LocationTrackerTests
{
    private static readonly DateTime T0 = new(2026, 9, 20, 20, 0, 0, DateTimeKind.Utc);

    private static LogEvent Move(string pilot, EventKind kind, string system) => new()
    {
        Timestamp = T0, Character = pilot, Kind = kind, Text = "", Actor = system,
    };

    [Fact]
    public void AJumpSetsTheDestinationSystem()
    {
        var loc = new LocationTracker();
        loc.Note(Move("A", EventKind.Jump, "Amamake"), T0);

        Assert.Equal("Amamake", loc.SystemOf("A"));
    }

    [Fact]
    public void AnUndockSetsTheSystemToo()
    {
        var loc = new LocationTracker();
        loc.Note(Move("A", EventKind.Undock, "Jita"), T0);

        Assert.Equal("Jita", loc.SystemOf("A"));
    }

    [Fact]
    public void TheLatestMoveWins_AndItsTimeIsRemembered()
    {
        var loc = new LocationTracker();
        loc.Note(Move("A", EventKind.Jump, "Amamake"), T0);
        loc.Note(Move("A", EventKind.Jump, "Siseide"), T0.AddSeconds(30));

        Assert.Equal("Siseide", loc.SystemOf("A"));
        Assert.Equal(T0.AddSeconds(30), loc.ChangedAt("A"));
    }

    [Fact]
    public void EventsThatDoNotNameASystemAreIgnored()
    {
        var loc = new LocationTracker();
        loc.Note(new LogEvent { Timestamp = T0, Character = "A", Kind = EventKind.DamageIn, Text = "", Amount = 500 }, T0);
        loc.Note(Move("A", EventKind.Jump, "   "), T0);   // a move with no name

        Assert.Null(loc.SystemOf("A"));
    }

    [Fact]
    public void APilotNotYetSeenIsBlank()
    {
        var loc = new LocationTracker();
        Assert.Null(loc.SystemOf("nobody"));
        Assert.Null(loc.ChangedAt("nobody"));
    }

    [Fact]
    public void ASystemNamedDirectlyIsKept_AndTheLatestSourceWins()
    {
        var loc = new LocationTracker();

        // The Local banner comes in as a bare name, the way the wormhole path feeds it.
        loc.Note("A", "J900202", T0);
        Assert.Equal("J900202", loc.SystemOf("A"));

        // A later game-log jump overrides it, and the other way round too.
        loc.Note(Move("A", EventKind.Jump, "Amamake"), T0.AddSeconds(10));
        Assert.Equal("Amamake", loc.SystemOf("A"));

        loc.Note("A", "J900505", T0.AddSeconds(20));
        Assert.Equal("J900505", loc.SystemOf("A"));
        Assert.Equal(T0.AddSeconds(20), loc.ChangedAt("A"));
    }

    [Fact]
    public void ADirectSystemWithNoNameIsIgnored()
    {
        var loc = new LocationTracker();
        loc.Note("A", "   ", T0);
        loc.Note("A", null, T0);

        Assert.Null(loc.SystemOf("A"));
    }

    // ---- who was with whom lately, for the yellow system line (owner 20.11)

    [Fact]
    public void TogetherNowIsNow()
    {
        var loc = new LocationTracker();
        loc.Note("A", "J1", T0);
        loc.Note("B", "J1", T0.AddSeconds(10));

        Assert.Equal(T0.AddMinutes(1), loc.LastTogether("A", "B", T0.AddMinutes(1)));
    }

    [Fact]
    public void TheOneLeftBehindWasTogetherUntilTheOthersJumped()
    {
        var loc = new LocationTracker();
        loc.Note("A", "J1", T0);
        loc.Note("B", "J1", T0);
        loc.Note("A", "J2", T0.AddMinutes(2));

        Assert.Equal(T0.AddMinutes(2), loc.LastTogether("A", "B", T0.AddMinutes(5)));
    }

    [Fact]
    public void TheSameSystemAtDifferentTimesIsNotTogether()
    {
        var loc = new LocationTracker();
        loc.Note("A", "J1", T0);
        loc.Note("A", "J2", T0.AddMinutes(1));
        loc.Note("B", "J1", T0.AddMinutes(3));

        Assert.Null(loc.LastTogether("A", "B", T0.AddMinutes(5)));
    }

    [Fact]
    public void NeverSeenTogetherIsNull()
    {
        var loc = new LocationTracker();
        loc.Note("A", "J1", T0);
        loc.Note("B", "Jita", T0);

        Assert.Null(loc.LastTogether("A", "B", T0.AddMinutes(1)));
        Assert.Null(loc.LastTogether("A", "Nobody", T0.AddMinutes(1)));
    }

    [Fact]
    public void ARepeatedBannerDoesNotStartANewStay()
    {
        var loc = new LocationTracker();
        loc.Note("A", "J1", T0);
        loc.Note("B", "J1", T0.AddSeconds(5));
        loc.Note("A", "J1", T0.AddMinutes(1));     // the same banner read again
        loc.Note("B", "J2", T0.AddMinutes(2));

        Assert.Equal(T0.AddMinutes(2), loc.LastTogether("A", "B", T0.AddMinutes(3)));
    }
}
