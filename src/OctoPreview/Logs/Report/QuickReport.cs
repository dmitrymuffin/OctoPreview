using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using OctoPreview.Logs.Index;
using OctoPreview.Localization;

namespace OctoPreview.Logs.Report;

/// <summary>The questions a fight leaves behind, each answerable in two clicks.</summary>
public enum QuickReport
{
    DamageOut,      // how much did I do, to whom, with what
    DamageIn,       // who shot me, with what, PvP or PvE
    RepairIn,       // who repaired me, how much
    RepairOut,      // whom I repaired
    Capacitor,      // neuts on me, capacitor in and out of a chain
    Ewar,           // scrams, points, jams on me
    Fight,          // all of it on one card
}

/// <summary>A table of a summary: a caption, the columns, the rows, and how many rows did not fit.</summary>
public sealed record QuickTable(string Caption, string[] Columns, List<string[]> Rows, int More = 0);

/// <summary>What a quick report came to: what it is about, the totals, and its tables.</summary>
public sealed record QuickSummary(
    QuickReport Kind, string Pilot, DateTime From, DateTime To,
    long Total, string Unit, double PerSecond, long PeakSecond,
    List<QuickTable> Tables, int Lines, long Taken = 0)
{
    public bool Empty => Lines == 0;

    /// <summary>The summary as plain text, columns padded, for a chat window.</summary>
    public string ToText()
    {
        var text = new StringBuilder();
        text.AppendLine(QuickReports.Header(this));
        if (Empty) { text.AppendLine(L.T("QuickNothing")); return text.ToString(); }
        text.AppendLine(QuickReports.Totals(this));

        foreach (var table in Tables)
        {
            text.AppendLine();
            text.AppendLine(table.Caption);
            var all = new List<string[]> { table.Columns };
            all.AddRange(table.Rows);
            var widths = Enumerable.Range(0, table.Columns.Length)
                .Select(c => all.Max(r => c < r.Length ? r[c].Length : 0)).ToArray();
            foreach (var row in all)
            {
                var cells = row.Select((cell, c) => c == 0 ? cell.PadRight(widths[c]) : cell.PadLeft(widths[c]));
                text.AppendLine("  " + string.Join("   ", cells).TrimEnd());
            }
            if (table.More > 0) text.AppendLine("  " + L.T("QuickMore", table.More));
        }
        return text.ToString();
    }
}

/// <summary>
/// Turns the lines of a report into the answers a pilot asks after a fight:
/// totals by target, by attacker, by weapon, by who repaired whom. Pure - the
/// report's index in, a summary out - so every number is pinned by a test.
/// </summary>
public static class QuickReports
{
    /// <summary>A gap this long between combat lines ends a fight.</summary>
    public static readonly TimeSpan FightGap = TimeSpan.FromMinutes(5);

    /// <summary>How many rows a table shows; the rest are counted.</summary>
    public const int MostRows = 15;

    private static readonly HashSet<RecordKind> CombatKinds = new()
    {
        RecordKind.DamageIn, RecordKind.DamageOut, RecordKind.MissIn, RecordKind.MissOut,
        RecordKind.TackleOnUs, RecordKind.TackleByUs,
        RecordKind.RemoteRepairReceived, RecordKind.RemoteRepairGiven,
        RecordKind.CapDrainedFromUs, RecordKind.CapDrainedByUs,
        RecordKind.CapTransferReceived, RecordKind.CapTransferGiven,
        RecordKind.Jammed, RecordKind.JamByUs, RecordKind.TargetLocksBroken,
    };

    private readonly record struct Line(long Ticks, RecordKind Kind, string Pilot, string Actor, string Subject, int Amount);

    private static List<Line> Lines(LogIndex index, IReadOnlyCollection<string>? pilots)
    {
        var only = pilots is { Count: > 0 } ? new HashSet<string>(pilots, StringComparer.OrdinalIgnoreCase) : null;
        var lines = new List<Line>();
        for (var i = 0; i < index.Count; i++)
        {
            var r = index.Records[i];
            if (!CombatKinds.Contains(r.Kind)) continue;
            var who = index.NameOf(r.CharacterId);
            if (only is not null && !only.Contains(who)) continue;
            lines.Add(new Line(r.Ticks, r.Kind, who, index.NameOf(r.ActorId), index.NameOf(r.SubjectId), r.Amount));
        }
        lines.Sort((a, b) => a.Ticks.CompareTo(b.Ticks));
        return lines;
    }

