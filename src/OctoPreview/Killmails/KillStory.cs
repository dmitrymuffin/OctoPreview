using System;
using System.Collections.Generic;
using System.Linq;
using OctoPreview.Logs.Index;
using OctoPreview.Logs.Sessions;

namespace OctoPreview.Killmails;

/// <summary>One attacker of a killmail, with what the logs add about him.</summary>
/// <param name="Name">The pilot; the rat's or the structure's type when there is no pilot.</param>
/// <param name="Ours">One of the player's pilots.</param>
/// <param name="ByLogs">The damage the logs counted for him, or null when no log on this computer saw him shoot.</param>
/// <param name="Tackles">Scrams and points he put on the victim.</param>
public sealed record StoryRow(KillParty Party, string Name, string Ship, bool Ours, long? ByLogs, int Shots, int Misses, int Tackles)
{
    /// <summary>Capacitor he took from the victim, GJ.</summary>
    public long Neuted { get; init; }

    /// <summary>How often he jammed the victim.</summary>
    public int Jams { get; init; }

    /// <summary>How many of <see cref="Tackles"/> were points - disruptors; the rest are scrams.</summary>
    public int Points { get; init; }
}

/// <summary>What a moment of the story is.</summary>
public enum MomentKind
{
    FirstShot,
    Scram,
    Point,
    Neut,
    Jam,
    /// <summary>A loss: the victim's capacitor was empty - a module of his would not start.</summary>
    CapEmpty,
    /// <summary>A loss: somebody began repairing the victim.</summary>
    Repair,
}

/// <summary>
/// One thing the logs saw on the way to the death, once per kind and name:
/// when it first happened, how often, and what it came to (GJ, hit points).
/// </summary>
public sealed record StoryMoment(DateTime At, MomentKind Kind, string Who, long Amount, int Times);

/// <summary>
/// What the game's logs know about a death that the killmail does not: when
/// the shooting began, who held the victim and who drained him, when his
/// capacitor ran dry, who repaired him, how much missed, what he did back,
/// how the damage built up to the last second. The killmail says who did how
/// much; the logs say how.
///
/// For a kill the lines are the player's pilots' shots at the victim; for a
/// loss, what the victim's own log took. Only the stretch that ends in the
/// death is read: walking back from it, the first pause longer than
/// <see cref="Lull"/> is where this fight with him began. Pure - the lines
/// and the killmail in, the story out.
/// </summary>
public sealed class KillStory
{
    /// <summary>How far before the death the logs are looked at.</summary>
    public static readonly TimeSpan Back = TimeSpan.FromMinutes(60);

    /// <summary>The logs' clock and the killmail's can be a few seconds apart.</summary>
    public static readonly TimeSpan Slack = TimeSpan.FromSeconds(10);

    /// <summary>No line about the victim for this long, and what came before was another meeting.</summary>
    public static readonly TimeSpan Lull = TimeSpan.FromMinutes(5);

    /// <summary>The chart has about this many points.</summary>
    public const int Points = 120;

    public required bool Loss { get; init; }

    /// <summary>At least one line of the logs is about this death.</summary>
    public bool HasLogs => Lines > 0;

    public int Lines { get; init; }

    /// <summary>The first line of the stretch, and the death.</summary>
    public DateTime From { get; init; }
    public DateTime To { get; init; }

    public DateTime? FirstShot { get; init; }
    public string FirstShooter { get; init; } = "";

    public DateTime? FirstTackle { get; init; }
    public string Tackler { get; init; } = "";

    /// <summary>Damage the logs counted on the victim, and what the killmail gives the same attackers.</summary>
    public long ByLogs { get; init; }
    public long ByKillmail { get; init; }

    public int Shots { get; init; }
    public int Misses { get; init; }

    /// <summary>What the victim was drained of (GJ), how often he was held and jammed.</summary>
    public long Drained { get; init; }
    public int Tackles { get; init; }
    public int Jams { get; init; }

