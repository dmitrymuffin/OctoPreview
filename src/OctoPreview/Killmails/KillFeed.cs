using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using OctoPreview.Diagnostics;

namespace OctoPreview.Killmails;

/// <summary>How a press of the wall's button went.</summary>
/// <param name="Pilots">How many of the player's pilots were in the game in the period.</param>
/// <param name="Asked">How many of them zKillboard was asked about.</param>
/// <param name="Fresh">How many were not asked: zKillboard would have given the same answer.</param>
/// <param name="New">Killmails that were not kept before.</param>
/// <param name="Problem">The code of what went wrong, or null.</param>
/// <param name="NextFresh">When the pilots not asked can be asked again - the earliest of them.</param>
public sealed record FeedResult(int Pilots, int Asked, int Fresh, int New, string? Problem, DateTime? NextFresh)
{
    public static readonly FeedResult Off = new(0, 0, 0, 0, null, null);
}

/// <summary>
/// Brings the killmails of the player's pilots in: one pilot after another
/// from zKillboard, then the names of everything new from CCP, then the file.
/// Runs only on a press and only with the switch on (owner, 28.12: by pilot,
/// by the button, off until the player turns it on); with the switch off not
/// one request is made, and that is the first thing it checks.
/// </summary>
public sealed class KillFeed
{
    /// <summary>How far back the wall reaches, and so how far back a pilot is read.</summary>
    public static readonly TimeSpan Reach = TimeSpan.FromDays(30);

    /// <summary>
    /// A pilot read before is read again from this long before the last time:
    /// zKillboard gets some killmails days late, and they are dated by the
    /// death, not by the day they arrived.
    /// </summary>
    public static readonly TimeSpan Overlap = TimeSpan.FromDays(2);

    private readonly Func<bool> _allowed;
    private readonly Func<DateTime, IReadOnlyDictionary<long, string>> _pilots;
    private readonly ZkillClient _zkill;
    private readonly HttpClient? _esi;
    private readonly Func<DateTime> _clock;
    private int _busy;

    public KillStore Store { get; }

    /// <summary>The player's switch, read at every ask.</summary>
    public bool Allowed => _allowed();

    public bool Busy => Volatile.Read(ref _busy) == 1;

    /// <summary>The live reading of zKillboard's stream, when the program has one.</summary>
    public KillStream? Stream { get; internal set; }

    /// <summary>
    /// Killmails came without a press, or the live reading changed what it is
    /// doing. Raised on whatever thread found out.
    /// </summary>
    public event Action? Changed;

    internal void Tell() => Changed?.Invoke();

    /// <summary>The player's pilots in the game since a moment: character id and name.</summary>
    public IReadOnlyDictionary<long, string> PilotsSince(DateTime since) => _pilots(since);

    /// <param name="allowed">The player's switch.</param>
    /// <param name="pilots">The player's pilots in the game since a moment: character id and name.</param>
    /// <param name="esi">For a test: answers instead of CCP.</param>
    public KillFeed(KillStore store, Func<bool> allowed, Func<DateTime, IReadOnlyDictionary<long, string>> pilots,
                    ZkillClient? zkill = null, HttpClient? esi = null, Func<DateTime>? clock = null)
    {
        Store = store;
        _allowed = allowed;
        _pilots = pilots;
        _zkill = zkill ?? new ZkillClient();
        _esi = esi;
        _clock = clock ?? (() => DateTime.UtcNow);
    }

    /// <summary>
    /// One press. <paramref name="progress"/> is told "pilot 3 of 12" as it
    /// goes, on whatever thread this runs on. Never throws for the network:
    /// what failed comes back as a code, and what was fetched before it is kept.
    /// </summary>
    public async Task<FeedResult> Refresh(Action<int, int>? progress = null, CancellationToken cancel = default)
    {
        if (!_allowed())
        {
            DevLog.Note("kills", "not asked: killmails are switched off");
            return FeedResult.Off;
        }
        if (Interlocked.Exchange(ref _busy, 1) == 1) return FeedResult.Off;

        try
        {
            var now = _clock();
            var since = now - Reach;
            var pilots = _pilots(since);
            DevLog.Note("kills", $"refresh: {pilots.Count} pilot(s) in the game since {since:dd.MM}");

            int asked = 0, fresh = 0, added = 0, done = 0;
            string? problem = null;
            DateTime? next = null;

            foreach (var (id, name) in pilots.OrderBy(p => p.Value, StringComparer.OrdinalIgnoreCase))
            {
                cancel.ThrowIfCancellationRequested();
                progress?.Invoke(++done, pilots.Count);

                var before = Store.AskedOf(id);
                if (before?.FreshUntil is { } until && until > now)
                {
                    fresh++;
                    if (next is null || until < next) next = until;
                    continue;
                }

                // Read before, and all the way back: only what is new since, with the overlap.
                var from = before is not null ? Max(since, before.At - Overlap) : since;
                try
                {
                    var answer = await _zkill.Of(id, from, cancel).ConfigureAwait(false);
                    asked++;
                    added += Store.Add(answer.Kills);
                    Store.Asked(id, new PilotAsked(name, now, answer.FreshUntil, since));
                    if (answer.Capped) problem ??= Problems.KillsTooMany.Report($"pilot {id}: more than {ZkillClient.MostPages} pages");
                }
                catch (ZkillException ex)
                {
                    problem ??= ex.Problem.Report(ex.Message, ex.InnerException);
                    if (ex.StopAsking) break;
                }
            }

            // Always: a pilot refused does not leave the others' killmails without names or unsaved.
            var kept = await NameAndKeep(now, cancel).ConfigureAwait(false);
            problem ??= kept;
            DevLog.Note("kills", $"refresh done: asked {asked}, fresh {fresh}, new killmails {added}, kept {Store.Count}" +
                                 (problem is null ? "" : $", problem {problem}"));
            return new FeedResult(pilots.Count, asked, fresh, added, problem, next);
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    /// <summary>
    /// The names of every number not named yet, from CCP, and the file. Returns
    /// the code of what failed, or null.
    /// </summary>
    internal async Task<string?> NameAndKeep(DateTime now, CancellationToken cancel = default)
    {
        string? problem = null;
        var unnamed = Store.Unnamed();
        if (unnamed.Count > 0)
        {
            try
            {
                var answer = await UniverseNames.Fetch(unnamed, _esi, cancel).ConfigureAwait(false);
                Store.Name(answer.Names);
                Store.Nameless(answer.Unknown);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                if (cancel.IsCancellationRequested) throw;
                problem = Problems.KillsNames.Report($"{unnamed.Count} number(s)", ex);
            }
        }

        if (!Store.Save(now)) problem ??= Problems.KillsKept.Code;
        return problem;
    }

    private static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;
}
