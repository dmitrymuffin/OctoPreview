using System;
using OctoPreview.Diagnostics;
using Xunit;

namespace OctoPreview.Tests.Diagnostics;

/// <summary>
/// The report exists to answer questions about a tester's desk that nobody
/// thinks to ask until a bug arrives, so this is about what it must always
/// contain rather than about any one machine's numbers.
/// </summary>
public sealed class SystemReportTests
{
    [Fact]
    public void TheReportDescribesTheToolTheMachineAndTheScreens()
    {
        var text = SystemReport.Compose();

        Assert.Contains("tool", text);
        Assert.Contains("elevated", text);
        Assert.Contains("machine", text);
        Assert.Contains("cores", text);
        Assert.Contains("screens", text);
        Assert.Contains("clients", text);

        // Every screen is written with its own scale. A machine where the
        // per-monitor call failed would say "scale ?", and that is worth
        // failing on: knowing what the tester was looking at is the point.
        Assert.DoesNotContain("scale ?", text);

        // The memory line only appears if the kernel call worked.
        Assert.Contains("GB total", text);
    }

    [Fact]
    public void AWindowThatIsGoneIsSaidToBeGoneRatherThanThrowing()
    {
        Assert.Equal("none", WindowFacts.Describe(IntPtr.Zero));
        Assert.EndsWith("gone", WindowFacts.Describe(new IntPtr(0x7FFFFFF0)));
    }

    [Fact]
    public void OnlyTheGamesOwnWindowsAreQuotedByTitle()
    {
        // The window in front of a failed switch can be anything the player had
        // open, and a browser's title is the name of a tab. The trace is sent to
        // us by hand, so what it may contain is a privacy question, not a
        // formatting one: process name yes, title no.
        var shell = OctoPreview.Interop.NativeMethods.GetShellWindow();
        var described = WindowFacts.Describe(shell);

        Assert.DoesNotContain("\"", described);
        Assert.Contains("pid=", described);
    }
}
