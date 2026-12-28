using System;
using System.Collections.Generic;
using System.Linq;
using OctoPreview.Logs.Index;

namespace OctoPreview.Logs.Sessions;

/// <summary>
/// Cuts a report's lines into sessions and fights. One rule (owner, 08.12):
/// a pause longer than <see cref="Break"/> ends it; a jump, a new system, a
/// dock do not. What the rule splits wrongly the player joins by hand
/// (<see cref="LogJoin"/>), and that is kept.
/// </summary>
public static class SessionFinder
{
    /// <summary>Nothing for this long, and the session is over.</summary>
    public static readonly TimeSpan Break = TimeSpan.FromMinutes(15);

    /// <summary>Fewer lines than this is not a session: one bounty tick, one stray hold-full.</summary>
    public const int FewestLines = 3;

    /// <summary>What counts as working in PvE: shooting, being shot, repairing, mining, salvaging, being paid.</summary>
    internal static bool IsWork(RecordKind kind) => kind switch
    {
        RecordKind.DamageIn or RecordKind.DamageOut or RecordKind.MissIn or RecordKind.MissOut
            or RecordKind.TackleOnUs or RecordKind.TackleByUs
            or RecordKind.RemoteRepairReceived or RecordKind.RemoteRepairGiven
            or RecordKind.CapDrainedFromUs or RecordKind.CapDrainedByUs
            or RecordKind.CapTransferReceived or RecordKind.CapTransferGiven
            or RecordKind.Jammed or RecordKind.JamByUs
            or RecordKind.Mining or RecordKind.Bounty or RecordKind.Salvage
            or RecordKind.HoldFull or RecordKind.Depleted => true,
        _ => false,
    };

    /// <summary>
    /// A line of a fight with a capsuleer: shots, tackle, neuts and jams with a
    /// player on the other end. Not repairs - the pilot repaired is a fleet
    /// mate, a player too, and repairing him is not a fight.
    /// </summary>
    /// <param name="ships">
    /// The ships capsuleers were seen in (<see cref="PlayerShips"/>): an
    /// overview can name the shooters in full and everybody else by the ship
    /// alone, and then a scram "from Devoter" is a player's all the same.
    /// </param>
    internal static bool IsPvp(RecordKind kind, string actor, IReadOnlySet<string>? ships = null) => kind switch
    {
        RecordKind.DamageIn or RecordKind.DamageOut or RecordKind.MissIn or RecordKind.MissOut => ActorName.IsPlayer(actor),
        RecordKind.TackleOnUs or RecordKind.TackleByUs
            or RecordKind.CapDrainedFromUs or RecordKind.CapDrainedByUs
            or RecordKind.Jammed or RecordKind.JamByUs => ActorName.IsPlayer(actor) || (ships is not null && ships.Contains(actor)),
        _ => false,
    };

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<LogIndex, HashSet<string>> Ships = new();

    /// <summary>
    /// The ship types capsuleers flew in these lines, read off the shots that
    /// name them in full - "Pilot[CORP](Devoter)". With them a line that names
    /// only "Devoter" is known for a capsuleer's and not a rat's (real logs,
    /// 28.12: every scram and neut of a fight was written that way, and the
    /// fight's report had none). Counted once per reading of the logs.
    /// </summary>
    internal static IReadOnlySet<string> PlayerShips(LogIndex index) => Ships.GetValue(index, static i =>
    {
        var ships = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<int>();
        for (var k = 0; k < i.Count; k++)
        {
            ref readonly var r = ref i.Records[k];
            if (r.Kind is not (RecordKind.DamageIn or RecordKind.DamageOut or RecordKind.MissIn or RecordKind.MissOut)) continue;
            if (r.ActorId == 0 || !seen.Add(r.ActorId)) continue;
            var who = ActorName.Parse(i.NameOf(r.ActorId));
            if (who.Player && who.Ship.Length > 0) ships.Add(who.Ship);
        }
        return ships;
    });

    /// <summary>
    /// Something in it to count: damage, reps, ore or ISK. Half a minute of
    /// misses and a scram is not a session (real logs, 08.12: a row of zeros
    /// at the top of the list).
    /// </summary>
    private static bool Counts(Session s) => s.DamageOut + s.DamageIn + s.RepairOut + s.MinedUnits + s.Bounty > 0;

