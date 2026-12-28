using System;
using System.Collections.Generic;
using OctoPreview.Clients;
using Xunit;

namespace OctoPreview.Tests.Clients;

/// <summary>
/// Who gets minimised when only the flown client should stay rendering. Pure, so
/// the rule is pinned without a single real window: the active one stays, a kept
/// pilot stays, an already-minimised one is left alone, everyone else goes down.
/// </summary>
public sealed class InactiveMinimizerTests
{
    private static InactiveMinimizer.Window W(int handle, string character, bool minimised = false) =>
        new(new IntPtr(handle), character, minimised);

    private static ISet<string> Keep(params string[] names) =>
        new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void EveryoneButTheActiveGoesDown()
    {
        var windows = new[] { W(1, "A"), W(2, "B"), W(3, "C") };

        var down = InactiveMinimizer.ToMinimize(new IntPtr(1), windows, Keep());

        Assert.Equal(new[] { new IntPtr(2), new IntPtr(3) }, down);
    }

    [Fact]
    public void AKeptPilotStaysUp()
    {
        var windows = new[] { W(1, "A"), W(2, "Scout"), W(3, "C") };

        var down = InactiveMinimizer.ToMinimize(new IntPtr(1), windows, Keep("scout"));

        Assert.DoesNotContain(new IntPtr(2), down);
        Assert.Contains(new IntPtr(3), down);
    }

    [Fact]
    public void AnAlreadyMinimisedWindowIsLeftAlone()
    {
        var windows = new[] { W(1, "A"), W(2, "B", minimised: true) };

        var down = InactiveMinimizer.ToMinimize(new IntPtr(1), windows, Keep());

        Assert.Empty(down);
    }

    [Fact]
    public void TheActiveIsNeverMinimisedEvenIfNotKept()
    {
        var windows = new[] { W(1, "A"), W(2, "B") };

        var down = InactiveMinimizer.ToMinimize(new IntPtr(2), windows, Keep());

        Assert.DoesNotContain(new IntPtr(2), down);
        Assert.Contains(new IntPtr(1), down);
    }
}
