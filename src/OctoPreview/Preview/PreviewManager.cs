using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using OctoPreview.Alerts;
using OctoPreview.Clients;
using OctoPreview.Config;
using OctoPreview.Localization;

namespace OctoPreview.Preview;

/// <summary>
/// Owns one thumbnail tile per running client, plus the compact lists and the
/// pinned crops, and keeps their geometry in the settings so a restart puts
/// everything back.
///
/// This file is the tiles themselves and the once-a-second tick that keeps
/// them true to the desk. The rest is beside it by subject: where a preview
/// stands and how big it is (Placement), what it wears (Look), what it says
/// (Readings), how a notification lights it (Alerts), the lists a group can
/// be shown as instead of tiles (CompactLists), and the crops (Regions).
/// </summary>
public sealed partial class PreviewManager : IDisposable
{
    private sealed class Tile
    {
        public required ThumbnailWindow Thumb { get; init; }

        /// <summary>The client window this preview mirrors. Its identity while running.</summary>
        public required IntPtr Handle { get; init; }

        /// <summary>Whoever is flying it right now; empty on the character screen.</summary>
        public string Character { get; set; } = "";

        /// <summary>
        /// Last pilot seen in this window, and the name its settings are filed
        /// under. Kept after a logout so the layout still has somewhere to go.
        /// </summary>
        public string Key { get; set; } = "";

        public string? AccountPlacement { get; set; }

        /// <summary>
        /// True once the position came from somewhere real - a saved layout or the
        /// player's own drag. While false the preview is still sitting on its
        /// default cascade spot and may be moved to a remembered one.
        /// </summary>
        public bool Placed { get; set; }

        /// <summary>
        /// When the client process started, and which it is. Launch order is the
        /// one order the player can predict - it is the order they double-clicked
        /// the launcher in - so it is what the stack and the login-screen rotation
        /// both follow, and what the number on a nameless preview counts.
        /// </summary>
        public required DateTime StartedAt { get; init; }
        public required uint ProcessId { get; init; }

        /// <summary>The notifications alive on this tile. While there are any, the animation owns the ring and the wash.</summary>
        public EffectTrack Effects { get; } = new();

        /// <summary>Whether the client's picture is on the tile or put away; see PreviewManager.Picture.cs.</summary>
        public PictureGate Gate { get; } = new();

        /// <summary>Nothing is drawn on the tile, so the picture can come back without anything over it.</summary>
        public bool Clean { get; set; } = true;

        /// <summary>The readings as they stand this second, for the corner of the picture. Empty when quiet.</summary>
        public IncomingRates Readings { get; set; }

        /// <summary>The same readings as a shape, for the balance and bars models; null under numbers or when quiet.</summary>
        public Controls.MeterReading? Meter { get; set; }

        /// <summary>
        /// The real aspect ratio is only knowable once DWM has the thumbnail
        /// registered, which is after the window is shown - so the first correct
        /// sizing happens on the tick after creation.
        /// </summary>
        public bool Sized { get; set; }
    }

    private readonly AppConfig _config;

    private readonly ClientTracker _tracker;

    /// <summary>
    /// Keyed by window handle: while a client is running, its window is what the
    /// preview belongs to. Settings are filed under the pilot name instead - see
    /// <see cref="Tile.Key"/> - because that is what survives a restart, and it
    /// does not care what order the clients were launched in.
    /// </summary>
    private readonly Dictionary<IntPtr, Tile> _tiles = new();

    private readonly DispatcherTimer _timer;

    private readonly ForegroundWatcher _foreground = new();

    /// <summary>What the dev log last saw the stand-down decision as, so it is written on change, not every tick.</summary>
    private bool _devStandDown;

    /// <summary>
    /// Raised when the window in front changes. The hotkey scope needs the same
    /// signal the previews do, and one SetWinEventHook is enough for both.
    /// </summary>
    public event Action? ForegroundChanged;

    /// <summary>
    /// Once a second, after the tick. For what must not depend on the foreground
    /// announcement alone - one missed announcement used to leave the keyboard
    /// hotkeys handed back for good.
    /// </summary>
    public event Action? Heartbeat;

    /// <summary>Raised when a preview resizes itself, so the settings UI can catch up.</summary>
    public event Action<string>? ScaleChanged;

    private bool _overlaysVisible = true;

    public PreviewManager(AppConfig config, ClientTracker tracker)
    {
        _config = config;
        _tracker = tracker;
        Colours = new FrameColours(config);
        _active = new ActiveClient(Foreground, h => _tracker.Clients.Any(c => c.Handle == h), IsOurWindow,
                                   () => ClockSource?.Invoke() ?? DateTime.UtcNow);
        _active.Unanswered += stuck => SwitchesUnanswered?.Invoke(stuck);

        // Focus changes arrive from the shell the moment they happen, so this tick
        // only has to expire alert flashes and catch clients appearing or going
        // away. It is deliberately slow: a fast tick that repaints layered windows
        // is exactly what made dragging stutter.
        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(1000),
        };
        _timer.Tick += (_, _) => { Tick(); Heartbeat?.Invoke(); };

