using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OctoPreview.Config;
using OctoPreview.Diagnostics;
using OctoPreview.Interop;
using OctoPreview.Localization;
using OctoPreview.Logs;

namespace OctoPreview.Controls;

/// <summary>
/// The settings that belong to the tool as a whole rather than to a preview,
/// a group or a rule: one block per subject, in the order a new player meets
/// them.
///
/// The panel writes what it can decide on its own straight into the settings.
/// Anything that reaches past them - restarting, re-claiming the hotkeys,
/// sweeping the inactive clients, wiping the settings - it asks the window
/// for, through the events below.
/// </summary>
public sealed partial class GlobalPanel : Grid
{
    private readonly AppConfig _config;
    private readonly LogFolders _folders;
    private readonly Action _save;

    /// <summary>The player wants the tool started again, to pick up a language or a log folder.</summary>
    public event Action? RestartRequested;

    /// <summary>The player pressed "reset everything". Asking whether they meant it is the window's job.</summary>
    public event Action? ResetRequested;

    /// <summary>"Remove OctoPreview" was pressed. The questions and the uninstall are the window's.</summary>
    public event Action? UninstallRequested;

    private readonly bool _installed;

    /// <summary>Raised with the id of a profile made from another tool's settings, for the host to switch to.</summary>
    public event Action<string>? ImportedProfile;

    /// <summary>A file of settings from another computer was chosen and reads: the window asks and takes it in.</summary>
    public event Action<Config.SettingsMove.Package>? SettingsChosen;

    /// <summary>Something the status line shows was changed here.</summary>
    public event Action? StatusChanged;

    /// <summary>The faces switch was flipped.</summary>
    public event Action? PortraitsChanged;

    private CheckBox? _killmails;

    /// <summary>The player flipped the killmails switch here: the live wall starts or stops at once.</summary>
    public event Action? KillmailsChanged;

    /// <summary>The killmails were switched from the wall itself: the switch here says the same.</summary>
    public void ShowKillmails(bool on)
    {
        if (_killmails is not null) _killmails.IsChecked = on;
    }

    /// <summary>The tentacles behind the window were set moving, still or off.</summary>
    public event Action? BackdropChanged;

