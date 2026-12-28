using System;
using OctoPreview.Clients;
using Xunit;

namespace OctoPreview.Tests.Clients;

/// <summary>
/// "In EVE" decides whether the previews stand down and whether the keyboard
/// hotkeys are held. An empty front is the middle of a switch, not a departure:
/// read as one, it blinked every preview and handed Tab back to the system for
/// good on a tester's desk.
/// </summary>
public sealed class ForegroundStateTests
{
    private static readonly IntPtr Client = new(0x1111);
    private static readonly IntPtr Browser = new(0x2222);

    [Fact]
    public void AnEmptyFrontRepeatsTheLastAnswer()
    {
        Assert.True(ForegroundState.Decide(IntPtr.Zero, false, new[] { Client }, last: true));
        Assert.False(ForegroundState.Decide(IntPtr.Zero, false, new[] { Client }, last: false));
    }

    [Fact]
    public void AClientInFrontIsInEve()
    {
        Assert.True(ForegroundState.Decide(Client, false, new[] { Client }, last: false));
    }

    [Fact]
    public void OurOwnWindowInFrontIsInEve()
    {
        Assert.True(ForegroundState.Decide(Browser, true, new[] { Client }, last: false));
    }

    [Fact]
    public void AnotherWindowInFrontIsNot()
    {
        Assert.False(ForegroundState.Decide(Browser, false, new[] { Client }, last: true));
    }

    private static readonly IntPtr Ghost = new(0x3333);

    private static IntPtr HungBehind(IntPtr window) => window == Ghost ? Client : IntPtr.Zero;

    /// <summary>
    /// A client frozen for five seconds - a long session change - is covered
    /// by Windows with a "Ghost" window of another process, and the ghost holds
    /// the front. Read raw, the player had "left EVE": hotkeys handed back,
    /// previews stood down, nothing left to switch away with.
    /// </summary>
    [Fact]
    public void AGhostInFrontIsTheFrozenClientItCovers()
    {
        var front = ForegroundState.Unghost(Ghost, HungBehind);

        Assert.Equal(Client, front);
        Assert.True(ForegroundState.Decide(front, false, new[] { Client }, last: false));
    }

    [Fact]
    public void AnyOtherFrontIsReadAsItIs()
    {
        Assert.Equal(Browser, ForegroundState.Unghost(Browser, HungBehind));
        Assert.Equal(IntPtr.Zero, ForegroundState.Unghost(IntPtr.Zero, _ => Client));
    }

    /// <summary>
    /// BringWindowToTop waits on the client it raises - for a client loading a
    /// grid, the whole load - and the switcher called it attached to the front's
    /// input queue, before asking for the front, and in the full form with the
    /// system's lock timeout at zero. A frozen client is not raised; the raw
    /// call is not made from the switcher at all, only through the guard.
    /// </summary>
    [Fact]
    public void TheSwitcherNeverWaitsOnAFrozenWindowItRaises()
    {
        var root = AppContext.BaseDirectory;
        var dir = new System.IO.DirectoryInfo(root);
        while (dir is not null && !System.IO.Directory.Exists(System.IO.Path.Combine(dir.FullName, "src"))) dir = dir.Parent;
        Assert.NotNull(dir);

        var source = System.IO.File.ReadAllText(System.IO.Path.Combine(dir!.FullName, "src", "OctoPreview", "Clients", "WindowSwitcher.cs"));
        var calls = System.Text.RegularExpressions.Regex.Matches(source, @"^(?!\s*//).*\bBringWindowToTop\s*\(",
            System.Text.RegularExpressions.RegexOptions.Multiline);

        Assert.Empty(calls);
        Assert.Contains("BringWindowToTopUnlessHung(", source);
    }
}
