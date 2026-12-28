using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using OctoPreview.Alerts;
using OctoPreview.Clients;
using OctoPreview.ClientSettings;
using OctoPreview.Config;
using OctoPreview.Controls;
using OctoPreview.Diagnostics;
using OctoPreview.Hotkeys;
using OctoPreview.Localization;
using OctoPreview.Logs;
using OctoPreview.Logs.Report;
using OctoPreview.Preview;
using OctoPreview.Tray;

namespace OctoPreview;

/// <summary>
/// The control panel, and the place where the parts of the tool are put
/// together: the tracker that finds the clients, the previews that float over
/// them, the hotkeys, the log watchers and the alert engine are all made here
/// and introduced to each other here.
///
/// The window itself is a settings screen. The previews that actually get used
/// in game are the floating always-on-top windows, not anything in this one.
///
/// Three files: this one builds the window and keeps the status line and the
/// feed; MainWindow.Rotations.cs is what happens to groups, profiles and
/// hotkeys; MainWindow.Lifecycle.cs is starting, restarting and leaving.
/// </summary>
public sealed partial class MainWindow : Window
{
    /// <summary>The red of a client that has just gone.</summary>
    private static readonly Color LostColour = Color.FromRgb(206, 84, 74);

    private readonly AppConfig _config;
    private readonly ClientTracker _tracker;
    private readonly GroupService _groupService;
    private readonly PreviewManager _previews;
    private readonly HotkeyManager _hotkeys = new();

    private readonly LogFolders _folders;
    private readonly GameLogWatcher _logs;
    private readonly ChatLogWatcher _chats;
    private readonly ReportService _reports;
    private readonly AlertEngine _alerts;
    private readonly LiveStats _stats = new();
    private readonly LocationTracker _location = new();

    /// <summary>Who shot and went quiet while the fleet still shoots. See Alerts/FireWatch.</summary>
    private readonly FireWatch _fire = new();

    /// <summary>The player's intel channels: a system of their list named there is a notification.</summary>
    private readonly IntelWatch _intel = new();

    /// <summary>The channels the intel rule's page offers, and when the folder was last listed for them.</summary>
    private (IReadOnlyList<string> Names, DateTime At) _recentChannels = (Array.Empty<string>(), DateTime.MinValue);

    /// <summary>Pilots' character ids, from the log names, and their faces from CCP's image server.</summary>
    private readonly PilotIds _pilotIds;
    private readonly Portraits _portraits;

    /// <summary>The modules' icons for the notification rules, from the same server and the same switch.</summary>
    private readonly EveImages _moduleIcons;
    private readonly DemoStand _demo;
    private readonly MeterFeeder _meterFeeder;

    private readonly InactiveSweep _sweep;
    private readonly AfterClose _afterClose;
    private readonly LostClients _lost = new();

    /// <summary>What the tool and the clients are costing, for the status line.</summary>
    private readonly ResourceMeter _meter = new();

    /// <summary>Looks for clients once a second.</summary>
    private readonly DispatcherTimer _refresh;

    // The pages. Null only while the window is still being put together.
    private PreviewsPanel? _previewsPanel;
    private LogToolPanel? _logTool;
    private LogsPanel? _logsPanel;
    private Killmails.KillFeed? _killFeed;
    private Killmails.KillStream? _killStream;
    private AlertsPanel? _alertsPanel;

    private readonly AlertFeed _feed = new();
    /// <summary>Made once the language is known: its build caption is written at construction.</summary>
    private readonly StatusLine _status;
    private Kraken? _kraken;

    private TrayIcon? _tray;

    /// <summary>Set from config: the window is created but never shown at startup.</summary>
    public bool StartHidden { get; }

    public MainWindow()
    {
        Title  = Branding.Shown.Length > 0 ? $"OctoPreview {Branding.Shown}" : "OctoPreview";

        var (width, height) = DefaultSize();
        Width  = width;
        Height = height;
        (MinWidth, MinHeight) = SmallestFor(SystemParameters.WorkArea.Size);
        Background = Ui.Window;

        // The title bar, Alt-Tab and the taskbar button all read this one, and all
        // three sit on shell chrome - so it follows the shell's theme.
        Icon = Branding.WindowIcon();
        Branding.Watch();

        // The title bar is chrome Windows draws, and by default it draws it light -
        // a white cap on a charcoal tool. It also decides which inking of the icon
        // belongs there, so it cannot be left to chance.
        SourceInitialized += (_, _) =>
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            Interop.Dwm.UseDarkTitleBar(hwnd);
            Interop.Dwm.RoundCorners(hwnd);
        };

        // The window draws its own top bar (Controls.TitleBar): the frame stays
        // Windows' - resizing, the shadow, snapping - and the caption is ours.
        // A one-pixel glass edge at the foot keeps the shadow and the corners.
        System.Windows.Shell.WindowChrome.SetWindowChrome(this, new System.Windows.Shell.WindowChrome
        {
            CaptionHeight = TitleBar.BarHeight,
            ResizeBorderThickness = SystemParameters.WindowResizeBorderThickness,
            GlassFrameThickness = new Thickness(0, 0, 0, 1),
            CornerRadius = new CornerRadius(0),
            UseAeroCaptionButtons = false,
        });

        Branding.Changed += () => Dispatcher.BeginInvoke(() => Icon = Branding.WindowIcon());

        _config   = AppConfig.Load();

        // The player's accent, before a single control that wears it is built.
        Ui.UseAccent(_config.Accent);

