using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using OctoPreview.Interop;

namespace OctoPreview.Diagnostics;

/// <summary>
/// Measures how fast this process is actually producing frames, from the inside.
///
/// Screen capture cannot answer this: CopyFromScreen reads a GDI copy of the
/// desktop, not the compositor's live output, and on a loaded desktop it lags by
/// enough to swamp what is being measured. CompositionTarget.Rendering fires once
/// per frame that WPF actually composes, so the interval between firings is this
/// app's real frame time - 16ms when it is keeping up, far more when Windows has
/// put it in the background slow lane.
///
/// Enabled with the OCTOPREVIEW_PROBE environment variable; otherwise it does
/// nothing at all.
/// </summary>
public sealed class RenderProbe
{
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly string _path;

    private double _lastFrameAt;
    private double _windowStartedAt;
    private int _frames;
    private double _worstGap;

    /// <summary>
    /// Starts a probe if the environment asks for one. The subscription is what
    /// keeps it alive: it lasts as long as the process does.
    /// </summary>
    public static void StartIfRequested()
    {
        if (Environment.GetEnvironmentVariable("OCTOPREVIEW_PROBE") is null) return;

        var probe = new RenderProbe();
        CompositionTarget.Rendering += probe.OnFrame;
    }

    /// <summary>Where the probe writes, whether or not one is running.</summary>
    public static string LogPath => Path.Combine(Storage.Folder, "render-probe.log");

    private RenderProbe()
    {
        _path = LogPath;

        try
        {
            var dir = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            File.WriteAllText(_path,
                $"throttling disabled: {ProcessTuning.ThrottlingDisabled}, " +
                $"1ms timer: {ProcessTuning.TimerResolutionRaised}{Environment.NewLine}" +
                $"{"foreground",-12}{"frames/s",10}{"worst gap ms",14}{"heap MB",10}{"gen2",6}{"private MB",12}{Environment.NewLine}");
        }
        catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); }
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = _clock.Elapsed.TotalMilliseconds;

        if (_lastFrameAt > 0)
        {
            var gap = now - _lastFrameAt;
            if (gap > _worstGap) _worstGap = gap;
        }
        _lastFrameAt = now;
        _frames++;

        if (now - _windowStartedAt < 2000) return;

        var seconds = (now - _windowStartedAt) / 1000.0;
        var fps = _frames / seconds;

        var foreground = NativeMethods.GetForegroundWindow();
        NativeMethods.GetWindowThreadProcessId(foreground, out var pid);
        var mine = pid == (uint)Environment.ProcessId;

        try
        {
            // Memory beside the frame rate: the two questions a tester's report
            // raises are "does it stutter the game" and "why is it that big",
            // and the answer to the second is which of these three numbers grew.
            // Heap is what the managed code is holding; private minus heap is the
            // runtime, WPF and DWM; gen2 ticking up with a flat heap is churn.
            var heap = GC.GetTotalMemory(false) / 1048576.0;
            double priv;
            using (var self = Process.GetCurrentProcess()) priv = self.PrivateMemorySize64 / 1048576.0;

            File.AppendAllText(_path,
                $"{(mine ? "ours" : "elsewhere"),-12}{fps,10:F1}{_worstGap,14:F0}" +
                $"{heap,10:F0}{GC.CollectionCount(2),6}{priv,12:F0}{Environment.NewLine}");
        }
        catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); }

        _windowStartedAt = now;
        _frames = 0;
        _worstGap = 0;
    }
}
