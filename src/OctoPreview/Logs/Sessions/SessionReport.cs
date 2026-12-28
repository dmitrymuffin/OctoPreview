using System;
using System.Collections.Generic;
using System.Linq;
using OctoPreview.Logs.Index;

namespace OctoPreview.Logs.Sessions;

/// <summary>Which lines of the span a report is about.</summary>
public enum SessionFocus
{
    /// <summary>Everything but the shooting with capsuleers: a PvE session.</summary>
    Pve,

    /// <summary>The shooting with capsuleers and the repairs inside it: a fight.</summary>
    Pvp,

    /// <summary>Every line.</summary>
    All,
}

/// <summary>One name and what it came to: a target, an attacker, a repairer.</summary>
public sealed record Share(ActorName Who, long Amount, int Lines);

/// <summary>A weapon: how often it fired, what it did, and how well it landed.</summary>
public sealed record WeaponRow(string Name, int Shots, int Misses, long Damage, IReadOnlyDictionary<string, int> Qualities);

/// <summary>What was mined: units, and m³ when the table knows the volume.</summary>
public sealed record OreRow(string Name, long Units, double? Cubic);

/// <summary>What a pilot was there for, read off what his log is made of.</summary>
public enum PilotRole
{
    /// <summary>Shot, and that was the main of it.</summary>
    Damage,

    /// <summary>Repaired or fed capacitor more than he shot.</summary>
    Logistics,

    /// <summary>Held, drained or jammed, and shot next to nothing.</summary>
    Support,

    /// <summary>Mined, with at most some drones on the rats.</summary>
    Mining,

    /// <summary>Salvaged and did nothing else.</summary>
    Salvage,

    /// <summary>Was there: took damage or repairs, did nothing the log can name.</summary>
    Other,
}

/// <summary>One pilot's part in a session or a fight.</summary>
public sealed record PilotRow(
    string Name, long DamageOut, long DamageIn, long RepairOut, long RepairIn,
    int Shots, int Misses, int Tackles, int Jams, TimeSpan Quiet, long MinedUnits, double MinedCubic)
{
    /// <summary>Capacitor he took from the other side, GJ.</summary>
    public long NeutOut { get; init; }

    /// <summary>Capacitor taken from him, GJ.</summary>
    public long NeutIn { get; init; }

    /// <summary>Capacitor he gave to fleet mates, GJ.</summary>
    public long CapOut { get; init; }

    /// <summary>How often he was scrammed or pointed, and jammed.</summary>
    public int TacklesOn { get; init; }
    public int JamsOn { get; init; }

    /// <summary>Bounty his log was paid, ISK.</summary>
    public long Bounty { get; init; }

    /// <summary>Wrecks he salvaged.</summary>
    public int Salvaged { get; init; }

    /// <summary>Mining lines: the cycles that brought ore.</summary>
    public int Cycles { get; init; }

    public PilotRole Role { get; init; }

    /// <summary>
    /// The role, from the pilot's own numbers and the biggest damage in the
    /// report. Repairs and capacitor given at least as large as the damage make
    /// a logi; ore with few shots a miner (the same quarter as
    /// <see cref="SessionWork"/>); EWAR with under a tenth of the top damage
    /// a support ship - a Pilgrim's drones do not make it a damage dealer.
    /// </summary>
    internal static PilotRole RoleOf(PilotRow p, long topDamage)
    {
        var given = p.RepairOut + p.CapOut;
        if (given > 0 && given >= p.DamageOut) return PilotRole.Logistics;
        if (p.Cycles > 0 && p.Shots <= p.Cycles * 4) return PilotRole.Mining;
        var ewar = p.Tackles + p.Jams > 0 || p.NeutOut > 0;
        if (ewar && p.DamageOut * 10 < topDamage) return PilotRole.Support;
        if (p.DamageOut > 0 || p.Shots > 0) return PilotRole.Damage;
        if (ewar) return PilotRole.Support;
        if (p.Salvaged > 0) return PilotRole.Salvage;
        return PilotRole.Other;
    }
}

/// <summary>
/// Everything the inspector shows about one session or fight, read from the
/// report's lines in one pass. Pure: the index and the span in, the numbers
/// out, so every one of them is pinned by a test.
/// </summary>
public sealed class SessionReport
{
    /// <summary>No shot for this long inside a session, and the next one starts a new site.</summary>
    public static readonly TimeSpan SiteGap = TimeSpan.FromMinutes(2);

