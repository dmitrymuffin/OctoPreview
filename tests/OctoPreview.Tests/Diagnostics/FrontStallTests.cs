using System.Linq;
using OctoPreview.Diagnostics;
using Xunit;

namespace OctoPreview.Tests.Diagnostics;

/// <summary>The numbers are a tester's, 16.12: 7.5 % and 1.35 cores in front, 0.6 % and 0.57 out of focus and in the window whose frames dropped.</summary>
public sealed class FrontStallTests
{
    private static (int, string, double, double, bool)[] Desk(int front, double gpu, double cores) =>
        new[] { 1, 2 }.Select(pid => (pid, "Fake Pilot " + pid, pid == front ? gpu : 0.1, pid == front ? cores : 0.15, pid == front)).ToArray();

    private static FrontStall Played(int readings = 8)
    {
        var stall = new FrontStall();
        for (var i = 0; i < readings; i++) Assert.Null(stall.Note(Desk(1, 7.5, 1.35)));
        return stall;
    }

    [Fact]
    public void AClientInFrontDrawingLikeOneThatIsNotIsSaidOnceAndSoIsItsReturn()
    {
        var stall = Played();
        Assert.Null(stall.Note(Desk(1, 0.6, 0.57)));
        Assert.Contains("Fake Pilot 1 is in front", stall.Note(Desk(1, 0.6, 0.57)));
        for (var i = 0; i < 40; i++) Assert.Null(stall.Note(Desk(1, 0.6, 0.57)));      // and it does not become its usual
        Assert.Contains("as usual again", stall.Note(Desk(1, 7.1, 1.4)));
    }

    [Fact]
    public void ALoadingScreenIsNot()
    {
        var stall = Played();
        for (var i = 0; i < 5; i++) Assert.Null(stall.Note(Desk(1, 0.8, 1.21)));        // the card idle, the processor busy
    }

    [Fact]
    public void NorIsTheFirstReadingAfterASwitchNorAClientNotYetKnown()
    {
        var stall = Played();
        Assert.Null(stall.Note(Desk(2, 0.5, 0.5)));
        Assert.Null(stall.Note(Desk(1, 0.6, 0.57)));       // partly the other client's two seconds
        Assert.Null(stall.Note(Desk(1, 0.6, 0.57)));
        Assert.NotNull(stall.Note(Desk(1, 0.6, 0.57)));

        for (var i = 0; i < 10; i++) Assert.Null(stall.Note(Desk(2, 0.5, 0.5)));        // always like that: nothing to compare with
    }
}
