using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using OctoPreview.Diagnostics;
using OctoPreview.Localization;
using OctoPreview.Logs.Sessions;

namespace OctoPreview.Controls;

/// <summary>
/// The pilots read together (owner, 28.12): the PvE sessions that ran at the
/// same time as one report with the pilots by role; the same roles in a
/// fight; and what the PvE brought by day - the bounty and the sites - on a
/// page of its own above the sessions.
/// </summary>
public sealed partial class LogsPanel
{
    /// <summary>The key of the earnings row among the picked ones.</summary>
    private const string EarnKey = "isk";

    /// <summary>Which days the earnings page sums: 0 today, 1 yesterday, 2 the whole period read.</summary>
    private int _earnSpan;

    // ---- the list ---------------------------------------------------------------------

    /// <summary>
    /// The PvE list in the order it is shown: newest first, and where pilots
    /// worked at the same time - all of them as one row, then each of them.
    /// The day is the group's, so a group over midnight stays under one caption.
    /// </summary>
    private IEnumerable<(DateTime Day, Session Session)> PveOrder()
    {
        bool In(Session s, Session fleet) => s.From >= fleet.From && s.To <= fleet.To;

        var groups = new List<(DateTime From, Session? Fleet, List<Session> Members)>();
        foreach (var fleet in _fleets)
            groups.Add((fleet.From, fleet, _pve.Where(s => In(s, fleet)).OrderByDescending(s => s.From).ToList()));
        foreach (var single in _pve.Where(s => !_fleets.Any(f => In(s, f))))
            groups.Add((single.From, null, new List<Session> { single }));

        foreach (var (from, fleet, members) in groups.OrderByDescending(g => g.From))
        {
            if (fleet is not null) yield return (from.Date, fleet);
            foreach (var member in members) yield return (from.Date, member);
        }
    }

    private Ui.ListRow FleetRow(Session fleet)
    {
        var sub = string.Join(" · ", new[] { L.T("LogsPilotsCount", fleet.Pilots.Count), WorkWord(fleet.Work), Ui.Length(fleet.Length) }.Where(s => s.Length > 0));
        var row = Ui.ListItem(L.T("LogsAllPilots"), () => Pick(fleet), Ui.Accent, meta: fleet.From.ToString("HH:mm"), sub: sub);
        AutomationProperties.SetAutomationId(row.Root, "logs.fleet");
        return row;
    }

    private Ui.ListRow EarningsRowItem()
    {
        var today = _earnings.Of(Clock());
        var sub = today.Bounty > 0 ? L.T("EarnRowToday", Ui.Length(today.InCombat), Ui.Short(today.Bounty))
            : today.Sites > 0 ? L.T("EarnRowTime", Ui.Length(today.InCombat))
            : L.T("EarnRowNone");
        var icon = Ui.Glyph("\uE9D2", 14, Ui.Sub);
        icon.Width = 26;
        icon.TextAlignment = TextAlignment.Center;
        icon.VerticalAlignment = VerticalAlignment.Center;
        icon.Margin = new Thickness(0, 0, Ui.Gap2, 0);
        var row = Ui.IconItem(L.T("EarnTitle"), PickEarnings, icon, sub);
        AutomationProperties.SetAutomationId(row.Root, "logs.earnings");
        return row;
    }

    private void PickEarnings()
    {
        _picked[Mode.Pve] = EarnKey;
        DevLog.Note("logs", "earnings are open");
        PaintPicks();
        ShowEarnings();
    }

    // ---- the PvE of the days: its time and its bounty ----------------------------------

