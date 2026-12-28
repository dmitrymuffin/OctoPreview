using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using OctoPreview.Clients;
using OctoPreview.Config;
using OctoPreview.Diagnostics;
using OctoPreview.Localization;
using OctoPreview.Logs;
using OctoPreview.Logs.Index;
using OctoPreview.Logs.Report;
using OctoPreview.Logs.Sessions;

namespace OctoPreview.Controls;

/// <summary>
/// The logs section (owner, 08.12): PvE sessions per pilot and PvP fights of
/// every pilot on this machine, picked by a switch in the head, and the report
/// builder behind the head's main button.
///
/// Two panes, as on the previews page: the list on the left, a day to a
/// section, and on the right what the picked session or fight came to. The
/// logs are read when the section is first opened, on a thread of their own,
/// for the last thirty days (owner, 28.12); the list's foot reaches further
/// back a month at a time. What a log file gave is kept on disk
/// (<see cref="LogCache"/>), so a later start opens only what is new; coming
/// back to the page after a while looks for new lines the same way.
/// Nothing here goes over the network.
/// </summary>
public sealed partial class LogsPanel : Grid
{
    /// <summary>What the head switch shows.</summary>
    private enum Mode { Pve, Pvp, Reports }

    private readonly LogFolders _folders;
    private readonly ReportSettings _settings;
    private readonly Action _save;
    private readonly Func<IReadOnlyCollection<string>> _live;
    private readonly Portraits? _faces;
    private readonly LogToolPanel _reports;
    private readonly LogCache? _cache;

    /// <summary>How far back the lists reach at first, and how much further each press of the foot's button takes them.</summary>
    public const int Step = 30;

    /// <summary>
    /// Where the reading stops: about 96 MB of records. A month of a dozen
    /// busy clients fits; past it the far end of the period is what is left out.
    /// </summary>
    internal const int MostLines = 2_000_000;

    /// <summary>Coming back to the page sooner than this does not look at the logs again.</summary>
    internal static readonly TimeSpan Fresh = TimeSpan.FromMinutes(2);

    private readonly ColumnDefinition _navColumn = new() { Width = new GridLength(300) };
    private readonly Border _navigator;
    private readonly Border _inspector;
    private readonly TextBlock _listTitle = new();
    private readonly StackPanel _list = new();
    private readonly TextBlock _listNote = new();
    private readonly Button _earlier;

    private Mode _mode = Mode.Pve;
    private Mode _back = Mode.Pve;
    private readonly List<RadioButton> _segments;
    private readonly Button _reportsButton;
    private readonly StackPanel _head = new() { Orientation = Orientation.Horizontal };

    /// <summary>How many days back the lists reach.</summary>
    private int _days = Step;

    /// <summary>When the lists were last read, by <see cref="Clock"/>; and the reading under way, to stop when another starts.</summary>
    private DateTime _readAt;
    private System.Threading.CancellationTokenSource? _reading;

    private LogIndex? _index;
    private bool _truncated;
    private bool _loading;
    private bool _loaded;
    private int _generation;
    private List<Session> _pve = new();
    private List<Session> _pvp = new();

    /// <summary>The PvE sessions that ran at the same time, each group as one; and what the PvE brought, by day.</summary>
    private List<Session> _fleets = new();
    private Earnings _earnings = new();

    /// <summary>The picked session's key per mode, so switching back keeps the pick.</summary>
    private readonly Dictionary<Mode, string> _picked = new();
    private readonly Dictionary<string, Ui.ListRow> _rows = new();

    /// <summary>The page's head, for the window to put at the top right.</summary>
    public FrameworkElement HeaderAction => _head;

    /// <summary>The report builder, which the window still feeds with progress and results.</summary>
    public LogToolPanel Reports => _reports;