        // Every surface writes the readings in the colours of the readings page.
        ReadingText.Colour = ReadingColour;

        // The animation: twenty frames a second, only while something is lit,
        // and at render priority so a busy tick cannot hold a frame back -
        // ten frames at background priority read as a stutter, measured by
        // eye on the owner's desk.
        _pulse = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(50),
        };
        _pulse.Tick += (_, _) => Animate();

        // The highlight has to land with the window, not a poll later.
        _foreground.Changed += _ => RecheckForeground();
    }

    /// <summary>What is on the screen, in one line, for the dev log's minute pulse.</summary>
    public string Census() =>
        $"tiles {_tiles.Count} (shown {_tiles.Values.Count(t => t.Thumb.IsVisible)}), lists {_lists.Count}, crops {_pinned.Count}, " +
        $"overlays {(_overlaysVisible ? "on" : "off")}, crops {(_cropsVisible ? "shown" : "put away")}, held {Held}";

    /// <summary>
    /// Held: no preview, list or crop is opened at all - a safe start, with a
    /// settings file that may be the reason the tool would not come up.
    /// </summary>
    public bool Held { get; set; }

    public void Start()
    {
        if (Held) return;
        _overlaysVisible = _config.Preview.FloatingPreviews;
        _cropsVisible = _config.Preview.CropsVisible;
        Sync();
        RebuildPinnedRegions();
        _timer.Start();
    }

    /// <summary>True while tiles are being opened or closed; see <see cref="Sync"/>.</summary>
    private bool _syncing;

    /// <summary>
    /// Creates and destroys tiles so they match the live client list.
    ///
    /// Guarded the way the crops' sync is: showing a window can pump messages,
    /// and a tick that ran inside the sync would build a second tile for the
    /// client the outer sync was still building - a ghost preview nothing
    /// closes. A nested call is a no-op; the next tick syncs again.
    /// </summary>
    public void Sync()
    {
        if (_syncing) return;
        _syncing = true;
        try { SyncNow(); }
        finally { _syncing = false; }
    }

    private void SyncNow()
    {
        if (Held) return;
        var clients = _tracker.Clients;
        var changed = false;

        SyncCompactLists();

        foreach (var stale in _tiles.Keys.Where(h => clients.All(c => c.Handle != h)).ToList())
        {
            CloseTile(_tiles[stale]);
            _tiles.Remove(stale);
            changed = true;
        }

        foreach (var stale in _listEffects.Keys.Where(h => clients.All(c => c.Handle != h)).ToList())
            _listEffects.Remove(stale);

        foreach (var client in clients)
        {
            // Somebody in a group being shown as a list has no preview of their
            // own: the list is instead of them, not as well as them.
            if (InCompactList(client.EffectiveCharacter))
            {
                if (_tiles.TryGetValue(client.Handle, out var listed))
                {
                    CloseTile(listed);
                    _tiles.Remove(client.Handle);
                    changed = true;
                }
                continue;
            }

            if (_tiles.TryGetValue(client.Handle, out var existing))
            {
                AdoptCharacter(existing, client);
                continue;
            }

            _tiles[client.Handle] = CreateTile(client);
            changed = true;
        }

        // A window coming or going leaves a hole in the stack, or a new end to it.
        if (changed) LayoutUnplaced();
    }

    // ---- the tiles ------------------------------------------------------------

    private Tile CreateTile(EveClient client)
    {
        var settings = _config.Preview;
        var key = client.EffectiveCharacter;
        var width = PreviewSettings.WidthForScale(EffectiveScale(key));

        var thumb = new ThumbnailWindow
        {
            Width  = width,
            Height = width / DefaultAspect,
            SkipGesture = MouseSkipGesture(),
            HotGesture = MouseHotGesture(),
            ClientAreaOnly = settings.ClientAreaOnly,
            ClickThrough = !settings.Unlocked,
            RoundCorners = settings.RoundCorners,
        };

        thumb.SetIdleFrame(Colours.FrameFor(key));
        thumb.SetActiveStyle(settings.ActiveStyle, settings.ActiveSpeed, settings.ActiveThickness);

        // A client the tool cannot switch from a hotkey - it outranks us - wears
        // SKIP across a dim, so it is plain which window the rotation will pass
        // by. Read once here: integrity does not change while the process lives.
        thumb.SetLocked(Diagnostics.Elevation.Outranks(client.Handle));

        var placed = false;

        if (key.Length > 0 && _config.SavedGeometry(key) is { Positioned: true } saved)
        {
            var home = OnScreen(saved, thumb);
            thumb.Left = home.X;
            thumb.Top  = home.Y;
            placed = true;
        }
        else
        {
            // Onto the end of the stack of previews nobody has arranged. The
            // caller lays the whole stack out again once this one is in it.
            var loose = _tiles.Values.Count(t => !t.Placed);
            var slot = Slot(loose, loose + 1, thumb.Width, thumb.Height, null);
            thumb.Left = slot.X;
            thumb.Top  = slot.Y;
        }

        thumb.Caption = EffectiveLabel(key, client.Character);
        thumb.ShowCaption = settings.ShowLabels;

        // A tile that never shows its picture never shows it at all - not for the first fade.
        thumb.SetPicture(settings.Picture != PreviewPicture.Never, instantly: true);

        var tile = new Tile
        {
            Thumb = thumb,
            Handle = client.Handle,
            Character = client.Character,
            Key = key,
            AccountPlacement = _config.SharedPlacementKey(key),
            Placed = placed,
            StartedAt = client.StartedAt,
            ProcessId = client.ProcessId,
        };

        // Read from the tile, not from the local. A preview created while its client
        // sat on the character screen has no name yet, and a closure over the name
        // it had then would go on reporting nothing for the rest of the session -
        // which is exactly what happened after a full relaunch: every preview was
        // built before anybody logged in, so the gesture had nobody to bench.
        thumb.HotRequested += () =>
        {
            if (tile.Key.Length > 0) HotRequested?.Invoke(tile.Key);
        };

        thumb.SkipRequested += () =>
        {
            if (tile.Key.Length > 0) SkipRequested?.Invoke(tile.Key);
        };

        thumb.Activated2 += () =>
        {
            if (!_config.Preview.ClickToSwitch) return;
            if (tile.Handle == IntPtr.Zero) return;

            SwitchTo(tile.Handle, $"click on {(tile.Character.Length > 0 ? tile.Character : "a login screen")} ({thumb.ClickLagMs} ms late)");
        };

        thumb.Moved += () => SavePlacement(tile);
        thumb.SnapNeighbours = NeighbourRects;

        // The wheel drives the same 1-100 dial as the settings slider rather than
        // resizing the window behind the setting's back.
        thumb.WheelNudged += direction =>
        {
            var next = Math.Clamp(EffectiveScale(tile.Key) + direction,
                PreviewSettings.MinScale, PreviewSettings.MaxScale);
            SetClientScale(tile.Key, next);
            ScaleChanged?.Invoke(tile.Key);
        };

        DressSkipped(tile);

        // Not shown if it would be put away again on the next tick. A client
        // appearing while the player is in a browser, with "hide while EVE is
        // not in front" on, used to flash its preview at them for up to a
        // second before the tick took it back.
        //
        // Such a preview gets its window and nothing more; the tick shows it.
        // Hidden-then-Show() was not that: WPF hides a window on a later turn of
        // the dispatcher, after Show() had already set it back to Visible, so the
        // preview was off the screen while saying it was on. Once EVE, or this
        // tool's own window, came to the front the tick saw nothing to change,
        // and the standing check reported "not on screen though shown" for
        // every such preview.
        if (!_overlaysVisible || EveIsInactive(_tracker.Clients))
        {
            thumb.Visibility = Visibility.Hidden;
            new System.Windows.Interop.WindowInteropHelper(thumb).EnsureHandle();
        }
        else
        {
            thumb.Show();
        }

        thumb.SetSource(client.Handle);

        Diagnostics.DevLog.Note("tile", $"+ {Diagnostics.WindowFacts.Hex(client.Handle)} '{key}' {width:0}px at {thumb.Left:0},{thumb.Top:0}");
        return tile;
    }

    /// <summary>
    /// Follows who is flying a window without ever moving its preview.
    ///
    /// Swapping pilots or dropping to the character screen leaves the window - and
    /// therefore the preview - exactly where it was. The only time a preview is
    /// repositioned is the first time a pilot appears in a window that is still
    /// sitting on its default cascade spot: launching every client and then logging
    /// in one by one has to end with the saved layout, not with a default one.
    /// </summary>
    private void AdoptCharacter(Tile tile, EveClient client)
    {
        // Whoever is flying the window, or - once they log out - whoever was. The
        // window keeps its identity through a character screen, so its position,
        // its size, its colour and its place in the rotation are all still there
        // when somebody logs back in.
        var name = client.EffectiveCharacter;

        // A window that changed pilot may have changed colour with them.
        tile.Thumb.SetIdleFrame(Colours.FrameFor(name));

        var sameFace = tile.Character == client.Character;
        tile.Character = client.Character;
        tile.Thumb.SetSource(client.Handle);

        if (name.Length == 0) return;
        var account = _config.SharedPlacementKey(name);
        var scopeChanged = account != tile.AccountPlacement;
        if (string.Equals(tile.Key, name, StringComparison.OrdinalIgnoreCase) && !scopeChanged)
        {
            // Same slot, but the caption has to follow somebody logging in or out -
            // and only then. This runs every second, as the tick does, and the
            // tick writes the name with what stands after it: "(disconnected)",
            // the system, the readings. Writing the bare name here each time
            // took those off and the tick put them back, once a second.
            if (!sameFace) tile.Thumb.Caption = EffectiveLabel(tile.Key, tile.Character);
            return;
        }

        tile.Key = name;
        tile.AccountPlacement = account;
        if (scopeChanged) tile.Placed = false;

        // A pilot arriving in this window brings their own place with them,
        // whatever the window was doing before - sitting in the stack, or
        // dragged somewhere as a nameless login screen. A pilot with no saved
        // place leaves the window where it is.
        if (_config.SavedGeometry(tile.Key) is { Positioned: true } saved)
        {
            var home = OnScreen(saved, tile.Thumb);
            tile.Thumb.Left = home.X;
            tile.Thumb.Top = home.Y;
            tile.Placed = true;

            // One left the stack for its remembered place; the rest close up.
            LayoutUnplaced();
        }

        tile.Thumb.Caption = EffectiveLabel(tile.Key, tile.Character);
        ApplySizes();
    }

    /// <summary>
    /// The name this window's preview settings are filed under - its current pilot,
    /// or the last one seen in it. Null if the window is not a tracked client, or
    /// has never had anyone logged in.
    /// </summary>
    public string? KeyOf(IntPtr handle) =>
        _tiles.TryGetValue(handle, out var tile) && tile.Key.Length > 0 ? tile.Key : null;

    private const double DefaultAspect = 16.0 / 9.0;

    /// <summary>
    /// Every other on-screen overlay, for the magnetic drag. Hidden ones are left
    /// out deliberately: snapping to something the player cannot see reads as the
    /// window sticking for no reason.
    /// </summary>
    private IReadOnlyList<Rect> NeighbourRects(object self)
    {
        var rects = new List<Rect>();

        void Add(ThumbnailWindow window)
        {
            if (ReferenceEquals(window, self)) return;
            if (window.Visibility != Visibility.Visible) return;

            // Device pixels, to match the coordinate space the drag works in.
            if (window.TryGetDeviceRect(out var rect)) rects.Add(rect);
        }

        void AddList(CompactList list)
        {
            if (ReferenceEquals(list, self)) return;
            if (list.Visibility != Visibility.Visible) return;
            if (list.TryGetDeviceRect(out var rect)) rects.Add(rect);
        }

        foreach (var tile in _tiles.Values) Add(tile.Thumb);
        foreach (var (_, window) in _pinned) Add(window);

        // A list is an overlay among overlays: previews stick to it and it
        // sticks to them, or it is the one window on the desk you line up by eye.
        foreach (var list in _lists.Values) AddList(list);

        return rects;
    }

    private static void CloseTile(Tile tile)
    {
        Diagnostics.DevLog.Note("tile", $"- {Diagnostics.WindowFacts.Hex(tile.Handle)} '{tile.Key}'");
        try { tile.Thumb.Close(); } catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); }
    }

    private static bool IsOurWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        Interop.NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
        return pid == (uint)Environment.ProcessId;
    }

    // ---- the tick -------------------------------------------------------------

    /// <summary>
    /// True when previews should stand down because the player is not in EVE -
    /// another application in front, or every client minimised.
    /// </summary>
    private bool EveIsInactive(IReadOnlyList<EveClient> clients) =>
        _config.Preview.HideWhenEveInactive && !ForegroundState.InEve(clients);

    /// <summary>
    /// Why no preview is on the screen right now, when the reason is the tool's
    /// rather than the absence of clients - for the one place that says so. It
    /// used to be pieced together from the status line, a switch on one page
    /// and a button on another; most often the answer was "EVE is not in
    /// front", and the player was looking at this window, not at EVE.
    /// </summary>
    public PreviewsAway WhyAway(IReadOnlyList<EveClient> clients)
    {
        if (Held) return PreviewsAway.SafeStart;
        if (clients.Count == 0) return PreviewsAway.None;
        if (!_overlaysVisible) return PreviewsAway.PutAway;
        if (EveIsInactive(clients)) return PreviewsAway.EveNotInFront;
        return PreviewsAway.None;
    }

    /// <summary>A tick is under way; one asked for meanwhile is owed, and run after it.</summary>
    private bool _ticking, _tickOwed;

    /// <summary>
    /// One tick at a time. The foreground announcement ticks the moment it comes,
    /// and Windows delivers it whenever this thread waits - and making a window,
    /// which a tick can do, waits. A tick inside a tick showed an overlay from
    /// inside its own first show (build 84); now the inner one waits its turn.
    /// </summary>
    private void Tick()
    {
        if (_ticking)
        {
            if (!_tickOwed)
            {
                _tickOwed = true;
                _timer.Dispatcher.BeginInvoke(new Action(() => { _tickOwed = false; Tick(); }));
            }
            return;
        }

        _ticking = true;
        try { TickNow(); }
        finally { _ticking = false; }
    }

    private void TickNow()
    {
        Diagnostics.HangWatch.Doing("the previews' tick");
        var laps = Diagnostics.UiTiming.Start();

        // Whose account a pilot is on is asked several times a preview here -
        // for the skipped look, for the label - and nothing changes it within
        // one tick: each pilot is worked out once (AppConfig.RememberAccounts).
        using var accounts = _config.RememberAccounts();
        var clients = _tracker.Clients;
        SyncPinnedRegions();
        var now = DateTime.UtcNow;

        // The reaction dial, read once a tick: every reading until the next one
        // uses the same smoothing, whichever surface asks.
        if (Stats is not null) Stats.Window = _config.Readings.Reactivity;
        var standDown = !_overlaysVisible || EveIsInactive(clients);
        if (Diagnostics.DevLog.Enabled && standDown != _devStandDown)
        {
            _devStandDown = standDown;
            Diagnostics.DevLog.Note("vis",
                $"standDown={standDown} overlaysVisible={_overlaysVisible} eveInactive={EveIsInactive(clients)} " +
                $"front={Diagnostics.WindowFacts.Hex(Interop.NativeMethods.GetForegroundWindow())}");
        }
        var active = ActiveHandle();

        // The nameless windows are told apart by a number in launch order - the
        // same order the login-screen rotation steps through, so "next" on the
        // keys and "next" on the screen agree.
        var ordinal = BlankOrdinals();

        // Who is not where their fleet is: once a tick, for every tile at once.
        var astray = Astray(clients, now);
        laps.Mark("setup");

        foreach (var tile in _tiles.Values)
        {
            // A preview being dragged owns its own geometry until the button comes
            // up; touching it here fights the drag and looks like stutter.
            if (tile.Thumb.IsDragging) continue;

            var client = clients.FirstOrDefault(c => c.Handle == tile.Handle);
            if (client is null) continue;

            var isActive = tile.Handle == active;

            var hideBecauseActive = _config.Preview.HideActiveClientThumbnail && isActive;
            var visible = !standDown && !hideBecauseActive;

            var want = visible ? Visibility.Visible : Visibility.Hidden;
            var turned = tile.Thumb.Visibility != want;
            if (turned) tile.Thumb.Visibility = want;

            // Every preview, shown or hidden, kept on its footing: one that lost
            // its place above everything sat under the game with its labels
            // over it, and a hidden one must not leave its labels behind.
            //
            // Not on the tick that just showed or hid it: the window is still on
            // its way, and asking then wrote "not on screen though shown" into
            // the error log every time the previews came back.
            if (!turned && tile.Thumb.KeepStanding() is { } wrong)
            {
                Diagnostics.DevLog.Note("tile", $"'{tile.Key}' {Diagnostics.WindowFacts.Hex(tile.Handle)}: {wrong} - put back");
                if (++_standingFixes <= 3)
                    Diagnostics.Problems.PreviewAstray.Report($"'{tile.Key}' {wrong}, front was {Diagnostics.WindowFacts.Describe(Interop.NativeMethods.GetForegroundWindow())}");
            }

            laps.Mark("standing");
            if (!visible) continue;

            // Fade is a property of the window, but being benched is a property of
            // the pilot - so the two come apart the moment somebody else logs into
            // that window. Deriving it here rather than remembering to refresh it
            // at every place a pilot can change means it cannot drift: the window
            // that used to hold a benched pilot goes back to full strength on its
            // own. The setter ignores a value it already has, so this costs nothing.
            DressSkipped(tile);

            if (!tile.Sized)
            {
                ApplySizes();
                tile.Sized = true;
            }

            // A blank mirror looks the same whatever the reason for it, and the
            // same as a broken tool. One word at the end of the caption is the
            // difference between "this is why" and "something is wrong".
            var caption = ordinal.TryGetValue(tile.Handle, out var n)
                ? L.T("SlotNumbered", n)
                : EffectiveLabel(tile.Key, tile.Character);

            // Losing the server comes first. A disconnected window mirrors and
            // switches like any other, so it is the one state nothing else on
            // screen can show, and the one worth the space.
            var note = client.Dropped ? L.T("HealthDropped") : HealthNote(client.Health);
            tile.Thumb.Caption = Captioned(tile, note is null ? caption : $"{caption} ({note})", now);
            PaintCaptionAlert(tile, now);
            laps.Mark("caption");

            // The solar system on the tile, faded in on a jump. Its own surface
            // toggle. It does not stand down for an alert here: the foot of the
            // tile is its own and the meter's, the column of words stops above
            // them, so there is never an alert "on the same spot" - and a label
            // that came and went moved the meter with it.
            //
            // The system stands over the picture too, as the name does: it says
            // who is where, not what happened. The readings and the notifications
            // only on a plain tile: no event is drawn over a client's picture.
            tile.Thumb.SetSystem(
                SystemLabelFor(tile.Character, now, alertActive: false, s => s.OnTile),
                astray.Contains(tile.Character));
            laps.Mark("system");
            var plain = PlainNow(tile, now);
            if (plain) tile.Clean = false;

            // The readings: the numbers in the corner every second; the wash
            // only while no notification owns it.
            if (plain && !tile.Effects.Any) ApplyReading(tile, now);
            else ReadMeter(tile, now);
            laps.Mark("readings");

            // A dropped client keeps its ring for as long as it is down. An
            // alert flash lasts three seconds because the thing it announced
            // is over in three seconds; losing the server is a state, and a
            // state that stops showing itself is a state nobody notices.
            if (Diagnostics.DevLog.Enabled && isActive)
                Diagnostics.DevLog.Note("tick",
                    $"{tile.Character} active: effects={tile.Effects.Any} dropped={client.Dropped} -> active frame");

            PaintRing(tile, client, isActive);


            // Previews butted together share a border, so whichever window is
            // higher draws it. A ring on the client in front must not be the
            // one underneath, or it shows on two sides and not the other two.
            if (isActive) Raise(tile);
            laps.Mark("ring");

            // No UpdateThumbnail here. The destination rectangle is expressed in
            // the preview's own client area, so it does not change when the window
            // moves - only when it resizes, which the window reports for itself.
            // Pushing it every tick was pure overhead on the UI thread.
        }

        // A list is an overlay like any other: the key that puts the previews
        // away puts it away, and "hide while EVE is not in front" hides it too.
        // Both were asked for by name - a compact list that stayed on top of a
        // browser would be the one overlay that ignores the switches.
        foreach (var list in _lists.Values)
        {
            var wanted = standDown ? Visibility.Hidden : Visibility.Visible;
            if (list.Visibility != wanted) { list.Visibility = wanted; continue; }

            // On its footing, like every preview; not on the tick that showed it.
            if (list.KeepStanding() is not { } wrong) continue;
            Diagnostics.DevLog.Note("list", $"{wrong} - put back");
            if (++_standingFixes <= 3)
                Diagnostics.Problems.PreviewAstray.Report($"a compact list {wrong}, front was {Diagnostics.WindowFacts.Describe(Interop.NativeMethods.GetForegroundWindow())}");
        }

        // And the mirror a line opened goes with it: it is a hover that nobody
        // can be hovering any more.
        if (standDown) _peek?.Hide();

        // The lists are told the slower things here - who is in game, the
        // readings, whose window is in front - and the fast ones on the pulse.
        PaintCompactLists(now);
        laps.Mark("lists");

        ApplyCropVisibility();
        laps.Mark("crops");
        laps.Sample("tick", $"{_tiles.Count} previews", fromMs: 30);

        _lookStandDown = standDown;
        _lookActive = active;
        _ringOn = active;
    }

    /// <summary>
    /// Puts a preview above its neighbours, once per change of who is in front.
    ///
    /// Only matters since previews overlap by a border: the ring of the client
    /// in front is drawn in the shared pixels, and if a neighbour sits above it
    /// the ring is missing along that edge. Without activation - these windows
    /// never take the foreground, which is the whole reason the player can click
    /// through them to the game.
    /// </summary>
    private void Raise(Tile tile)
    {
        if (tile.Handle == _raised) return;
        _raised = tile.Handle;

        var hwnd = tile.Thumb.Self;
        if (hwnd == IntPtr.Zero) return;

        OctoPreview.Interop.NativeMethods.SetWindowPos(
            hwnd, OctoPreview.Interop.NativeMethods.HWND_TOPMOST, 0, 0, 0, 0,
            OctoPreview.Interop.NativeMethods.SWP_NOMOVE |
            OctoPreview.Interop.NativeMethods.SWP_NOSIZE |
            OctoPreview.Interop.NativeMethods.SWP_NOACTIVATE);
    }

    /// <summary>How many previews have been found off their footing this session; the first few go to errors.log as well.</summary>
    private int _standingFixes;

    /// <summary>Whose preview was last brought above its neighbours.</summary>
    private IntPtr _raised = IntPtr.Zero;

    // ---- the ring -------------------------------------------------------------

    /// <summary>Which client the ring belongs on; see <see cref="ActiveClient"/>.</summary>
    private readonly ActiveClient _active;

    /// <summary>
    /// Raised when the ring stops following requests because they stopped being
    /// answered, and again when they start being answered. The window says so
    /// in the status line.
    /// </summary>
    public event Action<bool>? SwitchesUnanswered;

    /// <summary>
    /// Where "what is in front" comes from. The shell, always, outside a test -
    /// and a test cannot make Windows put a client in front on demand, so the
    /// one question this logic asks is the one it can be asked.
    /// </summary>
    public Func<IntPtr>? ForegroundSource { get; set; }

    /// <summary>The clock the ring reads how long a request has waited by; for the same tests.</summary>
    public Func<DateTime>? ClockSource { get; set; }

    private IntPtr Foreground() =>
        ForegroundSource?.Invoke() ?? ForegroundState.Front();

    /// <summary>
    /// Re-reads the front as if the shell had just announced it. Called when a
    /// switch is seen to have landed: the announcement for that window can come
    /// before the window has the front, and none follows once it does.
    /// </summary>
    public void RecheckForeground()
    {
        if (_recheckDue) return;
        _recheckDue = true;

        // Right away when the last one was a while ago - the highlight lands with
        // the window - and otherwise once the gap has passed, for everything that
        // came in meanwhile.
        var waitMs = RecheckGapMs - (Environment.TickCount64 - _recheckedAt);
        if (waitMs <= 0) _timer.Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(RecheckNow));
        else
        {
            _recheck ??= NewRecheckTimer();
            _recheck.Interval = TimeSpan.FromMilliseconds(waitMs);
            _recheck.Start();
        }
    }

    /// <summary>
    /// One look at the foreground for every announcement that came in since the
    /// last, at most every <see cref="RecheckGapMs"/> ms.
    ///
    /// 02.12, a tester holding the rotation key: twenty switches a second, each
    /// announced twice - by the shell and by the switch landing - and each
    /// announcement ran the whole tick of fourteen previews at once, inside the
    /// shell's callback. On his desk, the graphics card at its limit, a tick took
    /// some 65 ms: they piled up, and the roll stood still for 0.3-1.5 s while
    /// the window thread caught up, with nothing slow enough to be named.
    /// </summary>
    private const long RecheckGapMs = 100;

    private bool _recheckDue;
    private long _recheckedAt = long.MinValue / 2;
    private DispatcherTimer? _recheck;

    private DispatcherTimer NewRecheckTimer()
    {
        var timer = new DispatcherTimer(DispatcherPriority.Normal, _timer.Dispatcher);
        timer.Tick += (_, _) => { timer.Stop(); RecheckNow(); };
        return timer;
    }

    private void RecheckNow()
    {
        _recheckDue = false;
        _recheckedAt = Environment.TickCount64;
        LookNow();
        ForegroundChanged?.Invoke();
    }

    /// <summary>What the last tick or look stood on: whether the previews stood down, and which client was in front.</summary>
    private bool _lookStandDown;
    private IntPtr _lookActive;

    /// <summary>
    /// The client the highlight was last painted on, by whoever painted it. A
    /// press moves it without a look, so a look that finds the front where it
    /// left it still has to bring a highlight that went ahead back.
    /// </summary>
    private IntPtr _ringOn;

    /// <summary>
    /// The foreground changed: the ring moves from the tile that had it to the
    /// tile that has it now, and the new one comes up over its neighbours.
    /// Nothing else on a tile depends on which window is in front - the names,
    /// systems and readings come with the tick, once a second.
    ///
    /// 02.12: this used to be the whole tick of every preview, some 65 ms on
    /// a tester's desk, up to ten times a second through a held roll. The whole
    /// tick still runs when the change is bigger than the ring: the previews
    /// standing down or coming back (EVE left or entered), or a setting that
    /// hides the tile in front - previews then come into view, and they show
    /// what the tick says, not what it said while they were hidden.
    /// </summary>
    private void LookNow()
    {
        var clients = _tracker.Clients;
        var standDown = !_overlaysVisible || EveIsInactive(clients);
        if (_ticking || standDown != _lookStandDown || _config.Preview.HideActiveClientThumbnail)
        {
            Tick();
            return;
        }

        var active = ActiveHandle();
        if (standDown || (active == _lookActive && active == _ringOn)) return;

        Diagnostics.HangWatch.Doing("the previews' look at the front");
        var laps = Diagnostics.UiTiming.Start();
        var gone = new[] { _lookActive, _ringOn }.Where(h => h != active).Distinct().ToList();
        _lookActive = active;
        MarkLists(active);

        foreach (var handle in gone.Append(active))
        {
            if (handle == IntPtr.Zero || !_tiles.TryGetValue(handle, out var tile)) continue;
            if (tile.Thumb.IsDragging || tile.Thumb.Visibility != Visibility.Visible) continue;

            var isActive = handle == active;
            PaintRing(tile, clients.FirstOrDefault(c => c.Handle == handle), isActive);
            if (isActive) Raise(tile);
        }
        laps.Mark("ring");
        laps.Sample("look", Diagnostics.WindowFacts.Hex(active), fromMs: 20);
    }

    /// <summary>
    /// Records that the player asked to be taken to a client, and shows it at
    /// once - the ring follows the hand, not the shell's queue of activations.
    /// </summary>
    public void NoteSwitchIntent(IntPtr handle) => HighlightActive(_active.Asked(handle));

    /// <summary>
    /// Takes the player to a client: the request written down, Windows asked,
    /// and only then the ring painted.
    ///
    /// The request is recorded before focus is handed away, or the ring would
    /// follow the shell's queue of activations instead of the hand. The paint
    /// used to come before the asking too, and painting means showing the
    /// frame's own window - 15-50 ms on the players' desks (dev logs of 02.12) -
    /// spent in front of every switch, on the thread the next click waits for.
    /// The client takes longer than that to come forward, so the ring still
    /// arrives first.
    /// </summary>
    /// <param name="why">Who asked, for the switch log.</param>
    public void SwitchTo(IntPtr handle, string why)
    {
        var laps = Diagnostics.UiTiming.Start();
        var ring = _active.Asked(handle);
        WindowSwitcher.Focus(handle, why);
        laps.Mark("ask");
        HighlightActive(ring);
        laps.Mark("ring");
        laps.Sample("switch", why, fromMs: 20);
    }

    /// <summary>
    /// Which window the highlight should be on: the one asked for while a switch
    /// is still in flight, otherwise whatever is genuinely in front.
    /// </summary>
    private IntPtr ActiveHandle() => _active.Current();

    /// <summary>
    /// The ring a client wears while the server is gone. Not configurable and
    /// not one of the palette colours on purpose: this one is not decoration,
    /// and it has to mean the same thing on everybody's screen.
    /// </summary>
    private static readonly Color DroppedColour = Color.FromRgb(230, 60, 60);

    /// <summary>Puts the active-client frame on one preview and takes it off the others, at once, on a press.</summary>
    private void HighlightActive(IntPtr handle)
    {
        using var accounts = _config.RememberAccounts();   // every press: each pilot's account once
        var clients = _tracker.Clients;
        foreach (var tile in _tiles.Values)
        {
            if (tile.Thumb.Visibility != Visibility.Visible) continue;

            PaintRing(tile, clients.FirstOrDefault(c => c.Handle == tile.Handle),
                      handle != IntPtr.Zero && tile.Handle == handle);
        }

        // The same press, the same moment: a line is a preview of its pilot.
        MarkLists(handle);
    }

    /// <summary>Moves the outline in every compact list, and notes where the highlight is now.</summary>
    private void MarkLists(IntPtr handle)
    {
        if (handle != _ringOn && _lists.Count > 0 && Diagnostics.DevLog.Enabled)
            Diagnostics.DevLog.Note("list", $"outline on {Diagnostics.WindowFacts.Hex(handle)}");

        _ringOn = handle;
        foreach (var list in _lists.Values) list.MarkActive(handle);
    }

    /// <summary>
    /// The ring a tile wears: the active frame on the client in front, the
    /// dropped tint on one that lost the server, nothing otherwise. The active
    /// frame comes first - whatever else is true of a client, which one the
    /// player is in is the question the ring answers - and a notification never
    /// draws here at all (see <see cref="AlertLook"/>).
    /// </summary>
    private void PaintRing(Tile tile, EveClient? client, bool isActive)
    {
        if (isActive)                     tile.Thumb.SetActiveHighlight(Colours.ActiveFor(tile.Key));
        else if (client?.Dropped == true) tile.Thumb.SetHighlight(DroppedColour);
        else                              tile.Thumb.ClearHighlight();
    }

    // ---- the switches ---------------------------------------------------------

    public void ToggleOverlays()
    {
        Diagnostics.DevLog.Note("ui", $"overlays toggled: now {(!_overlaysVisible ? "on" : "off")}");
        _overlaysVisible = !_overlaysVisible;
        _config.Preview.FloatingPreviews = _overlaysVisible;
        Save();
        Tick();
    }

    public bool OverlaysVisible => _overlaysVisible;

    /// <summary>Locks the overlays so they ignore the mouse, or unlocks them for repositioning.</summary>
    public void ToggleLock()
    {
        _config.Preview.Unlocked = !_config.Preview.Unlocked;
        Diagnostics.DevLog.Note("ui", $"lock toggled: now {(_config.Preview.Unlocked ? "unlocked" : "locked")}");

        foreach (var tile in _tiles.Values)
            tile.Thumb.SetClickThrough(!_config.Preview.Unlocked);

        foreach (var (region, window) in _pinned)
            window.SetClickThrough(LetsClicksThrough(region));

        // A compact list is an overlay like the rest of them, and the lock is
        // about the whole screenful rather than about previews in particular.
        foreach (var list in _lists.Values)
            list.SetClickThrough(!_config.Preview.Unlocked);

        Save();
    }

    public bool Unlocked => _config.Preview.Unlocked;

    /// <summary>Asks for the settings to be written down.</summary>
    private void Save() => _config.TrySave();

    public void Dispose()
    {
        _foreground.Dispose();
        _timer.Stop();
        _pulse.Stop();
        foreach (var tile in _tiles.Values) CloseTile(tile);
        _tiles.Clear();

        foreach (var (_, window) in _pinned)
        {
            try { window.Close(); } catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); }
        }
        _pinned.Clear();

        foreach (var list in _lists.Values)
        {
            try { list.Close(); } catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); }
        }
        _lists.Clear();

        try { _peek?.Close(); } catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); }
        _peek = null;
    }
}