    private void ShowEarnings(bool top = true)
    {
        var now = Clock();
        var span = _earnSpan switch
        {
            0 => _earnings.Of(now),
            1 => _earnings.Of(now.AddDays(-1)),
            _ => _earnings.Of(now.AddDays(-_days), now),
        };

        // ---- head ----
        var name = new TextBlock
        {
            Text = L.T("EarnTitle"),
            Foreground = Brushes.White,
            FontSize = Ui.TitleSize,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        AutomationProperties.SetAutomationId(name, "logs.title");
        var facts = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
        facts.Children.Add(Fact(L.T("EarnFromLogs", _days)));
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(name);
        words.Children.Add(facts);
        var icon = Ui.Tile("\uE9D2", Ui.Accent);
        icon.Margin = new Thickness(0, 0, 14, 0);
        var head = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(icon, Dock.Left);
        head.Children.Add(icon);
        head.Children.Add(words);
        _inspectorHead.Child = head;

        // ---- the totals of the picked days ----
        _blocks.Children.Clear();
        var body = new StackPanel();
        var (plate, picks) = Ui.Segments("logs.earn.span",
            (L.T("LogsToday"), _earnSpan == 0), (L.T("LogsYesterday"), _earnSpan == 1), (L.T("EarnDays", _days), _earnSpan == 2));
        var ids = new[] { "logs.earn.today", "logs.earn.yesterday", "logs.earn.all" };
        for (var i = 0; i < picks.Count; i++)
        {
            var pick = i;
            AutomationProperties.SetAutomationId(picks[i], ids[i]);
            picks[i].Checked += (_, _) =>
            {
                if (_earnSpan == pick) return;
                _earnSpan = pick;
                DevLog.Note("logs", $"earnings span: {pick}");
                ShowEarnings(top: false);
            };
        }
        plate.HorizontalAlignment = HorizontalAlignment.Left;
        plate.Margin = new Thickness(0, 0, 0, Ui.Gap3);
        body.Children.Add(plate);

        // The time first: it is the number read straight off the shots. The bounty
        // is what the log says of it, and is called bounty.
        var tiles = new List<UIElement>
        {
            Ui.Stat(L.T("EarnPveTime"), Ui.Length(span.InCombat),
                    note: span.Sites > 0 ? L.T("EarnSites", span.Sites) : null, ink: span.Sites > 0 ? Ui.Accent : null),
            Ui.Stat(L.T("LogsStatBounty"), Ui.Short(span.Bounty), "ISK",
                    note: span.PerHour > 0 ? L.T("EarnPerHour", Ui.Short(span.PerHour)) : null, ink: span.Bounty > 0 ? Ui.Live : null),
        };
        if (span.MinedCubic > 0)
            tiles.Add(Ui.Stat(L.T("LogsStatMined"), Ui.Short(span.MinedCubic), L.T("UnitCubic"), ink: Ui.Ore));
        body.Children.Add(Ui.Stats(tiles.ToArray()));
        body.Children.Add(Ui.Hint(L.T("EarnHintSites"), Ui.Gap2));
        body.Children.Add(Ui.Hint(L.T("EarnHintBounty"), Ui.Gap1));
        _blocks.Children.Add(Wide(Ui.PaneBlock(L.T("LogsTotals"), body, id: "logs.earn.totals")));

        // ---- by day, by pilot, by system ----
        var fought = _earnings.Days.Where(d => d.Sites > 0).ToList();
        if (fought.Count > 0)
            _blocks.Children.Add(Wide(Ui.PaneBlock(L.T("EarnTimeByDay"),
                Ui.Bars(fought.Select(d => (DayCaption(d.Day) + " · " + L.T("EarnSites", d.Sites), d.InCombat.TotalSeconds, Ui.Length(d.InCombat))), Ui.Accent, most: 7, restCaption: "LogsRest"),
                id: "logs.earn.time-days")));
        var paid = _earnings.Days.Where(d => d.Bounty > 0).ToList();
        if (paid.Count > 0)
            _blocks.Children.Add(Wide(Ui.PaneBlock(L.T("EarnByDay"),
                Ui.Bars(paid.Select(d => (DayCaption(d.Day), (double)d.Bounty, Ui.Short(d.Bounty))), Ui.Live, most: 7, restCaption: "LogsRest"),
                id: "logs.earn.days")));
        if (span.TimeByPilot.Count > 0)
            _blocks.Children.Add(Ui.PaneBlock(L.T("EarnTimeByPilot"),
                Ui.Bars(span.TimeByPilot.OrderByDescending(p => p.Value).Select(p => (p.Key, (double)p.Value, Ui.Length(TimeSpan.FromTicks(p.Value)))), Ui.Accent, most: 8, restCaption: "LogsRest"),
                id: "logs.earn.time-pilots"));
        if (span.ByPilot.Count > 0)
            _blocks.Children.Add(Ui.PaneBlock(L.T("EarnByPilot"),
                Ui.Bars(span.ByPilot.OrderByDescending(p => p.Value).Select(p => (p.Key, (double)p.Value, Ui.Short(p.Value))), Ui.Live, most: 8, restCaption: "LogsRest"),
                id: "logs.earn.pilots"));
        if (span.BySystem.Count > 0)
            _blocks.Children.Add(Ui.PaneBlock(L.T("EarnBySystem"),
                Ui.Bars(span.BySystem.OrderByDescending(p => p.Value).Select(p => (p.Key, (double)p.Value, Ui.Short(p.Value))), Ui.Live, most: 8, restCaption: "LogsRest"),
                id: "logs.earn.systems"));

        _inspectorFoot.Content = null;
        if (top) _inspectorScroll?.ScrollToVerticalOffset(0);
    }

    // ---- the sessions together --------------------------------------------------------

    private IEnumerable<UIElement> FleetBlocks(SessionReport r)
    {
        var mining = r.MinedUnits > 0;
        var combat = r.DamageOut + r.DamageIn > 0;

        var tiles = new List<UIElement> { Ui.Stat(L.T("LogsPilots").ToLower(), r.Pilots.Count.ToString(), note: RolesLine(r)) };
        if (combat)
        {
            tiles.Add(Ui.Stat(L.T("LogsStatOut"), Ui.Short(r.DamageOut), note: L.T("LogsStatDps", Ui.Whole(r.DpsInCombat)), ink: Ui.Accent));
            tiles.Add(Ui.Stat(L.T("LogsStatIn"), Ui.Short(r.DamageIn),
                note: r.PeakIn > 0 ? L.T("LogsStatPeak", Ui.Whole(r.PeakIn), r.PeakInAt.ToString("HH:mm:ss")) : null, ink: Ui.Incoming));
            if (r.RepairOut > 0) tiles.Add(Ui.Stat(L.T("LogsStatRepOut"), Ui.Short(r.RepairOut), ink: Ui.Live));
            tiles.Add(Ui.Stat(L.T("LogsStatSites"), r.Sites.Count.ToString(), note: L.T("LogsStatInCombat", Ui.Length(r.InCombat))));
        }
        if (r.Bounty > 0)
            tiles.Add(Ui.Stat(L.T("LogsStatBounty"), Ui.Short(r.Bounty), "ISK",
                note: r.InCombat.TotalMinutes >= 1 ? L.T("EarnPerHour", Ui.Short(r.Bounty / r.InCombat.TotalHours)) : null, ink: Ui.Live));
        if (mining)
            tiles.Add(Ui.Stat(L.T("LogsStatMined"), Ui.Short(r.MinedCubic), L.T("UnitCubic"),
                note: r.UnknownVolume ? L.T("LogsStatSomeUnknown") : L.T("LogsStatUnits", Ui.Whole(r.MinedUnits)), ink: Ui.Ore));
        if (r.TacklesOnUs > 0) tiles.Add(Ui.Stat(L.T("LogsStatTackled"), r.TacklesOnUs.ToString(), ink: Ui.Hold));
        if (r.CapDrainedFromUs > 0) tiles.Add(Ui.Stat(L.T("LogsStatNeuted"), Ui.Short(r.CapDrainedFromUs), L.T("AlertGj"), ink: Ui.Neut));
        if (r.JamsOnUs > 0) tiles.Add(Ui.Stat(L.T("LogsStatJammed"), r.JamsOnUs.ToString(), ink: Ui.Jam));
        yield return Wide(Ui.PaneBlock(L.T("LogsTotals"), Ui.Stats(tiles.ToArray()), id: "logs.totals"));

        yield return Wide(Ui.PaneBlock(L.T("LogsOverTime"), Chart(r, mining && !combat), id: "logs.chart"));

        foreach (var block in RoleBlocks(r)) yield return block;

        if (r.Pilots.Count(p => p.Bounty > 0) > 1)
            yield return Ui.PaneBlock(L.T("EarnByPilot"),
                Ui.Bars(r.Pilots.Where(p => p.Bounty > 0).OrderByDescending(p => p.Bounty).Select(p => (p.Name, (double)p.Bounty, Ui.Short(p.Bounty))), Ui.Live, most: 8, restCaption: "LogsRest"),
                id: "logs.bounty");
        if (r.Targets.Count > 0)
            yield return Ui.PaneBlock(L.T("LogsTargets"), Shares(r.Targets, Ui.Accent), id: "logs.targets");
        if (r.Attackers.Count > 0)
            yield return Ui.PaneBlock(L.T("LogsAttackers"), Shares(r.Attackers, Ui.Incoming), id: "logs.attackers");
        if (r.Repairers.Count > 0)
            yield return Ui.PaneBlock(L.T("LogsRepairers"), Shares(r.Repairers, Ui.Live), id: "logs.repairers");
        if (r.Weapons.Count > 0)
            yield return Wide(Ui.PaneBlock(L.T("LogsWeapons"), Weapons(r), id: "logs.weapons"));
        if (r.Ores.Count > 0)
            yield return Ui.PaneBlock(L.T("LogsOres"), Ores(r), id: "logs.ores");
    }

    // ---- the pilots by role -----------------------------------------------------------

    private static readonly PilotRole[] RoleOrder =
        { PilotRole.Damage, PilotRole.Logistics, PilotRole.Support, PilotRole.Mining, PilotRole.Salvage, PilotRole.Other };

    private static string RoleName(PilotRole role) => L.T(role switch
    {
        PilotRole.Damage => "RoleDamage",
        PilotRole.Logistics => "RoleLogistics",
        PilotRole.Support => "RoleSupport",
        PilotRole.Mining => "RoleMining",
        PilotRole.Salvage => "RoleSalvage",
        _ => "RoleOther",
    });

    /// <summary>"damage 4 · logistics 2": the roles of a report in one line.</summary>
    internal static string RolesLine(SessionReport r) =>
        string.Join(" · ", RoleOrder
            .Select(role => (Role: role, Count: r.Pilots.Count(p => p.Role == role)))
            .Where(x => x.Count > 0)
            .Select(x => RoleName(x.Role).ToLower() + " " + x.Count));

    /// <summary>
    /// A block for each role that is there, each with the columns that role is
    /// judged by: the damage dealers by damage, share, hits and silence; the
    /// logi by what they gave; the support by what they held, drained and jammed.
    /// </summary>
    private IEnumerable<UIElement> RoleBlocks(SessionReport r)
    {
        var dash = new Ui.Cell("—", Ui.Faint);
        Ui.Cell Num(long value) => value > 0 ? new Ui.Cell(Ui.Whole(value)) : dash;
        Ui.Cell Count(int value) => value > 0 ? new Ui.Cell(value.ToString()) : dash;
        Ui.Cell Who(PilotRow p, string? under = null) => new(p.Name, Picture: Ui.NameWithFace(p.Name, under, _faces));

        // What a damage dealer did beside shooting stands under his name.
        string? Extras(PilotRow p)
        {
            var parts = new[]
            {
                p.Tackles > 0 ? L.T("KillTackle") + " ×" + p.Tackles : "",
                p.NeutOut > 0 ? L.T("KillNeut") + " " + Ui.Short(p.NeutOut) + " " + L.T("AlertGj") : "",
                p.Jams > 0 ? L.T("KillJam") + " ×" + p.Jams : "",
                p.RepairOut > 0 ? L.T("LogsColRepOut") + " " + Ui.Short(p.RepairOut) : "",
            }.Where(s => s.Length > 0).ToList();
            return parts.Count > 0 ? string.Join(" · ", parts) : null;
        }

        foreach (var role in RoleOrder)
        {
            var pilots = r.Pilots.Where(p => p.Role == role).ToList();
            if (pilots.Count == 0) continue;
            var title = RoleName(role) + " · " + pilots.Count;
            var id = "logs.role." + role.ToString().ToLowerInvariant();

            switch (role)
            {
                case PilotRole.Damage:
                    yield return Wide(Ui.PaneBlock(title, Ui.Table(
                        new[]
                        {
                            new Ui.Column(L.T("LogsColPilot"), Number: false), new(L.T("LogsColOut")), new(L.T("LogsColShare")),
                            new(L.T("LogsColLanding")), new(L.T("LogsColIn")), new(L.T("LogsColQuiet")),
                        },
                        pilots.Select(p => new[]
                        {
                            Who(p, Extras(p)),
                            Num(p.DamageOut),
                            r.DamageOut > 0 ? new Ui.Cell($"{100.0 * p.DamageOut / r.DamageOut:0}%") : dash,
                            p.Shots > 0 ? new Ui.Cell($"{100.0 * (p.Shots - p.Misses) / p.Shots:0}%") : dash,
                            Num(p.DamageIn),
                            p.Quiet > TimeSpan.Zero ? new Ui.Cell(Ui.Clock(p.Quiet), Ui.Ailing) : dash,
                        })), id: id));
                    break;

                case PilotRole.Logistics:
                    yield return Ui.PaneBlock(title, Ui.Table(
                        new[] { new Ui.Column(L.T("LogsColPilot"), Number: false), new(L.T("LogsColRepOut")), new(L.T("LogsColCapOut")), new(L.T("LogsColIn")) },
                        pilots.OrderByDescending(p => p.RepairOut + p.CapOut)
                              .Select(p => new[] { Who(p), Num(p.RepairOut), Num(p.CapOut), Num(p.DamageIn) })), id: id);
                    break;

                case PilotRole.Support:
                    yield return Ui.PaneBlock(title, Ui.Table(
                        new[] { new Ui.Column(L.T("LogsColPilot"), Number: false), new(L.T("KillTackle")), new(L.T("LogsColNeut")), new(L.T("KillJam")) },
                        pilots.Select(p => new[] { Who(p), Count(p.Tackles), Num(p.NeutOut), Count(p.Jams) })), id: id);
                    break;

                case PilotRole.Mining:
                    yield return Ui.PaneBlock(title, Ui.Table(
                        new[] { new Ui.Column(L.T("LogsColPilot"), Number: false), new(L.T("LogsColUnits")), new(L.T("UnitCubic")) },
                        pilots.OrderByDescending(p => p.MinedCubic)
                              .Select(p => new[] { Who(p), Num(p.MinedUnits), p.MinedCubic > 0 ? new Ui.Cell(Ui.Whole(p.MinedCubic)) : dash })), id: id);
                    break;

                case PilotRole.Salvage:
                    yield return Ui.PaneBlock(title, Ui.Table(
                        new[] { new Ui.Column(L.T("LogsColPilot"), Number: false), new(L.T("LogsColSalvaged")) },
                        pilots.OrderByDescending(p => p.Salvaged).Select(p => new[] { Who(p), Count(p.Salvaged) })), id: id);
                    break;

                default:
                    yield return Ui.PaneBlock(title, Ui.Table(
                        new[] { new Ui.Column(L.T("LogsColPilot"), Number: false), new(L.T("LogsColIn")), new(L.T("LogsColRepIn")) },
                        pilots.Select(p => new[] { Who(p), Num(p.DamageIn), Num(p.RepairIn) })), id: id);
                    break;
            }
        }
    }

    /// <summary>The lanes under a session's or a fight's chart: what was done to us, then what we did.</summary>
    private static ReportLanes Lanes(SessionReport r) => new(new[]
    {
        new ReportLanes.Lane(L.T("LogsStatTackled"), r.TackledSeries, Ui.Hold),
        new ReportLanes.Lane(L.T("LogsStatNeuted"), r.NeutedSeries, Ui.Neut),
        new ReportLanes.Lane(L.T("LogsStatJammed"), r.JammedSeries, Ui.Jam),
        new ReportLanes.Lane(L.T("LogsStatTackles"), r.TackleSeries, Ui.Hold),
        new ReportLanes.Lane(L.T("LogsStatNeuts"), r.NeutSeries, Ui.Neut),
        new ReportLanes.Lane(L.T("LogsStatJams"), r.JamSeries, Ui.Jam),
    });
}