    /// <summary>Every pilot's PvE sessions, newest first.</summary>
    public static List<Session> Pve(LogIndex index, IReadOnlyCollection<LogJoin> joins)
    {
        var byPilot = new Dictionary<int, List<long>>();
        var ships = PlayerShips(index);
        for (var i = 0; i < index.Count; i++)
        {
            ref readonly var r = ref index.Records[i];
            if (!IsWork(r.Kind) || IsPvp(r.Kind, index.NameOf(r.ActorId), ships)) continue;
            if (!byPilot.TryGetValue(r.CharacterId, out var ticks)) byPilot[r.CharacterId] = ticks = new();
            ticks.Add(r.Ticks);
        }

        var sessions = new List<Session>();
        foreach (var (id, ticks) in byPilot)
        {
            var pilot = index.NameOf(id);
            var scope = Session.PveScope(pilot);
            ticks.Sort();
            foreach (var (from, to, parts) in Join(Split(ticks), joins.Where(j => j.Scope == scope)))
                if (Describe(index, scope, from, to, parts, new HashSet<int> { id }) is { Lines: >= FewestLines } session && Counts(session))
                    sessions.Add(session);
        }

        sessions.Sort((a, b) => b.From.CompareTo(a.From));
        return sessions;
    }

    /// <summary>The fights with capsuleers, all pilots on this machine together, newest first.</summary>
    public static List<Session> Pvp(LogIndex index, IReadOnlyCollection<LogJoin> joins)
    {
        var ticks = new List<long>();
        var ships = PlayerShips(index);
        for (var i = 0; i < index.Count; i++)
        {
            ref readonly var r = ref index.Records[i];
            if (IsPvp(r.Kind, index.NameOf(r.ActorId), ships)) ticks.Add(r.Ticks);
        }
        ticks.Sort();

        var fights = new List<Session>();
        foreach (var (from, to, parts) in Join(Split(ticks), joins.Where(j => j.Scope == Session.PvpScope)))
            fights.Add(Describe(index, Session.PvpScope, from, to, parts, pilots: null));

        fights.Sort((a, b) => b.From.CompareTo(a.From));
        return fights;
    }

    /// <summary>
    /// The pilots' sessions that ran at the same time, each group as one
    /// session of all of them (owner, 28.12: "a report over every character of
    /// the session"). Sessions belong together when their spans overlap, one
    /// through another; a pilot working alone makes no group. Newest first.
    /// </summary>
    public static List<Session> Together(IReadOnlyList<Session> pve)
    {
        var fleets = new List<Session>();
        var group = new List<Session>();
        var end = DateTime.MinValue;

        void Close()
        {
            if (group.Select(s => s.Pilot).Distinct(StringComparer.OrdinalIgnoreCase).Count() >= 2) fleets.Add(Sum(group));
            group = new List<Session>();
        }

        foreach (var s in pve.OrderBy(s => s.From))
        {
            if (group.Count > 0 && s.From > end) Close();
            if (group.Count == 0 || s.To > end) end = s.To;
            group.Add(s);
        }
        Close();

        fleets.Sort((a, b) => b.From.CompareTo(a.From));
        return fleets;
    }

    private static Session Sum(List<Session> group) => new()
    {
        Scope = Session.FleetScope,
        From = group.Min(s => s.From),
        To = group.Max(s => s.To),
        Pilots = group.Select(s => s.Pilot).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
        Systems = group.SelectMany(s => s.Systems).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
        Work = group.All(s => s.Work == SessionWork.Mining) ? SessionWork.Mining
             : group.All(s => s.Work == SessionWork.Combat) ? SessionWork.Combat
             : SessionWork.Mixed,
        DamageOut = group.Sum(s => s.DamageOut),
        DamageIn = group.Sum(s => s.DamageIn),
        RepairOut = group.Sum(s => s.RepairOut),
        MinedUnits = group.Sum(s => s.MinedUnits),
        Bounty = group.Sum(s => s.Bounty),
        Lines = group.Sum(s => s.Lines),
    };

    /// <summary>Sorted moments into spans, a new one wherever the gap is longer than the break.</summary>
    internal static List<(long From, long To)> Split(IReadOnlyList<long> sorted)
    {
        var spans = new List<(long, long)>();
        if (sorted.Count == 0) return spans;

        var start = sorted[0];
        var last = sorted[0];
        foreach (var t in sorted)
        {
            if (t - last > Break.Ticks)
            {
                spans.Add((start, last));
                start = t;
            }
            last = t;
        }
        spans.Add((start, last));
        return spans;
    }

