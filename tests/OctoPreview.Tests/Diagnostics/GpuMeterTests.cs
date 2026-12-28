using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using OctoPreview.Diagnostics;
using Xunit;
using Xunit.Abstractions;

namespace OctoPreview.Tests.Diagnostics;

/// <summary>The graphics card per process, from Windows' GPU Engine counters.</summary>
public sealed class GpuMeterTests
{
    private readonly ITestOutputHelper _out;
    public GpuMeterTests(ITestOutputHelper output) => _out = output;

    [Theory]
    [InlineData("pid_1234_luid_0x00000000_0x0000D1B5_phys_0_eng_0_engtype_3D", 1234, "3D")]
    [InlineData("pid_88_luid_0x00000000_0x0000D1B5_phys_0_eng_5_engtype_VideoDecode", 88, "VideoDecode")]
    public void AnInstanceNameGivesItsProcessAndEngine(string name, int pid, string type)
    {
        Assert.True(GpuMeter.TryParse(name, out var p, out var t));
        Assert.Equal((pid, type), (p, t));
    }

    [Fact]
    public void ARandomNameIsNotAnInstance()
    {
        Assert.False(GpuMeter.TryParse("_Total", out _, out _));
    }

    /// <summary>On the machine it runs on: it reads, it costs little, and the compositor is in it.</summary>
    [Fact]
    public void ItReadsTheMachineCheaply()
    {
        using var meter = new GpuMeter();
        meter.Sample();
        Thread.Sleep(1000);

        var clock = Stopwatch.StartNew();
        var first = meter.Sample();
        var took = clock.Elapsed.TotalMilliseconds;

        if (meter.Unavailable is { } why) { _out.WriteLine("unavailable: " + why); return; }

        var dwm = Process.GetProcessesByName("dwm").Select(p => p.Id).ToHashSet();
        var dwmGpu = first.Where(kv => dwm.Contains(kv.Key)).Select(kv => kv.Value).DefaultIfEmpty(0).Max();
        _out.WriteLine($"one sample {took:0.0} ms, {first.Count} processes using the GPU, dwm {dwmGpu:0.0}%");

        Assert.True(took < 200, $"{took:0} ms for one sample");
        Assert.All(first.Values, v => Assert.InRange(v, 0, 100));
    }
}