    /// <param name="kills">The killmails of the player's pilots, for the wall; null and the page has no wall.</param>
    /// <param name="allowKills">Flips the player's switch for them and saves it.</param>
    /// <param name="icons">Ship icons for the wall, from the same pictures as the module icons.</param>
    public LogsPanel(LogFolders folders, ReportSettings settings, Action save, Func<IReadOnlyCollection<string>> live,
                     Portraits? faces, LogToolPanel reports,
                     Killmails.KillFeed? kills = null, Action<bool>? allowKills = null, EveImages? icons = null,
                     LogCache? cache = null)
    {
        _cache = cache;
        _kills = kills;
        if (kills is not null) kills.Changed += KillsCame;
        _allowKills = allowKills;
        _icons = icons;
        _folders = folders;
        _settings = settings;
        _save = save;
        _live = live;
        _faces = faces;
        _reports = reports;
        reports.Faces = faces;
        reports.Live = live;

        // ---- the head: PvE | PvP, then the reports ---------------------------------
        var (plate, segments) = Ui.Segments("logs.mode", ("PvE", true), ("PvP", false));
        _segments = segments;
        AutomationProperties.SetAutomationId(segments[0], "logs.pve");
        AutomationProperties.SetAutomationId(segments[1], "logs.pvp");
        segments[0].Checked += (_, _) => Show(Mode.Pve);
        segments[1].Checked += (_, _) => Show(Mode.Pvp);

        _reportsButton = Ui.Primary(Ui.HeadButton("", L.T("LogsReports"), "logs.reports"));
        _reportsButton.Click += (_, _) => Show(_mode == Mode.Reports ? _back : Mode.Reports);

        _head.Children.Add(plate);
        _reportsButton.Margin = new Thickness(Ui.Gap2, 0, 0, 0);
        _head.Children.Add(_reportsButton);
        reports.HeaderAction.Margin = new Thickness(Ui.Gap2, 0, 0, 0);
        reports.HeaderAction.Visibility = Visibility.Collapsed;
        _head.Children.Add(reports.HeaderAction);

        // ---- the panes ------------------------------------------------------------
        ColumnDefinitions.Add(_navColumn);
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        _listTitle.Foreground = Ui.Ink;
        _listTitle.FontSize = Ui.BodySize;
        _listTitle.FontWeight = FontWeights.SemiBold;
        _listTitle.VerticalAlignment = VerticalAlignment.Center;
        var listHead = new Border { Child = _listTitle, Height = 40, Margin = new Thickness(Ui.PaneInset, 4, Ui.PaneInset, 0) };

        _list.Margin = new Thickness(Ui.Gap2, 0, Ui.ScrollGutter, Ui.Gap2);
        AutomationProperties.SetAutomationId(_list, "logs.list");

        _earlier = Ui.Button(L.T("LogsEarlier"));
        _earlier.Padding = new Thickness(10, 3, 10, 3);
        AutomationProperties.SetAutomationId(_earlier, "logs.earlier");
        _earlier.Click += (_, _) =>
        {
            _days += Step;
            DevLog.Note("logs", $"lists reach {_days} days back");
            Load();
        };
        _listNote.Foreground = Ui.Faint;
        _listNote.FontSize = Ui.CaptionSize;
        _listNote.TextWrapping = TextWrapping.Wrap;
        _listNote.VerticalAlignment = VerticalAlignment.Center;
        _listNote.Margin = new Thickness(0, 0, Ui.Gap2, 0);
        var foot = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_earlier, Dock.Right);
        foot.Children.Add(_earlier);
        foot.Children.Add(_listNote);

        _navigator = Ui.Pane(listHead, Ui.PaneScroll(_list), foot);
        _navigator.Margin = new Thickness(0, 0, Ui.PaneGap, 0);
        Children.Add(_navigator);

        _inspector = BuildInspector();
        SetColumn(_inspector, 1);
        Children.Add(_inspector);

        SetColumnSpan(_reports, 2);
        _reports.Visibility = Visibility.Collapsed;
        Children.Add(_reports);

        SizeChanged += (_, e) => _navColumn.Width = new GridLength(Math.Clamp(e.NewSize.Width * 0.30, 250, 340));