    /// <summary>The spans, with every group a join touches made one. A join touching nothing does nothing.</summary>
    internal static List<(long From, long To, int Parts)> Join(List<(long From, long To)> spans, IEnumerable<LogJoin> joins)
    {
        var joined = spans.Select(s => (s.From, s.To, Parts: 1)).ToList();

        foreach (var join in joins)
        {
            var from = join.From.Ticks;
            var to = join.To.Ticks;
            var touched = joined.Where(s => s.From <= to && s.To >= from).ToList();
            if (touched.Count < 2) continue;

            foreach (var s in touched) joined.Remove(s);
            joined.Add((touched.Min(s => s.From), touched.Max(s => s.To), touched.Sum(s => s.Parts)));
        }

        joined.Sort((a, b) => a.From.CompareTo(b.From));
        return joined;
    }

    /// <summary>
    /// The join that makes one of a session and the one after it, for the
    /// "join with the next" button: from the start of one to the end of the other.
    /// </summary>
    public static LogJoin JoinOf(Session earlier, Session later) =>
        new(earlier.Scope, earlier.From < later.From ? earlier.From : later.From, earlier.To > later.To ? earlier.To : later.To);

    /// <summary>The joins to drop so a joined session falls apart again.</summary>
    public static IEnumerable<LogJoin> JoinsIn(Session session, IEnumerable<LogJoin> joins) =>
        joins.Where(j => j.Scope == session.Scope && j.From <= session.To && j.To >= session.From);

    /// <summary>Totals over a span, for the list row. The inspector reads the span again in full.</summary>
    private static Session Describe(LogIndex index, string scope, long from, long to, int parts, HashSet<int>? pilots)
    {
        long dmgOut = 0, dmgIn = 0, repOut = 0, mined = 0, bounty = 0;
        int lines = 0, combat = 0, mining = 0;
        var who = new List<string>();
        var seen = new HashSet<int>();
        var systems = new List<string>();
        var seenSystems = new HashSet<int>();
        var enemies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pvp = false;
        var ships = PlayerShips(index);

        for (var i = First(index, from); i < index.Count; i++)
        {
            ref readonly var r = ref index.Records[i];
            if (r.Ticks > to) break;
            if (pilots is not null && !pilots.Contains(r.CharacterId)) continue;
            if (!IsWork(r.Kind)) continue;

            var actor = index.NameOf(r.ActorId);
            var isPvp = IsPvp(r.Kind, actor, ships);

            // A session is the PvE: the shots at capsuleers in it are the fight's.
            if (pilots is not null && isPvp) continue;

            // A fight is its pilots in it: the ones who only repaired somebody
            // count, the ones ratting elsewhere at the same time do not.
            if (pilots is null && !isPvp && r.Kind is not (RecordKind.RemoteRepairGiven or RecordKind.RemoteRepairReceived
                    or RecordKind.CapTransferGiven or RecordKind.CapTransferReceived))
                continue;

            lines++;
            if (seen.Add(r.CharacterId)) who.Add(index.NameOf(r.CharacterId));
            if (r.SystemId != 0 && seenSystems.Add(r.SystemId)) systems.Add(index.NameOf(r.SystemId));
            // A ship named alone is a capsuleer's line, but not a name to count him by.
            if (isPvp) { pvp = true; if (ActorName.IsPlayer(actor)) enemies.Add(ActorName.Parse(actor).Name); }

            switch (r.Kind)
            {
                case RecordKind.DamageOut: dmgOut += r.Amount; combat++; break;
                case RecordKind.DamageIn: dmgIn += r.Amount; combat++; break;
                case RecordKind.MissOut or RecordKind.MissIn: combat++; break;
                case RecordKind.RemoteRepairGiven: repOut += r.Amount; break;
                case RecordKind.Mining: mined += r.Amount; mining++; break;
                case RecordKind.Bounty: bounty += r.Amount; break;
            }
        }

        var work = mining == 0 ? SessionWork.Combat
            : combat < mining / 4 ? SessionWork.Mining
            : SessionWork.Mixed;

        return new Session
        {
            Scope = scope,
            From = new DateTime(from, DateTimeKind.Utc),
            To = new DateTime(to, DateTimeKind.Utc),
            Pilots = who,
            Systems = systems,
            Parts = parts,
            Work = work,
            Pvp = pvp,
            DamageOut = dmgOut,
            DamageIn = dmgIn,
            RepairOut = repOut,
            MinedUnits = mined,
            Bounty = bounty,
            Enemies = enemies.Count,
            Lines = lines,
        };
    }

    /// <summary>The first record at or after a moment; the records are in time order.</summary>
    internal static int First(LogIndex index, long ticks)
    {
        int lo = 0, hi = index.Count;
        while (lo < hi)
        {
            var mid = (lo + hi) >>> 1;
            if (index.Records[mid].Ticks < ticks) lo = mid + 1; else hi = mid;
        }
        return lo;
    }
}
