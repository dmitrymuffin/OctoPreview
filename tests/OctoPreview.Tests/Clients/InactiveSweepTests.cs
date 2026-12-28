using System;
using System.Collections.Generic;
using System.Linq;
using OctoPreview.Clients;
using OctoPreview.Config;
using OctoPreview.Interop;
using Xunit;

namespace OctoPreview.Tests.Clients;

/// <summary>
/// 16.12, a tester's build 160 with "minimise inactive" on: the beat after one
/// switch ended 14 ms into the next, and the client being brought forward was
/// minimised with the rest - in front for two seconds with nothing to see.
/// </summary>
public sealed class InactiveSweepTests
{
    private static readonly IntPtr A = new(0xA1), B = new(0xB1), C = new(0xC1);

    private sealed class Desk
    {
        public IntPtr Front = A;
        public bool Switching;
        public readonly HashSet<IntPtr> Answering = new();
        public readonly List<IntPtr> Down = new();
        public readonly InactiveSweep Sweep;

        public Desk()
        {
            var config = new AppConfig { MinimizeInactive = true };
            var tracker = new ClientTracker(config)
            {
                Source = () => new[] { A, B, C }.Select((h, i) => new WindowInfo
                {
                    Handle = h, ProcessId = (uint)(i + 1), Title = "EVE - Fake Pilot " + i, Character = "Fake Pilot " + i, StartedAt = DateTime.Now,
                }).ToList(),
                HealthSource = _ => ClientHealth.Ok,
                ConnectionSource = () => new HashSet<uint>(),
            };
            tracker.Refresh();
            Sweep = new InactiveSweep(config, tracker)
            {
                Front = () => Front,
                SwitchUnderWay = () => Switching,
                StillAnswering = Answering.Contains,
                Minimise = Down.Add,
            };
        }
    }

    [Fact]
    public void NothingGoesDownWhileASwitchIsUnderWay()
    {
        Sta.Run(() =>
        {
            var desk = new Desk { Switching = true };          // B asked for, A still in front
            desk.Sweep.SweepNow();
            Assert.Empty(desk.Down);
            Assert.True(desk.Sweep.Waiting);                   // put off, not dropped

            (desk.Switching, desk.Front) = (false, B);
            desk.Sweep.SweepNow();
            Assert.Equal(new[] { A, C }, desk.Down);
            Assert.False(desk.Sweep.Waiting);
        });
    }

    [Fact]
    public void AClientStillAnsweringASwitchIsLeftUntilItHas()
    {
        Sta.Run(() =>
        {
            var desk = new Desk();
            desk.Answering.Add(B);
            desk.Sweep.SweepNow();
            Assert.Equal(new[] { C }, desk.Down);
            Assert.True(desk.Sweep.Waiting);

            desk.Down.Clear();
            desk.Answering.Clear();
            desk.Sweep.SweepNow();
            Assert.Contains(B, desk.Down);
            Assert.False(desk.Sweep.Waiting);
        });
    }

    [Fact]
    public void AClientThatNeverAnswersIsNotWaitedForForever()
    {
        Sta.Run(() =>
        {
            var desk = new Desk();
            desk.Answering.Add(B);
            for (var i = 0; i <= InactiveSweep.MaxWaits; i++) desk.Sweep.SweepNow();
            Assert.False(desk.Sweep.Waiting);
            Assert.DoesNotContain(B, desk.Down);

            desk.Sweep.Schedule();                             // the next change of the front starts over
            Assert.True(desk.Sweep.Waiting);
        });
    }

    [Theory]
    [InlineData(true, false, false, NativeMethods.SW_RESTORE)]
    [InlineData(false, true, false, NativeMethods.SW_RESTORE)]          // asked to go down, not down yet: the press comes back to it
    [InlineData(false, true, true, NativeMethods.SW_SHOWMAXIMIZED)]     // and a maximised one stays maximised
    [InlineData(false, false, false, null)]
    [InlineData(false, false, true, null)]
    public void AWindowOnItsWayDownIsAskedBackToo(bool minimised, bool goingDown, bool maximised, int? command) =>
        Assert.Equal(command, WindowSwitcher.RestoreWith(minimised, goingDown, maximised));
}
