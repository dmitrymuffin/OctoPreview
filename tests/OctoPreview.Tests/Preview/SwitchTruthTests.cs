using System;
using OctoPreview.Clients;
using OctoPreview.Config;
using OctoPreview.Preview;
using Xunit;

namespace OctoPreview.Tests.Preview;

/// <summary>
/// The ring shows where the player is, and for two seconds after a press it
/// shows where they asked to be - which keeps it in step with a fast hand.
///
/// A tester with ten clients found the cost of that: seven of them would not
/// come forward for eight minutes, every press renewed the grace, and the ring
/// walked the whole rotation over and over while the screen never changed. The
/// tool was showing its own intentions back as facts. Two unanswered requests
/// in a row now hand the ring back to reality, and say so.
/// </summary>
public sealed class SwitchTruthTests
{
    private static readonly IntPtr Stuck  = new(0x8056E);
    private static readonly IntPtr Wanted = new(0x30AA8);

    private static DateTime _now = new(2026, 12, 2, 12, 0, 0, DateTimeKind.Utc);

    private static (PreviewManager Previews, Action<IntPtr> SetForeground) Fixture()
    {
        var foreground = Stuck;
        var previews = new PreviewManager(new AppConfig(), new ClientTracker())
        {
            ForegroundSource = () => foreground,
            ClockSource = () => _now,
        };

        return (previews, h => foreground = h);
    }

    /// <summary>A press a little later: one overtaken within half a second says nothing (a tester, 02.12).</summary>
    private static void Press(PreviewManager previews)
    {
        _now += TimeSpan.FromSeconds(0.6);
        previews.NoteSwitchIntent(Wanted);
    }

    [Fact]
    public void TwoUnansweredRequestsHandTheRingBackToReality()
    {
        var (previews, _) = Fixture();
        var said = new System.Collections.Generic.List<bool>();
        previews.SwitchesUnanswered += said.Add;

        // Nothing is known yet on the first press: there is no earlier request
        // to have been answered or ignored.
        Press(previews);
        Assert.Empty(said);

        // The second press finds the first one unanswered, which is ordinary -
        // the shell is often a beat behind and the ring may run ahead.
        Press(previews);
        Assert.Empty(said);

        // The third finds the second unanswered too, and that is not ordinary.
        Press(previews);

        Assert.Equal(new[] { true }, said);
    }

    [Fact]
    public void ASwitchThatLandsIsBelievedAgain()
    {
        var (previews, setForeground) = Fixture();
        var said = new System.Collections.Generic.List<bool>();
        previews.SwitchesUnanswered += said.Add;

        Press(previews);
        Press(previews);
        Press(previews);
        Assert.Equal(new[] { true }, said);

        // The client comes back to life and the next press arrives where it was
        // aimed; the ring goes back to following the hand.
        setForeground(Wanted);
        Press(previews);

        Assert.Equal(new[] { true, false }, said);
    }
}