    /// <summary>A loss only: what the victim was repaired for, and by whom.</summary>
    public long Repaired { get; init; }
    public IReadOnlyList<(string Who, long Amount)> Repairers { get; init; } = Array.Empty<(string, long)>();

    /// <summary>A loss only: when a module of the victim's first would not start for want of capacitor.</summary>
    public DateTime? CapEmpty { get; init; }

    /// <summary>
    /// What the victim did back in the same stretch: for a loss, the damage
    /// the player's pilot dealt; for a kill, the damage the victim dealt to
    /// the player's pilots.
    /// </summary>
    public long Returned { get; init; }

    /// <summary>The player's pilots on the killmail, and how many of them the logs saw shoot.</summary>
    public int Ours { get; init; }
    public int OursWithLogs { get; init; }

    public IReadOnlyList<StoryRow> Rows { get; init; } = Array.Empty<StoryRow>();

    /// <summary>What happened on the way, in order.</summary>
    public IReadOnlyList<StoryMoment> Moments { get; init; } = Array.Empty<StoryMoment>();

    /// <summary>Damage on the victim so far, at even steps from <see cref="From"/>.</summary>
    public IReadOnlyList<double> Built { get; init; } = Array.Empty<double>();

    /// <summary>A loss: repairs on the victim so far, at the same steps. Empty when there were none.</summary>
    public IReadOnlyList<double> RepairBuilt { get; init; } = Array.Empty<double>();