    /// <summary>
    /// The last fight in these lines: walking back from the last combat line,
    /// as far as the lines keep coming no more than <see cref="FightGap"/> apart.
    /// Null when there is no combat at all.
    /// </summary>
    public static (DateTime From, DateTime To)? LastFight(LogIndex index, string? pilot) =>
        LastFight(index, pilot is null ? null : new[] { pilot });

    /// <summary>The same, over several pilots at once - none for everyone.</summary>
    public static (DateTime From, DateTime To)? LastFight(LogIndex index, IReadOnlyCollection<string>? pilots)
    {
        var lines = Lines(index, pilots);
        return LastFight(lines.Select(l => l.Ticks).ToList());
    }

    internal static (DateTime From, DateTime To)? LastFight(IReadOnlyList<long> ticks)
    {
        if (ticks.Count == 0) return null;
        var end = ticks[^1];
        var start = end;
        for (var i = ticks.Count - 2; i >= 0; i--)
        {
            if (start - ticks[i] > FightGap.Ticks) break;
            start = ticks[i];
        }
        return (new DateTime(start, DateTimeKind.Utc), new DateTime(end, DateTimeKind.Utc).AddSeconds(1));
    }

    /// <summary>The summary of one quick report over these lines, within an optional window.</summary>
    public static QuickSummary Build(LogIndex index, QuickReport kind, string? pilot, (DateTime From, DateTime To)? window = null) =>
        Build(index, kind, pilot is null ? null : new[] { pilot }, window);

    /// <summary>The same, over several pilots at once - none for everyone. A table by pilot is added whenever there is more than one.</summary>
    public static QuickSummary Build(LogIndex index, QuickReport kind, IReadOnlyCollection<string>? pilots, (DateTime From, DateTime To)? window = null)
    {
        var all = Lines(index, pilots);
        if (window is { } w) all = all.Where(l => l.Ticks >= w.From.Ticks && l.Ticks < w.To.Ticks).ToList();

        var one = pilots is { Count: 1 };
        var who = pilots switch
        {
            null or { Count: 0 } => L.T("QuickAllPilots"),
            { Count: 1 }         => pilots.First(),
            _                    => string.Join(", ", pilots),
        };
        var tables = new List<QuickTable>();
        var unit = L.T("QuickUnitHp");
        List<Line> counted;

        switch (kind)
        {
            case QuickReport.DamageOut:
                counted = all.Where(l => l.Kind == RecordKind.DamageOut).ToList();
                if (!one) tables.Add(Sum(counted, l => l.Pilot, "QuickByPilot", "QuickColPilot", "QuickColDamage", "QuickColHits"));
                tables.Add(Sum(counted, l => Name(l.Actor), "QuickByTarget", "QuickColTarget", "QuickColDamage", "QuickColHits"));
                tables.Add(Sum(counted, l => l.Subject, "QuickByWeapon", "QuickColWeapon", "QuickColDamage", "QuickColHits"));
                break;

            case QuickReport.DamageIn:
                counted = all.Where(l => l.Kind == RecordKind.DamageIn).ToList();
                tables.Add(Split(counted));
                tables.Add(Sum(counted, l => Name(l.Actor), "QuickByAttacker", "QuickColAttacker", "QuickColDamage", "QuickColHits"));
                tables.Add(Sum(counted, l => l.Subject, "QuickByWeapon", "QuickColWeapon", "QuickColDamage", "QuickColHits"));
                if (!one) tables.Add(Sum(counted, l => l.Pilot, "QuickByPilot", "QuickColPilot", "QuickColDamage", "QuickColHits"));
                break;

            case QuickReport.RepairIn:
                counted = all.Where(l => l.Kind == RecordKind.RemoteRepairReceived).ToList();
                tables.Add(Sum(counted, l => Name(l.Actor), "QuickByRepper", "QuickColRepper", "QuickColRepair", "QuickColCycles"));
                tables.Add(Sum(counted, l => l.Subject, "QuickByModule", "QuickColModule", "QuickColRepair", "QuickColCycles"));
                if (!one) tables.Add(Sum(counted, l => l.Pilot, "QuickByPilot", "QuickColPilot", "QuickColRepair", "QuickColCycles"));
                break;

            case QuickReport.RepairOut:
                counted = all.Where(l => l.Kind == RecordKind.RemoteRepairGiven).ToList();
                tables.Add(Sum(counted, l => Name(l.Actor), "QuickByRepaired", "QuickColRepaired", "QuickColRepair", "QuickColCycles"));
                tables.Add(Sum(counted, l => l.Subject, "QuickByModule", "QuickColModule", "QuickColRepair", "QuickColCycles"));
                if (!one) tables.Add(Sum(counted, l => l.Pilot, "QuickByPilot", "QuickColPilot", "QuickColRepair", "QuickColCycles"));
                break;

            case QuickReport.Capacitor:
                unit = L.T("QuickUnitGj");
                counted = all.Where(l => l.Kind == RecordKind.CapDrainedFromUs).ToList();
                tables.Add(Sum(counted, l => Name(l.Actor), "QuickNeutOnMe", "QuickColAttacker", "QuickColGj", "QuickColTimes"));
                tables.Add(Sum(all.Where(l => l.Kind == RecordKind.CapTransferReceived).ToList(), l => Name(l.Actor), "QuickCapIn", "QuickColFrom", "QuickColGj", "QuickColCycles"));
                tables.Add(Sum(all.Where(l => l.Kind == RecordKind.CapTransferGiven).ToList(), l => Name(l.Actor), "QuickCapOut", "QuickColTo", "QuickColGj", "QuickColCycles"));
                tables.RemoveAll(t => t.Rows.Count == 0);
                if (counted.Count == 0)
                    counted = all.Where(l => l.Kind is RecordKind.CapTransferReceived or RecordKind.CapTransferGiven).ToList();
                break;

            case QuickReport.Ewar:
                unit = L.T("QuickUnitTimes");
                counted = all.Where(l => l.Kind is RecordKind.TackleOnUs or RecordKind.Jammed or RecordKind.TargetLocksBroken).ToList();
                tables.Add(Ewar(counted));
                break;

            default:
                return Fight(all, who, window);
        }

        return Summary(kind, who, all, counted, unit, tables, window);
    }

