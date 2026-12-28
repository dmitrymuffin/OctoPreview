using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OctoPreview.Diagnostics;

namespace OctoPreview.Killmails;

/// <summary>What the live wall is doing.</summary>
public enum StreamState
{
    /// <summary>The player's switch is off: nothing is asked.</summary>
    Off,
    /// <summary>No client of the game is running: nothing is asked until one is.</summary>
    Waiting,
    /// <summary>Reading killmails that came while it was not looking.</summary>
    Behind,
    /// <summary>At the newest killmail, waiting for the next.</summary>
    Live,
    /// <summary>zKillboard does not answer, or told the tool to stop for a while.</summary>
    Trouble,
}

/// <summary>
/// The wall without the button (owner, 28.12: "online, so that Refresh need
/// not be pressed"; his choice of the two ways: the live stream).
///
/// zKillboard publishes every killmail of the game as a numbered file, one
/// number after another. With the player's switch on and a client of the
/// game running, this reads them in order and keeps those with one of the
/// player's pilots in. Nothing about the player is sent: the same files are
/// asked for whoever he is, and the picking is done here. What it missed
/// while the tool was closed for long comes by pilot, as a press of the
/// button would bring it.
///
/// Their rules, kept to the letter: after "no such file yet" the same
/// number is asked again not sooner than six seconds later, never a later
/// one; the pointer to the newest is read once at the start, not polled;
/// "temporarily blocked" stops every request for as long as they say.
/// </summary>
public sealed class KillStream : IDisposable
{
    private const string Base = "https://r2z2.zkillboard.com/ephemeral/";

    /// <summary>After "no such file yet": their minimum before the same number is asked again.</summary>
    public static readonly TimeSpan AtEdge = TimeSpan.FromSeconds(6);

    /// <summary>The longest wait between two tries at the edge, when the game is quiet.</summary>
    public static readonly TimeSpan MostAtEdge = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Between two files that were there: seven a second at most, under half
    /// of what they allow. Only "no such file yet" is waited out for long, so
    /// a big fight's burst of killmails is read as fast as it comes.
    /// </summary>
    public static readonly TimeSpan Between = TimeSpan.FromMilliseconds(150);

    /// <summary>
    /// A kept place younger than this is walked on from, file by file; an
    /// older one is dropped for the pointer, and the gap comes by pilot.
    /// </summary>
    public static readonly TimeSpan WalkBack = TimeSpan.FromMinutes(90);

    /// <summary>A killmail published this long ago or less is the edge.</summary>
    public static readonly TimeSpan Fresh = TimeSpan.FromSeconds(20);

    /// <summary>The player's pilots are looked up again this often: one may have logged in since.</summary>
    public static readonly TimeSpan PilotsEvery = TimeSpan.FromMinutes(10);

    /// <summary>The place is written to disk this often while nothing of the player's comes.</summary>
    public static readonly TimeSpan KeepEvery = TimeSpan.FromMinutes(10);

    /// <summary>With no new file for this long, the pointer is read once more: the place may be a hole.</summary>
    public static readonly TimeSpan PointerAfter = TimeSpan.FromMinutes(30);

    private readonly KillFeed _feed;
    private readonly Func<bool> _playing;
    private readonly Func<DateTime, IReadOnlyCollection<long>> _ids;
    private readonly HttpClient _http;
    private readonly Func<TimeSpan, CancellationToken, Task> _wait;
    private readonly Func<DateTime> _clock;

    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _woken = new(0, 1);
    private Task? _loop;

    private bool _running;                 // a place is held and files are being read
    private long _next;                    // the number of the file to ask for
    private int _misses;                   // "no such file yet" in a row
    private DateTime _missingSince;
    private DateTime _pointerAt;
    private int _troubles;                 // failures in a row
    private bool _oddSaid;
    private HashSet<long> _own = new();
    private DateTime _ownAt;
    private DateTime _keptAt;
    private bool _placeMoved;
    private long _read, _mine;
    private DateTime _saidAt;

    /// <param name="playing">Is a client of the game running.</param>
    /// <param name="ids">The player's pilots since a moment, by number; the feed's own lookup when not given.</param>
    /// <param name="http">For a test: answers instead of zKillboard.</param>
    /// <param name="wait">For a test, which has no six seconds.</param>
    public KillStream(KillFeed feed, Func<bool> playing, Func<DateTime, IReadOnlyCollection<long>>? ids = null, HttpClient? http = null,
                      Func<TimeSpan, CancellationToken, Task>? wait = null, Func<DateTime>? clock = null)
    {
        _feed = feed;
        _playing = playing;
        _ids = ids ?? (since => feed.PilotsSince(since).Keys.ToList());
        _http = http ?? ZkillClient.Web;
        _wait = wait ?? Task.Delay;
        _clock = clock ?? (() => DateTime.UtcNow);
        feed.Stream = this;
    }

