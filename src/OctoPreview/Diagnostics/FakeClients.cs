using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using OctoPreview.Clients;

namespace OctoPreview.Diagnostics;

/// <summary>
/// Twenty clients on a machine that has one.
///
/// Everything about this tool that could hurt on a weak PC scales with the
/// number of clients, and the person writing it has three accounts. Measuring
/// "does twenty previews still cost nothing" needed twenty accounts, twenty
/// logins and a downtime's worth of patience, so it was never measured.
///
/// So the seam the tests already use gets a second user. Set
/// OCTOPREVIEW_FAKE_CLIENTS=20 and the tool builds twenty real windows off the
/// side of the desktop and treats them as clients. They are real windows on
/// purpose: DWM composes them, the previews mirror them, the tiles lay
/// themselves out, the rotation walks them and the colours apply. The only
/// thing that is pretend is who they belong to.
/// </summary>
internal static class FakeClients
{
    private const string Variable = "OCTOPREVIEW_FAKE_CLIENTS";

    /// <summary>Kept alive for the life of the process; closing one would drop a client.</summary>
    private static readonly List<Window> Windows = new();

    /// <summary>
    /// How many were asked for. Capped, because the point is to find the cost
    /// of a plausible fleet and not to run the machine out of window handles.
    /// </summary>
    public static int Requested =>
        int.TryParse(Environment.GetEnvironmentVariable(Variable), out var n) ? Math.Clamp(n, 0, 64) : 0;

    public static bool Wanted => Requested > 0;

    /// <summary>
    /// OCTOPREVIEW_FAKE_CLIENTS=0: the windows are looked at as always, and no
    /// client is ever found - "EVE is not running" on a machine where it is,
    /// for measuring what the tool costs with nothing to do (28.11).
    /// </summary>
    public static bool NoneWanted => Environment.GetEnvironmentVariable(Variable)?.Trim() == "0";

    /// <summary>
    /// Builds the windows and hands back what the tracker's source should say
    /// about them. Called once; the list it returns never changes, which is
    /// exactly the steady state worth measuring.
    /// </summary>
    public static List<WindowInfo> Build(int count)
    {
        var infos = new List<WindowInfo>(count);
        var started = DateTime.Now;

        for (var i = 1; i <= count; i++)
        {
            var name = $"Fake Pilot {i:00}";

            // Off the side of every real monitor, so nothing of this appears
            // over anything. DWM composes an off-screen window perfectly well,
            // which is what makes the mirrors real work rather than no-ops.
            var window = new Window
            {
                Title = "EVE - " + name,
                Width = 480,
                Height = 300,
                Left = -8000,
                Top = -8000 + i * 4,
                ShowInTaskbar = false,
                WindowStyle = WindowStyle.None,
                Background = new SolidColorBrush(Color.FromRgb((byte)(20 + i * 7 % 200), 40, 60)),
                ShowActivated = false,
            };

            window.Show();
            Windows.Add(window);

            infos.Add(new WindowInfo
            {
                Handle = new WindowInteropHelper(window).Handle,
                ProcessId = (uint)(100000 + i),
                StartedAt = started.AddSeconds(i),
                Title = window.Title,
                Character = name,
            });
        }

        return infos;
    }
}