    private static QuickSummary Summary(QuickReport kind, string who, List<Line> all, List<Line> counted, string unit,
                                        List<QuickTable> tables, (DateTime From, DateTime To)? window)
    {
        var total = kind == QuickReport.Ewar ? counted.Count : counted.Sum(l => (long)l.Amount);
        // Within a fight, the fight's own ends: every report of one fight then
        // spans the same minutes, and their rates can be set side by side.
        var (from, to) = window ?? Span(counted.Count > 0 ? counted : all, null);
        var seconds = Math.Max(1, (to - from).TotalSeconds);
        var peak = kind == QuickReport.Ewar ? 0 : counted.GroupBy(l => l.Ticks / TimeSpan.TicksPerSecond).Select(g => g.Sum(l => (long)l.Amount)).DefaultIfEmpty(0).Max();
        return new QuickSummary(kind, who, from, to, total, unit, kind == QuickReport.Ewar ? 0 : total / seconds, peak, tables, counted.Count);
    }

    private static (DateTime, DateTime) Span(List<Line> lines, (DateTime From, DateTime To)? window)
    {
        if (lines.Count == 0) return window ?? (DateTime.MinValue, DateTime.MinValue);
        return (new DateTime(lines[0].Ticks, DateTimeKind.Utc), new DateTime(lines[^1].Ticks, DateTimeKind.Utc).AddSeconds(1));
    }

    /// <summary>A table of totals by one key: the amount, its share, how many lines, the biggest one.</summary>
    private static QuickTable Sum(List<Line> lines, Func<Line, string> key, string caption, string keyColumn, string amountColumn, string countColumn)
    {
        var total = Math.Max(1, lines.Sum(l => (long)l.Amount));
        var groups = lines.GroupBy(l => key(l).Length > 0 ? key(l) : "?")
            .Select(g => (Key: g.Key, Sum: g.Sum(l => (long)l.Amount), Count: g.Count(), Max: g.Max(l => l.Amount)))
            .OrderByDescending(g => g.Sum).ToList();

        var rows = groups.Take(MostRows).Select(g => new[]
        {
            g.Key, N(g.Sum), Percent(g.Sum, total), N(g.Count), N(g.Max),
        }).ToList();

        return new QuickTable(L.T(caption),
            new[] { L.T(keyColumn), L.T(amountColumn), L.T("QuickColShare"), L.T(countColumn), L.T("QuickColMax") },
            rows, Math.Max(0, groups.Count - MostRows));
    }

