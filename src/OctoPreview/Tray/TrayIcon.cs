using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using OctoPreview.Localization;

namespace OctoPreview.Tray;

/// <summary>
/// The notification-area icon: the tool's only visible trace when its window is
/// away.
///
/// WPF has no tray icon, so this is the WinForms one. It is the single reason the
/// project references WinForms at all - everything else is WPF.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _profiles;

    /// <summary>Raised by the menu, or by double-clicking the icon.</summary>
    public event Action? OpenRequested;

    /// <summary>Raised by the menu only - quitting is never one stray click away.</summary>
    public event Action? ExitRequested;

    /// <summary>Raised when a profile is picked from the menu. Carries its id.</summary>
    public event Action<string>? ProfilePicked;

    /// <summary>Raised by the menu: close every EVE client. The host confirms it first.</summary>
    public event Action? CloseClientsRequested;

    /// <summary>
    /// Raised by the menu: close every EVE client and, once they are all closed,
    /// lay the reference's window layout over the chosen pilots. The host confirms
    /// the closing first, as for the plain close.
    /// </summary>
    public event Action? CloseAndLayoutRequested;

    /// <summary>Raised by the menu: collect the diagnostics zip, without opening the window.</summary>
    public event Action? CollectRequested;

    public TrayIcon(string tooltip)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add(L.T("TrayOpen"), null, (_, _) => { Diagnostics.DevLog.Note("ui", "tray: TrayOpen"); OpenRequested?.Invoke(); });

        // Switching setups is the one thing worth doing without opening the window
        // at all - the point of a profile is to change everything mid-session.
        _profiles = new ToolStripMenuItem(L.T("TrayProfile"));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_profiles);

        // A report in one click from wherever the player is, window open or not:
        // the thing just happened, and the logs are about it right now.
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(L.T("TrayCollect"), null, (_, _) => { Diagnostics.DevLog.Note("ui", "tray: TrayCollect"); CollectRequested?.Invoke(); });

        // Closing every client at once is destructive, so it is set apart from the
        // ordinary items and the host asks before it happens. Handy at the end of a
        // fleet, or to clear the desk fast.
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(L.T("TrayCloseClients"), null, (_, _) => { Diagnostics.DevLog.Note("ui", "tray: TrayCloseClients"); CloseClientsRequested?.Invoke(); });

        // The same, and then the windows put back where the reference has them:
        // the end of an evening, with every client's layout drifted a little.
        menu.Items.Add(L.T("TrayCloseAndLayout"), null, (_, _) => { Diagnostics.DevLog.Note("ui", "tray: TrayCloseAndLayout"); CloseAndLayoutRequested?.Invoke(); });

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(L.T("TrayExit"), null, (_, _) => { Diagnostics.DevLog.Note("ui", "tray: TrayExit"); ExitRequested?.Invoke(); });

        // In the window's look, not WinForms' grey (see TrayMenuLook).
        TrayMenuLook.Dress(menu);

        _icon = new NotifyIcon
        {
            Text = tooltip,
            Icon = LoadIcon(),
            ContextMenuStrip = menu,
            Visible = true,
        };

        _icon.DoubleClick += (_, _) => OpenRequested?.Invoke();

        Branding.Watch();
        Branding.Changed += Restyle;
    }

    /// <summary>
    /// Refills the profile list. Called whenever a profile is added, renamed,
    /// removed or put in force, so the menu never offers something stale.
    /// </summary>
    public void SetProfiles(IReadOnlyList<(string Id, string Name)> profiles, string activeId)
    {
        _profiles.DropDownItems.Clear();

        foreach (var (id, name) in profiles)
        {
            var item = new ToolStripMenuItem(name)
            {
                Checked = id == activeId,
                CheckOnClick = false,
            };
            var captured = id;
            item.Click += (_, _) => { Diagnostics.DevLog.Note("ui", "tray: profile " + captured); ProfilePicked?.Invoke(captured); };
            _profiles.DropDownItems.Add(item);
        }

        _profiles.Enabled = _profiles.DropDownItems.Count > 0;
    }

    /// <summary>
    /// A tray balloon, for the rare thing the player must see even with the window
    /// away - a client that hotkeys cannot reach because it outranks the tool. Not
    /// used for log events, which stay on the border and the feed; this is about
    /// the tool's own footing, and a toast is the one channel that reaches a
    /// minimised window.
    /// </summary>
    /// <summary>
    /// A tray balloon for something the tool did on its own and the player
    /// should know about, without the warning sign: nothing is wrong.
    /// </summary>
    public void Tell(string title, string body)
    {
        try { _icon.ShowBalloonTip(6000, title, body, ToolTipIcon.Info); }
        catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); /* a toast the shell declined is not worth a crash */ }
    }

    public void Notify(string title, string body)
    {
        Diagnostics.DevLog.Note("ui", $"toast: {title} - {body}");
        try { _icon.ShowBalloonTip(8000, title, body, ToolTipIcon.Warning); }
        catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); /* a toast the shell declined is not worth a crash */ }
    }

    /// <summary>
    /// The badge, at the size the notification area actually wants.
    ///
    /// ExtractAssociatedIcon would also work and used to be what this did, but it
    /// hands back a single 32-pixel frame that Windows then squashes to 16 - and a
    /// squashed octopus is a smudge. Reading the .ico directly lets the runtime
    /// pick the frame drawn for this size.
    /// </summary>
    private static Icon LoadIcon() => Branding.TrayIcon() ?? Fallback();

    private static Icon Fallback()
    {
        try
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(path))
            {
                var extracted = Icon.ExtractAssociatedIcon(path);
                if (extracted is not null) return extracted;
            }
        }
        catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); }

        return SystemIcons.Application;
    }

    /// <summary>
    /// Re-inks the tray icon for the shell's current theme. The old handle is
    /// disposed after the new one is in place, never before: a NotifyIcon whose
    /// icon is disposed while it is showing draws nothing at all.
    /// </summary>
    public void Restyle()
    {
        var next = Branding.TrayIcon();
        if (next is null) return;

        var previous = _icon.Icon;
        _icon.Icon = next;
        try { previous?.Dispose(); } catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); }
    }

    public void Dispose()
    {
        Branding.Changed -= Restyle;
        _icon.Visible = false;
        _icon.Dispose();
    }
}
