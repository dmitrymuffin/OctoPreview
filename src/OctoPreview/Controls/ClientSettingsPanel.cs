using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using OctoPreview.ClientSettings;
using OctoPreview.Config;
using OctoPreview.Localization;
using OctoPreview.Logs;

namespace OctoPreview.Controls;

/// <summary>
/// The client-settings page: make these pilots exactly like that one.
///
/// It reads as the act it is, in three steps from left to right: from whom,
/// to whom, what will happen - with the button at the end of the third. Under
/// them, what is wanted after a transfer: the copies to go back to, and the
/// standing order that does the same on its own when the clients close. What
/// is wanted once in a while - another settings profile, a file from somebody
/// else, a whole profile over another - is under "More" and out of the way.
///
/// The first version was a list, a board of account cards and a column of
/// settings, the shape of the game's files: a window layout per pilot, an
/// overview per account, and a tick for each. It was all there and nobody
/// could tell what to press. The model underneath has not changed; the page
/// asks it the player's questions now.
///
/// Which pilot is on which account is worked out (<see cref="AccountEvidence"/>)
/// and corrected from a pilot's row. Everything that writes is in
/// <see cref="SettingsTransfer"/>.
/// </summary>
/// <remarks>
/// Six files: this one is the frame, the state and the loading; the three
/// steps are in ClientSettingsPanel.Steps.cs, the player's sets in
/// ClientSettingsPanel.Sets.cs, the copies in ClientSettingsPanel.Below.cs, the rare things in
/// ClientSettingsPanel.More.cs, and the plan, the summary and every action in
/// ClientSettingsPanel.Actions.cs.
/// </remarks>
public sealed partial class ClientSettingsPanel : Grid
{
    private readonly AppConfig _config;
    private readonly Action _save;
    private readonly LogFolders _folders;
    private readonly Action _closeClients;
    private readonly string _root;
    private readonly string? _packsFolder;
    private readonly string _backupFolder;
    private readonly DispatcherTimer _watch;

    private readonly StackPanel _head = new();
    private readonly Border _more = new() { Visibility = Visibility.Collapsed };
    private readonly Grid _steps = new();
    private readonly Grid _below = new();

    private IReadOnlyList<SettingsProfile> _real = Array.Empty<SettingsProfile>();
    private IReadOnlyList<SettingsProfile> _packs = Array.Empty<SettingsProfile>();
    private Dictionary<long, string> _names = new();
    private SettingsProfile? _source;
    private SettingsProfile? _target;
    private bool _asked;
    private bool _ready;
    private int _running;
    private long? _reference;
    private readonly HashSet<long> _pilots = new();

    /// <summary>The player has ticked or unticked someone: from then on the receivers are theirs, not "everyone else".</summary>
    private bool _toldWho;

    /// <summary>The pilots' faces, on the list to copy from. Null in the tests and while portraits are off.</summary>
    internal Clients.Portraits? Faces { get; set; }

    private string _said = "";
    private bool _saidBad;

    /// <summary>Whether every copy is listed under "go back", or only the newest few.</summary>
    private bool _allPoints;

    // Rebuilt with the page; written to between rebuilds.
    private StackPanel? _summary;
    /// <summary>"Copy": the page's main button, shown in its head; made once, so the head can hold it.</summary>
    private readonly Button _apply = MakeApply();

    /// <summary>"Copy", for the page's head.</summary>
    public Button HeaderAction => _apply;

    private static Button MakeApply()
    {
        var apply = Ui.Primary(Ui.Button(L.T("ClientSettingsApply")));
        AutomationProperties.SetAutomationId(apply, "cs.apply");
        apply.IsEnabled = false;
        return apply;
    }
    private Button? _remember;
    private readonly Dictionary<long, CheckBox> _ticks = new();

    private ClientSettingsMemory Memory => _config.ClientSettings;

