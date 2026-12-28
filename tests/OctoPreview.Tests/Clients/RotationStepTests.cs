using System;
using System.Collections.Generic;
using OctoPreview.Clients;
using Xunit;

namespace OctoPreview.Tests.Clients;

/// <summary>
/// One step through a rotation, with the foreground window and the clock handed
/// in rather than asked for.
///
/// The bug these exist to keep dead: under a fast hand every press but the
/// first went to the same window, because Windows had not moved the foreground
/// yet and the step was counted from where the player still was. On six clients
/// that read as a window skipped and the tool freezing.
/// </summary>
public sealed class RotationStepTests
{
    private static EveClient Client(int n) =>
        new() { Handle = new IntPtr(1000 + n), ProcessId = (uint)n, Character = "P" + n };

    private sealed class Rotation
    {
        public readonly List<(string Key, EveClient Client)> Live = new()
        {
            ("A", Client(1)), ("B", Client(2)), ("C", Client(3)),
        };

        private GroupService.Sent? _last;

        public void Forget() => _last = null;

        public string? Press(int direction, IntPtr foreground, DateTime now)
        {
            return GroupService.Step(Live, direction, ref _last, foreground, now)?.Character;
        }
    }

    private static readonly DateTime T0 = new(2026, 9, 3, 12, 0, 0);

    [Fact]
    public void EveryPressMovesExactlyOneStepWhileTheSwitchIsStillInFlight()
    {
        var r = new Rotation();
        var stuck = r.Live[0].Client.Handle;            // the OS has not caught up yet

        Assert.Equal("P2", r.Press(1, stuck, T0));
        Assert.Equal("P3", r.Press(1, stuck, T0.AddMilliseconds(120)));
        Assert.Equal("P1", r.Press(1, stuck, T0.AddMilliseconds(240)));
        Assert.Equal("P2", r.Press(1, stuck, T0.AddMilliseconds(360)));
    }

    [Fact]
    public void OnceTheFlightWindowHasPassedTheForegroundIsTheTruth()
    {
        var r = new Rotation();
        r.Press(1, r.Live[0].Client.Handle, T0);

        // The player clicked C themselves and waited: the rotation continues
        // from there, not from where it last sent them.
        Assert.Equal("P1", r.Press(1, r.Live[2].Client.Handle, T0.AddSeconds(5)));
    }

    [Fact]
    public void AForegroundOutsideTheRotationContinuesFromWhereItLastSent()
    {
        var r = new Rotation();
        Assert.Equal("P2", r.Press(1, r.Live[0].Client.Handle, T0));
        Assert.Equal("P3", r.Press(1, r.Live[1].Client.Handle, T0.AddSeconds(5)));

        // A browser, or a dialog. Nothing in this rotation is in front, so the
        // rotation's own memory is all there is to step from.
        Assert.Equal("P1", r.Press(1, new IntPtr(1), T0.AddSeconds(10)));
    }

    [Fact]
    public void BackwardsStepsBackwardsAndWrapsTheSameWay()
    {
        var r = new Rotation();
        Assert.Equal("P1", r.Press(-1, r.Live[1].Client.Handle, T0));
        Assert.Equal("P3", r.Press(-1, r.Live[1].Client.Handle, T0.AddMilliseconds(100)));
    }

    [Fact]
    public void WithNoMemoryAndNothingInFrontItStartsAtTheEnd()
    {
        var r = new Rotation();
        Assert.Equal("P1", r.Press(1, new IntPtr(1), T0));

        r.Forget();
        Assert.Equal("P3", r.Press(-1, new IntPtr(1), T0));
    }
}