        // Before any window of ours exists: a render thread that died once on
        // this card is not asked to come back. See Diagnostics.RenderFailure.
        if (_config.SoftwareRender)
            RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;

        // A new session starts with the hot group empty: whoever was pulled into
        // it mid-fight last time goes back to the groups they came from, and the
        // mutes that pull set are lifted. Done before anything reads the groups.
        _config.ResetHotGroup();

        // The tracker writes the last-pilot-per-client memory into the config, so
        // a logged-out client is still recognisable after the tool restarts.
        _tracker  = new ClientTracker(_config);

        // Before a single control is built: every caption is read at construction.
        L.Current = L.Parse(_config.Language);
        LayoutSets.NameTheNameless(_config.ClientSettings);
        _status = new StatusLine();

        // A safe start says so where it is always seen.
        if (SafeStart.Active) Title += "  —  " + L.T("SafeStartTag");

        // The hot group is a fixture, not something that springs into being the
        // first time a pilot is dragged in: always present and always last, so it
        // reads as an empty rotation waiting at the bottom rather than a missing
        // one - on the groups page and on the screen alike.
        _config.EnsureHotGroup(L.T("HotGroupName"), adopt: false);
        // Not after an update: the player asked for it from the window, and the
        // window is what they expect back.
        StartHidden = _config.StartMinimisedToTray && !SafeStart.Active &&
                      !Environment.GetCommandLineArgs().Contains(Updates.InstalledUpdates.AfterUpdateArg);

        _groupService = new GroupService(_tracker, _config);
        _previews = new PreviewManager(_config, _tracker) { Held = SafeStart.Active };
        _alerts   = new AlertEngine(_config, _previews);
        _folders  = LogFolders.Resolve(_config.GameLogDirectory);
        DevLog.Note("log", $"game logs {_folders.Gamelogs} ({(_folders.GamelogsExist ? "there" : "not there")}), chat logs {_folders.Chatlogs}");
        if (_config.WatchGameLogs && !_folders.GamelogsExist) Problems.NoGameLogs.Report(_folders.Gamelogs);
        _logs     = new GameLogWatcher(_folders.Gamelogs);
        _chats    = new ChatLogWatcher(_folders.Chatlogs);
        _reports  = new ReportService(_folders);
        _pilotIds = new PilotIds(() => (_folders.Gamelogs, _folders.Chatlogs), _config.CharacterIds);
        _config.CharacterId = _pilotIds.Of;
        _config.AccountLayoutAvailable = account => _tracker.Clients
            .Where(client => client.HasCharacter && _config.AccountKey(client.Character) == account).Take(2).Count() < 2;
        _portraits = new Portraits(System.IO.Path.Combine(Storage.Folder, "portraits"), _pilotIds.Of,
                                   () => _config.ShowPortraits, Dispatcher);

        // Ids the logs gave up only now - a pilot new to this machine - get their face on the next look.
        _moduleIcons = new EveImages(System.IO.Path.Combine(Storage.Folder, "icons"), EveImages.Kind.TypeIcon,
                                     () => _config.ShowPortraits, Dispatcher);
        _pilotIds.Learnt += () => Dispatcher.BeginInvoke(() =>
        {
            RememberPilotIds();
            _previewsPanel?.RefreshFaces();
        });
        _portraits.Renewed += () => _previewsPanel?.RefreshFaces();
        if (_config.ShowPortraits) _pilotIds.Read();
        _demo     = new DemoStand(LivePilots, Feed);
        _meterFeeder = new MeterFeeder(_stats);
        _sweep    = new InactiveSweep(_config, _tracker);

        _afterClose = new AfterClose(_config, Dispatcher, () => _tracker.Clients.Count, Save);
        _afterClose.Said += (title, text, good) =>
        {
            if (good) _tray?.Tell(title, text);
            else _tray?.Notify(title, text);
        };

        // Every button in the window, including the ones inside the panels.
        Resources.Add(typeof(Button), Ui.ButtonStyle());

        // Every scroll bar in the tool. Application-wide rather than on this
        // window, so the lists inside drop-downs and menus - separate windows as
        // far as WPF is concerned - get the dark bar too.
        if (Application.Current is { } app)
        {
            app.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] = Ui.ScrollBarStyle();

            // A scrolling column keeps the keys but not Windows' dotted focus frame:
            // after a Tab or an Alt it boxed a whole column in black dashes, and the
            // column itself is not something a player picks.
            var scrollers = new Style(typeof(ScrollViewer));
            scrollers.Setters.Add(new Setter(FrameworkElement.FocusVisualStyleProperty, null));
            app.Resources[typeof(ScrollViewer)] = scrollers;