    /// <summary>Damage coming in, capsuleers against rats.</summary>
    private static QuickTable Split(List<Line> lines)
    {
        var total = Math.Max(1, lines.Sum(l => (long)l.Amount));
        var pvp = lines.Where(l => IsPlayer(l.Actor)).ToList();
        var pve = lines.Where(l => !IsPlayer(l.Actor)).ToList();
        string[] Row(string key, List<Line> part) => new[] { L.T(key), N(part.Sum(l => (long)l.Amount)), Percent(part.Sum(l => (long)l.Amount), total), N(part.Count), N(part.Select(l => l.Amount).DefaultIfEmpty(0).Max()) };
        return new QuickTable(L.T("QuickPvpPve"),
            new[] { "", L.T("QuickColDamage"), L.T("QuickColShare"), L.T("QuickColHits"), L.T("QuickColMax") },
            new List<string[]> { Row("QuickFromPlayers", pvp), Row("QuickFromNpcs", pve) });
    }

    /// <summary>Scrams, points, jams and broken locks on us: who, what, how often, when first and last.</summary>
    private static QuickTable Ewar(List<Line> lines)
    {
        string What(Line l) => l.Kind switch
        {
            RecordKind.Jammed => L.T("KindJammed"),
            RecordKind.TargetLocksBroken => L.T("KindTargetLocksBroken"),
            _ => l.Subject.Contains("Disruptor", StringComparison.OrdinalIgnoreCase) ? L.T("KindTacklePoint") : L.T("KindTackleScram"),
        };

        var groups = lines.GroupBy(l => (Who: Name(l.Actor), What: What(l)))
            .Select(g => (g.Key, Count: g.Count(), First: g.Min(l => l.Ticks), Last: g.Max(l => l.Ticks)))
            .OrderByDescending(g => g.Count).ToList();

        var rows = groups.Take(MostRows).Select(g => new[]
        {
            g.Key.Who, g.Key.What, N(g.Count), Time(g.First), Time(g.Last),
        }).ToList();

        return new QuickTable(L.T("QuickEwar"),
            new[] { L.T("QuickColAttacker"), L.T("QuickColWhat"), L.T("QuickColTimes"), L.T("QuickColFirst"), L.T("QuickColLast") },
            rows, Math.Max(0, groups.Count - MostRows));
    }

