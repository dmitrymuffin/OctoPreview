using System;
using System.Collections.Generic;
using System.Linq;
using OctoPreview.Logs.Index;

namespace OctoPreview.Logs.Sessions;

/// <summary>One EVE day of PvE, every pilot on this machine together.</summary>
/// <param name="Day">The day by the game's clock, as the logs are stamped.</param>
/// <param name="Bounty">ISK the logs say went to the next bounty payout.</param>
/// <param name="Sites">Stretches of shooting, cut by <see cref="SessionReport.SiteGap"/> - see <see cref="Earnings"/>.</param>
/// <param name="InCombat">The PvE time: between the first and the last shot of each stretch, all pilots together.</param>
/// <param name="TimeByPilot">Each pilot's own PvE time, in ticks: the stretches of that pilot's shooting. Two pilots in one site each have its time, so these do not add up to <paramref name="InCombat"/>.</param>
public sealed record EarningDay(DateTime Day, long Bounty, int Sites, TimeSpan InCombat, double MinedCubic,
                                IReadOnlyDictionary<string, long> ByPilot, IReadOnlyDictionary<string, long> BySystem,
                                IReadOnlyDictionary<string, long> TimeByPilot)
{
    /// <summary>ISK per hour of shooting; zero with under a minute of it.</summary>
    public double PerHour => InCombat.TotalMinutes >= 1 ? Bounty / InCombat.TotalHours : 0;
}

/// <summary>
/// The PvE by day: how long it went on, the bounty lines of every pilot summed
/// (owner, 28.12: "ISK for today, so a nice number is shown"), and how many
/// sites were run.
///
/// The time is the number that can be trusted (owner, 28.12, later: "we cannot
/// count the bounty, but we can count the PvE time"): it is read straight off
/// the shots. The bounty is called bounty and nothing louder - the page was
/// "Earnings", and it is not what a pilot earned.
///
/// The bounty is what the client wrote into the log as added to the next
/// payout - the pilot's own share, after the system's taxes. Wormhole loot,
/// mission rewards and what was sold are not in any log, and are not here.
///
/// The game writes no line when an anomaly is finished. A site here is a
/// stretch of shooting rats with no pause longer than two minutes, all pilots
/// together - close to the number of anomalies when the fleet warps from one
/// to the next, an estimate otherwise, and it is called one on the page.
/// Pure: the lines in, the days out.
/// </summary>
public sealed class Earnings
{
    /// <summary>The days that had any PvE, newest first.</summary>
    public IReadOnlyList<EarningDay> Days { get; init; } = Array.Empty<EarningDay>();

    /// <summary>The day, or an empty one when nothing happened on it.</summary>
    public EarningDay Of(DateTime day) =>
        Days.FirstOrDefault(d => d.Day == day.Date) ?? Empty(day.Date);

    /// <summary>The days from one to another, both in, as one.</summary>
    public EarningDay Of(DateTime from, DateTime to)
    {
        var days = Days.Where(d => d.Day >= from.Date && d.Day <= to.Date).ToList();
        if (days.Count == 0) return Empty(from.Date);
        return new EarningDay(from.Date, days.Sum(d => d.Bounty), days.Sum(d => d.Sites),
            TimeSpan.FromTicks(days.Sum(d => d.InCombat.Ticks)), days.Sum(d => d.MinedCubic),
            Merge(days.Select(d => d.ByPilot)), Merge(days.Select(d => d.BySystem)), Merge(days.Select(d => d.TimeByPilot)));
    }

    private static EarningDay Empty(DateTime day) =>
        new(day, 0, 0, TimeSpan.Zero, 0, new Dictionary<string, long>(), new Dictionary<string, long>(), new Dictionary<string, long>());

    private static Dictionary<string, long> Merge(IEnumerable<IReadOnlyDictionary<string, long>> parts)
    {
        var all = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in parts)
            foreach (var (name, amount) in part)
                all[name] = all.GetValueOrDefault(name) + amount;
        return all;
    }

    public static Earnings Build(LogIndex index)
    {
        var days = new SortedDictionary<long, Tally>();
        var ships = SessionFinder.PlayerShips(index);
        for (var i = 0; i < index.Count; i++)
        {
            ref readonly var r = ref index.Records[i];
            if (!SessionFinder.IsWork(r.Kind) || SessionFinder.IsPvp(r.Kind, index.NameOf(r.ActorId), ships)) continue;

            var day = r.Ticks / TimeSpan.TicksPerDay;
            var t = days.TryGetValue(day, out var had) ? had : days[day] = new Tally();
            switch (r.Kind)
            {
                case RecordKind.Bounty when r.Amount > 0:
                    t.Bounty += r.Amount;
                    var pilot = index.NameOf(r.CharacterId);
                    if (pilot.Length > 0) t.ByPilot[pilot] = t.ByPilot.GetValueOrDefault(pilot) + r.Amount;
                    var system = r.SystemId != 0 ? index.NameOf(r.SystemId) : "";
                    if (system.Length > 0) t.BySystem[system] = t.BySystem.GetValueOrDefault(system) + r.Amount;
                    break;
                case RecordKind.DamageOut or RecordKind.MissOut or RecordKind.DamageIn or RecordKind.MissIn:
                    t.Shots.Add(r.Ticks);
                    var shooter = index.NameOf(r.CharacterId);
                    if (shooter.Length > 0)
                    {
                        if (!t.ShotsByPilot.TryGetValue(shooter, out var own)) t.ShotsByPilot[shooter] = own = new List<long>();
                        own.Add(r.Ticks);
                    }
                    break;
                case RecordKind.Mining when r.Amount > 0:
                    t.Mined += r.Amount * (Ores.VolumeOf(index.NameOf(r.SubjectId)) ?? 0);
                    break;
            }
        }

        var list = new List<EarningDay>();
        foreach (var (day, t) in days)
        {
            t.Shots.Sort();
            var sites = SessionReport.FindSites(t.Shots);
            if (t.Bounty == 0 && sites.Count == 0 && t.Mined <= 0) continue;
            var times = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            foreach (var (pilot, shots) in t.ShotsByPilot)
            {
                shots.Sort();
                times[pilot] = Length(SessionReport.FindSites(shots));
            }
            list.Add(new EarningDay(new DateTime(day * TimeSpan.TicksPerDay, DateTimeKind.Utc), t.Bounty, sites.Count,
                TimeSpan.FromTicks(Length(sites)), t.Mined, t.ByPilot, t.BySystem, times));
        }
        list.Reverse();
        return new Earnings { Days = list };
    }

    /// <summary>How long the stretches lasted together, in ticks; a stretch of one shot counts as a second.</summary>
    private static long Length(IEnumerable<(DateTime From, DateTime To)> stretches) =>
        stretches.Sum(s => Math.Max(TimeSpan.TicksPerSecond, (s.To - s.From).Ticks));

    private sealed class Tally
    {
        public long Bounty;
        public double Mined;
        public readonly List<long> Shots = new();
        public readonly Dictionary<string, List<long>> ShotsByPilot = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, long> ByPilot = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, long> BySystem = new(StringComparer.OrdinalIgnoreCase);
    }
}
