using System;
using System.Runtime.InteropServices;

namespace OctoPreview.Interop;

/// <summary>
/// Keeps this process off Windows' background slow lane.
///
/// Every preview window is WS_EX_NOACTIVATE and the control panel usually sits
/// behind the game, so from the OS point of view this process essentially never
/// owns the foreground. Windows treats such a process as background work and
/// applies EcoQoS: reduced execution speed and coarsened timers. For a normal
/// background app that is exactly right. For an overlay whose entire job is to
/// repaint the instant the player switches clients, it is the difference between
/// the highlight landing with the click and landing visibly after it.
///
/// Both calls are advisory - they fail harmlessly on older Windows.
/// </summary>
internal static class ProcessTuning
{
    private const int ProcessPowerThrottling = 4;

    private const uint CurrentVersion = 1;
    private const uint ExecutionSpeed = 0x1;
    private const uint IgnoreTimerResolution = 0x4;

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_POWER_THROTTLING_STATE
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessInformation(IntPtr process, int informationClass,
        ref PROCESS_POWER_THROTTLING_STATE information, uint size);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("winmm.dll", EntryPoint = "timeBeginPeriod")]
    private static extern uint TimeBeginPeriod(uint period);

    public static bool ThrottlingDisabled { get; private set; }
    public static bool TimerResolutionRaised { get; private set; }

    public static void Apply()
    {
        // Escape hatch for measuring what the tuning is actually worth.
        if (Environment.GetEnvironmentVariable("OCTOPREVIEW_NOTUNE") is not null) return;

        try
        {
            // ControlMask says which policies we are deciding; StateMask 0 turns
            // them off. So: we control execution speed, and we want it not throttled.
            var state = new PROCESS_POWER_THROTTLING_STATE
            {
                Version = CurrentVersion,
                ControlMask = ExecutionSpeed | IgnoreTimerResolution,
                StateMask = 0,
            };

            ThrottlingDisabled = SetProcessInformation(
                GetCurrentProcess(),
                ProcessPowerThrottling,
                ref state,
                (uint)Marshal.SizeOf<PROCESS_POWER_THROTTLING_STATE>());
        }
        catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); ThrottlingDisabled = false; }

        try
        {
            // Ask for 1ms scheduling. Since Windows 10 2004 this affects only the
            // calling process, so it is not the system-wide hammer it once was.
            TimerResolutionRaised = TimeBeginPeriod(1) == 0;
        }
        catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); TimerResolutionRaised = false; }
    }
}