            // And every drop-down: the stock one is a white slab on this dark window.
            app.Resources[typeof(ComboBox)] = Ui.ComboBoxStyle();
            app.Resources[typeof(TextBox)] = Ui.FieldStyle();
            app.Resources[typeof(ComboBoxItem)] = Ui.ComboBoxItemStyle();
        }

        // The window's buttons on the page itself, top right, and a frame that
        // keeps a maximised window on its screen: maximised, Windows lets the
        // frame hang past the edges by its own thickness, and without this the
        // top of the page and the buttons would be cut off.
        var framed = new Grid();
        _kraken = new Kraken(_config, Save);
        framed.Children.Add(_kraken);
        framed.Children.Add(BuildLayout());
        framed.Children.Add(_kraken.CrabLayer);     // the rare crab, over the page - see Kraken
        framed.Children.Add(new TitleBar(this));
        _layers = framed;
        var frame = new Border { Child = framed };
        void Fit() => frame.Padding = WindowState == WindowState.Maximized
            ? new Thickness(SystemParameters.WindowResizeBorderThickness.Left + 4, SystemParameters.WindowResizeBorderThickness.Top + 4,
                            SystemParameters.WindowResizeBorderThickness.Right + 4, SystemParameters.WindowResizeBorderThickness.Bottom + 4)
            : new Thickness(0);
        StateChanged += (_, _) => Fit();
        Fit();
        Content = frame;

        _previews.SkipRequested += ToggleSkipEverywhere;
        _previews.RotationReordered += AfterPreviewAction;
        _previews.HotRequested += ToggleHotMembership;

        // A drag that switched the stack to its custom position has to show on
        // the schematic, or the lit cell would be lying.
        _previews.StackChanged += () => _previewsPanel?.RefreshPlacement();

        // The wheel over a floating preview edits the same dial as the slider, so
        // the panel has to follow along when it is the selected client.
        _previews.ScaleChanged += slot =>
            Dispatcher.BeginInvoke(() => _previewsPanel?.SyncScale(slot));

        // The watcher raises on its own thread. Everything the engine touches
        // from there - the rules, the tracker, the preview tiles - belongs to
        // this one, so the hop happens before the engine, not after it.
        _logs.Event += ev => Dispatcher.BeginInvoke(() =>
        {
            NoteConnection(ev);
            Feed(ev, DateTime.UtcNow);
        });
        _previews.Stats = _stats;
        _previews.Location = _location;

        // Both logs as the config has them - on unless the player turned them
        // off - or OCTOPREVIEW_DEVLOG=1 for a tester who cannot find the switch.
        EventLog.Enabled = _config.LogEvents;
        if (EventLog.Enabled) EventLog.Begin();

        DevLog.Enabled = _config.DevLog ||
            Environment.GetEnvironmentVariable("OCTOPREVIEW_DEVLOG") == "1";
        if (DevLog.Enabled) DevLog.Begin();

        // What this session is, in one line, so a log is read against the
        // settings it ran with rather than against a guess.
        DevLog.Note("life",
            $"settings {AppConfig.DefaultPath}: profile '{_config.Active.Name}' of {_config.Profiles.Count}, " +
            $"groups {_config.CharacterGroups.Count}, known pilots {_config.KnownCharacters.Count}, " +
            $"alerts on {_config.Alerts.Count(a => a.Enabled)}/{_config.Alerts.Count}, language {_config.Language}, " +
            $"hotkeys only in EVE {_config.HotkeysOnlyInEve}, minimise inactive {_config.MinimizeInactive}, " +
            $"software render {_config.SoftwareRender}, safe start {SafeStart.Active}, fake clients {FakeClients.Wanted}");
        // The Local banner is the only source that survives a wormhole, so it
        // feeds the same tracker as the game log. Stamped with arrival time here,
        // exactly as the game-log path is, so the after-a-jump window agrees.
        _chats.SystemChanged += seen => Dispatcher.BeginInvoke(() =>
        {
            _location.Note(seen.Character, seen.System, DateTime.UtcNow);
            EventLog.NoteSystem(seen.Character, seen.System, seen.When);
        });

        // What is written in the channels the intel rule follows.
        _chats.Said += line => Dispatcher.BeginInvoke(() => NoteIntel(line));

        // A client that stopped existing: said on the status line, and the
        // moment its settings files are looked at (see AfterClose).
        _tracker.Vanished += client => Dispatcher.BeginInvoke(() => NoteLost(client));
        _tracker.Vanished += client => _afterClose.ClientClosed(PilotIdOf(client.EffectiveCharacter));

        // Losing the server. This comes from the socket, not from the gamelog,
        // so it works with log watching switched off entirely - and it arrives
        // in seconds rather than in the one to twenty-six minutes the log takes.
        _tracker.ConnectionLost += client => Dispatcher.BeginInvoke(() => NoteDropped(client));
        _tracker.ConnectionRestored += _ => Dispatcher.BeginInvoke(() => UpdateStatus());
        _alerts.Raised += AppendAlert;

        // What the engine cannot work out on its own. Our own pilots, for the
        // friendly-fire rule: everyone in a client now and everyone the tool has
        // ever met, so an alt that logged off a moment ago still counts as ours.
        _alerts.IsOurs = name =>
            name.Length > 0 && (
                _tracker.Clients.Any(c => c.EffectiveCharacter.Equals(name, StringComparison.OrdinalIgnoreCase)) ||
                _config.KnownCharacters.Any(k => k.Equals(name, StringComparison.OrdinalIgnoreCase)));

        // And whether that pilot's client is the window the player is actually
        // looking at.
        _alerts.IsInFront = character =>
            _tracker.ByCharacter(character) is { HasCharacter: true } client && client.IsForeground;

        // While a gesture field is armed, every binding stands aside so the press
        // lands in the field - including a button some rotation already owns.
        GestureBox.CaptureChanged += capturing => _hotkeys.Suspend(capturing);

        // And while a crop is being drawn, for a different reason: a rotation
        // press brings a client to the front, the overlay loses focus, and it
        // cancels - so brushing a side button mid-drag loses the crop.
        RegionPicker.PickingChanged += picking => _hotkeys.Suspend(picking);

        _refresh = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1),
        };
        _refresh.Tick += (_, _) => RefreshWindows();

        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    // ---- layout ------------------------------------------------------------

    /// <summary>The frame: side menu, page, status line. Kept to switch pages from outside.</summary>
    private Shell? _shell;
    private GlobalPanel? _globalPanel;

    /// <summary>
    /// The window: the side menu and the page it opens. The pages are in the
    /// order of how often they are wanted - previews and groups, then the tools
    /// used now and then, settings at the foot. The profiles have no page of
    /// their own: they are switched and edited from the previews page.
    /// </summary>
    private UIElement BuildLayout()
    {
        var sections = new List<Shell.Section>
        {
            new("previews", "\uE8A9", L.T("TabPreviews"), BuildPreviewsTab(), Action: _previewsPanel!.HeaderAction),
            // The three tools still being shaped say so beside their names (owner, 28.12).
            new("alerts", "\uEA8F", L.T("TabAlerts"), BuildAlertsTab(), GroupStart: true, Action: _alertsPanel!.HeaderAction, Tag: L.T("TagBeta")),
            new("logs", "\uE9F9", L.T("TabLogs"), BuildLogToolTab(), Action: _logsPanel!.HeaderAction, Tag: L.T("TagBeta")),
            new("transfer", "\uE8C8", L.T("TabClientSettings"), BuildClientSettingsTab(), Action: _transfer!.HeaderAction, Tag: L.T("TagBeta")),
            new("settings", "\uE713", L.T("TabGlobal"), BuildGlobalTab(), Bottom: true),
        };

        _shell = new Shell(sections, _config.MenuCollapsed, collapsed =>
        {
            _config.MenuCollapsed = collapsed;
            Save();
        }, _status);
        _shell.UpdateAsked += OnUpdateMenuPressed;
        if (_updates is not null) ShowUpdate(_updates.State);
        _shell.Selected += key =>
        {
            DevLog.Note("ui", $"page: {key}");
        };
        _shell.Select("previews");
        return _shell;
    }

    /// <summary>
    /// One page for everything this tool puts on screen: the profile in force,
    /// the groups and the pilots on the left, and on the right whatever was
    /// picked there - a pilot, a group, every preview, a profile.
    /// </summary>
    private UIElement BuildPreviewsTab()
    {
        var panel = new PreviewsPanel(_config, _previews, _groupService, Save, _portraits);
        panel.CropRequested += PinRegionFrom;
        panel.Changed += () => { Save(); RefreshWindows(); _sweep.Schedule(); };
        panel.HotkeysChanged += () => { Save(); BindHotkeys(); };
        panel.GroupsChanged += OnGroupsChanged;
        panel.GesturesChanged += ApplyGestureSettings;
        panel.HotGroupEmptied += AfterPreviewAction;
        panel.ProfileSwitched += SwitchProfile;
        panel.ProfilesRestructured += OnProfilesRestructured;
        panel.HotkeyScopeChanged += ApplyHotkeyScope;
        panel.MinimizeInactiveChanged += () => { _sweep.Schedule(); _sweep.NoteState(); };
        panel.Import = StartImport;

        // Back to lining themselves up. The saved places live in the profile,
        // so clearing them is the window's job, not the page's.
        panel.ReturnToStackRequested += () =>
        {
            _config.BlankPlacements.Clear();
            _config.Preview.NewPreviewAnchor = PreviewAnchor.TopCentre;
            Save();

            _previews.LayoutUnplaced();
            panel.RefreshPlacementQuietly();
        };

        _previewsPanel = panel;
        return panel;
    }

    private UIElement BuildLogToolTab()
    {
        _logTool = new LogToolPanel(
            () => _reports.Current.Index,
            _config.Report,
            // Everyone the tool has ever seen, not just who is in the game
            // now: the report is about the past, and the chips must be there
            // before anything is read.
            () => _config.KnownCharacters
                .Concat(_tracker.Clients.Select(c => c.EffectiveCharacter))
                .Where(n => n.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList(),
            Save);
        _logTool.ExportFolders = _folders;
        _logTool.BuildRequested += BuildReport;
        _logTool.CancelRequested += _reports.Cancel;

        // Says "no report yet" from the first moment, and switches the button
        // off if the saved period is "own dates" with nothing typed in yet.
        DescribeReport();

        // Sessions and fights first; the report builder behind the head's main button.
        // The wall of kills: asked of zKillboard on a press, and only with the player's switch on.
        _killFeed = new Killmails.KillFeed(
            new Killmails.KillStore(System.IO.Path.Combine(Storage.Folder, "killmails.json")),
            () => _config.Killmails,
            since => Killmails.OwnPilots.Active(_folders.Gamelogs, _folders.Chatlogs, since));

        // The wall without the button (owner, 28.12): with the same switch on and a client running,
        // zKillboard's stream of every killmail is read and the player's are picked out here.
        // With the switch off, or nobody in the game, it sleeps and asks nothing.
        _killStream = new Killmails.KillStream(_killFeed, () => _idle == false,
            since => Killmails.OwnPilots.Ids(_folders.Gamelogs, since));
        _killStream.Start();

        _logsPanel = new LogsPanel(_folders, _config.Report, Save, LivePilots, _portraits, _logTool, _killFeed,
            on =>
            {
                _config.Killmails = on;
                Save();
                _globalPanel?.ShowKillmails(on);
                _killStream?.Wake();
            },
            _moduleIcons,
            // What the log files of the past gave, so a start reads only what is new (owner, 28.12).
            new Logs.Report.LogCache(System.IO.Path.Combine(Storage.Folder, "logcache"), Branding.Build));
        return _logsPanel;
    }

    /// <summary>
    /// The notifications tab: what the tool is allowed to tell you about, and what
    /// it has told you. The feed sits beside the rules on purpose - the feed is
    /// how you find out a rule is wrong, and the rule is right there to fix.
    /// </summary>
    private UIElement BuildAlertsTab()
    {
        _alertsPanel = new AlertsPanel(_config, Save, ApplyWatchPolicy, _demo.Play, _feed, _meterFeeder, LivePilots, _moduleIcons, RecentChannels);

        // The picture during a notification has one home, with every preview's settings.
        _alertsPanel.PictureSettingsRequested += () =>
        {
            _shell?.Select("previews");
            _previewsPanel?.ShowVisibility();
        };
        return _alertsPanel;
    }

    /// <summary>
    /// Carrying the game's own settings from one pilot to others. The panel
    /// lists nothing until it is opened, and writes only through
    /// ClientSettings.SettingsTransfer - with every client closed, which is why
    /// it is handed the same "close all clients" the tray has.
    /// </summary>
    private UIElement BuildClientSettingsTab()
    {
        _transfer = new ClientSettingsPanel(_config, Save, _folders, () => Dispatcher.BeginInvoke(() => CloseAllClients())) { Faces = _portraits };
        _afterClose.Held = () => _transfer is { IsVisible: true, ContradictsOrder: true };
        return _transfer;
    }

    private ClientSettingsPanel? _transfer;

    private UIElement BuildGlobalTab()
    {
        // A copy run on settings of its own (a test, a bench) is not one to start with Windows.
        var ownSettings = Environment.GetEnvironmentVariable("OCTOPREVIEW_CONFIG") is { Length: > 0 };
        IAutostart? autostart = ownSettings || FakeClients.Wanted || Environment.ProcessPath is not { Length: > 0 } exe ? null : new Autostart(exe);
        var installed = !ownSettings && !FakeClients.Wanted && Updates.InstalledUpdates.LooksInstalled(Environment.ProcessPath);
        var panel = new GlobalPanel(_config, _folders, Save, autostart, installed);
        _globalPanel = panel;
        panel.UninstallRequested += AskToUninstall;
        panel.RestartRequested += () => Restart();
        panel.StatusChanged += UpdateStatus;
        panel.KillmailsChanged += () => _killStream?.Wake();
        panel.PortraitsChanged += () =>
        {
            if (_config.ShowPortraits) _pilotIds.Read();
            _previewsPanel?.RefreshFaces();
        };
        panel.ResetRequested += ResetEverything;
        panel.ImportedProfile += id => Dispatcher.BeginInvoke(() => SwitchProfile(id));
        panel.Import = StartImport;
        panel.SettingsChosen += package => TakeSettings(package, found: false);
        panel.DeveloperModeChanged += ApplyDeveloperMode;
        panel.BackdropChanged += () => _kraken?.Refresh();
        panel.UpdatesSwitched += () => _updates?.WantedChanged();
        panel.UpdateAsked += OnUpdateAsked;
        return panel;
    }

    /// <summary>Developer mode on or off: the crops come or go, their key with them.</summary>
    private void ApplyDeveloperMode()
    {
        DevLog.Note("ui", $"developer mode {(_config.DeveloperMode ? "on" : "off")}");
        Save();
        _previews.RebuildPinnedRegions();
        BindHotkeys();
        _previewsPanel?.Refresh();
    }

    /// <summary>Asks for the settings to be written down. Cheap enough for a field that fires on every keystroke.</summary>
    private void Save() => _config.TrySave();

    /// <summary>The ids the logs gave, into the config, so the faces are there without the logs next time.</summary>
    private void RememberPilotIds()
    {
        var changed = false;
        foreach (var (name, id) in _pilotIds.Known)
        {
            if (_config.CharacterIds.TryGetValue(name, out var had) && had == id) continue;
            _config.CharacterIds[name] = id;
            changed = true;
        }
        if (changed) Save();
    }

    // ---- the clients ---------------------------------------------------------

    /// <summary>
    /// A pilot's character id: from the logs, else from the names the settings
    /// page has learnt. Null for a pilot neither has seen.
    /// </summary>
    private long? PilotIdOf(string name)
    {
        if (name.Length == 0) return null;
        if (_pilotIds.Of(name) is { } id) return id;
        foreach (var (key, known) in _config.ClientSettings.Names)
            if (string.Equals(known, name, StringComparison.OrdinalIgnoreCase) && long.TryParse(key, out var found)) return found;
        return null;
    }

    /// <summary>The pilots in the game right now are on as many accounts: remembered, for the settings page to rule out wrong guesses.</summary>
    private void NoteWhoIsTogether()
    {
        var ids = _tracker.Clients
            .Select(c => PilotIdOf(c.Character))
            .OfType<long>()
            .ToList();
        if (ids.Count > 1 && ClientSettings.AccountEvidence.SeenTogether(_config.ClientSettings, ids)) Save();
    }

    private void RefreshWindows()
    {
        HangWatch.Doing("refreshing the client list");
        var laps = UiTiming.Start();
        _tracker.Refresh(laps);
        laps.Mark("clients");
        SetIdle(_tracker.Clients.Count == 0);
        NoteWhoIsTogether();
        laps.Mark("together");

        // One pass of reading the accounts: the page, the fire check and the previews all ask.
        using var accounts = _config.RememberAccounts();
        _previewsPanel?.Refresh(laps);
        laps.Mark("page");
        CheckFire();
        laps.Mark("fire");

        // The intel rule's channels as they stand this second: the rule is
        // switched and edited in more places than one.
        _chats.Channels = IntelWatch.ChannelsOf(_config.Alerts);
        _previews.Sync();
        laps.Mark("previews");
        UpdateStatus();
        laps.Mark("status");
        laps.Report("refresh", $"{_tracker.Clients.Count} clients");
    }

    /// <summary>
    /// Every window that shot and went quiet while its fleet still shoots, once
    /// a second, through the rules like any event: the "window not shooting"
    /// rule decides what it looks like. Raised again every second while it
    /// holds, so a look that lasts "while it lasts" lasts exactly that long
    /// and goes out with the first shot; the rule's cooldown spares the ears.
    /// </summary>
    private void CheckFire()
    {
        var now = DateTime.UtcNow;
        var rule = _config.Alerts.FirstOrDefault(r => string.Equals(r.Kind, nameof(EventKind.NotShooting), StringComparison.OrdinalIgnoreCase));
        var limits = FireWatch.Limits.From(rule?.SilenceSeconds, rule?.MissileSeconds);
        var fleets = _previews.Fleets();
        var (silent, fresh) = _fire.Check(now, fleets, _location.SystemOf, limits);

        // Every silence on one line when it starts and one when it ends: how
        // long, against which pause, with what weapon and who kept shooting.
        // A player who finds it lights too early sends these, and the pause
        // on the rule is set from them.
        foreach (var pilot in fresh)
        {
            var fleet = fleets.FirstOrDefault(f => f.Contains(pilot, StringComparer.OrdinalIgnoreCase)) ?? new[] { pilot };
            DevLog.Note("fire", "stopped shooting while the fleet shoots: " + _fire.Explain(pilot, now, fleet, _location.SystemOf, limits));
        }
        foreach (var (pilot, quiet, missile) in _fire.Ended())
            DevLog.Note("fire", $"{pilot} shot again after {quiet.TotalSeconds:F0}s quiet (pause {limits.For(missile).TotalSeconds:F0}s{(missile ? ", missiles" : "")})");

        foreach (var pilot in silent)
            _alerts.Handle(new LogEvent
            {
                Timestamp = DateTime.UtcNow,   // the feed has one clock, the logs': EVE time
                Character = pilot,
                Kind = EventKind.NotShooting,
                Text = L.T("KindNotShooting"),
            });
    }

    /// <summary>
    /// One line of a followed channel, through the intel rule. Every client
    /// with the channel open sends its own copy; the first is the
    /// notification and the rest only reach their own pilot's preview.
    ///
    /// The diagnostic line carries when the game stamped the message and when
    /// it was read here, which is how the delay of the chat log is measured.
    /// </summary>
    private void NoteIntel(ChatLogWatcher.ChannelSaid line)
    {
        var rule = _config.Alerts.FirstOrDefault(r => string.Equals(r.Kind, IntelWatch.Rule, StringComparison.OrdinalIgnoreCase));
        if (rule is null) return;

        var now = DateTime.UtcNow;
        var ev = _intel.Hear(line, rule, now);
        if (ev is null)
        {
            if (_intel.Dropped.Length > 0) DevLog.Note("intel", $"{line.Channel} via {line.Listener}: {_intel.Dropped} - left alone");
            return;
        }

        DevLog.Note("intel", $"{line.Channel} via {line.Listener}: {ev.Module} named{(_intel.Written.Length > 0 ? $" (written '{_intel.Written}')" : "")} by {line.Sender}" +
                             $"{(ev.Echo ? " (a copy)" : "")}, stamped {line.When:HH:mm:ss}, read {now:HH:mm:ss.fff}");
        if (!ev.Echo) EventLog.Note(ev);
        _alerts.Handle(ev);
    }

    /// <summary>The chat channels the game has logged lately, for the intel rule's page. One walk of the folder, kept for a short while.</summary>
    private IReadOnlyList<string> RecentChannels()
    {
        if (DateTime.UtcNow - _recentChannels.At > TimeSpan.FromSeconds(20))
            _recentChannels = (ChatChannels.Recent(_folders.Chatlogs), DateTime.UtcNow);
        return _recentChannels.Names;
    }

    /// <summary>The pilots in a running client right now, each once.</summary>
    private IReadOnlyList<string> LivePilots() => _tracker.Clients
        .Where(c => c.HasCharacter)
        .Select(c => c.EffectiveCharacter)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToList();

    private void PinRegionFrom(EveClient client)
    {
        if (client.IsMinimised)
        {
            MessageBox.Show(L.T("MinimisedBody", client.Character), L.T("MinimisedTitle"));
            return;
        }

        var wasVisible = IsVisible;
        if (wasVisible) Hide();

        PinnedRegion? region;
        try { region = _previews.PickAndAddRegion(client, null); }
        finally { if (wasVisible) Show(); }

        if (region is null) return;

        // No "it worked" dialog. The overlay is on screen the same instant, so a
        // modal box between the player and the thing they just drew is only in the
        // way. Selecting the new region instead puts its settings under the cursor.
        _previewsPanel?.Refresh();
        _previewsPanel?.Select(region.Character);
        Activate();
    }

    // ---- the logs --------------------------------------------------------------

    /// <summary>
    /// One event on its way in: the readings, the pilot's whereabouts, the
    /// diagnostic log and the rules. A parsed log line and a demo event go
    /// through here alike, so a demo shows exactly what the real thing would.
    /// </summary>
    private void Feed(LogEvent ev, DateTime now)
    {
        _stats.Note(ev, now);
        _location.Note(ev, now);
        _fire.Note(ev, now);
        EventLog.Note(ev);
        _alerts.Handle(ev);
    }

    private bool? _idle;

    /// <summary>
    /// No client running: the program should cost about nothing (28.11). The
    /// log folders are not listed, the mouse hook is down and the meter reads
    /// every ten seconds; the window still looks for clients once a second, so
    /// the first one is picked up as fast as ever.
    /// </summary>
    private void SetIdle(bool idle)
    {
        if (_idle == idle) return;
        _idle = idle;

        _logs.Idle = idle;
        _chats.Idle = idle;
        _meter.Idle = idle;
        _hotkeys.SetIdle(idle);
        HangWatch.Idle = idle;
        _killStream?.Wake();
        DevLog.Note("life", idle ? "no client - idling: logs not read, mouse hook down, meter every 10 s" : "a client - back to work");
    }

    /// <summary>
    /// Applies the one setting that decides whether logs are tailed at all.
    /// Safe to call before the window is loaded; the tail is started there.
    /// </summary>
    private void ApplyWatchPolicy()
    {
        var wanted = _config.WatchGameLogs;

        if (wanted && !_logs.IsRunning) _logs.Start();
        if (!wanted && _logs.IsRunning) _logs.Stop();

        // The Local watcher rides the same switch: it is the only source of the
        // current system for a character that came in through a wormhole.
        _chats.Channels = IntelWatch.ChannelsOf(_config.Alerts);
        if (wanted && !_chats.IsRunning) _chats.Start();
        if (!wanted && _chats.IsRunning) _chats.Stop();

        _alertsPanel?.SetWatching(wanted);

        UpdateStatus();
    }

    /// <summary>The button press. One read of the folder, in the background, then the search runs again.</summary>
    private void BuildReport(ReportRequest request)
    {
        if (!_reports.Build(request)) return;

        DescribeReport();
        UpdateStatus();
    }

    /// <summary>What the Log tool says beside its button: building, nothing yet, or what the last report came to.</summary>
    private void DescribeReport()
    {
        if (_logTool is null) return;

        var busy = _reports.Busy;
        var report = _reports.Current;

        string note;
        if (busy) note = L.T("LogBuilding");
        else if (ReferenceEquals(report, Report.None)) note = "";   // the empty list says it
        else
        {
            note = L.T("ReportBuilt",
                report.Count.ToString("N0"), report.FilesRead,
                report.Elapsed.TotalSeconds, report.BuiltAt.ToString("HH:mm"));

            if (report.Truncated) note += "  " + L.T("ReportTruncated", report.Count.ToString("N0"));
            else if (report.Cancelled) note += "  (" + L.T("ReportCancelled") + ")";
        }

        _logTool.SetRefreshState(busy, note);
    }

    // ---- what the player is told -------------------------------------------------

    // Into the feed only. The settings window does not light up with a
    // notification's colour: the previews are where it is seen.
    private void AppendAlert(Alert alert) => _feed.Append(alert);

    /// <summary>
    /// Writes down a client whose window is gone, and says so where it will be
    /// seen. No sound: the tool cannot tell a crash from somebody deliberately
    /// closing a client, and chiming every time a window is closed on purpose
    /// is how a warning turns into noise.
    /// </summary>
    private void NoteLost(EveClient client)
    {
        var who = client.EffectiveCharacter.Length > 0
            ? client.EffectiveCharacter
            : L.T("LostBlankWindow");

        _lost.Note(who, DateTime.Now);

        AppendAlert(new Alert(DateTime.UtcNow, client.EffectiveCharacter, EventKind.Unknown,
            L.T("LostClient", who), LostColour));

        UpdateStatus();
    }

    /// <summary>
    /// Says out loud that a client has lost the server.
    ///
    /// Routed through the alert engine rather than done here, so it obeys the
    /// same rule row the player already knows: the switch, the sound, the
    /// chosen wav, the mute. The engine ignores "only when I am not looking at
    /// it" for this one kind, because a disconnect happens once and the client
    /// you are staring at is not where you will notice it.
    /// </summary>
    private void NoteDropped(EveClient client)
    {
        _alerts.Handle(new LogEvent
        {
            Timestamp = DateTime.UtcNow,   // the feed has one clock, the logs': EVE time
            Character = client.EffectiveCharacter,
            Kind = EventKind.Disconnect,
            Text = L.T("HealthDropped"),
        });

        UpdateStatus();
    }

    /// <summary>
    /// Keeps the disconnect mark on a client's preview, and takes it off again.
    ///
    /// A disconnected window looks entirely normal from outside, so the log is
    /// the only witness - and the next line from that pilot is the moment they
    /// are back, whatever the line says.
    /// </summary>
    private void NoteConnection(LogEvent ev)
    {
        if (_tracker.ByCharacter(ev.Character) is not { } client) return;

        if (ev.Kind == EventKind.Disconnect)
        {
            client.DisconnectedAt = DateTime.Now;
            return;
        }

        // Any other line is proof the client is talking to the server right now -
        // a disconnected one writes nothing new. So a fresh line both lifts the
        // log-based drop and resets the socket misses, which is what stops a gate
        // roll from being read as a disconnect the moment the pilot lands.
        client.DisconnectedAt = null;
        client.ConnectionMisses = 0;
    }

    // ---- the status line ---------------------------------------------------------

    /// <summary>How many clients the last system-report note was written for.</summary>
    private int _countInReport = -1;

    /// <summary>Whether asked-for switches have stopped being answered.</summary>
    private bool _switchesStuck;

    /// <summary>
    /// Whether that stuck switch is the integrity gap - a client running above the
    /// tool, which a hotkey cannot reach. Decided on the stuck signal (it costs a
    /// token per window), then read cheaply by the status line.
    /// </summary>
    private bool _switchBlockedByElevation;

    /// <summary>
    /// Latched once the elevation toast has been shown, so the warning is a warning
    /// and not a drum: the status line carries it from then on, the toast does not
    /// repeat for the rest of the session.
    /// </summary>
    private bool _elevationWarned;

    /// <summary>
    /// A client will not come forward, or has started to again. It is the
    /// player's business, not a detail: without this the rotation looks broken
    /// and the tool looks like the thing that broke it.
    /// </summary>
    private void NoteSwitchesStuck(bool stuck)
    {
        _switchesStuck = stuck;

        // The one cause we can name and the player can act on: the client
        // outranks the tool, so Windows refuses the switch in silence. Decided
        // here, on the rare stuck signal, because it reads a token per window.
        _switchBlockedByElevation = stuck &&
            Elevation.SwitchingBlocked(_tracker.Clients.Select(c => c.Handle));

        if (stuck) SystemReport.Note("a client will not come to the front");

        // Said once, as a toast, so it reaches a minimised window; the status
        // line keeps it visible after. Not repeated - a warning, not a drum.
        if (_switchBlockedByElevation && !_elevationWarned)
        {
            _elevationWarned = true;
            _tray?.Notify(L.T("ElevationToastTitle"), L.T("ElevationToastBody"));
        }

        UpdateStatus();
    }

    /// <summary>
    /// Every pilot in a client, and whether their game log and Local log of
    /// this session are being read (see LogCheck).
    ///
    /// Only asked while the tail is meant to be running and the folder is there:
    /// with log watching switched off, silence is the player's own choice and
    /// saying anything about it would be nagging.
    /// </summary>
    private IReadOnlyList<PilotLogs> CheckLogs()
    {
        if (!_config.WatchGameLogs || !_folders.GamelogsExist) return Array.Empty<PilotLogs>();

        var now = DateTime.Now;
        var checks = new List<PilotLogs>();

        foreach (var client in _tracker.Clients)
        {
            var character = client.EffectiveCharacter;
            if (character.Length == 0) continue;

            checks.Add(LogCheck.For(character, client.StartedAt, _logs.OpenedFor(character), _chats.OpenedFor(character), now));
        }

        return checks;
    }

    /// <summary>Gathers what the status line says and has it redrawn.</summary>
    private void UpdateStatus()
    {
        var clients = _tracker.Clients;

        // The system report describes the desk at startup, and a report about
        // ten clients is the wrong answer to "what was up when it broke" once
        // two of them have gone. Every change of the set writes a fresh block,
        // which costs one window walk and only when the number actually moves.
        if (clients.Count != _countInReport)
        {
            if (_countInReport >= 0) SystemReport.Note($"clients now {clients.Count}");
            _countInReport = clients.Count;
        }

        var report = _reports.Current;

        var pilotLogs = CheckLogs();
        _globalPanel?.ShowLogCheck(pilotLogs, _config.WatchGameLogs && _folders.GamelogsExist);

        _status.Show(new StatusFacts
        {
            Clients = clients.Count,
            // A tool that repeats keystrokes into the clients matters only while there are clients.
            Broadcasters = _idle == true ? Array.Empty<string>() : BroadcasterWatch.Current(),
            SwitchesStuck = _switchesStuck,
            BlockedByElevation = _switchBlockedByElevation,
            LogsWanted = _config.WatchGameLogs,
            LogsFound = _folders.GamelogsExist,
            LogsRunning = _logs.IsRunning,
            LogsRoot = _folders.Root,
            GamelogsFolder = _folders.Gamelogs,
            PilotLogs = pilotLogs,
            ReportBusy = _reports.Busy,
            ReportLines = ReferenceEquals(report, Report.None) ? null : report.Count,
            Resources = _meter.Current,
            Lost = _lost.Recent(DateTime.Now, clients.Select(c => c.EffectiveCharacter)),
            Dropped = clients.Where(c => c.Dropped).Select(c => c.EffectiveCharacter).Where(n => n.Length > 0).ToList(),
            FailedHotkeys = _hotkeys.Failed.ToList(),
            KeysPausedBy = _hotkeys.Paused ? _config.Preview.PauseKeysGesture : null,
            GpuLimitNow = _meter.LimitNow,
            GpuLimitWas = _meter.LimitLast is { } was && DateTime.UtcNow - was.To < GpuLimit.Remember ? was : null,
            MemoryLowNow = _meter.MemoryLowNow,
            AnyClientMinimised = clients.Any(c => c.IsMinimised),
            LoadNumbers = _config.LoadNumbers,
            PreviewsAway = _previews.WhyAway(clients),
            OverlayKey = Input.Gesture.Display(_config.Hotkeys.FirstOrDefault(b => b.Action == "ToggleOverlays")?.Gesture),
            NewBuild = NewBuild(),
        });
    }
}
