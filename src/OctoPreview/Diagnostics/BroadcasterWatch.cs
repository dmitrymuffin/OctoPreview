using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace OctoPreview.Diagnostics;

/// <summary>
/// Notices when an input broadcaster is running alongside the tool.
///
/// OctoPreview is built to never broadcast input - one press reaches one
/// client, always. A broadcaster like Inner Space (which ISBoxer runs on) does
/// the opposite, and it is a bannable cheat. The two running together is a
/// setup that can get an account banned and that this tool wants no part of, so
/// it says so, loudly, and keeps working - the player decides.
///
/// The detection is deliberately the cleanest thing that works: the system
/// process list, by name, which the tool already reads to find the clients.
/// Nothing is injected, no game memory is read, no process is opened - looking
/// inside a broadcaster to be sure would be the very intrusion the tool refuses
/// to make. It is defeatable in a fork, and that is fine: this guards the honest
/// player and states an intent, it is not a lock.
/// </summary>
public static class BroadcasterWatch
{
    /// <summary>
    /// Needles that name a runtime layer which broadcasts input, each with the
    /// name to show. Matched as a substring of a running process name, not for
    /// equality: the first build looked for the exact name "innerspace" and an
    /// elevated tester's report - which could see every process on the box - came
    /// back with no broadcaster at all, because the ISBoxer runtime does not
    /// present under that bare name. A substring catches "InnerSpace",
    /// "ISBoxer Toolkit", "LavishScript" and the rest of the family from the one
    /// list. Kept short and specific still - a general remote or KVM tool is not
    /// a broadcaster, and a false alarm on one would cry wolf.
    /// </summary>
    private static readonly (string Needle, string Shown)[] Known =
    {
        ("innerspace", "Inner Space / ISBoxer"),
        ("isboxer", "Inner Space / ISBoxer"),
        ("lavish", "Inner Space / ISBoxer"),
        ("hotkeynet", "HotKeyNet"),
    };

    /// <summary>The broadcasters among a set of running process names. Pure, for the test.</summary>
    public static IReadOnlyList<string> Detect(IEnumerable<string> runningProcessNames)
    {
        var running = runningProcessNames.ToList();

        return Known.Where(k => running.Any(
                       name => name.IndexOf(k.Needle, StringComparison.OrdinalIgnoreCase) >= 0))
                    .Select(k => k.Shown)
                    .Distinct()
                    .ToList();
    }

    private static readonly TimeSpan Every = TimeSpan.FromSeconds(5);
    private static DateTime _checkedAt;
    private static IReadOnlyList<string> _cached = Array.Empty<string>();

    /// <summary>
    /// The broadcasters running right now, rechecked at most every few seconds -
    /// walking the whole process list on each foreground change would be a tax
    /// on the machine this tool must stay out of the way of.
    /// </summary>
    public static IReadOnlyList<string> Current()
    {
        if (DateTime.UtcNow - _checkedAt < Every) return _cached;
        _checkedAt = DateTime.UtcNow;

        try
        {
            var names = new List<string>();
            foreach (var process in Process.GetProcesses())
            {
                try { names.Add(process.ProcessName); }
                catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); /* a process that ended mid-walk */ }
                finally { process.Dispose(); }
            }

            _cached = Detect(names);
        }
        catch (Exception caught)
        {
            Diagnostics.ExceptionWatch.Caught(caught);
            // A locked-down machine that will not list processes. Nothing to say.
            _cached = Array.Empty<string>();
        }

        return _cached;
    }
}
