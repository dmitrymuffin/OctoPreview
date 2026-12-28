using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Principal;
using OctoPreview.Interop;

namespace OctoPreview.Diagnostics;

/// <summary>
/// Whether this tool has the right to switch the clients that are running.
///
/// Windows will not let a process at one integrity level take the foreground
/// from a window at a higher one, and it refuses in silence - the frame does not
/// move and no error is raised. A tester's ISBoxer rig launched its clients at
/// high integrity while the tool ran at medium, so every hotkey switch to those
/// clients did nothing, while the launcher's own clients (medium, like the tool)
/// switched fine and a mouse click switched all of them (the click makes the
/// tool the foreground, which is its own permission).
///
/// Running the tool elevated raises it to high and the gap closes. This is the
/// one place that knows both halves - are we elevated, and is anything above us -
/// so the report and the status line say the same thing.
/// </summary>
public static class Elevation
{
    /// <summary>
    /// True when the tool itself runs elevated. Computed once: a process does not
    /// change its own token mid-run.
    /// </summary>
    public static bool ToolElevated { get; } = ComputeElevated();

    private static bool ComputeElevated()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); return false; }
    }

    /// <summary>The integrity words that sit above a medium, non-elevated tool.</summary>
    private static bool IsAbove(string integrity) =>
        integrity is "high" or "system" or "denied";

    /// <summary>
    /// The decision, in the pure form a test can drive: a non-elevated tool is
    /// blocked exactly when at least one client runs above it. An elevated tool is
    /// never blocked this way, whatever the clients are.
    /// </summary>
    public static bool Blocks(bool toolElevated, IEnumerable<string> clientIntegrities) =>
        !toolElevated && clientIntegrities.Any(IsAbove);

    /// <summary>How many of these windows run above the tool's integrity.</summary>
    public static int ClientsAbove(IEnumerable<IntPtr> handles)
    {
        var above = 0;
        foreach (var handle in handles)
            if (IsAbove(IntegrityOf(handle))) above++;
        return above;
    }

    /// <summary>
    /// Whether this one window outranks the tool - the mark a tile and a row wear
    /// to say a hotkey will pass it by. False whenever the tool is elevated, since
    /// then nothing is above it. Read per tile as previews are built, so the
    /// integrity is remembered per process (it never changes while the process
    /// lives) rather than a token opened on every frame.
    /// </summary>
    public static bool Outranks(IntPtr handle) =>
        !ToolElevated && IsAbove(IntegrityOf(handle));

    private static readonly object Gate = new();
    private static readonly Dictionary<uint, (string Level, long At)> ByPid = new();

    /// <summary>
    /// How long an answer is believed. The level never changes while a process
    /// lives, but Windows hands its number to the next one: kept for good, a
    /// client could wear the lock of a program long gone, or lose its own.
    /// </summary>
    private const long BelievedMs = 30_000;

    private static string IntegrityOf(IntPtr handle)
    {
        NativeMethods.GetWindowThreadProcessId(handle, out var pid);
        if (pid == 0) return "?";

        lock (Gate)
        {
            var now = Environment.TickCount64;
            if (ByPid.TryGetValue(pid, out var cached) && now - cached.At < BelievedMs) return cached.Level;
            if (ByPid.Count > 256) ByPid.Clear();
            var level = WindowFacts.IntegrityOf(pid);
            ByPid[pid] = (level, now);
            return level;
        }
    }

    /// <summary>
    /// True when a stuck switch is explained by integrity: the tool is not
    /// elevated and at least one live client is above it. Reads a token per
    /// window, so it is called on the rare stuck signal, not on every refresh.
    /// </summary>
    public static bool SwitchingBlocked(IEnumerable<IntPtr> handles) =>
        Blocks(ToolElevated, handles.Select(IntegrityOf));
}