    /// <param name="folders">The log folders in force for this run, to tell a typed path that differs from them.</param>
    /// <param name="save">Writes the settings down.</param>
    /// <param name="autostart">"Start with Windows"; null for a copy that is not to have the row - a test, a copy run on settings of its own.</param>
    /// <param name="installed">True for a copy the installer put in: only such a copy has "Remove OctoPreview", for there is an uninstaller to start.</param>
    public GlobalPanel(AppConfig config, LogFolders folders, Action save, IAutostart? autostart = null, bool installed = false)
    {
        _installed = installed;
        _config = config;
        _folders = folders;
        _save = save;
        _autostart = autostart;

        // The groups in as many columns as the window holds: one column of cards
        // up to a reading width left a wide window mostly empty.
        var blocks = new BlockColumns { ColumnWidth = 520, MaxColumns = 2, Gap = Ui.Gap4 };
        blocks.Children.Add(GeneralGroup());
        blocks.Children.Add(OwnSettingsGroup());
        blocks.Children.Add(GameLogsGroup());
        blocks.Children.Add(DiagnosticsGroup());
        blocks.Children.Add(SupportGroup());

        foreach (FrameworkElement group in blocks.Children) group.Margin = new Thickness(0);
        var column = new Grid();
        column.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = 1400 });
        column.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        column.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        column.Children.Add(blocks);
        blocks.Margin = new Thickness(0, Ui.Gap2, Ui.Gap4, Ui.Gap3);

        // The build, quietly at the foot of the page: where a tester looks to say
        // which one they are on, now that there is no line under every page. A
        // public release has no build to speak of: it says its version.
        var foot = new StackPanel { Margin = new Thickness(4, 0, Ui.Gap4, Ui.Gap6) };
        if (Branding.Build.Length > 0)
        {
            var build = new TextBlock
            {
                Text = Branding.IsRelease ? "OctoPreview " + Branding.Release : "OctoPreview · " + L.T("StatusBuild", Branding.Build),
                Foreground = Ui.Faint,
                FontSize = Ui.CaptionSize,
                Margin = new Thickness(0, 0, 0, 4),
            };
            AutomationProperties.SetAutomationId(build, "settings.build");
            foot.Children.Add(build);
        }

        // Whose the game's names and pictures are. The tool shows pilots' portraits
        // and icons from CCP's image server and names from its API, and the licence
        // those come under (Developer License Agreement, 7.1) asks that this notice
        // stay with them. It is here, where the pictures are shown, and in NOTICE.
        var notice = new TextBlock
        {
            Text = L.T("CcpNotice"),
            Foreground = Ui.Faint,
            FontSize = Ui.CaptionSize,
            TextWrapping = TextWrapping.Wrap,
        };
        AutomationProperties.SetAutomationId(notice, "settings.notice");
        foot.Children.Add(notice);
        Grid.SetRow(foot, 1);
        column.Children.Add(foot);
        Children.Add(new ScrollViewer
        {
            Content = column,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        });
    }


    private readonly TextBlock _importSaid = Ui.Hint("", top: 8);

    /// <summary>The two log switches: developer mode only.</summary>
    private readonly System.Collections.Generic.List<Border> _logRows = new();

    /// <summary>
    /// Starts the import from another tool's settings and calls back with the
    /// profile made, if one was. The window's: the file, what it holds and why
    /// it does not fit are all said in its own window over the program
    /// (Controls/ImportWindow) - a system message box asked here before (to 28.12).
    /// </summary>
    public Action<Action<Profile>>? Import { get; set; }

    /// <summary>The button under Settings: starts the import, and says under itself what was made.</summary>
    public void StartImport()
    {
        _importSaid.Visibility = Visibility.Collapsed;
        Import?.Invoke(SaidImported);
    }

    internal void SaidImported(Profile profile)
    {
        _importSaid.Text = L.T("ImportDone", profile.Name);
        _importSaid.Foreground = Ui.Live;
        _importSaid.Visibility = Visibility.Visible;
        ImportedProfile?.Invoke(profile.Id);
    }

    // ---- the groups -------------------------------------------------------------

    /// <summary>
    /// The language, the window, the faces, the update check (GlobalPanel.Updates),
    /// the accent and the backdrop. Where
    /// the hotkeys work and whether inactive clients are minimized moved to the
    /// previews page, with every preview's settings: they are about the clients.
    /// </summary>
    private StackPanel GeneralGroup()
    {
        // Offered, not forced: the tool may well be watching a fleet right now, and
        // a language change is no reason to take the previews down under the player.
        var restart = RestartButton("");
        var language = new ComboBox { MinWidth = 160 };
        AutomationProperties.SetAutomationId(language, "settings.language");
        foreach (Language option in Enum.GetValues<Language>()) language.Items.Add(L.NameOf(option));
        language.SelectedIndex = (int)L.Parse(_config.Language);
        language.SelectionChanged += (_, _) =>
        {
            if (language.SelectedIndex < 0) return;
            var picked = (Language)language.SelectedIndex;
            _config.Language = L.CodeOf(picked);
            _save();

            // Captioned in the language just picked, because that is the one the
            // player can read.
            restart.Content = L.In(picked, "RestartNow");
            restart.Visibility = picked == L.Current ? Visibility.Collapsed : Visibility.Visible;
        };
        var languageSide = new StackPanel { Orientation = Orientation.Horizontal };
        languageSide.Children.Add(restart);
        restart.Margin = new Thickness(0, 0, Ui.Gap2, 0);
        languageSide.Children.Add(language);

        var close = Ui.SettingChoice("settings.close", _config.CloseToTray ? 1 : 0, L.T("CloseExit"), L.T("CloseTray"));
        close.SelectionChanged += (_, _) => { _config.CloseToTray = close.SelectedIndex == 1; _save(); };

        var start = Ui.SettingChoice("settings.start", _config.StartMinimisedToTray ? 1 : 0, L.T("StartWindow"), L.T("StartTray"));
        start.SelectionChanged += (_, _) => { _config.StartMinimisedToTray = start.SelectedIndex == 1; _save(); };

        var faces = Switched(L.T("ShowPortraits"), _config.ShowPortraits, on =>
        {
            _config.ShowPortraits = on;
            _save();
            PortraitsChanged?.Invoke();
        });

        _killmails = Switched(L.T("KillmailsRow"), _config.Killmails, on =>
        {
            if (_config.Killmails == on) return;
            _config.Killmails = on;
            _save();
            DevLog.Note("setting", $"killmails from zKillboard: {(on ? "on" : "off")}");
            KillmailsChanged?.Invoke();
        });
        AutomationProperties.SetAutomationId(_killmails, "settings.killmails");

        // Taken up at start, so a new pick offers the restart, as the language does.
        var accentRestart = RestartButton(L.T("RestartNow"));
        var started = _config.Accent;
        var accent = Ui.SettingChoice("settings.accent", (int)_config.Accent,
            L.T("AccentCopper"), L.T("AccentDryRose"), L.T("AccentPlum"), L.T("AccentBone"));
        accent.SelectionChanged += (_, _) =>
        {
            if (accent.SelectedIndex < 0) return;
            _config.Accent = (AccentChoice)accent.SelectedIndex;
            _save();
            accentRestart.Visibility = _config.Accent == started ? Visibility.Collapsed : Visibility.Visible;
        };
        var accentSide = new StackPanel { Orientation = Orientation.Horizontal };
        accentSide.Children.Add(accentRestart);
        accentRestart.Margin = new Thickness(0, 0, Ui.Gap2, 0);
        accentSide.Children.Add(accent);

        var backdrop = Ui.SettingChoice("settings.backdrop", (int)_config.Backdrop,
            L.T("BackdropLive"), L.T("BackdropStill"), L.T("BackdropOff"));
        backdrop.SelectionChanged += (_, _) =>
        {
            if (backdrop.SelectedIndex < 0) return;
            _config.Backdrop = (BackdropMode)backdrop.SelectedIndex;
            _save();
            BackdropChanged?.Invoke();
        };

        var rows = new List<UIElement>
        {
            Ui.SettingRow(L.T("Language"), null, languageSide),
            Ui.SettingRow(L.T("OnCloseRow"), null, close),
            Ui.SettingRow(L.T("OnStart"), null, start),
            Ui.SettingRow(L.T("ShowPortraits"), L.T("ShowPortraitsLine"), faces),
            Ui.SettingRow(L.T("KillmailsRow"), L.T("KillmailsRowLine"), _killmails),
            UpdatesRow(),
            Ui.SettingRow(L.T("AccentRow"), null, accentSide),
            Ui.SettingRow(L.T("KrakenRow"), null, backdrop),
        };
        if (AutostartRow() is { } autostart) rows.Insert(3, autostart);
        return Ui.SettingGroup(L.T("GeneralSection"), rows.ToArray());
    }

    private readonly IAutostart? _autostart;

    /// <summary>
    /// "Start with Windows", under "On start". The switch shows what Windows
    /// has, not what the settings file says: the line in the registry is the
    /// setting. A change Windows refuses is said under the switch, with its
    /// code, and the switch goes back to what is true.
    /// </summary>
    private Border? AutostartRow()
    {
        if (_autostart is not { } autostart) return null;

        var said = new TextBlock
        {
            Foreground = Ui.Ailing,
            FontSize = Ui.CaptionSize,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, Ui.Gap1, 0, 0),
            Visibility = Visibility.Collapsed,
        };
        AutomationProperties.SetAutomationId(said, "settings.autostart-said");

        var settling = false;
        CheckBox box = null!;
        box = Switched(L.T("AutostartRow"), autostart.On, on =>
        {
            if (settling) return;
            try
            {
                autostart.Set(on);
                said.Visibility = Visibility.Collapsed;
                DevLog.Note("setting", $"start with Windows: {(on ? "on" : "off")}");
            }
            catch (Exception ex)
            {
                said.Text = Problems.AutostartFailed.ReportAndTell(L.T("AutostartFailed"), on ? "turning on" : "turning off", ex);
                said.Visibility = Visibility.Visible;
                settling = true;
                box.IsChecked = autostart.On;
                settling = false;
            }
        });
        AutomationProperties.SetAutomationId(box, "settings.autostart");
        return Ui.SettingRow(L.T("AutostartRow"), null, box, said);
    }

    /// <summary>
    /// The program's own settings as a whole: a copy of them in a file, the
    /// import from EVE-O Preview or EVE-X Preview, and the reset. They were in
    /// two places (to 28.12) - the first two under "Import and logs", the reset
    /// under "Diagnostics", where nobody looks for it.
    /// </summary>
    private StackPanel OwnSettingsGroup()
    {
        var pick = Ui.Button(L.T("ImportButton"));
        AutomationProperties.SetAutomationId(pick, "settings.import");
        pick.Click += (_, _) => StartImport();
        _importSaid.Visibility = Visibility.Collapsed;
        var import = Ui.SettingRow(L.T("ImportSection"), null, pick, _importSaid);

        // The one destructive thing on this page: it says what it will take
        // before it does, and leaves a way back. Danger red, which in this
        // window means deletion and nothing else.
        var reset = Ui.Button(L.T("ResetAll"));
        AutomationProperties.SetAutomationId(reset, "settings.reset");
        reset.Foreground = Ui.Danger;
        reset.Click += (_, _) => ResetRequested?.Invoke();

        var rows = new List<UIElement> { MoveRow(), import, Ui.SettingRow(L.T("ResetRow"), null, reset) };

        // Taking the program off the computer (owner 28.12). Only an installed
        // copy has an uninstaller to start; a zip copy is removed by deleting
        // its file, and a button that could not do that would be a dead one.
        if (_installed)
        {
            var remove = Ui.Button(L.T("UninstallButton"));
            AutomationProperties.SetAutomationId(remove, "settings.uninstall");
            remove.Foreground = Ui.Danger;
            remove.Click += (_, _) => UninstallRequested?.Invoke();
            rows.Add(Ui.SettingRow(L.T("UninstallRow"), null, remove));
        }

        return Ui.SettingGroup(L.T("AppSettingsSection"), rows.ToArray());
    }

    /// <summary>
    /// Where the game's logs are, and whether they are being read. A change of
    /// the folder takes a restart, which is offered and not forced.
    /// </summary>
    private StackPanel GameLogsGroup()
    {
        var pathBox = Ui.Field(_config.GameLogDirectory ?? "", 0);
        pathBox.Width = double.NaN;
        pathBox.HorizontalAlignment = HorizontalAlignment.Stretch;
        AutomationProperties.SetAutomationId(pathBox, "settings.log-path");

        // Empty means "where EVE keeps them": that folder is shown in the field
        // itself, grey, and not as a line under it that reads like a second path.
        var usual = new TextBlock
        {
            Text = LogFolders.Resolve("").Root,
            Foreground = Ui.FieldHint,
            FontSize = Ui.BodySize,
            Margin = new Thickness(10, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            IsHitTestVisible = false,
            Visibility = pathBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed,
        };
        AutomationProperties.SetAutomationId(usual, "settings.log-path-usual");
        var field = new Grid();
        field.Children.Add(pathBox);
        field.Children.Add(usual);

        var state = new TextBlock { Foreground = Ui.Sub, FontSize = Ui.CaptionSize, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, Ui.Gap2, 0, 0) };

        // Offered, not forced: the watcher is running and a fleet may be up. Same
        // manners as the language switch.
        var restart = RestartButton(L.T("RestartNow"));

        // One path, two folders: the line under the field says which Gamelogs and
        // which Chatlogs it resolved to and whether each is there, so a wrong
        // guess is visible before the restart.
        void DescribePath()
        {
            var folders = LogFolders.Resolve(pathBox.Text);
            var typed = pathBox.Text.Trim().TrimEnd('\\', '/');

            // The folder it resolved to is said only when it is not what the field shows.
            var other = typed.Length > 0 && !string.Equals(typed, folders.Root.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
            state.Text = (other ? folders.Root + "\n" : "") +
                         LogFolders.GamelogsName + ": " + DescribeFolder(folders.Gamelogs) + "   ·   " +
                         LogFolders.ChatlogsName + ": " + DescribeFolder(folders.Chatlogs);
        }

        pathBox.TextChanged += (_, _) =>
        {
            var typed = pathBox.Text.Trim();
            _config.GameLogDirectory = typed.Length > 0 ? typed : null;
            _save();
            usual.Visibility = pathBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

            DescribePath();
            restart.Visibility =
                string.Equals(_folders.Root, LogFolders.Resolve(typed).Root, StringComparison.OrdinalIgnoreCase)
                    ? Visibility.Collapsed
                    : Visibility.Visible;
        };

        var choose = Ui.Button(L.T("LogPathPick"));
        choose.Click += (_, _) =>
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog
            {
                InitialDirectory = Directory.Exists(_folders.Root) ? _folders.Root : null,
            };

            var picked = Window.GetWindow(this) is { } owner ? dialog.ShowDialog(owner) : dialog.ShowDialog();
            if (picked == true) pathBox.Text = dialog.FolderName;
        };

        var reset = Ui.Button(L.T("LogPathReset"));
        reset.Margin = new Thickness(Ui.Gap2, 0, 0, 0);
        reset.Click += (_, _) => pathBox.Text = "";
        restart.Margin = new Thickness(Ui.Gap2, 0, 0, 0);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(choose);
        buttons.Children.Add(reset);
        buttons.Children.Add(restart);

        var under = new StackPanel();
        under.Children.Add(field);
        under.Children.Add(state);
        DescribePath();

        return Ui.SettingGroup(L.T("GameLogsSection"),
            Ui.SettingRow(L.T("LogPath"), null, buttons, under),
            Ui.SettingRow(L.T("LogCheckTitle"), null, null, _logCheck));
    }

    private StackPanel DiagnosticsGroup()
    {
        // The event log: on means "write down every parsed line"; the button opens
        // the file's folder so a tester can jump a gate and read what the tool saw.
        var events = Switched(L.T("LogEvents"), _config.LogEvents, on =>
        {
            _config.LogEvents = on;
            _save();
            Diagnostics.EventLog.Enabled = on;
            if (on) Diagnostics.EventLog.Begin();
        });

        // The everything-log: the one to turn on for "the frame vanished" and "the
        // switch lagged", where the ordinary logs each hold half the story.
        var dev = Switched(L.T("DevLog"), _config.DevLog, on =>
        {
            _config.DevLog = on;
            _save();
            DevLog.Enabled = on;
            if (on) DevLog.Begin();
        });

        // Set by the tool itself after a render failure; shown so it can be seen
        // and turned off once the card or the driver has been dealt with.
        var soft = Switched(L.T("SoftwareRender"), _config.SoftwareRender, on =>
        {
            _config.SoftwareRender = on;
            _save();
            RenderOptions.ProcessRenderMode = on ? RenderMode.SoftwareOnly : RenderMode.Default;
        });

        var load = Switched(L.T("LoadNumbers"), _config.LoadNumbers, on =>
        {
            _config.LoadNumbers = on;
            _save();
            StatusChanged?.Invoke();
        });

        var folder = Ui.Button(L.T("DiagnosticsOpen"));
        folder.Click += (_, _) => Explorer.ShowFolderOf(SystemReport.LogPath);

        var collect = Ui.Button(L.T("DiagnosticsZip"));
        collect.Margin = new Thickness(Ui.Gap2, 0, 0, 0);
        var said = new TextBlock { Foreground = Ui.Sub, FontSize = Ui.CaptionSize, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        collect.Click += (_, _) =>
        {
            try
            {
                var zip = DiagnosticBundle.Write();
                said.Text = L.T("DiagnosticsDone", Path.GetFileName(zip));
                Explorer.ShowFile(zip);
            }
            catch (Exception ex)
            {
                said.Text = Problems.BundleFailed.ReportAndTell(L.T("DiagnosticsFailed"), "from the settings page", ex);
            }

            said.Visibility = Visibility.Visible;
        };
        var report = new StackPanel { Orientation = Orientation.Horizontal };
        report.Children.Add(folder);
        report.Children.Add(collect);

        // Developer mode, once it has been found: only then is there a switch to turn it off.
        _developerBox = Ui.SettingSwitch(L.T("DeveloperMode"), _config.DeveloperMode);
        _developerBox.Unchecked += (_, _) => SetDeveloperMode(false);
        _developerBox.Checked += (_, _) => SetDeveloperMode(true);
        _developerRow = Ui.SettingRow(L.T("DeveloperMode"), null, _developerBox);
        _developerRow.Visibility = _config.DeveloperMode ? Visibility.Visible : Visibility.Collapsed;

        // The two logs are on unless turned off, and are not the player's business:
        // their switches are shown in developer mode only.
        _logRows.Add(Ui.SettingRow(L.T("LogEvents"), null, WithOpen(events, Diagnostics.EventLog.LogPath)));
        _logRows.Add(Ui.SettingRow(L.T("DevLog"), null, WithOpen(dev, DevLog.LogPath)));
        foreach (var row in _logRows) row.Visibility = _config.DeveloperMode ? Visibility.Visible : Visibility.Collapsed;

        return Ui.SettingGroup(L.T("DiagnosticsSection"),
            Ui.SettingRow(L.T("DiagnosticsRow"), null, report, said),
            _logRows[0],
            _logRows[1],
            Ui.SettingRow(L.T("SoftwareRender"), null, soft),
            Ui.SettingRow(L.T("LoadNumbers"), null, load),
            _developerRow);
    }

    /// <summary>Where to send ISK, for whoever wants to.</summary>
    private StackPanel SupportGroup()
    {
        var name = Ui.Field(Branding.DonationCharacter, 240);
        name.IsReadOnly = true;

        var copy = Ui.Button(L.T("Copy"));
        copy.Margin = new Thickness(Ui.Gap2, 0, 0, 0);
        copy.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetText(name.Text);
                copy.Content = L.T("Copied");
            }
            catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); /* another process owns the clipboard - nothing to do about it */ }
        };

        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(new TextBlock { Text = L.T("SupportHelp"), Foreground = Ui.Sub, FontSize = Ui.CaptionSize, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, Ui.Gap2) });
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(name);
        row.Children.Add(copy);
        words.Children.Add(row);
        words.Children.Add(_developerSaid);

        // The portrait, so the name in the box has a face attached to it.
        var line = new DockPanel { LastChildFill = true };
        if (Portrait() is { } portrait)
        {
            // Ten quick clicks on the portrait: the way into developer mode.
            portrait.MouseLeftButtonUp += (_, _) =>
            {
                if (!_taps.Tap(DateTime.UtcNow) || _config.DeveloperMode) return;
                SetDeveloperMode(true);
                _developerSaid.Text = L.T("DeveloperModeOn");
                _developerSaid.Visibility = Visibility.Visible;
            };
            DockPanel.SetDock(portrait, Dock.Left);
            line.Children.Add(portrait);
        }
        line.Children.Add(words);

        return Ui.SettingGroup(L.T("Support"), Ui.SettingCard(line));
    }

    /// <summary>A switch with an "open" beside it, for a log that is written to a file.</summary>
    private static StackPanel WithOpen(CheckBox box, string path)
    {
        var open = Ui.SmallButton(L.T("OpenShort"));
        open.Margin = new Thickness(0, 0, Ui.Gap3, 0);
        open.Click += (_, _) => Explorer.ShowFolderOf(path);

        var side = new StackPanel { Orientation = Orientation.Horizontal };
        side.Children.Add(open);
        side.Children.Add(box);
        return side;
    }

    /// <summary>The bare switch for the right of a card, reporting which way it was flipped. Everything here takes effect at once.</summary>
    private static CheckBox Switched(string name, bool on, Action<bool> flipped)
    {
        var box = Ui.SettingSwitch(name, on);
        box.Checked += (_, _) => flipped(true);
        box.Unchecked += (_, _) => flipped(false);
        return box;
    }

    private static string DescribeFolder(string folder)
    {
        try
        {
            return Directory.Exists(folder)
                ? L.T("LogPathFound", Directory.EnumerateFiles(folder, "*.txt").Count())
                : L.T("LogPathMissing");
        }
        catch (Exception caught)
        {
            Diagnostics.ExceptionWatch.Caught(caught);
            return L.T("LogPathMissing");
        }
    }


    /// <summary>Where to send ISK, for whoever wants to.</summary>
    /// <summary>Developer mode was turned on or off here. The host brings the crops in or out.</summary>
    public event Action? DeveloperModeChanged;

    private readonly DeveloperTaps _taps = new();
    private readonly TextBlock _developerSaid = new() { Foreground = Ui.Accent, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed, TextWrapping = TextWrapping.Wrap };
    private CheckBox? _developerBox;
    private Border? _developerRow;


    /// <summary>
    /// The donation character's portrait, or nothing if the image will not load -
    /// a missing picture is not a reason to lose the name beside it.
    /// </summary>
    private void SetDeveloperMode(bool on)
    {
        if (_config.DeveloperMode == on) return;
        _config.DeveloperMode = on;
        _save();
        if (_developerBox is not null) _developerBox.IsChecked = on;
        if (_developerRow is not null) _developerRow.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        foreach (var row in _logRows) row.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        DeveloperModeChanged?.Invoke();
    }

    private static FrameworkElement? Portrait()
    {
        try
        {
            var image = new Image
            {
                Source = new BitmapImage(new Uri("pack://application:,,,/Assets/donation-portrait.png")),
                Width = 72,
                Height = 72,
                Stretch = Stretch.UniformToFill,
            };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);

            return new Border
            {
                Child = image,
                Width = 72,
                Height = 72,
                CornerRadius = new CornerRadius(4),
                ClipToBounds = true,
                BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(Color.FromArgb(90, 120, 120, 120)),
                Margin = new Thickness(0, 0, 12, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
        }
        catch (Exception caught)
        {
            Diagnostics.ExceptionWatch.Caught(caught);
            return null;
        }
    }

    // ---- to another computer ------------------------------------------------------

    private readonly TextBlock _moveSaid = Ui.Hint("", top: 8);

    /// <summary>
    /// Every setting into one file, and back out of one on the new computer
    /// (owner 29.11). Taking a file in is the window's: it replaces everything
    /// and starts the program again.
    /// </summary>
    private UIElement MoveRow()
    {
        var save = Ui.Button(L.T("MoveExport"));
        System.Windows.Automation.AutomationProperties.SetAutomationId(save, "move.export");
        save.Click += (_, _) => ExportSettings();

        var take = Ui.Button(L.T("MoveImport"));
        System.Windows.Automation.AutomationProperties.SetAutomationId(take, "move.import");
        take.Margin = new Thickness(Ui.Gap2, 0, 0, 0);
        take.Click += (_, _) => ChooseSettings();

        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(save);
        buttons.Children.Add(take);

        var under = new StackPanel();
        under.Children.Add(Ui.Hint(L.T("MoveHint"), top: 8));
        _moveSaid.Visibility = Visibility.Collapsed;
        under.Children.Add(_moveSaid);
        return Ui.SettingRow(L.T("MoveSection"), null, buttons, under);
    }

    private void SayMove(string text, bool bad)
    {
        _moveSaid.Text = text;
        _moveSaid.Foreground = bad ? Ui.Ailing : Ui.Live;
        _moveSaid.Visibility = Visibility.Visible;
    }

    private void ExportSettings()
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = Config.SettingsMove.SuggestedName(DateTime.Now),
            Filter = L.T("MoveFilter") + " (*.zip)|*.zip",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
        };
        if (dialog.ShowDialog() != true) return;

        try
        {
            _save();
            var sounds = Config.SettingsMove.Export(_config, dialog.FileName);
            DevLog.Note("move", $"settings saved to {dialog.FileName} ({new FileInfo(dialog.FileName).Length} bytes, {sounds} sound(s))");
            SayMove(L.T("MoveSaved", dialog.FileName), bad: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException)
        {
            SayMove(Problems.SettingsExport.ReportAndTell(L.T("MoveSaveFailed", ex.Message), dialog.FileName, ex), bad: true);
        }
    }

    private void ChooseSettings()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Filter = L.T("MoveFilter") + " (*.zip)|*.zip",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + "\\Downloads",
        };
        if (dialog.ShowDialog() != true) return;

        _moveSaid.Visibility = Visibility.Collapsed;
        if (ReadSettings(dialog.FileName, out var failure) is { } package) SettingsChosen?.Invoke(package);
        else SayMove(failure!, bad: true);
    }

    /// <summary>A file of settings, read and checked, or null and why not - the words to show, with the code.</summary>
    public static Config.SettingsMove.Package? ReadSettings(string file, out string? failure)
    {
        failure = null;
        try
        {
            var package = Config.SettingsMove.ReadAny(file);
            DevLog.Note("move", $"read {file}: from {package.ExportedBy} at {package.ExportedAt:yyyy-MM-dd HH:mm}, " +
                                $"{package.Profiles} profile(s), {package.Groups} group(s), {package.Pilots} pilot(s), {package.Sounds} sound(s)");
            return package;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException or NotSupportedException)
        {
            failure = Problems.SettingsNotOurs.ReportAndTell(L.T("MoveNotOurs", ex.Message), Path.GetFileName(file), ex);
            return null;
        }
    }

    // ---- the pieces the blocks are made of ------------------------------------

    /// <summary>A "restart now" button that stays out of sight until a change needs one.</summary>
    private Button RestartButton(string caption)
    {
        var button = Ui.Button(caption);
        button.Margin = new Thickness(8, 0, 0, 0);
        button.Visibility = Visibility.Collapsed;
        button.Click += (_, _) => RestartRequested?.Invoke();
        return button;
    }



}