    /// <summary>A pilot quiet this long while the others shoot is "not shooting" - the NO DPS pause.</summary>
    public static readonly TimeSpan QuietAfter = TimeSpan.FromSeconds(15);

    /// <summary>The chart has about this many points, however long the session.</summary>
    public const int Points = 160;

    public required DateTime From { get; init; }
    public required DateTime To { get; init; }

    public long DamageOut { get; init; }
    public long DamageIn { get; init; }
    public long RepairOut { get; init; }
    public long RepairIn { get; init; }
    public long CapDrainedFromUs { get; init; }
    public long CapDrainedByUs { get; init; }
    public long CapIn { get; init; }
    public long CapOut { get; init; }
    public long Bounty { get; init; }
    public int HoldFull { get; init; }
    public int Depleted { get; init; }
    public int TacklesOnUs { get; init; }
    public int JamsOnUs { get; init; }
    public int TacklesByUs { get; init; }
    public int JamsByUs { get; init; }
    public int Salvaged { get; init; }
    public long PeakIn { get; init; }
    public DateTime PeakInAt { get; init; }

    /// <summary>Time spent between the first and last shot of each site.</summary>
    public TimeSpan InCombat { get; init; }

    public IReadOnlyList<(DateTime From, DateTime To)> Sites { get; init; } = Array.Empty<(DateTime, DateTime)>();

    public TimeSpan Bucket { get; init; }
    public IReadOnlyList<double> OutSeries { get; init; } = Array.Empty<double>();
    public IReadOnlyList<double> InSeries { get; init; } = Array.Empty<double>();
    public IReadOnlyList<double> RepairSeries { get; init; } = Array.Empty<double>();
    public IReadOnlyList<double> MinedSeries { get; init; } = Array.Empty<double>();

    /// <summary>
    /// What happened beside the damage, per step of the chart, as plain sums:
    /// scrams and points on us and ours, capacitor taken from us and by us (GJ),
    /// jams on us and ours. For the lanes under the chart.
    /// </summary>
    public IReadOnlyList<double> TackledSeries { get; init; } = Array.Empty<double>();
    public IReadOnlyList<double> NeutedSeries { get; init; } = Array.Empty<double>();
    public IReadOnlyList<double> JammedSeries { get; init; } = Array.Empty<double>();
    public IReadOnlyList<double> TackleSeries { get; init; } = Array.Empty<double>();
    public IReadOnlyList<double> NeutSeries { get; init; } = Array.Empty<double>();
    public IReadOnlyList<double> JamSeries { get; init; } = Array.Empty<double>();

    public IReadOnlyList<Share> Targets { get; init; } = Array.Empty<Share>();
    public IReadOnlyList<Share> Attackers { get; init; } = Array.Empty<Share>();
    public IReadOnlyList<Share> Repairers { get; init; } = Array.Empty<Share>();
    public IReadOnlyList<WeaponRow> Weapons { get; init; } = Array.Empty<WeaponRow>();
    public IReadOnlyList<OreRow> Ores { get; init; } = Array.Empty<OreRow>();
    public IReadOnlyList<PilotRow> Pilots { get; init; } = Array.Empty<PilotRow>();

    public long MinedUnits => Ores.Sum(o => o.Units);

    /// <summary>m³ of what the table knows; the rest is counted in <see cref="UnknownVolume"/>.</summary>
    public double MinedCubic => Ores.Sum(o => o.Cubic ?? 0);
    public bool UnknownVolume => Ores.Any(o => o.Cubic is null);

    public int Lines { get; init; }

    /// <summary>Outgoing damage per second of combat, not of the whole session.</summary>
    public double DpsInCombat => InCombat.TotalSeconds >= 1 ? DamageOut / InCombat.TotalSeconds : 0;

