using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using OctoPreview.Clients;
using OctoPreview.Config;

namespace OctoPreview.Preview;

/// <summary>
/// The crops: a rectangle cut out of a client and pinned anywhere on the desk.
/// Kept in step with the settings by every tick, shown and hidden as one by
/// the crop key.
/// </summary>
public sealed partial class PreviewManager
{
    private readonly List<(PinnedRegion Region, ThumbnailWindow Window)> _pinned = new();

    /// <summary>
    /// Whether the crops are on screen. Its own switch, because a crop and a
    /// preview are wanted at different moments: the previews go away when you
    /// stop watching other windows, the crops go away when you want the screen
    /// back.
    /// </summary>
    private bool _cropsVisible = true;

    /// <summary>True while overlays are being opened or closed; see <see cref="SyncPinnedRegions"/>.</summary>
    private bool _syncingPinned;

    /// <summary>
    /// Makes the overlays on screen match the config, touching only what changed:
    /// a crop that lost its region, its switch or its client is closed, a crop
    /// that has all three and no window yet gets one, and a crop whose pilot
    /// moved to another window is pointed at it. Called from every tick, so a
    /// crop whose client the tracker had not found yet at startup comes back on
    /// its own rather than after the next edit.
    ///
    /// This used to close everything and build it all again, and that is what
    /// took the tool down on the third crop. Showing a window pumps messages;
    /// the tick ran inside the rebuild, saw fewer overlays than regions, and
    /// started a second rebuild inside the first - clearing the very list the
    /// first was still walking. With a crop per pilot the nesting compounded,
    /// which was the two-second freeze before the picker. The guard makes a
    /// nested call a no-op, and the diff means there is nothing to nest anyway.
    /// </summary>
    private void SyncPinnedRegions()
    {
        if (_syncingPinned) return;
        _syncingPinned = true;

        try
        {
            foreach (var entry in _pinned.ToList())
            {
                var (region, window) = entry;
                var wanted = region.Enabled && _config.DeveloperMode && _config.PinnedRegions.Contains(region);
                var client = wanted ? _tracker.ByCharacter(region.Character) : null;

                if (client is not null)
                {
                    if (window.Source != client.Handle) window.SetSource(client.Handle);
                    continue;
                }

                _pinned.Remove(entry);
                _litCrops.Remove(window);
                Diagnostics.DevLog.Note("crop", $"- {entry.Region.Character} '{entry.Region.Name}'");
                try { window.Close(); } catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); }
            }

            foreach (var region in _config.PinnedRegions.ToList())
            {
                // Kept in the settings, never opened: developer mode is off.
                if (!region.Enabled || !_config.DeveloperMode) continue;
                if (_pinned.Any(p => ReferenceEquals(p.Region, region))) continue;

                var client = _tracker.ByCharacter(region.Character);
                if (client is null) continue;

                _pinned.Add((region, OpenRegionWindow(region, client)));
                Diagnostics.DevLog.Note("crop", $"+ {region.Character} '{region.Name}' from {Diagnostics.WindowFacts.Hex(client.Handle)}");
            }

