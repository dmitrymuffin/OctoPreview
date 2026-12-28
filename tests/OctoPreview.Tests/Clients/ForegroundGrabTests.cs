using System;
using OctoPreview.Clients;
using Xunit;

namespace OctoPreview.Tests.Clients;

/// <summary>
/// The two cases where the plain foreground call is known in advance to be
/// honoured: no foreground window at all - which a fast rotation on a loaded
/// machine can leave the desktop in - and a front that is already ours. Only
/// then is it made. Over another program's window it is refused, and a refusal
/// is a pink taskbar button (owner, 10.12), so the press borrows the right first.
/// </summary>
public sealed class ForegroundGrabTests
{
    [Fact]
    public void NoForegroundMeansWeMayGrabItDirectly()
    {
        Assert.True(WindowSwitcher.MayGrabForeground(IntPtr.Zero, owner: 4321));
    }

    [Fact]
    public void OurOwnForegroundMeansWeMayGrabItDirectly()
    {
        Assert.True(WindowSwitcher.MayGrabForeground(new IntPtr(0x1234), (uint)Environment.ProcessId));
    }

    [Fact]
    public void AnotherProcessesForegroundIsLeftToTheLaterStages()
    {
        var notUs = (uint)(Environment.ProcessId ^ 0x5555);
        Assert.False(WindowSwitcher.MayGrabForeground(new IntPtr(0x1234), notUs));
    }

    [Theory]
    [InlineData(false, false, false)]  // a live client in front: nothing is asked without the right
    [InlineData(true,  false, true)]   // ours or nobody's
    [InlineData(false, true,  true)]   // frozen: its queue may not be lent, so the shell is asked as well
    public void TheShellIsAskedOnlyWhereItDoesNotAnswerWithAFlash(bool ours, bool frontHung, bool asks)
    {
        Assert.Equal(asks, WindowSwitcher.AsksShell(ours, frontHung));
    }
}