    /// <summary>
    /// Reads the span. <paramref name="pilots"/> narrows it to them, null is
    /// everyone; <paramref name="focus"/> says whether it is the PvE, the fight
    /// with capsuleers (and the repairs inside it), or all of it.
    /// </summary>
    public static SessionReport Build(LogIndex index, DateTime from, DateTime to, IReadOnlyCollection<string>? pilots, SessionFocus focus)
    {
        var only = pilots is null ? null : new HashSet<string>(pilots, StringComparer.OrdinalIgnoreCase);
        var start = from.Ticks;
        var end = to.Ticks;

        var length = Math.Max(TimeSpan.TicksPerSecond, end - start + TimeSpan.TicksPerSecond);
        // About Points steps; at least ten seconds, so a long session is not a
        // saw of single volleys - but a short fight still gets a step a second.
        var least = Math.Clamp(length / 20 / TimeSpan.TicksPerSecond, 1, 10) * TimeSpan.TicksPerSecond;
        var bucket = Math.Max(least, (length / Points / TimeSpan.TicksPerSecond + 1) * TimeSpan.TicksPerSecond);
        var slots = (int)(length / bucket) + 1;
        var outS = new double[slots];
        var inS = new double[slots];
        var repS = new double[slots];
        var minS = new double[slots];
        var tackledS = new double[slots];
        var neutedS = new double[slots];
        var jammedS = new double[slots];
        var tackleS = new double[slots];
        var neutS = new double[slots];
        var jamS = new double[slots];

        long dmgOut = 0, dmgIn = 0, repOut = 0, repIn = 0, capFrom = 0, capBy = 0, capIn = 0, capOut = 0, bounty = 0;
        int holdFull = 0, depleted = 0, tackles = 0, jams = 0, lines = 0, tacklesBy = 0, jamsBy = 0, salvaged = 0;
        var perSecondIn = new Dictionary<long, long>();
        var targets = new Dictionary<string, (long Amount, int Lines)>(StringComparer.OrdinalIgnoreCase);
        var attackers = new Dictionary<string, (long Amount, int Lines)>(StringComparer.OrdinalIgnoreCase);
        var repairers = new Dictionary<string, (long Amount, int Lines)>(StringComparer.OrdinalIgnoreCase);
        var weapons = new Dictionary<string, (int Shots, int Misses, long Damage, Dictionary<string, int> Q)>(StringComparer.OrdinalIgnoreCase);
        var ores = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var shots = new List<long>();
        var people = new Dictionary<string, PilotTally>(StringComparer.OrdinalIgnoreCase);
        var ships = SessionFinder.PlayerShips(index);

        for (var i = SessionFinder.First(index, start); i < index.Count; i++)
        {
            ref readonly var r = ref index.Records[i];
            if (r.Ticks > end) break;
            if (!SessionFinder.IsWork(r.Kind)) continue;

            var pilot = index.NameOf(r.CharacterId);
            if (only is not null && !only.Contains(pilot)) continue;

            var actor = index.NameOf(r.ActorId);
            var isPvp = SessionFinder.IsPvp(r.Kind, actor, ships);
            if (focus == SessionFocus.Pve && isPvp) continue;
            if (focus == SessionFocus.Pvp && !isPvp
                && r.Kind is not (RecordKind.RemoteRepairGiven or RecordKind.RemoteRepairReceived
                    or RecordKind.CapTransferGiven or RecordKind.CapTransferReceived))
                continue;

            lines++;
            var slot = (int)Math.Clamp((r.Ticks - start) / bucket, 0, slots - 1);
            var me = people.TryGetValue(pilot, out var t) ? t : people[pilot] = new PilotTally();
            var subject = index.NameOf(r.SubjectId);

            switch (r.Kind)
            {
                case RecordKind.DamageOut:
                    dmgOut += r.Amount; outS[slot] += r.Amount; me.DamageOut += r.Amount; me.Shots++;
                    Add(targets, actor, r.Amount);
                    Fire(weapons, subject, r.Amount, miss: false, index.NameOf(r.QualityId));
                    shots.Add(r.Ticks); me.ShotTicks.Add(r.Ticks);
                    break;
                case RecordKind.MissOut:
                    me.Shots++; me.Misses++;
                    Fire(weapons, subject, 0, miss: true, null);
                    shots.Add(r.Ticks); me.ShotTicks.Add(r.Ticks);
                    break;
                case RecordKind.DamageIn:
                    dmgIn += r.Amount; inS[slot] += r.Amount; me.DamageIn += r.Amount;
                    Add(attackers, actor, r.Amount);
                    perSecondIn[r.Ticks / TimeSpan.TicksPerSecond] = perSecondIn.GetValueOrDefault(r.Ticks / TimeSpan.TicksPerSecond) + r.Amount;
                    shots.Add(r.Ticks);
                    break;
                case RecordKind.MissIn:
                    shots.Add(r.Ticks);
                    break;
                case RecordKind.RemoteRepairGiven:
                    repOut += r.Amount; me.RepairOut += r.Amount; break;
                case RecordKind.RemoteRepairReceived:
                    repIn += r.Amount; repS[slot] += r.Amount; me.RepairIn += r.Amount;
                    Add(repairers, actor, r.Amount);
                    break;
                case RecordKind.CapDrainedFromUs: capFrom += r.Amount; me.NeutIn += r.Amount; neutedS[slot] += r.Amount; break;
                case RecordKind.CapDrainedByUs: capBy += r.Amount; me.NeutOut += r.Amount; neutS[slot] += r.Amount; break;
                case RecordKind.CapTransferReceived: capIn += r.Amount; break;
                case RecordKind.CapTransferGiven: capOut += r.Amount; me.CapOut += r.Amount; break;
                case RecordKind.TackleOnUs: tackles++; me.TacklesOn++; tackledS[slot]++; break;
                case RecordKind.TackleByUs: me.Tackles++; tacklesBy++; tackleS[slot]++; break;
                case RecordKind.Jammed: jams++; me.JamsOn++; jammedS[slot]++; break;
                case RecordKind.JamByUs: me.Jams++; jamsBy++; jamS[slot]++; break;
                case RecordKind.Bounty: bounty += r.Amount; me.Bounty += r.Amount; break;
                case RecordKind.Salvage: salvaged++; me.Salvaged++; break;
                case RecordKind.HoldFull: holdFull++; break;
                case RecordKind.Depleted: depleted++; break;
                case RecordKind.Mining when r.Amount > 0 && subject.Length > 0:
                    ores[subject] = ores.GetValueOrDefault(subject) + r.Amount;
                    var cubic = r.Amount * (Sessions.Ores.VolumeOf(subject) ?? 0);
                    minS[slot] += cubic; me.MinedUnits += r.Amount; me.MinedCubic += cubic; me.Cycles++;
                    break;
            }
        }

        shots.Sort();
        var sites = FindSites(shots);
        var peak = perSecondIn.Count == 0 ? default : perSecondIn.MaxBy(p => p.Value);
        var allShots = people.Values.SelectMany(p => p.ShotTicks).OrderBy(x => x).ToList();
        var topDamage = people.Count == 0 ? 0 : people.Values.Max(p => p.DamageOut);
        var rows = people
            .Select(p => new PilotRow(p.Key, p.Value.DamageOut, p.Value.DamageIn, p.Value.RepairOut, p.Value.RepairIn,
                p.Value.Shots, p.Value.Misses, p.Value.Tackles, p.Value.Jams,
                Quiet(p.Value.ShotTicks, allShots), p.Value.MinedUnits, p.Value.MinedCubic)
            {
                NeutOut = p.Value.NeutOut,
                NeutIn = p.Value.NeutIn,
                CapOut = p.Value.CapOut,
                TacklesOn = p.Value.TacklesOn,
                JamsOn = p.Value.JamsOn,
                Bounty = p.Value.Bounty,
                Salvaged = p.Value.Salvaged,
                Cycles = p.Value.Cycles,
            })
            .Select(p => p with { Role = PilotRow.RoleOf(p, topDamage) })
            .OrderByDescending(p => p.DamageOut).ThenByDescending(p => p.RepairOut).ThenBy(p => p.Name).ToList();

        return new SessionReport
        {
            From = from,
            To = to,
            DamageOut = dmgOut,
            DamageIn = dmgIn,
            RepairOut = repOut,
            RepairIn = repIn,
            CapDrainedFromUs = capFrom,
            CapDrainedByUs = capBy,
            CapIn = capIn,
            CapOut = capOut,
            Bounty = bounty,
            HoldFull = holdFull,
            Depleted = depleted,
            TacklesOnUs = tackles,
            JamsOnUs = jams,
            TacklesByUs = tacklesBy,
            JamsByUs = jamsBy,
            Salvaged = salvaged,
            PeakIn = peak.Value,
            PeakInAt = peak.Key == 0 ? default : new DateTime(peak.Key * TimeSpan.TicksPerSecond, DateTimeKind.Utc),
            Sites = sites,
            InCombat = TimeSpan.FromTicks(sites.Sum(s => Math.Max(TimeSpan.TicksPerSecond, (s.To - s.From).Ticks))),
            Bucket = TimeSpan.FromTicks(bucket),
            OutSeries = PerSecond(outS, bucket),
            InSeries = PerSecond(inS, bucket),
            RepairSeries = PerSecond(repS, bucket),
            MinedSeries = minS,
            TackledSeries = tackledS,
            NeutedSeries = neutedS,
            JammedSeries = jammedS,
            TackleSeries = tackleS,
            NeutSeries = neutS,
            JamSeries = jamS,
            Targets = Shares(targets),
            Attackers = Shares(attackers),
            Repairers = Shares(repairers),
            Weapons = weapons
                .Select(w => new WeaponRow(w.Key, w.Value.Shots, w.Value.Misses, w.Value.Damage, w.Value.Q))
                .OrderByDescending(w => w.Damage).ToList(),
            Ores = ores
                .Select(o => new OreRow(o.Key, o.Value, Sessions.Ores.VolumeOf(o.Key) is { } v ? o.Value * v : null))
                .OrderByDescending(o => o.Cubic ?? 0).ThenByDescending(o => o.Units).ToList(),
            Pilots = rows,
            Lines = lines,
        };
    }