    /// <summary>The whole fight on one card: every flow's total and rate, and the top of each.</summary>
    private static QuickSummary Fight(List<Line> all, string who, (DateTime From, DateTime To)? window)
    {
        var (from, to) = window ?? Span(all, null);
        var seconds = Math.Max(1, (to - from).TotalSeconds);

        long Of(RecordKind k) => all.Where(l => l.Kind == k).Sum(l => (long)l.Amount);
        var damageIn = all.Where(l => l.Kind == RecordKind.DamageIn).ToList();
        var pvp = damageIn.Where(l => IsPlayer(l.Actor)).Sum(l => (long)l.Amount);

        string Rate(double perSecond) => perSecond < 10
            ? perSecond.ToString("0.0", CultureInfo.CurrentCulture)
            : N((long)Math.Round(perSecond));
        string[] Flow(string key, long sum, string unit) => new[] { L.T(key), N(sum) + " " + unit, Rate(sum / seconds) + " /" + L.T("QuickUnitSecond") };
        var hp = L.T("QuickUnitHp");
        var gj = L.T("QuickUnitGj");
        var totals = new List<string[]>
        {
            Flow("QuickFlowDamageOut", Of(RecordKind.DamageOut), hp),
            Flow("QuickFlowDamageIn", damageIn.Sum(l => (long)l.Amount), hp),
            Flow("QuickFlowDamageInPvp", pvp, hp),
            Flow("QuickFlowRepairIn", Of(RecordKind.RemoteRepairReceived), hp),
            Flow("QuickFlowRepairOut", Of(RecordKind.RemoteRepairGiven), hp),
            Flow("QuickFlowNeutIn", Of(RecordKind.CapDrainedFromUs), gj),
            Flow("QuickFlowCapIn", Of(RecordKind.CapTransferReceived), gj),
        };
        totals.RemoveAll(r => r[1].StartsWith("0 ", StringComparison.Ordinal));

        var tables = new List<QuickTable>
        {
            new(L.T("QuickTotals"), new[] { "", L.T("QuickColTotal"), L.T("QuickColRate") }, totals),
        };

        QuickTable Top(RecordKind kind, string caption, string column, string amount)
        {
            var table = Sum(all.Where(l => l.Kind == kind).ToList(), l => Name(l.Actor), caption, column, amount, "QuickColHits");
            return table with { Rows = table.Rows.Take(5).ToList(), More = Math.Max(0, table.Rows.Count - 5) + table.More };
        }

        tables.Add(Top(RecordKind.DamageOut, "QuickTopTargets", "QuickColTarget", "QuickColDamage"));
        tables.Add(Top(RecordKind.DamageIn, "QuickTopAttackers", "QuickColAttacker", "QuickColDamage"));
        tables.Add(Top(RecordKind.RemoteRepairReceived, "QuickTopReppers", "QuickColRepper", "QuickColRepair"));
        tables.RemoveAll(t => t.Rows.Count == 0);

        var total = Of(RecordKind.DamageOut);
        var peak = all.Where(l => l.Kind == RecordKind.DamageOut).GroupBy(l => l.Ticks / TimeSpan.TicksPerSecond)
            .Select(g => g.Sum(l => (long)l.Amount)).DefaultIfEmpty(0).Max();
        return new QuickSummary(QuickReport.Fight, who, from, to, total, hp, total / seconds, peak, tables, all.Count, damageIn.Sum(l => (long)l.Amount));
    }

    // ---- words -------------------------------------------------------------

    public static string Header(QuickSummary s)
    {
        var length = s.To - s.From;
        return L.T("QuickHeader", L.T("Quick" + s.Kind), s.Pilot,
            s.From.ToString("dd.MM HH:mm:ss", CultureInfo.InvariantCulture), s.To.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
            Duration(length));
    }

    /// <summary>
    /// The total alone with its unit, for a card: "426 590 HP", "12 раз". A
    /// fight has no one total, so its card has both ways of the damage: a pilot
    /// who only took fire used to read "0 HP" there.
    /// </summary>
    public static string Amount(QuickSummary s) => s.Kind switch
    {
        QuickReport.Ewar  => N(s.Total) + " " + L.T("QuickUnitTimes"),
        QuickReport.Fight => $"↑ {N(s.Total)}  ↓ {N(s.Taken)} {s.Unit}",
        _                 => N(s.Total) + " " + s.Unit,
    };

    public static string Totals(QuickSummary s) => s.Kind switch
    {
        QuickReport.Ewar  => L.T("QuickTotalTimes", N(s.Total)),
        QuickReport.Fight => L.T("QuickFightTotal", N(s.Total), N(s.Taken), s.Unit),
        _                 => L.T("QuickTotal", N(s.Total), s.Unit, N((long)Math.Round(s.PerSecond)), N(s.PeakSecond)),
    };

    public static string Duration(TimeSpan t) =>
        t.TotalHours >= 1 ? L.T("QuickHoursMinutes", (int)t.TotalHours, t.Minutes)
        : L.T("QuickMinutesSeconds", t.Minutes, t.Seconds);

    private static string Time(long ticks) => new DateTime(ticks, DateTimeKind.Utc).ToString("HH:mm:ss", CultureInfo.InvariantCulture);

    private static string N(long value) => value.ToString("N0", CultureInfo.CurrentCulture).Replace(' ', ' ');

    private static string Percent(long part, long total) => (part * 100.0 / total).ToString("0.0", CultureInfo.CurrentCulture) + "%";

    /// <summary>"fake pilot 34[FAKE1](Legion)" as a reader would write it: "fake pilot 34 [FAKE1] (Legion)".</summary>
    internal static string Name(string actor) =>
        actor.Replace("[", " [").Replace("](", "] (").Replace("  ", " ").Trim();

    /// <summary>A capsuleer is named with a corporation ticker in brackets; a rat is a bare name.</summary>
    internal static bool IsPlayer(string actor) => actor.Contains('[') && actor.Contains(']');
}
