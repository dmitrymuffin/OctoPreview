using System.Windows.Input;
using OctoPreview.Input;
using Xunit;

namespace OctoPreview.Tests.Input;

/// <summary>
/// A worn thumb button presses twice (owner 13.12: 34 ms apart, and the roll
/// stepped over a pilot; 23.12: the echo comes as the button is let go, 14-26 ms
/// after the release). The second is the first again.
/// </summary>
public sealed class ButtonBounceTests
{
    private const MouseButton Thumb = MouseButton.XButton1;

    [Fact]
    public void APressRightAfterATakenOneIsItsEcho()
    {
        var bounce = new ButtonBounce();
        Assert.False(bounce.Of(Thumb, 1000, 1000).Echo);             // the first press is its own
        bounce.Took(Thumb, 1000);

        Assert.True(bounce.Of(Thumb, 1034, 1034).Echo);              // what the log had
        Assert.Equal(34, bounce.Of(Thumb, 1034, 1034).SincePress);
        Assert.True(bounce.Of(Thumb, 1047, 1047).Echo);
        Assert.False(bounce.Of(Thumb, 1070, 1070).Echo);             // as fast as a hand clicks
        Assert.False(bounce.Of(Thumb, 1415, 1415).Echo);             // the roll's usual step
    }

    [Theory]
    // What the owner's button did on 23.12: held, let go, closed again by itself.
    // The system's clock reads in steps of 15.6 ms; ours reads what happened.
    //          held  echo after release
    [InlineData(40, 18)]
    [InlineData(43, 14)]
    [InlineData(19, 26)]
    [InlineData(31, 19)]
    [InlineData(95, 20)]   // the same switch after a long hold: 115 ms from press to press
    public void APressRightAfterTheReleaseIsAnEcho(int held, int after)
    {
        var bounce = new ButtonBounce();
        bounce.Took(Thumb, Coarse(1000));
        bounce.Released(Thumb, Coarse(1000 + held), 1000 + held);

        var echo = bounce.Of(Thumb, Coarse(1000 + held + after), 1000 + held + after);
        Assert.True(echo.Echo);
        Assert.Equal(after, echo.SinceRelease);
    }

    [Theory]
    // The owner rolling as fast as he can, the same evening: none of these is an echo.
    //          held  pressed again after release
    [InlineData(103, 34)]
    [InlineData(92, 38)]
    [InlineData(30, 50)]   // 80 ms from press to press, the fastest pair of the evening
    [InlineData(28, 84)]
    [InlineData(81, 70)]
    public void AFastHandIsNotAnEcho(int held, int after)
    {
        var bounce = new ButtonBounce();
        bounce.Took(Thumb, Coarse(1000));
        bounce.Released(Thumb, Coarse(1000 + held), 1000 + held);

        Assert.False(bounce.Of(Thumb, Coarse(1000 + held + after), 1000 + held + after).Echo);
    }

    [Fact]
    public void TwoEventsThatWaitedTogetherAreNotAnEcho()
    {
        // The program was busy for a moment and was told of the release and of
        // the next press at once: 2 ms apart by our clock. The system stamped
        // them three of its steps apart - over 31 ms - and that is believed.
        var bounce = new ButtonBounce();
        bounce.Took(Thumb, 1000);
        bounce.Released(Thumb, 1094, 1160);

        var press = bounce.Of(Thumb, 1141, 1162);
        Assert.False(press.Echo);
        Assert.Equal(2, press.SinceRelease);
    }

    [Fact]
    public void ASwitchThatChattersOnIsStillOnePress()
    {
        var bounce = new ButtonBounce();
        bounce.Took(Thumb, 1000);
        bounce.Released(Thumb, 1094, 1090);

        Assert.True(bounce.Of(Thumb, 1109, 1105).Echo);              // closed again
        bounce.Released(Thumb, 1125, 1121);                          // ...opened
        Assert.True(bounce.Of(Thumb, 1141, 1139).Echo);              // ...and closed once more, 139 ms after the press

        bounce.Released(Thumb, 1156, 1160);
        Assert.False(bounce.Of(Thumb, 1203, 1205).Echo);             // a press of its own
    }

    [Fact]
    public void ATakenPressForgetsTheReleaseBeforeIt()
    {
        // The release of the press before last says nothing about the next press.
        var bounce = new ButtonBounce();
        bounce.Took(Thumb, 1000);
        bounce.Released(Thumb, 1094, 1090);
        bounce.Took(Thumb, 1500);

        var press = bounce.Of(Thumb, 2000, 2000);
        Assert.Null(press.SinceRelease);
        Assert.False(press.Echo);
    }

    [Fact]
    public void AnotherButtonIsNotAnEcho()
    {
        var bounce = new ButtonBounce();
        bounce.Took(Thumb, 1000);
        bounce.Released(Thumb, 1031, 1030);
        Assert.False(bounce.Of(MouseButton.XButton2, 1040, 1040).Echo);   // next, then back at once: two buttons
    }

    [Fact]
    public void AnEchoDoesNotStretchTheWait()
    {
        // The echo is not "taken": a button chattering on does not hold real presses off for ever.
        var bounce = new ButtonBounce();
        bounce.Took(Thumb, 1000);
        Assert.True(bounce.Of(Thumb, 1040, 1040).Echo);
        Assert.False(bounce.Of(Thumb, 1080, 1080).Echo);
    }

    [Fact]
    public void TheSystemsClockWrappingIsStillAShortGap()
    {
        var bounce = new ButtonBounce();
        bounce.Took(Thumb, uint.MaxValue - 10);
        Assert.Equal(30, bounce.Of(Thumb, 19, 5000).SincePress);
        Assert.True(bounce.Of(Thumb, 19, 5000).Echo);

    }

    [Fact]
    public void TheReleaseIsReadAcrossTheWrapToo()
    {
        var bounce = new ButtonBounce();
        bounce.Took(Thumb, uint.MaxValue - 100);
        bounce.Released(Thumb, uint.MaxValue - 3, 4990);

        var press = bounce.Of(Thumb, 12, 5008);                      // 16 by the system's clock, 113 after the press
        Assert.Equal(113, press.SincePress);
        Assert.True(press.Echo);
    }

    [Fact]
    public void TheEchoTheOldRuleLetThrough()
    {
        // 23.12, 19:44:26: held 40 ms, closed again 18 ms after the release.
        // From press to press 58 ms - and 62 by the system's clock, past the 60.
        var bounce = new ButtonBounce();
        bounce.Took(Thumb, 1000);
        bounce.Released(Thumb, 1031, 1040);

        var press = bounce.Of(Thumb, 1062, 1058);
        Assert.Equal(62, press.SincePress);
        Assert.Equal(18, press.SinceRelease);
        Assert.True(press.Echo);
    }

    [Fact]
    public void WhatTheLogSays()
    {
        var bounce = new ButtonBounce();
        Assert.Equal("no press before it", bounce.Of(Thumb, 1000, 1000).Said);

        bounce.Took(Thumb, 1000);
        Assert.Equal("62 ms after its last press", bounce.Of(Thumb, 1062, 1058).Said);

        bounce.Released(Thumb, 1031, 1040);
        Assert.Equal("62 ms after its last press, 18 ms after its release", bounce.Of(Thumb, 1062, 1058).Said);
    }

    /// <summary>A moment as the system's clock stamps it: in whole steps of 15.6 ms.</summary>
    private static uint Coarse(int ms) => (uint)((int)(ms / 15.625) * 15.625);
}