    private sealed class PilotTally
    {
        public long DamageOut, DamageIn, RepairOut, RepairIn, MinedUnits, NeutOut, NeutIn, CapOut, Bounty;
        public double MinedCubic;
        public int Shots, Misses, Tackles, Jams, TacklesOn, JamsOn, Salvaged, Cycles;
        public readonly List<long> ShotTicks = new();
    }

    private static void Add(Dictionary<string, (long Amount, int Lines)> into, string who, long amount)
    {
        if (who.Length == 0) return;
        var (a, n) = into.GetValueOrDefault(who);
        into[who] = (a + amount, n + 1);
    }

    private static void Fire(Dictionary<string, (int Shots, int Misses, long Damage, Dictionary<string, int> Q)> into,
        string weapon, long damage, bool miss, string? quality)
    {
        if (weapon.Length == 0) return;
        if (!into.TryGetValue(weapon, out var w)) w = (0, 0, 0, new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));
        if (!string.IsNullOrEmpty(quality)) w.Q[quality] = w.Q.GetValueOrDefault(quality) + 1;
        into[weapon] = (w.Shots + 1, w.Misses + (miss ? 1 : 0), w.Damage + damage, w.Q);
    }

    private static List<Share> Shares(Dictionary<string, (long Amount, int Lines)> from) =>
        from.Select(p => new Share(ActorName.Parse(p.Key), p.Value.Amount, p.Value.Lines))
            .OrderByDescending(s => s.Amount).ToList();

    private static double[] PerSecond(double[] sums, long bucket)
    {
        var seconds = (double)bucket / TimeSpan.TicksPerSecond;
        return sums.Select(v => v / seconds).ToArray();
    }

    /// <summary>The stretches of shooting, cut wherever nobody fired or was fired on for <see cref="SiteGap"/>.</summary>
    internal static List<(DateTime From, DateTime To)> FindSites(IReadOnlyList<long> sorted)
    {
        var sites = new List<(DateTime, DateTime)>();
        if (sorted.Count == 0) return sites;

        var start = sorted[0];
        var last = sorted[0];
        foreach (var t in sorted)
        {
            if (t - last > SiteGap.Ticks)
            {
                sites.Add((new DateTime(start, DateTimeKind.Utc), new DateTime(last, DateTimeKind.Utc)));
                start = t;
            }
            last = t;
        }
        sites.Add((new DateTime(start, DateTimeKind.Utc), new DateTime(last, DateTimeKind.Utc)));
        return sites;
    }

    /// <summary>
    /// How long a pilot held fire while the others kept shooting: of every gap
    /// between his own shots, the seconds past <see cref="QuietAfter"/> in which
    /// somebody else in the report fired within the five seconds before. Zero
    /// for a pilot who never fired - a logi is not quiet, he is repairing.
    /// </summary>
    internal static TimeSpan Quiet(List<long> own, List<long> everyone)
    {
        if (own.Count == 0 || everyone.Count == 0) return TimeSpan.Zero;
        own.Sort();

        var seconds = new HashSet<long>(everyone.Select(t => t / TimeSpan.TicksPerSecond));
        long quiet = 0;
        var after = (long)QuietAfter.TotalSeconds;

        for (var i = 1; i < own.Count; i++)
        {
            var a = own[i - 1] / TimeSpan.TicksPerSecond;
            var b = own[i] / TimeSpan.TicksPerSecond;
            if (b - a <= after) continue;
            if (b - a > SiteGap.TotalSeconds * 3) continue;    // between sites, not quiet

            for (var s = a + after + 1; s < b; s++)
                if (FiredNear(seconds, s)) quiet++;
        }

        return TimeSpan.FromSeconds(quiet);
    }

    private static bool FiredNear(HashSet<long> seconds, long s)
    {
        for (var k = 0; k <= 5; k++)
            if (seconds.Contains(s - k)) return true;
        return false;
    }
}
