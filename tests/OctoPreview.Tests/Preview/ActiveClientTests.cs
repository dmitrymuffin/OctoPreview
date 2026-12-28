using System;
using System.Collections.Generic;
using OctoPreview.Preview;
using Xunit;

namespace OctoPreview.Tests.Preview;

/// <summary>
/// Where the ring belongs, second by second: on the client asked for while the
/// request is fresh, on whatever is really in front once it has gone stale,
/// and never off the clients just because the tool's own window took the front.
/// </summary>
public sealed class ActiveClientTests
{
    private static readonly IntPtr A = new(0x1001), B = new(0x1002), Ours = new(0x2001), Browser = new(0x3001);

    private sealed class Desk
    {
        public IntPtr Front = A;
        public DateTime Now = new(2026, 10, 1, 12, 0, 0);
        public readonly List<bool> Said = new();
        public readonly ActiveClient Ring;

        public Desk()
        {
            Ring = new ActiveClient(() => Front, h => h == A || h == B, h => h == Ours, () => Now);
            Ring.Unanswered += Said.Add;
        }
    }

    [Fact]
    public void ARequestIsBelievedForTwoSecondsThenRealityWins()
    {
        var desk = new Desk();

        Assert.Equal(B, desk.Ring.Asked(B));
        Assert.Equal(B, desk.Ring.Current());

        desk.Now += TimeSpan.FromSeconds(1.9);
        Assert.Equal(B, desk.Ring.Current());

        desk.Now += TimeSpan.FromSeconds(0.2);
        Assert.Equal(A, desk.Ring.Current());
        Assert.Empty(desk.Said);
    }

    [Fact]
    public void ARequestThatLandsIsOverTheMomentItLands()
    {
        var desk = new Desk();
        desk.Ring.Asked(B);

        desk.Front = B;
        Assert.Equal(B, desk.Ring.Current());

        // Nothing is in flight any more: the ring follows the shell again at once.
        desk.Front = A;
        Assert.Equal(A, desk.Ring.Current());
    }

    [Fact]
    public void TheToolsOwnWindowInFrontLeavesTheRingWhereItWas()
    {
        var desk = new Desk();
        Assert.Equal(A, desk.Ring.Current());

        desk.Front = Ours;
        Assert.Equal(A, desk.Ring.Current());

        // A browser in between is not "where they were": it is remembered as nowhere...
        desk.Front = Browser;
        Assert.Equal(Browser, desk.Ring.Current());

        // ...so touching the tool after the browser still points back to the last client.
        desk.Front = Ours;
        Assert.Equal(A, desk.Ring.Current());
    }

    /// <summary>
    /// 02.12, a tester holding the rotation key: a press every 35-55 ms, each switch
    /// landing in about 45. A request overtaken that soon is not one that went
    /// unanswered, and the ring keeps following the hand.
    /// </summary>
    [Fact]
    public void AHeldRotationKeyOvertakingItsOwnSwitchesIsNotDoubted()
    {
        var desk = new Desk();

        for (var press = 0; press < 20; press++)
        {
            var target = press % 2 == 0 ? B : A;
            Assert.Equal(target, desk.Ring.Asked(target));
            desk.Now += TimeSpan.FromMilliseconds(40);
        }

        Assert.Empty(desk.Said);
    }

    [Fact]
    public void TwoUnansweredRequestsHandTheRingBackAndALandingHandsItForward()
    {
        var desk = new Desk();

        Assert.Equal(B, desk.Ring.Asked(B));
        desk.Now += TimeSpan.FromSeconds(0.6);
        Assert.Equal(B, desk.Ring.Asked(B));   // one unanswered: ordinary
        desk.Now += TimeSpan.FromSeconds(0.6);
        Assert.Equal(A, desk.Ring.Asked(B));   // two: the ring shows the front instead
        Assert.Equal(new[] { true }, desk.Said);

        desk.Front = B;
        Assert.Equal(B, desk.Ring.Current());
        Assert.Equal(new[] { true, false }, desk.Said);

        Assert.Equal(A, desk.Ring.Asked(A));
        Assert.Equal(new[] { true, false }, desk.Said);
    }
}