    /// <summary>
    /// What was done to the victim beside the damage, per step of the chart:
    /// scrams and points, capacitor taken (GJ), jams, and for a loss the
    /// repairs that reached him. For the lanes under the chart.
    /// </summary>
    public IReadOnlyList<double> TackleSlots { get; init; } = Array.Empty<double>();
    public IReadOnlyList<double> NeutSlots { get; init; } = Array.Empty<double>();
    public IReadOnlyList<double> JamSlots { get; init; } = Array.Empty<double>();
    public IReadOnlyList<double> RepairSlots { get; init; } = Array.Empty<double>();
    public TimeSpan Step { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>Damage per second over the stretch.</summary>
    public double Dps => (To - From).TotalSeconds >= 1 ? ByLogs / (To - From).TotalSeconds : ByLogs;

    /// <summary>How far the logs and the killmail are apart on the same attackers, as a share; null with nothing to compare.</summary>
    public double? Apart => ByKillmail > 0 && ByLogs > 0 ? Math.Abs(ByLogs - ByKillmail) / (double)ByKillmail : null;

    private static readonly System.Text.RegularExpressions.Regex CapOnly = new(
        @"capacitor has only (?<n>\d+(?:[.,]\d+)?) units", System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <param name="index">Lines that cover the hour before the death; null or empty gives the killmail alone.</param>
    /// <param name="nameOf">What a number of the killmail is called, or null.</param>
    /// <param name="own">The player's pilots: character id and the name the logs know them by.</param>
    /// <param name="notBefore">An earlier death of the same victim - his ship, when this is his capsule: nothing before it counts.</param>
    public static KillStory Build(LogIndex? index, Killmail kill, Func<long, string?> nameOf,
                                  IReadOnlyDictionary<long, string> own, DateTime? notBefore = null)
    {
        var loss = kill.Victim.Character > 0 && own.ContainsKey(kill.Victim.Character);
        // A pilot by his name, and by nothing else: his ship's type would name every pilot in one.
        var victim = (loss ? own[kill.Victim.Character] : kill.Victim.Character > 0 ? nameOf(kill.Victim.Character) : nameOf(kill.Victim.Ship)) ?? "";
        var victimShip = kill.Victim.Character > 0 ? nameOf(kill.Victim.Ship) ?? "" : "";

        var death = kill.Time.Ticks;
        var end = death + Slack.Ticks;
        var start = Math.Max(death - Back.Ticks, notBefore is { } earlier ? earlier.Ticks + Slack.Ticks : long.MinValue);

        // ---- the lines about this victim ------------------------------------------
        var hostile = new List<int>();      // what was done to the victim
        var byShip = new List<int>();       // a kill: EWAR on "a Pilgrim" - his, if he was the only one
        var friendly = new List<int>();     // a loss: repairs on the victim
        var back = new List<int>();         // what the victim did in return
        var dry = new List<int>();          // a loss: "the capacitor has only 0,0 units"
        var sameShip = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (index is not null && victim.Length > 0)
        {
            for (var i = SessionFinder.First(index, start); i < index.Count; i++)
            {
                ref readonly var r = ref index.Records[i];
                if (r.Ticks > end) break;

                if (loss)
                {
                    if (!index.NameOf(r.CharacterId).Equals(victim, StringComparison.OrdinalIgnoreCase)) continue;
                    if (r.Kind is RecordKind.DamageIn or RecordKind.MissIn or RecordKind.TackleOnUs
                        or RecordKind.CapDrainedFromUs or RecordKind.Jammed) hostile.Add(i);
                    else if (r.Kind == RecordKind.RemoteRepairReceived) friendly.Add(i);
                    else if (r.Kind == RecordKind.DamageOut) back.Add(i);
                    else if (r.Kind == RecordKind.Other && r.TextLength > 0 && r.TextLength < 400) dry.Add(i);
                    continue;
                }

                var actor = index.NameOf(r.ActorId);
                if (r.Kind is RecordKind.DamageOut or RecordKind.MissOut or RecordKind.TackleByUs
                    or RecordKind.CapDrainedByUs or RecordKind.JamByUs)
                {
                    if (Mentions(actor, victim)) hostile.Add(i);
                    else if (victimShip.Length > 0)
                    {
                        // The overview may name the other side by the ship alone - "Pilgrim".
                        var named = ActorName.Parse(actor);
                        if (named.Player && named.Ship.Equals(victimShip, StringComparison.OrdinalIgnoreCase)) sameShip.Add(named.Name);
                        else if (!named.Player && r.Kind is not (RecordKind.DamageOut or RecordKind.MissOut)
                                 && named.Name.Equals(victimShip, StringComparison.OrdinalIgnoreCase)) byShip.Add(i);
                    }
                }
                else if (r.Kind == RecordKind.DamageIn && Mentions(actor, victim)) back.Add(i);
            }

            // Another pilot in the same ship was on the field: "a Pilgrim" is then nobody in particular.
            if (byShip.Count > 0 && sameShip.Count == 0)
            {
                hostile.AddRange(byShip);
                hostile.Sort();
            }
        }

        // ---- the stretch that ends in the death -----------------------------------
        var first = hostile.Count;
        for (var k = hostile.Count - 1; k >= 0; k--)
        {
            if (k < hostile.Count - 1 && index!.Records[hostile[k + 1]].Ticks - index.Records[hostile[k]].Ticks > Lull.Ticks) break;
            first = k;
        }
        hostile.RemoveRange(0, first);

        var from = hostile.Count > 0 ? index!.Records[hostile[0]].Ticks : death;
        var length = Math.Max(TimeSpan.TicksPerSecond, death - from);
        var seconds = length / TimeSpan.TicksPerSecond;
        var step = Math.Max(1, (seconds + Points - 1) / Points) * TimeSpan.TicksPerSecond;
        var slots = new double[(int)(length / step) + 1];
        var repairSlots = new double[slots.Length];
        var tackleSlots = new double[slots.Length];
        var neutSlots = new double[slots.Length];
        var jamSlots = new double[slots.Length];
        int Slot(long ticks) => (int)Math.Clamp((ticks - from) / step, 0, slots.Length - 1);

        // ---- per attacker ------------------------------------------------------------
        var tallies = new Dictionary<string, Tally>(StringComparer.OrdinalIgnoreCase);
        long byLogs = 0, repaired = 0, drained = 0, returned = 0;
        int shots = 0, misses = 0, jams = 0, tackles = 0;
        DateTime? firstShot = null, firstTackle = null, capEmpty = null;
        string firstShooter = "", tackler = "";

        foreach (var i in hostile)
        {
            ref readonly var r = ref index!.Records[i];
            // A kill: which of the player's pilots wrote the line. A loss: who the line names, as the client wrote it.
            var who = loss ? index.NameOf(r.ActorId) : index.NameOf(r.CharacterId);
            if (who.Length == 0) continue;
            var t = tallies.TryGetValue(who, out var had) ? had : tallies[who] = new Tally();
            var at = new DateTime(r.Ticks, DateTimeKind.Utc);

            switch (r.Kind)
            {
                case RecordKind.DamageOut or RecordKind.DamageIn:
                    t.Damage += r.Amount; t.Shots++; shots++; byLogs += r.Amount;
                    slots[Slot(r.Ticks)] += r.Amount;
                    if (firstShot is null) { firstShot = at; firstShooter = who; }
                    break;
                case RecordKind.MissOut or RecordKind.MissIn:
                    t.Shots++; t.Misses++; shots++; misses++;
                    if (firstShot is null) { firstShot = at; firstShooter = who; }
                    break;
                case RecordKind.TackleByUs or RecordKind.TackleOnUs:
                    t.Tackles++; tackles++; tackleSlots[Slot(r.Ticks)]++;
                    // "Scrambler" or "Disruptor", as the parser tells them apart; neither is a scram.
                    if (index.NameOf(r.SubjectId).StartsWith("Disrupt", StringComparison.OrdinalIgnoreCase))
                    {
                        t.Points++;
                        t.FirstPoint ??= at;
                    }
                    else t.FirstScram ??= at;
                    if (firstTackle is null) { firstTackle = at; tackler = who; }
                    break;
                case RecordKind.CapDrainedFromUs or RecordKind.CapDrainedByUs:
                    drained += r.Amount; t.Neuted += r.Amount; t.Neuts++; neutSlots[Slot(r.Ticks)] += r.Amount;
                    if (r.Amount > 0) t.FirstNeut ??= at;
                    break;
                case RecordKind.Jammed or RecordKind.JamByUs:
                    jams++; t.Jams++; jamSlots[Slot(r.Ticks)]++;
                    t.FirstJam ??= at;
                    break;
            }
        }

        var repairers = new Dictionary<string, (long Amount, DateTime First, int Times)>(StringComparer.OrdinalIgnoreCase);
        foreach (var i in friendly)
        {
            ref readonly var r = ref index!.Records[i];
            if (r.Ticks < from || r.Ticks > end || r.Amount <= 0) continue;
            repaired += r.Amount;
            repairSlots[Slot(r.Ticks)] += r.Amount;
            var by = ActorName.Parse(index.NameOf(r.ActorId)).Name;
            if (by.Length == 0) continue;
            var had = repairers.TryGetValue(by, out var before) ? before : (0, new DateTime(r.Ticks, DateTimeKind.Utc), 0);
            repairers[by] = (had.Item1 + r.Amount, had.Item2, had.Item3 + 1);
        }
        foreach (var i in back)
        {
            ref readonly var r = ref index!.Records[i];
            if (r.Ticks >= from && r.Ticks <= end) returned += r.Amount;
        }
        if (hostile.Count > 0)
            foreach (var i in dry)
            {
                ref readonly var r = ref index!.Records[i];
                if (r.Ticks < from || r.Ticks > end) continue;
                var m = CapOnly.Match(index.TextOf(i));
                if (!m.Success || !double.TryParse(m.Groups["n"].Value.Replace(',', '.'), System.Globalization.NumberStyles.Float,
                                                   System.Globalization.CultureInfo.InvariantCulture, out var left) || left >= 1) continue;
                capEmpty = new DateTime(r.Ticks, DateTimeKind.Utc);
                break;
            }

        // ---- the killmail's attackers, with the logs beside them ---------------------
        var parties = kill.Attackers.OrderByDescending(a => a.Damage).ThenByDescending(a => a.FinalBlow)
            .Select(party =>
            {
                var mine = party.Character > 0 && own.ContainsKey(party.Character);
                return (Party: party, Mine: mine,
                        Name: (mine ? own[party.Character] : party.Character > 0 ? nameOf(party.Character) : nameOf(party.Ship)) ?? "",
                        Ship: party.Character > 0 ? nameOf(party.Ship) ?? "" : "");
            }).ToList();

        // The logs are matched by name, and each line of them once: a rat type
        // that is on the killmail twice gets its lines on the first.
        var matched = new Tally?[parties.Count];
        var owner = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);     // what the client wrote → the attacker
        for (var p = 0; p < parties.Count; p++)
        {
            var (_, mine, name, _) = parties[p];
            if (name.Length == 0) continue;
            if (loss)
            {
                foreach (var (written, one) in tallies)
                {
                    if (owner.ContainsKey(written) || !Mentions(written, name)) continue;
                    owner[written] = p;
                    (matched[p] ??= new Tally()).Add(one);
                }
            }
            else if (mine && !owner.ContainsKey(name) && tallies.TryGetValue(name, out var his))
            {
                owner[name] = p;
                matched[p] = his;
            }
        }

        // A loss, and an overview that names the other side by the ship alone ("Devoter"):
        // the line is his when one attacker on the killmail flies that ship, and nobody's when several do.
        if (loss)
            foreach (var (written, one) in tallies)
            {
                if (owner.ContainsKey(written)) continue;
                var ship = ActorName.Parse(written).Name;
                var flying = Enumerable.Range(0, parties.Count)
                    .Where(p => parties[p].Ship.Length > 0 && parties[p].Ship.Equals(ship, StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
                if (flying.Count != 1) continue;
                owner[written] = flying[0];
                (matched[flying[0]] ??= new Tally()).Add(one);
            }

        var rows = new List<StoryRow>();
        long byKillmail = 0;
        int ours = 0, oursWithLogs = 0;
        for (var p = 0; p < parties.Count; p++)
        {
            var (party, mine, name, ship) = parties[p];
            var tally = matched[p];
            if (mine) ours++;
            var shot = tally is { Shots: > 0 };
            if (shot)
            {
                byKillmail += party.Damage;
                if (mine) oursWithLogs++;
            }
            rows.Add(new StoryRow(party, name, ship, mine, shot ? tally!.Damage : null, tally?.Shots ?? 0, tally?.Misses ?? 0, tally?.Tackles ?? 0)
            {
                Neuted = tally?.Neuted ?? 0,
                Jams = tally?.Jams ?? 0,
                Points = tally?.Points ?? 0,
            });
        }

        // Who did it, by the killmail's name for them when it has one.
        string Shown(string written)
        {
            if (!loss || written.Length == 0) return written;
            if (owner.TryGetValue(written, out var p) && parties[p].Name.Length > 0) return parties[p].Name;
            return ActorName.Parse(written).Name;
        }

        // ---- the moments, in order -------------------------------------------------
        var moments = new List<StoryMoment>();
        if (firstShot is { } began) moments.Add(new StoryMoment(began, MomentKind.FirstShot, Shown(firstShooter), 0, 1));
        foreach (var group in tallies.GroupBy(t => Shown(t.Key), StringComparer.OrdinalIgnoreCase))
        {
            var all = group.Select(g => g.Value).ToList();
            DateTime? First(Func<Tally, DateTime?> pick) => all.Select(pick).Where(d => d is not null).DefaultIfEmpty(null).Min();
            if (First(t => t.FirstScram) is { } scram)
                moments.Add(new StoryMoment(scram, MomentKind.Scram, group.Key, 0, all.Sum(t => t.Tackles - t.Points)));
            if (First(t => t.FirstPoint) is { } point)
                moments.Add(new StoryMoment(point, MomentKind.Point, group.Key, 0, all.Sum(t => t.Points)));
            if (First(t => t.FirstNeut) is { } neut)
                moments.Add(new StoryMoment(neut, MomentKind.Neut, group.Key, all.Sum(t => t.Neuted), all.Sum(t => t.Neuts)));
            if (First(t => t.FirstJam) is { } jam)
                moments.Add(new StoryMoment(jam, MomentKind.Jam, group.Key, 0, all.Sum(t => t.Jams)));
        }
        foreach (var (who, (amount, at, times)) in repairers)
            moments.Add(new StoryMoment(at, MomentKind.Repair, who, amount, times));
        if (capEmpty is { } empty) moments.Add(new StoryMoment(empty, MomentKind.CapEmpty, "", 0, 1));
        moments = moments.OrderBy(m => m.At).ThenBy(m => m.Kind).ToList();

        var built = new double[slots.Length];
        var repairBuilt = new double[slots.Length];
        double sum = 0, mended = 0;
        for (var k = 0; k < slots.Length; k++)
        {
            built[k] = sum += slots[k];
            repairBuilt[k] = mended += repairSlots[k];
        }

        return new KillStory
        {
            Loss = loss,
            Lines = hostile.Count,
            From = new DateTime(from, DateTimeKind.Utc),
            To = kill.Time,
            FirstShot = firstShot,
            FirstShooter = Shown(firstShooter),
            FirstTackle = firstTackle,
            Tackler = Shown(tackler),
            ByLogs = byLogs,
            ByKillmail = byKillmail,
            Shots = shots,
            Misses = misses,
            Repaired = repaired,
            Repairers = repairers.Select(r => (r.Key, r.Value.Amount)).OrderByDescending(r => r.Amount).ToList(),
            CapEmpty = capEmpty,
            Returned = returned,
            Drained = drained,
            Tackles = tackles,
            Jams = jams,
            Ours = ours,
            OursWithLogs = oursWithLogs,
            Rows = rows,
            Moments = moments,
            Built = built,
            RepairBuilt = repaired > 0 ? repairBuilt : Array.Empty<double>(),
            TackleSlots = tackleSlots,
            NeutSlots = neutSlots,
            JamSlots = jamSlots,
            RepairSlots = repairSlots,
            Step = TimeSpan.FromTicks(step),
        };
    }

    /// <summary>
    /// Whether what the client wrote names this pilot. How a line names the
    /// other side is the player's overview setting - "Pilot[CORP](Ship)",
    /// "Ship [Pilot] -", the pilot alone - so the name is looked for inside it,
    /// whole: "Bob" is not in "Bobby". A setting that writes the ship type
    /// alone names nobody by itself; such a line is tied to a pilot only when
    /// he is the one flying that ship.
    /// </summary>
    internal static bool Mentions(string written, string name)
    {
        if (written.Length == 0 || name.Length == 0) return false;
        for (var at = written.IndexOf(name, StringComparison.OrdinalIgnoreCase); at >= 0;
             at = written.IndexOf(name, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            var before = at == 0 || !char.IsLetterOrDigit(written[at - 1]);
            var after = at + name.Length == written.Length || !char.IsLetterOrDigit(written[at + name.Length]);
            if (before && after) return true;
        }
        return false;
    }

    private sealed class Tally
    {
        public long Damage, Neuted;
        public int Shots, Misses, Tackles, Points, Neuts, Jams;
        public DateTime? FirstScram, FirstPoint, FirstNeut, FirstJam;

        public void Add(Tally other)
        {
            Damage += other.Damage; Neuted += other.Neuted;
            Shots += other.Shots; Misses += other.Misses; Tackles += other.Tackles; Points += other.Points; Neuts += other.Neuts; Jams += other.Jams;
        }
    }
}
