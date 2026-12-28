using System;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using OctoPreview.Config;

namespace OctoPreview;

/// <summary>
/// One running copy per configuration file.
///
/// Two copies of this tool is not merely untidy. They both write the same
/// config.json, so whichever saves last wins and the other one's window
/// positions vanish. They both put a preview over every client, so the player
/// gets two of everything. They both ask Windows for the same hotkeys, and the
/// second one silently gets none of them - which looks exactly like the hotkeys
/// being broken.
///
/// Keyed on the config path rather than on the executable, because
/// OCTOPREVIEW_CONFIG exists precisely so a second copy can be run against a
/// throwaway configuration. Those two are not in conflict and are allowed to
/// coexist; two copies over the same settings are not.
/// </summary>
internal static class SingleInstance
{
    /// <summary>Held for the life of the process. Never waited on - only its existence matters.</summary>
    private static Mutex? _claim;

    /// <summary>Set by a later launch to ask the running copy to show itself.</summary>
    private static EventWaitHandle? _knock;

    /// <summary>Set by the uninstall to ask the running copy to close.</summary>
    private static EventWaitHandle? _door;

    private const int AsfwAny = -1;

    /// <summary>
    /// Local\ rather than Global\: two Windows users signed in at once, or two
    /// remote desktop sessions, each get their own copy. They have their own
    /// AppData and their own EVE clients, so they are not the same setup.
    /// </summary>
    private static string Key
    {
        get
        {
            var path = AppConfig.DefaultPath.ToLowerInvariant();
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(path));
            return Convert.ToHexString(hash, 0, 8);
        }
    }

    private static string ClaimName => $@"Local\OctoPreview.{Key}";

    private static string KnockName => $@"Local\OctoPreview.{Key}.show";

    private static string DoorName => $@"Local\OctoPreview.{Key}.leave";

    /// <summary>
    /// True when this process should carry on and start. False when another copy
    /// is already running - it has been asked to bring its window forward, and
    /// this one should quit without building anything.
    /// </summary>
    public static bool Claim()
    {
        try
        {
            // initiallyOwned: false on purpose. The mutex is never waited on, so
            // owning it would only add abandoned-mutex semantics to worry about;
            // the kernel object lives as long as any process holds a handle, and
            // createdNew is the whole answer.
            _claim = new Mutex(false, ClaimName, out var first);

            if (first)
            {
                _knock = new EventWaitHandle(false, EventResetMode.AutoReset, KnockName);
                _door = new EventWaitHandle(false, EventResetMode.AutoReset, DoorName);
                return true;
            }

            if (EventWaitHandle.TryOpenExisting(KnockName, out var running))
            {
                using (running)
                {
                    // Windows will not let a background process take the
                    // foreground on its own. This process can, because the player
                    // just launched it - so it spends that right on the copy that
                    // is actually going to show a window.
                    Interop.NativeMethods.AllowSetForegroundWindow(AsfwAny);
                    running.Set();
                }

                return false;
            }
        }
        catch (Exception caught)
        {
            Diagnostics.ExceptionWatch.Caught(caught);
            // Anything from a locked-down machine refusing named objects to a
            // corrupt handle. None of it is a reason to refuse to start.
        }

        // The claim is held but nobody is listening: a copy that died badly, or an
        // environment where the event could not be opened. A second window beats
        // no window at all.
        return true;
    }

    /// <summary>
    /// What the copy already running calls itself - "0.1.0-alpha.1 build 56" -
    /// read from its exe, or null when it cannot be told. A tester unzips a new
    /// build, starts it, and the old one comes to the front: without saying so,
    /// they went on testing build 56 and reporting it as the new one.
    /// </summary>
    public static string? RunningVersion()
    {
        try
        {
            var self = System.Diagnostics.Process.GetCurrentProcess();
            foreach (var other in System.Diagnostics.Process.GetProcessesByName(self.ProcessName))
            {
                using (other)
                {
                    if (other.Id == self.Id) continue;
                    if (Interop.NativeMethods.ImagePathOf((uint)other.Id) is not { } path) continue;

                    var version = System.Diagnostics.FileVersionInfo.GetVersionInfo(path).ProductVersion;
                    if (string.IsNullOrEmpty(version)) continue;

                    var plus = version.IndexOf('+');
                    return plus < 0 ? version : version[..plus];
                }
            }
        }
        catch (Exception caught)
        {
            Diagnostics.ExceptionWatch.Caught(caught);
        }

        return null;
    }

    /// <summary>
    /// Lets go of the claim early, for a restart. The replacement is started
    /// while this process is still on its way out, and it must find the door
    /// open rather than knock on a copy that is about to leave. The listener
    /// thread is a background thread and goes with the process.
    /// </summary>
    public static void Release()
    {
        try { _knock?.Dispose(); } catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); }
        try { _door?.Dispose(); } catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); }
        try { _claim?.Dispose(); } catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); }
        _knock = null;
        _door = null;
        _claim = null;
    }

    /// <summary>
    /// Asks the copy running over these settings to close, and waits until it
    /// has. For the uninstall: the copy in the tray saves its settings on the
    /// way out, and it must be out before its folder is cleared and its exe
    /// removed. True when no copy is left running.
    /// </summary>
    public static bool AskRunningToLeave(TimeSpan patience) => AskToLeave(ClaimName, DoorName, patience);

    /// <summary><see cref="AskRunningToLeave"/> by the objects' names, so a test can use names of its own and never reach a real copy.</summary>
    internal static bool AskToLeave(string claim, string door, TimeSpan patience)
    {
        try
        {
            if (!Held(claim)) return true;

            // A copy with no such door is a build older than the door.
            if (!EventWaitHandle.TryOpenExisting(door, out var open)) return false;
            using (open) open.Set();

            var waited = System.Diagnostics.Stopwatch.StartNew();
            while (waited.Elapsed < patience)
            {
                Thread.Sleep(50);
                if (!Held(claim)) return true;
            }
        }
        catch (Exception caught)
        {
            Diagnostics.ExceptionWatch.Caught(caught);
        }

        return false;
    }

    private static bool Held(string claim)
    {
        if (!Mutex.TryOpenExisting(claim, out var held)) return false;
        held.Dispose();
        return true;
    }

    /// <summary>
    /// Starts answering later launches, and the uninstall's request to close.
    /// <paramref name="surface"/> and <paramref name="leave"/> are called on a
    /// background thread, so they must marshal to the UI thread themselves.
    /// </summary>
    public static void Listen(Action surface, Action leave)
    {
        if (_knock is not { } knock) return;
        var asked = _door is { } door ? new WaitHandle[] { knock, door } : new WaitHandle[] { knock };

        var thread = new Thread(() =>
        {
            while (true)
            {
                int which;
                try
                {
                    which = WaitHandle.WaitAny(asked);
                }
                catch (Exception caught)
                {
                    Diagnostics.ExceptionWatch.Caught(caught);
                    return;
                }

                try
                {
                    if (which == 1) leave(); else surface();
                }
                catch (Exception caught)
                {
                    Diagnostics.ExceptionWatch.Caught(caught);
                    // A failed attempt to show the window must not kill the
                    // listener, or every launch after it does nothing.
                }
            }
        })
        {
            IsBackground = true,
            Name = "OctoPreview second-launch listener",
        };

        thread.Start();
    }
}