    /// <summary>
    /// How many clients are up: the game's processes, unless a test says
    /// otherwise - a test run on a desk with the game open would otherwise be
    /// refused, as it should be, by the very check it is not about.
    /// </summary>
    internal Func<int> ClientsRunning { get; set; } = SettingsTransfer.ClientsRunning;

    /// <param name="root">The game's settings root; the real one unless a test says otherwise.</param>
    /// <param name="packsFolder">Where taken-in packs live; the tool's own folder unless a test says otherwise.</param>
    /// <param name="backupFolder">Where dated copies go; the tool's own folder unless a test says otherwise.</param>
    public ClientSettingsPanel(AppConfig config, Action save, LogFolders folders, Action closeClients,
                               string? root = null, string? packsFolder = null, string? backupFolder = null)
    {
        _apply.Click += (_, _) => Apply();
        _config = config;
        _save = save;
        _folders = folders;
        _closeClients = closeClients;
        _root = root ?? SettingsCatalog.DefaultRoot();
        _packsFolder = packsFolder;
        _backupFolder = backupFolder ?? SettingsTransfer.DefaultBackupFolder;

        Margin = new Thickness(0, 8, 0, 0);

        _steps.SizeChanged += (_, e) => LayoutSteps(e.NewSize.Width);
        var page = new StackPanel { Margin = new Thickness(4, 0, 12, 12) };
        page.Children.Add(_head);
        page.Children.Add(_more);
        page.Children.Add(_steps);
        page.Children.Add(_below);

        var scroller = new ScrollViewer
        {
            Content = page,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        Children.Add(scroller);

        _watch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _watch.Tick += (_, _) => NoticeClients();

        // Nothing is looked for until the tab is opened: a player who never
        // comes here never has the game's folders listed.
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                if (!_asked) { _asked = true; Reload(); }
                NoticeClients();
                _watch.Start();
            }
            else _watch.Stop();
        };

