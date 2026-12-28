using System;
using System.Collections.Generic;
using System.Diagnostics;
using OctoPreview.Interop;

namespace OctoPreview.Clients;

/// <summary>
/// Finds running EVE client windows, and nothing else.
///
/// The process name is the primary filter - every EVE client runs as exefile.exe.
/// The structural checks around it exist to drop the things a client process can
/// also own: modal dialogs, hidden helper windows, and the pre-login window that
/// has no character behind it yet.
///
/// This only reads window metadata the shell already publishes. No process is
/// opened, no memory is read.
/// </summary>
public static class WindowEnumerator
{
    public const string EveProcessName = "exefile";

    /// <summary>Titles an EVE process shows before a character is logged in.</summary>
    private static readonly string[] PreLoginTitles = { "EVE", "EVE Launcher" };

    // Resolving a process name opens a handle, and the window list is walked once a
    // second. Rebuilding the map every pass put a measurable hitch on the UI thread,
    // so it is kept across calls with a short expiry - long enough to matter, short
    // enough that a recycled process id cannot linger.
    private readonly record struct ProcessFacts(string Name, DateTime StartedAt, DateTime Resolved);

    private static readonly Dictionary<uint, ProcessFacts> ProcessCache = new();
    private static readonly TimeSpan ProcessCacheLifetime = TimeSpan.FromSeconds(20);

    /// <summary>
    /// Process name and start time together. The start time is what gives a client
    /// a stable identity: it is the launch order, so "the third client I opened"
    /// keeps meaning the same window even when its pilot changes.
    /// </summary>
    private static ProcessFacts ResolveProcess(uint pid)
    {
        var now = DateTime.UtcNow;

        if (ProcessCache.TryGetValue(pid, out var cached) &&
            now - cached.Resolved < ProcessCacheLifetime)
            return cached;

        ProcessFacts facts;
        try
        {
            using var process = Process.GetProcessById((int)pid);
            facts = new ProcessFacts(process.ProcessName, process.StartTime, now);
        }
        catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); facts = new ProcessFacts("", DateTime.MaxValue, now); }

        ProcessCache[pid] = facts;
        return facts;
    }

    public static List<WindowInfo> Enumerate()
    {
        var results = new List<WindowInfo>();

        NativeMethods.EnumWindows((hWnd, _) =>
        {
            if (!NativeMethods.IsWindowVisible(hWnd)) return true;

            // Owned windows are dialogs and palettes belonging to a real window.
            if (NativeMethods.GetWindow(hWnd, NativeMethods.GW_OWNER) != IntPtr.Zero) return true;

            var style = NativeMethods.GetWindowLongW(hWnd, NativeMethods.GWL_STYLE);
            if ((style & NativeMethods.WS_CHILD) != 0) return true;

            // Cloaked windows - the ones the shell hides rather than shows, which
            // is what a window on another virtual desktop is - used to be dropped
            // here. That threw away the client along with the window: its preview
            // closed, and switching desktops back made it a brand new client that
            // landed in the stack instead of its own place. They are kept now and
            // reported as cloaked; the rest of the tool decides what that means.
            // Everything else cloaked - suspended store apps, mostly - is thrown
            // out a few lines below by the process name anyway.
            var title = NativeMethods.GetWindowTitle(hWnd);
            if (string.IsNullOrWhiteSpace(title)) return true;

            NativeMethods.GetWindowThreadProcessId(hWnd, out var pid);
            if (pid == 0) return true;

            var facts = ResolveProcess(pid);

            if (!facts.Name.Equals(EveProcessName, StringComparison.OrdinalIgnoreCase))
                return true;

            // A client sitting on the character-select screen is still a client.
            // It used to be filtered out, which quietly destroyed its preview and
            // sent it back to the default cascade the moment somebody logged off or
            // swapped pilots. The window is what the preview belongs to, so the
            // window is what gets tracked.
            var loggedIn = !Array.Exists(PreLoginTitles,
                t => t.Equals(title, StringComparison.OrdinalIgnoreCase));

            // Anything else the game opens on its own - "UIHubMouseHiderWindow",
            // seen by a tester - is not a client. It was taken for one, its whole
            // title for a pilot's name: a stranger in the list, with a preview.
            if (loggedIn && !IsClientTitle(title)) return true;

            results.Add(new WindowInfo
            {
                Handle = hWnd,
                ProcessId = pid,
                StartedAt = facts.StartedAt,
                Title = title,
                Character = loggedIn ? ParseCharacter(title) : "",
            });

            return true;
        }, IntPtr.Zero);

        return results;
    }

    /// <summary>Whether a title is a logged-in client's: "EVE - Character Name".</summary>
    public static bool IsClientTitle(string title) =>
        title.StartsWith(ClientPrefix, StringComparison.Ordinal) && title.Length > ClientPrefix.Length;

    private const string ClientPrefix = "EVE - ";

    /// <summary>
    /// A name remembered from a helper window before such windows were told
    /// apart. Only the shapes actually seen, so no pilot is ever taken for one.
    /// </summary>
    public static bool IsHelperName(string name) =>
        name.StartsWith("UIHub", StringComparison.Ordinal)
        || name.Contains("MouseHider", StringComparison.Ordinal);

    /// <summary>The client titles its window "EVE - Character Name".</summary>
    public static string ParseCharacter(string title)
    {
        const string prefix = "EVE - ";
        return title.StartsWith(prefix, StringComparison.Ordinal)
            ? title[prefix.Length..].Trim()
            : title.Trim();
    }
}