        // Read when first seen, not at start: most sessions of the app never open this page.
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible && !_loaded && !_loading) Load();
            // Back after a while: what the game wrote since is looked for, with the lists left as they are meanwhile.
            else if (IsVisible && _loaded && !_loading && Clock() - _readAt >= Fresh) LookAgain();
            // The switch for killmails is also in the settings: the wall says what it is now.
            else if (IsVisible && _loaded && _mode == Mode.Pvp && _kills is not null) { FillList(); ShowPicked(); }
        };

        PaintMode();
    }

    // ---- mode -----------------------------------------------------------------------

    private void Show(Mode mode)
    {
        if (mode == _mode) return;
        if (mode == Mode.Reports) _back = _mode;
        _mode = mode;
        DevLog.Note("logs", $"mode: {mode}");
        PaintMode();
        if (mode != Mode.Reports) { FillList(); ShowPicked(); }
    }

    private void PaintMode()
    {
        var reports = _mode == Mode.Reports;
        _reports.Visibility = reports ? Visibility.Visible : Visibility.Collapsed;
        _navigator.Visibility = reports ? Visibility.Collapsed : Visibility.Visible;
        _inspector.Visibility = reports ? Visibility.Collapsed : Visibility.Visible;
        _reports.HeaderAction.Visibility = reports ? Visibility.Visible : Visibility.Collapsed;

        // In the reports the build button is the page's main one: "Reports" steps
        // down to an ordinary head button, lit, and is the way back.
        if (reports) _reportsButton.ClearValue(StyleProperty);
        else Ui.Primary(_reportsButton);
        Ui.LightHead(_reportsButton, reports);

        _segments[0].IsChecked = _mode == Mode.Pve;
        _segments[1].IsChecked = _mode == Mode.Pvp;

        _listTitle.Text = L.T(_mode == Mode.Pvp ? "LogsFights" : "LogsSessions");
    }

    // ---- reading --------------------------------------------------------------------

    /// <summary>The clock the period is counted back from. A test sets its own.</summary>
    internal Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

    /// <summary>Reads the period on a thread of its own and fills the lists when done.</summary>
    private void Load() => Load(wait: _inline);

    /// <summary>Reads the period here and now - for a test, which has no time to wait.</summary>
    internal void ReadNow()
    {
        _inline = true;
        Load(wait: true);
    }

    /// <summary>What the game wrote since the lists were read; they stay as they are unless there is something.</summary>
    internal void LookAgain() => Load(wait: _inline, quiet: true);

    /// <param name="quiet">
    /// A look for what is new: the lists stay on screen and stay live while it
    /// runs, and are redrawn only if the logs have something they do not.
    /// </param>
    private void Load(bool wait, bool quiet = false)
    {
        if (!quiet) _loading = true;
        var generation = ++_generation;
        var days = _days;
        var joins = _settings.Joins.ToList();
        if (!quiet) ShowLoading();

        // A reading still under way is for a period nobody waits for now.
        _reading?.Cancel();
        var reading = _reading = new System.Threading.CancellationTokenSource();
        var cancel = reading.Token;

        var now = Clock();
        var request = SectionRequest(now, days);
        var had = _index;

        void Read()
        {
            try
            {
                var started = DateTime.UtcNow;
                // The first reading of a month opens thousands of files: it says how far it is.
                var told = Environment.TickCount64;
                void Progress(int done, int all)
                {
                    if (quiet || wait || Environment.TickCount64 - told < 250) return;
                    told = Environment.TickCount64;
                    Dispatcher.BeginInvoke(() =>
                    {
                        if (generation == _generation && _loading && _readingHint is { } hint)
                            hint.Text = L.T("LogsReadingFiles", Ui.Whole(done), Ui.Whole(all));
                    });
                }
                var report = new ReportBuilder(_folders, _cache).Build(request, Progress, cancel);
                if (report.Cancelled) return;

                // Nothing new since the last look: the lists on screen are the lists.
                // (Lines that slid out of the far end of the period meanwhile are not news.)
                if (quiet && had is not null && report.Index.Last == had.Last && report.Count <= had.Count)
                {
                    DevLog.Note("logs", $"looked again, {days} days: nothing new ({report.FilesRead - report.FilesFromCache} of {report.FilesRead} files opened) " +
                                        $"in {(DateTime.UtcNow - started).TotalSeconds:0.0} s");
                    Back(() => { });
                    return;
                }

                var pve = SessionFinder.Pve(report.Index, joins);
                var pvp = SessionFinder.Pvp(report.Index, joins);
                var fleets = SessionFinder.Together(pve);
                var earnings = Earnings.Build(report.Index);
                var kept = _cache?.Size() ?? (0, 0L);
                DevLog.Note("logs", $"{(quiet ? "looked again" : "read")} {days} days: {report.FilesRead} files, {report.FilesRead - report.FilesFromCache} opened and " +
                                    $"{report.FilesFromCache} from the cache{(_cache is null ? " (no cache)" : $" ({kept.Item1} days, {kept.Item2 / 1024} KB on disk)")}, " +
                                    $"{report.Count} lines{(report.Truncated ? " (cap: the far end left out)" : "")}, " +
                                    $"{pve.Count} sessions ({fleets.Count} together), {pvp.Count} fights, {earnings.Days.Count} day(s) of PvE, " +
                                    $"bounty {earnings.Days.Sum(d => d.Bounty)} in {(DateTime.UtcNow - started).TotalSeconds:0.0} s");
                Back(() =>
                {
                    _index = report.Index;
                    _truncated = report.Truncated;
                    _pve = pve;
                    _pvp = pvp;
                    _fleets = fleets;
                    _earnings = earnings;
                    FillList();
                    ShowPicked();
                });
            }
            catch (Exception ex)
            {
                var code = Problems.LogSessions.Report(_folders.Gamelogs, ex);
                // A look for news that failed leaves what is on screen: it was read, and is still true.
                if (quiet) { Back(() => { }); return; }
                Back(() =>
                {
                    _list.Children.Clear();
                    _rows.Clear();
                    _listNote.Text = L.T("LogsReadFailed", code);
                    ShowNothing(L.T("LogsReadFailed", code));
                });
            }
        }

        void Back(Action done)
        {
            void Apply()
            {
                if (generation != _generation) return;
                _loading = false;
                _loaded = true;
                _readAt = now;
                _earlier.IsEnabled = true;
                done();
            }
            if (wait) Apply();
            else Dispatcher.BeginInvoke(() => Apply());
        }

        if (wait) Read();
        else Task.Run(Read);
    }

    /// <summary>
    /// What the section asks of the logs: fights and work of every pilot, where
    /// they were, no words - the shape <see cref="LogCache"/> keeps.
    /// </summary>
    internal static ReportRequest SectionRequest(DateTime now, int days) =>
        new(now.AddDays(-days), now.AddDays(1), null, LogCache.Kinds, IncludeChat: false, MaxRecords: MostLines)
        {
            Places = true,
            KeepText = false,
            NewestFirst = true,
        };

    /// <summary>The joins changed: the same lines, cut again. No file is read.</summary>
    private void Recount()
    {
        if (_index is not { } index) return;
        var joins = _settings.Joins.ToList();
        var generation = ++_generation;
        void Cut()
        {
            var pve = SessionFinder.Pve(index, joins);
            var pvp = SessionFinder.Pvp(index, joins);
            var fleets = SessionFinder.Together(pve);
            void Apply()
            {
                if (generation != _generation) return;
                _pve = pve;
                _pvp = pvp;
                _fleets = fleets;
                FillList();
                ShowPicked();
            }
            if (_inline) Apply();
            else Dispatcher.BeginInvoke(() => Apply());
        }
        if (_inline) Cut();
        else Task.Run(Cut);
    }

    /// <summary>Everything on the calling thread: set by <see cref="ReadNow"/>, for a test.</summary>
    private bool _inline;

    /// <summary>The line in the list while the logs are read; it counts the files on a long first reading.</summary>
    private TextBlock? _readingHint;

    private void ShowLoading()
    {
        _list.Children.Clear();
        _rows.Clear();
        _readingHint = Ui.Hint(L.T("LogsReading"), 4);
        _list.Children.Add(_readingHint);
        _listNote.Text = "";
        _earlier.IsEnabled = false;
        ShowNothing(L.T("LogsReading"));
    }

    // ---- the list -------------------------------------------------------------------

    private List<Session> Current => _mode == Mode.Pvp ? _pvp : _pve;

    private void FillList()
    {
        _list.Children.Clear();
        _rows.Clear();
        _earlier.IsEnabled = !_loading;
        if (_loading) return;

        var sessions = Current;
        _listNote.Text = _truncated ? L.T("LogsCapped") : L.T("LogsReach", _days);

        // The wall of kills stands above the fights, whether there are any or not.
        if (_mode == Mode.Pvp && _kills is not null)
        {
            var wall = WallRowItem();
            _rows[WallKey] = wall;
            _list.Children.Add(wall.Root);
        }

        // What the PvE brought stands above the sessions, as the wall stands above the fights.
        if (_mode == Mode.Pve)
        {
            var earned = EarningsRowItem();
            _rows[EarnKey] = earned;
            _list.Children.Add(earned.Root);
        }

        if (sessions.Count == 0)
        {
            _list.Children.Add(Ui.Hint(L.T(_mode == Mode.Pvp ? "LogsNoFights" : "LogsNoSessions", _days), 4));
            PaintPicks();
            return;
        }

        var live = new HashSet<string>(_live(), StringComparer.OrdinalIgnoreCase);
        DateTime? day = null;
        foreach (var (of, session) in _mode == Mode.Pvp ? sessions.Select(s => (s.From.Date, s)) : PveOrder())
        {
            if (of != day)
            {
                day = of;
                _list.Children.Add(Ui.ListSection(DayCaption(of), _list.Children.Count == 0));
            }

            var row = _mode == Mode.Pvp ? FightRow(session)
                : session.Scope == Session.FleetScope ? FleetRow(session)
                : SessionRow(session, live);
            _rows[session.Key] = row;
            _list.Children.Add(row.Root);
        }

        PaintPicks();
    }

    private Ui.ListRow SessionRow(Session session, HashSet<string> live)
    {
        var pilot = session.Pilot;
        var sub = string.Join(" · ", new[] { WorkWord(session.Work), Places(session), Ui.Length(session.Length) }.Where(s => s.Length > 0));
        var row = Ui.ListItem(pilot, () => Pick(session), live.Contains(pilot) ? Ui.Live : Ui.Sleeping,
                              meta: session.From.ToString("HH:mm"), sub: sub, face: true);
        if (_faces?.Want(pilot, picture => row.ShowFace(picture)) is { } kept) row.ShowFace(kept);
        AutomationProperties.SetAutomationId(row.Root, "logs.session");
        return row;
    }

    private Ui.ListRow FightRow(Session fight)
    {
        var where = Places(fight);
        var title = where.Length > 0 ? where : L.T("LogsFight");
        var sub = L.T("LogsFightLine", fight.Pilots.Count, fight.Enemies, Ui.Length(fight.Length));
        var row = Ui.ListItem(title, () => Pick(fight), Ui.Loss, meta: fight.From.ToString("HH:mm"), sub: sub);
        AutomationProperties.SetAutomationId(row.Root, "logs.fight");
        return row;
    }

    /// <summary>"J160410 → J999999", the first three; empty when Local said nothing.</summary>
    private static string Places(Session session) =>
        session.Systems.Count == 0 ? ""
        : session.Systems.Count <= 3 ? string.Join(" → ", session.Systems)
        : string.Join(" → ", session.Systems.Take(3)) + " +" + (session.Systems.Count - 3);

    private static string WorkWord(SessionWork work) => L.T(work switch
    {
        SessionWork.Mining => "LogsWorkMining",
        SessionWork.Mixed => "LogsWorkMixed",
        _ => "LogsWorkCombat",
    });

    /// <summary>"Today", "Yesterday", "06.12": EVE's own days, as the logs are stamped.</summary>
    private string DayCaption(DateTime moment)
    {
        var today = Clock().Date;
        if (moment.Date == today) return L.T("LogsToday");
        if (moment.Date == today.AddDays(-1)) return L.T("LogsYesterday");
        return moment.ToString("dd.MM");
    }

    // ---- the pick -------------------------------------------------------------------

    private void Pick(Session session)
    {
        _openKill = null;
        _picked[_mode] = session.Key;
        DevLog.Note("logs", $"picked {(session.Scope == Session.PvpScope ? "fight" : session.Scope == Session.FleetScope ? "sessions together" : "session")} " +
                            $"{session.From:dd.MM HH:mm}, {session.Pilots.Count} pilot(s), {session.Lines} lines");
        PaintPicks();
        ShowPicked();
    }

    private void PaintPicks()
    {
        // A kill on the page keeps the row it was opened from lit: the wall, or its fight.
        var key = _mode == Mode.Pvp && _openKill is { } open ? open.Back : _picked.GetValueOrDefault(_mode);
        foreach (var (k, row) in _rows) row.Paint(k == key);
    }

    /// <summary>The picked one in the inspector; the newest when none is picked or the pick is gone.</summary>
    private void ShowPicked()
    {
        if (_mode == Mode.Reports || _loading) return;
        if (_mode == Mode.Pvp && _kills is not null)
        {
            if (_openKill is { } open)
            {
                PaintPicks();
                ShowKill(open.Kill);
                return;
            }
            // With no fight to show, the wall is what there is.
            if (_picked.GetValueOrDefault(Mode.Pvp) == WallKey || Current.Count == 0)
            {
                _picked[Mode.Pvp] = WallKey;
                PaintPicks();
                ShowWall();
                return;
            }
        }
        if (_index is null) return;
        if (_mode == Mode.Pve && (_picked.GetValueOrDefault(Mode.Pve) == EarnKey || Current.Count == 0))
        {
            // With no session to show, what the days brought is what there is.
            _picked[Mode.Pve] = EarnKey;
            PaintPicks();
            ShowEarnings();
            return;
        }
        // The sessions together are in the list with the pilots' own, and come first: the newest is what opens.
        var sessions = _mode == Mode.Pve ? PveOrder().Select(o => o.Session).ToList() : Current;
        if (sessions.Count == 0)
        {
            ShowNothing(L.T(_mode == Mode.Pvp ? "LogsNoFights" : "LogsNoSessions", _days));
            return;
        }

        var key = _picked.GetValueOrDefault(_mode);
        var session = sessions.FirstOrDefault(s => s.Key == key)
                      // A join or a split changes the key: keep to the one that covers the old start.
                      ?? (key is not null ? sessions.FirstOrDefault(s => Covers(s, key)) : null)
                      ?? sessions[0];
        _picked[_mode] = session.Key;
        PaintPicks();
        ShowSession(session);
    }

    private static bool Covers(Session session, string key)
    {
        var bar = key.LastIndexOf('|');
        if (bar < 0 || !long.TryParse(key[(bar + 1)..], out var ticks)) return false;
        return key[..bar] == session.Scope && session.From.Ticks <= ticks && session.To.Ticks >= ticks;
    }

    /// <summary>The next one of the same pilot (or the next fight), later in time.</summary>
    private Session? NextOf(Session session) =>
        Current.Where(s => s.Scope == session.Scope && s.From > session.To).MinBy(s => s.From);

    private void JoinWithNext(Session session)
    {
        if (NextOf(session) is not { } next) return;
        var join = SessionFinder.JoinOf(session, next);
        _settings.Joins.Add(join);
        _save();
        DevLog.Note("logs", $"joined {session.Scope.Split(':')[0]} {session.From:dd.MM HH:mm} with {next.From:dd.MM HH:mm}");
        Recount();
    }

    private void Split(Session session)
    {
        var drop = SessionFinder.JoinsIn(session, _settings.Joins).ToList();
        if (drop.Count == 0) return;
        foreach (var join in drop) _settings.Joins.Remove(join);
        _save();
        DevLog.Note("logs", $"split {session.Scope.Split(':')[0]} {session.From:dd.MM HH:mm}: {drop.Count} joins dropped");
        Recount();
    }
}
