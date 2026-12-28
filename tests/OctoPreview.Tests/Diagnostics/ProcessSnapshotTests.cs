using System;
using System.Diagnostics;
using System.Linq;
using OctoPreview.Diagnostics;
using Xunit;
using Xunit.Abstractions;

namespace OctoPreview.Tests.Diagnostics;

/// <summary>
/// The kernel's process list, read by offset. This process is read both ways -
/// from the list and from .NET - so a field read from the wrong place shows up
/// here, not as a strange number on a tester's status line.
/// </summary>
public sealed class ProcessSnapshotTests
{
    private readonly ITestOutputHelper _out;
    public ProcessSnapshotTests(ITestOutputHelper output) => _out = output;

    [Fact]
    public void ThisProcessReadsTheSameBothWays()
    {
        using var self = Process.GetCurrentProcess();
        self.Refresh();
        var list = ProcessSnapshot.Take();
        self.Refresh();

        Assert.True(list.Count > 20, $"only {list.Count} processes");
        var me = Assert.Single(list, e => e.Pid == self.Id);

        _out.WriteLine($"name {me.Name}, session {me.Session}, cpu {me.CpuTicks / 10_000} ms, " +
                       $"private ws {me.PrivateWorkingSet >> 20} MB, ws {me.WorkingSet >> 20} MB, commit {me.Commit >> 20} MB; " +
                       $".NET: cpu {self.TotalProcessorTime.TotalMilliseconds:0} ms, ws {self.WorkingSet64 >> 20} MB, private {self.PrivateMemorySize64 >> 20} MB");

        Assert.Equal(self.ProcessName + ".exe", me.Name, ignoreCase: true);
        Assert.Equal(self.SessionId, me.Session);

        // Read a moment apart, so close rather than equal.
        Assert.InRange(me.CpuTicks / 10_000.0, self.TotalProcessorTime.TotalMilliseconds - 2000, self.TotalProcessorTime.TotalMilliseconds + 50);
        Assert.InRange(me.WorkingSet, self.WorkingSet64 * 0.8, self.WorkingSet64 * 1.25);
        Assert.InRange(me.Commit, self.PrivateMemorySize64 * 0.8, self.PrivateMemorySize64 * 1.25);

        // Task Manager's figure: private, resident - never more than either.
        Assert.InRange(me.PrivateWorkingSet, 1L << 20, Math.Min(me.WorkingSet, me.Commit) + (16L << 20));
    }

    [Fact]
    public void TheCompositorIsInTheListThoughItCannotBeOpened()
    {
        using var self = Process.GetCurrentProcess();
        var dwm = ProcessSnapshot.Take().Where(e => e.Name.Equals("dwm.exe", StringComparison.OrdinalIgnoreCase)).ToList();

        Assert.Contains(dwm, e => e.Session == self.SessionId);
        Assert.All(dwm, e => Assert.True(e.CpuTicks > 0 && e.PrivateWorkingSet > 0, $"dwm {e.Pid}: {e}"));
    }
}