    public StreamState State { get; private set; } = StreamState.Off;

    /// <summary>The code of what is wrong while <see cref="State"/> is Trouble.</summary>
    public string? Problem { get; private set; }

    /// <summary>The number of the next file: where the reading stands.</summary>
    public long Next => _next;

    /// <summary>Starts the reading on a thread of its own. Once.</summary>
    public void Start() => _loop ??= Task.Run(() => Run(_stop.Token));

    /// <summary>The switch was flipped or a client came or went: look again now.</summary>
    public void Wake()
    {
        try { if (_woken.CurrentCount == 0) _woken.Release(); }
        catch (SemaphoreFullException) { }
        catch (ObjectDisposedException) { }
    }

    private async Task Run(CancellationToken cancel)
    {
        try
        {
            while (!cancel.IsCancellationRequested)
            {
                TimeSpan? pause;
                try { pause = await Once(cancel).ConfigureAwait(false); }
                catch (OperationCanceledException) when (cancel.IsCancellationRequested) { break; }
                catch (Exception ex)
                {
                    // Nothing here is worth the program: say it and try again in a while.
                    Trouble(Problems.KillsUnreadable, "the stream's step failed", ex);
                    pause = TimeSpan.FromMinutes(5);
                }

                // A wake ends only the wait with nothing asked: their six seconds, and a block, are waited out.
                if (pause is null) await _woken.WaitAsync(cancel).ConfigureAwait(false);
                else if (pause > TimeSpan.Zero) await _wait(pause.Value, cancel).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>
    /// One step: at most one file asked for. Returns how long to wait before
    /// the next step; null is "until woken" - the switch is off or nobody is
    /// in the game, and then not one request is made.
    /// </summary>
    internal async Task<TimeSpan?> Once(CancellationToken cancel = default)
    {
        if (!_feed.Allowed) { Rest(StreamState.Off); return null; }
        if (!_playing()) { Rest(StreamState.Waiting); return null; }

        var now = _clock();
        if (!_running)
        {
            var begun = await Begin(now, cancel).ConfigureAwait(false);
            if (begun is { } later) return later;
        }

        if (now - _ownAt >= PilotsEvery) Pilots(now);

        HttpResponseMessage answer;
        try { answer = await _http.GetAsync($"{Base}{_next}.json", cancel).ConfigureAwait(false); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            if (cancel.IsCancellationRequested) throw new OperationCanceledException(cancel);
            Trouble(Problems.KillsNetwork, $"stream, file {_next}", ex);
            return Grow(TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(5));
        }

        using (answer)
        {
            if (answer.StatusCode == HttpStatusCode.NotFound) return await Missing(now, cancel).ConfigureAwait(false);
            if (answer.StatusCode == HttpStatusCode.TooManyRequests) return Blocked(answer);
            if (!answer.IsSuccessStatusCode)
            {
                Trouble(Problems.KillsServer, $"stream, file {_next}: zKillboard answered {(int)answer.StatusCode}", null);
                return Grow(TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(10));
            }

            Killmail? kill = null;
            DateTime? published = null;
            try
            {
                using var json = JsonDocument.Parse(await answer.Content.ReadAsByteArrayAsync(cancel).ConfigureAwait(false));
                (kill, published) = Killmail.ReadPublished(json.RootElement);
            }
            catch (JsonException ex)
            {
                // One file that does not read is stepped over: the next is another killmail.
                if (!_oddSaid) { _oddSaid = true; Problems.KillsUnreadable.Report($"stream, file {_next}", ex); }
            }

            _troubles = 0;
            _misses = 0;
            _read++;
            _next++;
            _placeMoved = true;
            _feed.Store.Place(_next, now);

            if (kill is not null && Mine(kill)) await Take(kill, now, cancel).ConfigureAwait(false);
            else if (now - _keptAt >= KeepEvery) Keep(now);

            Say(published is { } at && now - at <= Fresh ? StreamState.Live : StreamState.Behind, null);
            Tell(now);
            return Between;
        }
    }

    // ---- the start -------------------------------------------------------------------------

    /// <summary>Finds the place to read from. Returns a wait when it could not, null when reading can go on.</summary>
    private async Task<TimeSpan?> Begin(DateTime now, CancellationToken cancel)
    {
        Pilots(now);
        var kept = _feed.Store.PlaceKept;
        if (kept is { Next: > 0 } place && now - place.At <= WalkBack && now >= place.At)
        {
            _next = place.Next;
            DevLog.Note("kills", $"stream: on from the kept place {_next}, {(now - place.At).TotalMinutes:0} min old; pilots watched {_own.Count}");
        }
        else
        {
            long pointer;
            try { pointer = await Pointer(cancel).ConfigureAwait(false); }
            catch (StreamRefused refused) { return refused.Wait; }
            _next = pointer;
            DevLog.Note("kills", $"stream: from the pointer {_next}" + (kept is null ? "" : $" - the kept place is {(now - kept.At).TotalHours:0.#} h old") +
                                 $"; pilots watched {_own.Count}");

            // What came while nobody was looking is brought by pilot, as the button brings it -
            // unless the button is bringing it this very moment.
            if (!_feed.Busy)
            {
                var result = await _feed.Refresh(cancel: cancel).ConfigureAwait(false);
                if (result.New > 0) _feed.Tell();
            }
        }

        _running = true;
        _misses = 0;
        _keptAt = now;
        _saidAt = now;
        return null;
    }

    private sealed class StreamRefused : Exception
    {
        public TimeSpan Wait { get; }
        public StreamRefused(TimeSpan wait) => Wait = wait;
    }

    /// <summary>The number of a recent file: where to start when no place is kept.</summary>
    private async Task<long> Pointer(CancellationToken cancel)
    {
        _pointerAt = _clock();
        try
        {
            using var answer = await _http.GetAsync(Base + "sequence.json", cancel).ConfigureAwait(false);
            if (answer.StatusCode == HttpStatusCode.TooManyRequests) throw new StreamRefused(Blocked(answer));
            if (!answer.IsSuccessStatusCode)
            {
                Trouble(Problems.KillsServer, $"stream, pointer: zKillboard answered {(int)answer.StatusCode}", null);
                throw new StreamRefused(Grow(TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30)));
            }
            using var json = JsonDocument.Parse(await answer.Content.ReadAsByteArrayAsync(cancel).ConfigureAwait(false));
            if (json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("sequence", out var number)
                && number.ValueKind == JsonValueKind.Number && number.TryGetInt64(out var pointer) && pointer > 0)
                return pointer;
            Trouble(Problems.KillsUnreadable, "stream, pointer: no sequence in the answer", null);
        }
        catch (JsonException ex) { Trouble(Problems.KillsUnreadable, "stream, pointer", ex); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            if (cancel.IsCancellationRequested) throw new OperationCanceledException(cancel);
            Trouble(Problems.KillsNetwork, "stream, pointer", ex);
            throw new StreamRefused(Grow(TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(5)));
        }
        // The pointer is not to be polled: an answer that does not read is not asked for again soon.
        throw new StreamRefused(Grow(TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30)));
    }

    // ---- what an answer comes to ------------------------------------------------------------

    /// <summary>"No such file yet": the edge. The same number again, not sooner than their six seconds.</summary>
    private async Task<TimeSpan> Missing(DateTime now, CancellationToken cancel)
    {
        if (_misses++ == 0) _missingSince = now;
        _troubles = 0;
        Say(StreamState.Live, null);
        if (_placeMoved && now - _keptAt >= KeepEvery) Keep(now);
        Tell(now);

        // Half an hour without one killmail in the whole game is downtime - or a number that will
        // never be: one look at the pointer, and on from it only if it is well past this place.
        if (now - _missingSince >= PointerAfter && now - _pointerAt >= PointerAfter)
            return await Recheck(cancel).ConfigureAwait(false) ?? MostAtEdge;

        return _misses <= 5 ? AtEdge
             : _misses <= 7 ? TimeSpan.FromSeconds(10)
             : _misses <= 9 ? TimeSpan.FromSeconds(15)
             : _misses <= 11 ? TimeSpan.FromSeconds(20)
             : MostAtEdge;
    }

    /// <returns>A wait when the pointer was refused - a block is a block for every file - or null.</returns>
    private async Task<TimeSpan?> Recheck(CancellationToken cancel)
    {
        try
        {
            var pointer = await Pointer(cancel).ConfigureAwait(false);
            // The pointer moves every 51 killmails: past that, the files went on without this number.
            if (pointer >= _next + 51)
            {
                DevLog.Note("kills", $"stream: {_next} never came and the pointer is at {pointer} - on from there");
                _next = pointer;
                _misses = 0;
            }
        }
        catch (StreamRefused refused) { return refused.Wait; }
        return null;
    }

    /// <summary>"Temporarily blocked": every request stops for as long as they say, or a quarter of an hour and growing.</summary>
    private TimeSpan Blocked(HttpResponseMessage answer)
    {
        var asked = answer.Headers.RetryAfter?.Delta
                    ?? (answer.Headers.RetryAfter?.Date is { } until ? until.UtcDateTime - _clock() : (TimeSpan?)null);
        var own = Grow(TimeSpan.FromMinutes(15), TimeSpan.FromHours(2), say: false);
        var wait = asked is { } theirs && theirs > own ? theirs : own;
        if (wait > TimeSpan.FromHours(6)) wait = TimeSpan.FromHours(6);
        Trouble(Problems.KillStreamBlocked, $"stream, file {_next}: 429, waiting {wait.TotalMinutes:0} min" +
                                            (asked is null ? "" : $" (Retry-After {asked.Value.TotalSeconds:0} s)"), null, counted: true);
        return wait;
    }

    private bool Mine(Killmail kill) =>
        _own.Contains(kill.Victim.Character) || kill.Attackers.Any(a => a.Character > 0 && _own.Contains(a.Character));

    /// <summary>One of the player's: kept, named, written, and the wall is told.</summary>
    private async Task Take(Killmail kill, DateTime now, CancellationToken cancel)
    {
        if (_feed.Store.Add(new[] { kill }) == 0) return;
        _mine++;
        DevLog.Note("kills", $"stream: killmail {kill.Id} of {kill.Time:HH:mm:ss} is the player's ({(_own.Contains(kill.Victim.Character) ? "loss" : "kill")}), " +
                             $"file {_next - 1}, {(now - kill.Time).TotalSeconds:0} s after the death");
        await _feed.NameAndKeep(now, cancel).ConfigureAwait(false);
        _keptAt = now;
        _placeMoved = false;
        _feed.Tell();
    }

    // ---- housekeeping ----------------------------------------------------------------------

    private void Pilots(DateTime now)
    {
        _ownAt = now;
        try { _own = _ids(now - KillFeed.Reach).ToHashSet(); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            DevLog.Note("kills", $"stream: the pilots could not be looked up ({ex.Message}) - the {_own.Count} known before stay");
        }
    }

    private void Keep(DateTime now)
    {
        _keptAt = now;
        _placeMoved = false;
        _feed.Store.Save(now);
    }

    /// <summary>Stops asking: the switch went off or the last client closed. The place is kept for the next time.</summary>
    private void Rest(StreamState state)
    {
        if (_running)
        {
            _running = false;
            if (_placeMoved) Keep(_clock());
            DevLog.Note("kills", $"stream: stopped at {_next} ({(state == StreamState.Off ? "switched off" : "no client")}); read {_read}, the player's {_mine}");
        }
        _troubles = 0;
        Say(state, null);
    }

    private TimeSpan Grow(TimeSpan first, TimeSpan most, bool say = true)
    {
        var n = Math.Min(_troubles, 6);
        if (say) _troubles++;
        var wait = TimeSpan.FromTicks(first.Ticks << n);
        return wait > most ? most : wait;
    }

    /// <summary>Said once for a run of failures, not once a try.</summary>
    private void Trouble(Problem problem, string detail, Exception? ex, bool counted = false)
    {
        if (counted) _troubles++;
        var first = State != StreamState.Trouble || Problem != problem.Code;
        if (first) problem.Report(detail, ex);
        else DevLog.Note("kills", $"{detail} - still {problem.Code}");
        Say(StreamState.Trouble, problem.Code);
    }

    private void Say(StreamState state, string? problem)
    {
        if (State == state && Problem == problem) return;
        if (State == StreamState.Trouble && state != StreamState.Trouble) DevLog.Note("kills", "stream: answering again");
        State = state;
        Problem = problem;
        _feed.Tell();
    }

    /// <summary>A line every ten minutes: where the reading stands.</summary>
    private void Tell(DateTime now)
    {
        if (now - _saidAt < TimeSpan.FromMinutes(10)) return;
        _saidAt = now;
        DevLog.Note("kills", $"stream: {(State == StreamState.Behind ? "catching up" : "at the edge")}, file {_next}, read {_read}, the player's {_mine}, pilots watched {_own.Count}");
    }

    public void Dispose()
    {
        try { _stop.Cancel(); } catch (ObjectDisposedException) { }
        try { _loop?.Wait(TimeSpan.FromSeconds(2)); } catch (AggregateException) { }
        if (_running && _placeMoved) Keep(_clock());
    }
}