        Rebuild();
    }

    private void NoticeClients()
    {
        var running = ClientsRunning();
        if (running == _running) return;
        _running = running;

        // A client that has just closed has just saved: look again, and learn.
        if (running == 0 && _asked) Reload();
        else Rebuild();
    }

    /// <summary>Lists the game's settings and reads the names off its logs, away from the window's thread.</summary>
    private void Reload()
    {
        var gamelogs = _folders.Gamelogs;
        var chatlogs = _folders.Chatlogs;
        var root = _root;
        var packsFolder = _packsFolder;

        Task.Run(() =>
        {
            IReadOnlyList<SettingsProfile> real, packs;
            Dictionary<long, string> names;
            try
            {
                real = SettingsCatalog.Find(root);
                packs = SettingsPack.Taken(packsFolder);
                names = CharacterNames.FromLogs(gamelogs, chatlogs);
            }
            catch (Exception ex)
            {
                Diagnostics.Problems.SettingsList.ReportOnce(root + " " + ex.GetType().Name, ex);
                real = packs = Array.Empty<SettingsProfile>();
                names = new Dictionary<long, string>();
            }

            Dispatcher.BeginInvoke(() => Listed(real, names, packs));
        });
    }

    /// <summary>Shows what was found. Internal so a test can hand the page a desk of its own.</summary>
    internal void Listed(IReadOnlyList<SettingsProfile> real, Dictionary<long, string> fresh,
                         IReadOnlyList<SettingsProfile>? packs = null)
    {
        // A write of ours keeps the file's time (SettingsTransfer.Put), so a
        // fresh look at the folder is a fresh look at what is alike.
        _alike.Clear();

        // A name learnt once is kept: the logs that taught it get cleaned out,
        // the settings file they named does not.
        var changed = Learn(fresh);

        // And every look at the files is a chance to see a pilot saved with an account.
        changed |= AccountEvidence.Observe(Memory, real);
        if (changed) _save();

        var sourceKey = _source?.Key ?? Memory.LastProfile;
        var targetKey = _target?.Key ?? Memory.LastTarget;
        var sourceWasPack = _source is not null && _packs.Contains(_source);

        _real = real;
        _packs = packs ?? Array.Empty<SettingsProfile>();

        _source = (sourceWasPack ? _packs.FirstOrDefault(p => p.Key == sourceKey) : null)
                  ?? _real.FirstOrDefault(p => p.Key == sourceKey)
                  ?? _real.FirstOrDefault();
        _target = _real.FirstOrDefault(p => p.Key == targetKey) ?? (IsPack(_source) ? _real.FirstOrDefault() : _source);

        _ready = true;
        _alike.Clear();
        KeepChoicesThatStillExist();
        Rebuild();
    }

    private bool Learn(IReadOnlyDictionary<long, string> fresh)
    {
        var learnt = false;
        foreach (var (id, name) in fresh)
        {
            var key = id.ToString();
            if (Memory.Names.TryGetValue(key, out var known) && known == name) continue;
            Memory.Names[key] = name;
            learnt = true;
        }

        _names = Memory.Names
            .Where(p => long.TryParse(p.Key, out _))
            .ToDictionary(p => long.Parse(p.Key), p => p.Value);
        return learnt;
    }

    private void KeepChoicesThatStillExist()
    {
        if (_reference is { } r && _source?.Characters.Any(c => c.Id == r) != true) _reference = null;
        _pilots.IntersectWith(_target?.Characters.Select(c => c.Id).Where(InScope) ?? Enumerable.Empty<long>());
        if (_reference is { } reference && SameProfile) _pilots.Remove(reference);
    }

    private bool IsPack(SettingsProfile? profile) => profile is not null && _packs.Contains(profile);

    private bool SameProfile => _source is not null && _target is not null && _source.Path == _target.Path;
    private string NameOf(long pilot) => CharacterNames.Label(pilot, _names);

    /// <summary>Every pilot of the two profiles in play, once each, by name.</summary>
    private List<SettingsFile> Everyone() =>
        (_source?.Characters ?? Enumerable.Empty<SettingsFile>())
            .Concat(_target?.Characters ?? Enumerable.Empty<SettingsFile>())
            .DistinctBy(c => c.Id)
            .OrderBy(c => NameOf(c.Id), StringComparer.OrdinalIgnoreCase)
            .ToList();

    // ---- who is on which account ---------------------------------------------

    private SettingsFile? ReferenceCharacter() => _source?.Characters.FirstOrDefault(c => c.Id == _reference);

    /// <summary>
    /// The account file that goes with the reference. In a real profile, the
    /// account the pilot is on; in a pack, the one account it was saved with.
    /// </summary>
    private SettingsFile? ReferenceAccount()
    {
        if (_source is null || _reference is not { } pilot) return null;
        if (IsPack(_source)) return _source.Accounts.Count == 1 ? _source.Accounts[0] : null;

        var answer = AccountEvidence.Resolve(Memory, pilot);
        return _source.Accounts.FirstOrDefault(a => a.Id == answer.Account);
    }

    private long? AccountIn(SettingsProfile profile, long pilot)
    {
        var answer = AccountEvidence.Resolve(Memory, pilot).Account;
        return answer is { } id && profile.Accounts.Any(a => a.Id == id) ? id : null;
    }

    /// <summary>A pilot who is the reference in this very profile is not a receiver of their own layout.</summary>
    private bool IsReferenceHere(long pilot) => SameProfile && pilot == _reference;

    // ---- the page ------------------------------------------------------------

    private void Rebuild()
    {
        _summary = null;
        _remember = null;
        _ticks.Clear();

        FillHead();
        FillMore();
        FillSteps();
        FillBelow();
        UpdateSummary();
    }

    /// <summary>
    /// The line above the steps: whether the clients are closed - the one
    /// condition everything here waits on - where the settings go from and to,
    /// and the button that opens the rare things.
    /// </summary>
    private void FillHead()
    {
        _head.Children.Clear();

        var line = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 12) };

        var more = Ui.SmallButton(L.T("ClientSettingsMore") + (_more.Visibility == Visibility.Visible ? "  ▴" : "  ▾"));
        AutomationProperties.SetAutomationId(more, "cs.more");
        more.Click += (_, _) =>
        {
            _more.Visibility = _more.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            Rebuild();
        };
        DockPanel.SetDock(more, Dock.Right);
        line.Children.Add(more);

        // Pilots the logs never named stand as numbers: one press asks CCP for
        // those names, and only those (ClientSettings/EsiNames). Not there when
        // every pilot has a name, which is nearly always.
        var unnamed = Everyone().Select(c => c.Id).Where(id => !_names.ContainsKey(id)).ToList();
        if (_ready && !IsPack(_source) && unnamed.Count > 0)
        {
            var ask = Ui.SmallButton(L.T("ClientSettingsAskNames", unnamed.Count));
            AutomationProperties.SetAutomationId(ask, "cs.names");
            ask.Margin = new Thickness(0, 0, 8, 0);
            ask.Click += async (_, _) =>
            {
                ask.IsEnabled = false;
                try
                {
                    var found = await EsiNames.Fetch(unnamed);
                    if (Learn(found)) _save();
                    Say(L.T("ClientSettingsNamesLearnt", found.Count, unnamed.Count), bad: found.Count < unnamed.Count);
                }
                catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TaskCanceledException)
                {
                    Say(Diagnostics.Problems.NamesFromCcp.ReportAndTell(L.T("ClientSettingsNamesFailed", ex.Message), $"{unnamed.Count} pilot(s)", ex), bad: true);
                }
                Rebuild();
            };
            DockPanel.SetDock(ask, Dock.Right);
            line.Children.Add(ask);
        }

        if (_ready && _source is not null && _target is not null && (!SameProfile || IsPack(_source)))
        {
            var route = Ui.Pill(L.T("ClientSettingsRouteShort",
                IsPack(_source) ? _source.Installation : _source.Name, _target.Name));
            route.Margin = new Thickness(0, 0, 8, 0);
            DockPanel.SetDock(route, Dock.Right);
            line.Children.Add(route);
        }

        var state = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var lamp = new System.Windows.Shapes.Ellipse
        {
            Width = 8, Height = 8,
            Fill = _running == 0 ? Ui.Live : Ui.Ailing,
            Margin = new Thickness(2, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        state.Children.Add(lamp);

        var said = Ui.Text(_running == 0 ? L.T("ClientSettingsIdle") : L.T("ClientSettingsRunningShort", _running));
        said.Foreground = _running == 0 ? Ui.Sub : Ui.Ailing;
        said.VerticalAlignment = VerticalAlignment.Center;
        state.Children.Add(said);

        if (_running > 0)
        {
            var close = Ui.SmallButton(L.T("TrayCloseClients"));
            close.Margin = new Thickness(12, 0, 0, 0);
            close.Click += (_, _) => _closeClients();
            state.Children.Add(close);
        }

        line.Children.Add(state);
        _head.Children.Add(line);
        FillSetBar();
    }

    /// <summary>A card of the page: a pane of glass, as every tab's blocks are.</summary>
    private static Border Card(UIElement content, double right = 10) => Glass.Make(new Border
    {
        Padding = new Thickness(16, 12, 16, 16),
        Margin = new Thickness(0, 0, right, 12),
        Child = content,
    });

    /// <summary>A step's title: its number and its question, in the accent, and what it is for under it.</summary>
    private static StackPanel StepHead(string title)
    {
        // Only the title: a paragraph under
        // every step was read once and then stood in the way for good.
        var head = new StackPanel();
        head.Children.Add(new TextBlock
        {
            Text = title,
            Foreground = Ui.Accent,
            FontSize = Ui.HeadingSize,
            FontWeight = FontWeights.SemiBold,
        });
        return head;
    }
}
