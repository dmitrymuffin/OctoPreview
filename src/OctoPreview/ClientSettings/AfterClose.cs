using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;
using OctoPreview.Config;
using OctoPreview.Localization;

namespace OctoPreview.ClientSettings;

/// <summary>
/// What the client-settings side of the tool does when a client closes.
///
/// Two things, and both wait for the game to finish writing first. A client
/// that has just gone has just saved its pilot's settings and its account's,
/// seconds apart - the one moment the two can be told to belong together
/// (<see cref="AccountEvidence"/>). And once the last client is gone, the
/// standing order on window layouts is carried out (<see cref="LayoutSync"/>).
///
/// The files are read and written on a worker thread; everything that touches
/// the settings in memory comes back to the window's thread first.
/// </summary>
public sealed class AfterClose
{
    /// <summary>How long after a client is gone before its files are looked at for who belongs to which account.</summary>
    private static readonly TimeSpan LearnDelay = TimeSpan.FromSeconds(8);

    /// <summary>How long after the last client is gone before its files are taken as written.</summary>
    private static readonly TimeSpan SyncDelay = TimeSpan.FromSeconds(10);

    private readonly AppConfig _config;
    private readonly Dispatcher _dispatcher;
    private readonly Func<int> _clientsRunning;
    private readonly Action _save;
    private DispatcherTimer? _syncTimer;

    /// <summary>
    /// A layout asked for once, from the tray: run after the clients close
    /// whether or not the standing order is on, then forgotten. Given until
    /// <see cref="_onceUntil"/> for every client to close; a client that will not
    /// (a quit dialog nobody answered) is not waited for for ever.
    /// </summary>
    private bool _once;
    private DateTime _onceUntil;

    private static readonly TimeSpan OnceWait = TimeSpan.FromMinutes(3);

    /// <summary>
    /// Whether the player is in the middle of a transfer by hand that the
    /// standing order contradicts. A transfer needs every client closed, and
    /// that is the order's own cue: it would lay its reference over the pilot
    /// about to be copied from. So it waits until the choice is carried out or left.
    /// </summary>
    public Func<bool>? Held { get; set; }
    private bool _holding;

    /// <summary>The game's settings root, unless a test hands it a desk of its own.</summary>
    internal string? Root { get; init; }

    /// <summary>The wait after the last close, unless a test cannot spend ten seconds on it.</summary>
    internal TimeSpan? Delay { get; init; }

    /// <summary>Where the dated copies go, unless a test says otherwise.</summary>
    internal string? Backups { get; init; }

    /// <summary>
    /// The game's processes, asked right before the write - not the windows,
    /// which go a moment before the process has finished saving. A test with
    /// the game open on the same desk says none.
    /// </summary>
    internal Func<int>? ProcessCount { get; init; }

    /// <summary>
    /// Something worth telling the player happened with nobody watching:
    /// the title, the sentence, and whether it is good news.
    /// </summary>
    public event Action<string, string, bool>? Said;

    /// <param name="clientsRunning">How many clients are up right now, asked on the window's thread.</param>
    /// <param name="save">Writes the settings down.</param>
    public AfterClose(AppConfig config, Dispatcher dispatcher, Func<int> clientsRunning, Action save)
    {
        _config = config;
        _dispatcher = dispatcher;
        _clientsRunning = clientsRunning;
        _save = save;
    }

    /// <summary>The pilots whose clients went lately, and when: what <see cref="AccountEvidence.ObserveClosed"/> pairs up.</summary>
    private readonly List<(long Character, DateTime Gone)> _closed = new();
    private readonly object _closedLock = new();

    /// <summary>A client's window has gone.</summary>
    /// <param name="character">Its pilot's character id, when it is known.</param>
    public void ClientClosed(long? character = null)
    {
        if (character is { } id)
            lock (_closedLock) _closed.Add((id, DateTime.Now));
        LearnAccountsSoon();
        _dispatcher.BeginInvoke(() => SyncLayoutsSoon());
    }

    /// <summary>
    /// Arms the standing order on window layouts. One timer, restarted by every
    /// client that closes, so five clients closed in a row are one look ten
    /// seconds after the last of them. Also called once at startup: the clients
    /// may have been closed while the tool was not running.
    /// </summary>
    /// <summary>Lays the window layout out once, after every client has closed. See <see cref="_once"/>.</summary>
    public void LayOutOnceAllClosed()
    {
        _once = true;
        _onceUntil = DateTime.UtcNow + OnceWait;
        Diagnostics.DevLog.Note("transfer", "lay out once: waiting for every client to close");
        SyncLayoutsSoon();
    }

    public void SyncLayoutsSoon()
    {
        if (!_once && !_config.ClientSettings.Sets.Any(s => s.Enabled)) return;

        if (_syncTimer is null)
        {
            var timer = new DispatcherTimer { Interval = Delay ?? SyncDelay };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                SyncLayoutsNow();
            };
            _syncTimer = timer;
        }