            // A crop whose pilot just logged in, while the crops are put away,
            // must not come back on its own.
            ApplyCropVisibility();
        }
        finally
        {
            _syncingPinned = false;
        }
    }

    /// <summary>Closes every overlay and opens them afresh. For a profile switch, where every region is a new object.</summary>
    public void RebuildPinnedRegions()
    {
        if (Held) return;
        _litCrops.Clear();
        foreach (var (_, window) in _pinned.ToList())
        {
            try { window.Close(); } catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); }
        }
        _pinned.Clear();

        SyncPinnedRegions();
    }

    /// <summary>
    /// Whether a crop lets the mouse through: when the previews are pinned, like
    /// every other overlay, and otherwise by its own switch. One rule for the
    /// three places that set it - a crop being opened, its settings changed, the
    /// pin toggled. They each had their own: a crop opened or edited ignored the
    /// pin, and unpinning took every crop's own switch off until its next edit.
    /// </summary>
    private bool LetsClicksThrough(PinnedRegion region) => !_config.Preview.Unlocked || region.ClickThrough;

    private ThumbnailWindow OpenRegionWindow(PinnedRegion region, EveClient client)
    {
        // Brought home like a tile, for a crop saved on a screen not plugged in today.
        var home = StackLayout.OnScreen(new Point(region.Left, region.Top), region.Width, region.Height, Desktop());
        var window = new ThumbnailWindow
        {
            Left = home.X,
            Top = home.Y,
            Width = region.Width,
            Height = region.Height,
            ThumbnailOpacity = region.Opacity,
            ClickThrough = LetsClicksThrough(region),

            // Layered, unlike a client preview. A crop is the one overlay
            // that may be asked to let clicks through, and input routing
            // only skips a window that is layered as well as transparent -
            // WPF will not let a window become layered after the fact, so
            // it is decided here, once, for every crop. The mirror draws on
            // a layered window just the same (measured), and the price of
            // the CPU-painted path is a frame and a caption that never
            // change.
            AllowsTransparency = true,

            // The crop. DWM clips the mirror to this rectangle of the source
            // window, which is what makes "just the capacitor" or "just the
            // local chat list" possible without touching the game.
            SourceRect = new Interop.RECT
            {
                Left = region.SourceLeft,
                Top = region.SourceTop,
                Right = region.SourceLeft + region.SourceWidth,
                Bottom = region.SourceTop + region.SourceHeight,
            },

            // Must stay true: RegionPicker measures its rectangle from the
            // client-area origin, so the crop has to be interpreted from the
            // same origin or every pinned region is off by the title bar.
            ClientAreaOnly = true,

            ScaleOnWheel = true,
            AspectRatio = region.SourceHeight > 0
                ? (double)region.SourceWidth / region.SourceHeight
                : 0,

            // The strip appears only when there is something to put in it.
            ShowCaption = region.Label.Length > 0,
            Caption = region.Label,
        };

        window.SnapNeighbours = NeighbourRects;

        var captured = region;

        // A crop as an extra preview: a left click brings its pilot forward, by
        // the same path a preview's click takes. The right button still drags
        // and the wheel still sizes - the window keeps those whatever this says.
        window.Cursor = region.ClickToSwitch && !region.ClickThrough ? System.Windows.Input.Cursors.Hand : null;
        window.Activated2 += () =>
        {
            if (!captured.ClickToSwitch || captured.ClickThrough) return;
            var handle = window.Source;
            if (handle == IntPtr.Zero) return;

            Diagnostics.DevLog.Note("crop", $"click on '{captured.Name}' of {captured.Character} - switching to {Diagnostics.WindowFacts.Hex(handle)}");
            SwitchTo(handle, $"crop '{captured.Name}' ({window.ClickLagMs} ms late)");
        };

        window.Moved += () =>
        {
            captured.Left = window.Left;
            captured.Top = window.Top;
            captured.Width = window.Width;
            captured.Height = window.Height;
            Save();
        };

        window.Show();
        window.SetSource(client.Handle);
        return window;
    }

    public IReadOnlyList<PinnedRegion> Regions => _config.PinnedRegions;

    /// <summary>The window a crop is shown in, for a test.</summary>
    internal ThumbnailWindow? WindowOf(PinnedRegion region) => _pinned.FirstOrDefault(p => ReferenceEquals(p.Region, region)).Window;

    /// <summary>
    /// Runs the drag-to-select overlay over a client and pins whatever the user drew.
    /// The new overlay lands next to the mouse at 1:1 scale so it is immediately
    /// visible; from there it is dragged to whichever monitor it belongs on.
    /// </summary>
    public PinnedRegion? PickAndAddRegion(EveClient client, Window? owner)
    {
        var picked = RegionPicker.Pick(client, owner);
        if (picked is null) return null;

        var region = new PinnedRegion
        {
            // Filed under whoever this window counts as - the pilot in it, or the
            // one remembered in it - so a crop cut on the character screen still
            // has an owner to come back for.
            Name = $"{client.EffectiveCharacter} {picked.Width}x{picked.Height}",
            Character = client.EffectiveCharacter,
            Label = "",
            SourceLeft = picked.Left,
            SourceTop = picked.Top,
            SourceWidth = picked.Width,
            SourceHeight = picked.Height,
            Width = picked.Width,
            Height = picked.Height,
            Left = 80,
            Top = 80,
            Opacity = 255,

            // Draggable the moment it appears. Click-through is something you turn
            // on afterwards, once it sits where you want it.
            ClickThrough = false,
            Enabled = true,
        };

        _config.PinnedRegions.Add(region);
        Save();

        SyncPinnedRegions();
        return region;
    }

    public void RemoveRegion(PinnedRegion region)
    {
        _config.PinnedRegions.Remove(region);
        Save();
        SyncPinnedRegions();
    }

    /// <summary>
    /// Applies an edited region to the overlay that is already on screen.
    ///
    /// Not a rebuild. Closing the window and making a new one for every notch of an
    /// opacity slider is what made the picture jump - the crop vanished and came
    /// back several times a second. Only a change that alters which windows should
    /// exist at all needs the heavier path.
    /// </summary>
    public void UpdateRegion(PinnedRegion region)
    {
        Save();

        foreach (var (pinned, window) in _pinned)
        {
            if (!ReferenceEquals(pinned, region)) continue;

            window.ThumbnailOpacity = region.Opacity;
            window.Caption = region.Label;
            window.ShowCaption = region.Label.Length > 0;
            window.SetClickThrough(LetsClicksThrough(region));
            window.Cursor = region.ClickToSwitch && !region.ClickThrough ? System.Windows.Input.Cursors.Hand : null;

            // Switched off mid-alert, with the pulse perhaps already stopped: out now.
            if (!region.ShowAlerts && _litCrops.Remove(window)) window.SetOverlay(null, 0, null);
            else if (region.ShowAlerts && !_pulse.IsEnabled) _pulse.Start();
            return;
        }

        // Not on screen yet - it was disabled, or its client only just appeared.
        SyncPinnedRegions();
    }

    public void SetRegionEnabled(PinnedRegion region, bool enabled)
    {
        region.Enabled = enabled;
        Save();
        SyncPinnedRegions();
    }

    /// <summary>
    /// Shows or hides every crop at once, and remembers which it was.
    ///
    /// The overlays are not closed and reopened: closing them would lose the
    /// DWM registration and reopening a dozen pumps messages, which is the
    /// path that used to take the tool down on the third crop. They are hidden,
    /// which is one flag per window and no windows created or destroyed.
    /// </summary>
    public void ToggleCrops()
    {
        _cropsVisible = !_cropsVisible;
        _config.Preview.CropsVisible = _cropsVisible;
        Save();
        ApplyCropVisibility();
    }

    public bool CropsVisible => _cropsVisible;

    /// <summary>
    /// The one place a crop's visibility is decided.
    ///
    /// There used to be two. The key's answer was applied whenever the crops
    /// were synced, and the stand-down answer a moment later in the same tick:
    /// with the game minimised and "hide while EVE is not active" on, every
    /// tick showed each crop and hid it again - a blink a second, for as long
    /// as the player was away. Two writers of one flag will always disagree
    /// eventually; now there is one, and it asks both questions.
    /// </summary>
    private void ApplyCropVisibility()
    {
        var settings = _config.Preview;

        // The crops answer the previews' two questions with settings of their
        // own. They used to borrow the previews' answer to the second one, and
        // a minimised game then took every crop with it, with nothing in the
        // settings to say why. Alt+F11 and the crop key still put them all
        // away regardless: those are the player's hands, not a rule.
        var away = !settings.HideCropsWhenEveInactive
            ? false
            : !ForegroundState.InEve(_tracker.Clients);

        var down = !_overlaysVisible || !_cropsVisible || away;
        var active = settings.HideCropsOfActiveClient ? ActiveHandle() : IntPtr.Zero;

        foreach (var (region, window) in _pinned)
        {
            if (!region.Enabled || window.IsDragging) continue;

            var hide = down || (active != IntPtr.Zero && window.Source == active);
            var want = hide ? Visibility.Hidden : Visibility.Visible;
            if (window.Visibility == want) continue;

            if (Diagnostics.DevLog.Enabled)
            {
                var why = !hide ? "" :
                          !_overlaysVisible ? " (overlays put away)" :
                          !_cropsVisible ? " (crops put away)" :
                          away ? " (EVE not in front)" :
                          " (its client is in front)";
                Diagnostics.DevLog.Note("crop", $"'{region.Name}' {(hide ? "hidden" : "shown")}{why}");
            }
            window.Visibility = want;
        }
    }
}