        _syncTimer.Stop();
        _syncTimer.Start();
    }

    private void SyncLayoutsNow()
    {
        if (!_once && !_config.ClientSettings.Sets.Any(s => s.Enabled)) return;

        if (_clientsRunning() > 0)
        {
            if (!_once) return;

            // Asked for from the tray: keep waiting for the stragglers, up to a point.
            if (DateTime.UtcNow < _onceUntil) { _syncTimer?.Start(); return; }

            _once = false;
            Diagnostics.DevLog.Note("transfer", $"lay out once: {_clientsRunning()} client(s) still up after {OnceWait.TotalMinutes:0} min - given up");
            Said?.Invoke(L.T("ClientSettingsAutoTitle"), L.T("ClientSettingsAutoNotClosed", OnceWait.TotalMinutes), false);
            return;
        }

        if (!_once && Held?.Invoke() == true)
        {
            if (!_holding) Diagnostics.DevLog.Note("transfer", "standing order: waiting, a transfer it contradicts is being chosen");
            _holding = true;
            _syncTimer?.Start();
            return;
        }
        _holding = false;

        var once = _once;
        _once = false;

        // Copies for the other thread: the sets themselves are the window's.
        // Asked for from the tray, every set that can be laid out is.
        var orders = _config.ClientSettings.Sets
            .Where(s => once ? LayoutSets.Complete(s) : s.Enabled)
            .Select(s => (Set: s, Who: NameOf(s.Reference), Order: new LayoutSyncRule
            {
                Enabled = true,
                Name = s.Name,
                SourceProfile = s.SourceProfile,
                TargetProfile = s.TargetProfile,
                Reference = s.Reference,
                Receivers = s.Receivers.ToList(),
                Own = s.Own.ToList(),
            }))
            .ToList();
        var keepChat = _config.ClientSettings.KeepChat;

        Task.Run(() =>
        {
            var results = new List<(LayoutSyncRule Set, string Who, SyncResult Result)>();
            foreach (var (set, who, order) in orders)
            {
                SyncResult result;
                try
                {
                    var root = Root ?? SettingsCatalog.DefaultRoot();
                    result = LayoutSync.Run(order, SettingsCatalog.Find(root), root, Backups, ProcessCount,
                        note: L.T("ClientSettingsNoteAuto", order.Name, who), keepChat: keepChat);
                }
                catch (Exception ex)
                {
                    Diagnostics.ExceptionWatch.Caught(ex);   // the code (CST-11) is given with the result, below
                    result = new SyncResult(SyncOutcome.Failed, 0, ex.Message, null);
                }
                results.Add((set, who, result));
            }

            _dispatcher.BeginInvoke(() => Report(results, once));
        });
    }

    private string NameOf(string pilot) =>
        _config.ClientSettings.Names.TryGetValue(pilot, out var name) ? name : "ID " + pilot;

    /// <summary>
    /// Says what the standing orders did - out loud, because it happened with
    /// nobody watching, and on each set's card, for whoever comes to look
    /// later. One message however many sets there are. A run that had nothing
    /// to do says nothing.
    /// </summary>
    private void Report(IReadOnlyList<(LayoutSyncRule Set, string Who, SyncResult Result)> results, bool asked)
    {
        var told = new List<string>();
        var good = true;
        foreach (var (set, who, result) in results)
        {
            string? said = result.Outcome switch
            {
                SyncOutcome.Done             => L.T("ClientSettingsAutoDone", who, result.Pilots),
                // Asked for by hand, "nothing to do" is an answer worth giving.
                SyncOutcome.NothingToDo when asked => L.T("ClientSettingsAutoNothing", who),
                SyncOutcome.Failed           => Diagnostics.Problems.LayoutFailed.ReportAndTell(L.T("ClientSettingsAutoFailed", result.Detail), $"set '{set.Name}', {who}: {result.Detail}"),
                SyncOutcome.ReferenceMissing => L.T("ClientSettingsAutoNoReference", who),
                _                            => null,
            };
            if (said is null) continue;

            if (Diagnostics.DevLog.Enabled) Diagnostics.DevLog.Note("sync", $"'{set.Name}' {result.Outcome} pilots={result.Pilots} {result.Detail}");
            set.LastRun = $"{DateTime.Now:dd.MM HH:mm} — {said}";
            told.Add(results.Count > 1 ? $"{set.Name}: {said}" : said);
            good &= result.Outcome is SyncOutcome.Done or SyncOutcome.NothingToDo;
        }
        if (told.Count == 0) return;

        _save();
        Said?.Invoke(L.T("ClientSettingsAutoTitle"), string.Join("\n", told), good);
    }

    /// <summary>
    /// Looks, a little later, at which pilot files and which account files were
    /// saved together. Names, sizes and times only; no file is opened.
    /// </summary>
    private void LearnAccountsSoon()
    {
        Task.Delay(LearnDelay).ContinueWith(_ =>
        {
            try
            {
                var profiles = SettingsCatalog.Find(Root ?? SettingsCatalog.DefaultRoot());
                List<(long, DateTime)> closed;
                lock (_closedLock)
                {
                    // Kept a while: a client that took its time saving is still
                    // that client's save when the next one's look comes round.
                    _closed.RemoveAll(c => DateTime.Now - c.Gone > AccountEvidence.AroundClose + LearnDelay);
                    closed = _closed.ToList();
                }
                _dispatcher.BeginInvoke(() =>
                {
                    var memory = _config.ClientSettings;
                    var watched = AccountEvidence.ObserveClosed(memory, profiles, closed);
                    var guessed = AccountEvidence.Observe(memory, profiles);
                    if (watched || guessed) _save();
                    if (watched && Diagnostics.DevLog.Enabled)
                        Diagnostics.DevLog.Note("accounts", $"watched {closed.Count} close(s): {string.Join(", ", closed.Select(c => c.Item1))}");
                });
            }
            catch (Exception ex)
            {
                Diagnostics.Problems.AccountsScan.ReportOnce("after a client closed", ex);
            }
        });
    }
}
