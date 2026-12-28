using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using OctoPreview.Diagnostics;
using OctoPreview.Localization;
using OctoPreview.Logs.Sessions;

namespace OctoPreview.Controls;

/// <summary>
/// The right pane of the logs section: what one session or one fight came to.
/// A head with who, when and where; the totals as tiles; the numbers over
/// time; who was shot and who shot back; the weapons and the ore. The foot
/// joins a session with the next one, splits it again, and copies it as text.
/// </summary>
public sealed partial class LogsPanel
{
    private readonly Border _inspectorHead = new() { Padding = new Thickness(Ui.PaneInset, 16, Ui.PaneInset, 14) };
    private readonly ContentControl _inspectorFoot = new() { Focusable = false, IsTabStop = false };
    private readonly BlockColumns _blocks = new() { ColumnWidth = 420, MaxColumns = 2, Gap = Ui.Gap3 };
    private ScrollViewer? _inspectorScroll;

    private Border BuildInspector()
    {
        _blocks.Margin = new Thickness(Ui.PaneInset, 2, Ui.ScrollGutter, 12);
        _inspectorScroll = Ui.PaneScroll(_blocks);
        AutomationProperties.SetAutomationId(_inspectorScroll, "logs.inspector");
        return Ui.Pane(_inspectorHead, _inspectorScroll, _inspectorFoot);
    }

    private void ShowNothing(string text)
    {
        _inspectorHead.Child = Ui.Hint(text, 0);
        _blocks.Children.Clear();
        _inspectorFoot.Content = null;
    }

    private void ShowSession(Session session)
    {
        if (_index is null) return;
        var fight = session.Scope == Session.PvpScope;
        var together = session.Scope == Session.FleetScope;
        var report = SessionReport.Build(_index, session.From, session.To, fight ? null : session.Pilots,
                                         fight ? SessionFocus.Pvp : SessionFocus.Pve);
        if (fight || together)
            DevLog.Note("logs", $"{(fight ? "fight" : "sessions together")} {session.From:dd.MM HH:mm}: {report.Pilots.Count} pilot(s), roles {RolesLine(report)}, " +
                                $"tackled {report.TacklesOnUs}, neuted {report.CapDrainedFromUs}, jammed {report.JamsOnUs}, reps in {report.RepairIn}");

        _inspectorHead.Child = Head(session, fight);
        _blocks.Children.Clear();
        foreach (var block in fight ? FightBlocks(session, report) : together ? FleetBlocks(report) : SessionBlocks(session, report))
            _blocks.Children.Add(block);
        _inspectorFoot.Content = Foot(session, report, fight);
        _inspectorScroll?.ScrollToVerticalOffset(0);
    }

    // ---- head -----------------------------------------------------------------------

    private UIElement Head(Session session, bool fight)
    {
        FrameworkElement icon;
        string title;
        if (fight)
        {
            icon = Ui.Tile("", Ui.Loss);
            var where = Places(session);
            title = where.Length > 0 ? where : L.T("LogsFight");
        }
        else if (session.Scope == Session.FleetScope)
        {
            icon = Ui.Tile("\uE716", Ui.Accent);
            title = L.T("LogsAllPilots");
        }
        else
        {
            var (holder, picture, lamp) = Ui.PilotFace(session.Pilot, Ui.Sleeping, 44);
            lamp.Visibility = Visibility.Collapsed;
            void Put(ImageSource image) { picture.Fill = new ImageBrush(image) { Stretch = Stretch.UniformToFill }; picture.Visibility = Visibility.Visible; }
            if (_faces?.Want(session.Pilot, Put) is { } kept) Put(kept);
            icon = holder;
            title = session.Pilot;
        }

        var name = new TextBlock
        {
            Text = title,
            Foreground = Brushes.White,
            FontSize = Ui.TitleSize,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        AutomationProperties.SetAutomationId(name, "logs.title");

        var facts = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
        void Fact(string text, Brush? ink = null) => facts.Children.Add(new TextBlock
        {
            Text = text,
            Foreground = ink ?? Ui.Sub,
            FontSize = Ui.CaptionSize,
            Margin = new Thickness(0, 0, Ui.Gap3, 0),
            VerticalAlignment = VerticalAlignment.Center,
        });

        Fact(Span(session));
        Fact(Ui.Length(session.Length));
        if (fight) Fact(L.T("LogsFightLine", session.Pilots.Count, session.Enemies, "").TrimEnd(' ', '·'));
        else
        {
            if (session.Scope == Session.FleetScope) Fact(L.T("LogsPilotsCount", session.Pilots.Count));
            if (Places(session) is { Length: > 0 } where) Fact(where);
        }
        if (session.Joined)
        {
            var pill = Ui.Pill(L.T("LogsJoinedPill", session.Parts), Ui.PillKind.Live);
            pill.Margin = new Thickness(0, 0, Ui.Gap3, 0);
            facts.Children.Add(pill);
        }

        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(name);
        words.Children.Add(facts);

        icon.Margin = new Thickness(0, 0, 14, 0);
        var head = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(icon, Dock.Left);
        head.Children.Add(icon);
        head.Children.Add(words);
        return head;
    }

    // ---- a PvE session ----------------------------------------------------------------

    private IEnumerable<UIElement> SessionBlocks(Session session, SessionReport r)
    {
        var mining = session.Work != SessionWork.Combat;
        var combat = session.Work != SessionWork.Mining;

        var tiles = new List<Border>();
        if (combat)
        {
            tiles.Add(Ui.Stat(L.T("LogsStatOut"), Ui.Short(r.DamageOut), note: L.T("LogsStatDps", Ui.Whole(r.DpsInCombat)), ink: Ui.Accent));
            tiles.Add(Ui.Stat(L.T("LogsStatIn"), Ui.Short(r.DamageIn),
                note: r.PeakIn > 0 ? L.T("LogsStatPeak", Ui.Whole(r.PeakIn), r.PeakInAt.ToString("HH:mm:ss")) : null, ink: Ui.Incoming));
            if (r.RepairIn > 0) tiles.Add(Ui.Stat(L.T("LogsStatRepIn"), Ui.Short(r.RepairIn), ink: Ui.Live));
            tiles.Add(Ui.Stat(L.T("LogsStatSites"), r.Sites.Count.ToString(), note: L.T("LogsStatInCombat", Ui.Length(r.InCombat))));
            if (r.Bounty > 0) tiles.Add(Ui.Stat(L.T("LogsStatBounty"), Ui.Short(r.Bounty), "ISK"));
        }
        if (mining)
        {
            tiles.Add(Ui.Stat(L.T("LogsStatMined"), Ui.Short(r.MinedCubic), L.T("UnitCubic"),
                note: r.UnknownVolume ? L.T("LogsStatSomeUnknown") : L.T("LogsStatUnits", Ui.Whole(r.MinedUnits)), ink: Ui.Ore));
            if (r.HoldFull > 0) tiles.Add(Ui.Stat(L.T("LogsStatHoldFull"), r.HoldFull.ToString()));
            if (r.Depleted > 0) tiles.Add(Ui.Stat(L.T("LogsStatDepleted"), r.Depleted.ToString()));
        }
        yield return Wide(Ui.PaneBlock(L.T("LogsTotals"), Ui.Stats(tiles.ToArray()), id: "logs.totals"));

        yield return Wide(Ui.PaneBlock(L.T("LogsOverTime"), Chart(r, mining && !combat), id: "logs.chart"));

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

    // ---- a fight ----------------------------------------------------------------------

    private IEnumerable<UIElement> FightBlocks(Session session, SessionReport r)
    {
        var deaths = KillsOf(r.From, r.To);
        var tiles = new List<Border>
        {
            Ui.Stat(L.T("LogsStatOut"), Ui.Short(r.DamageOut), note: L.T("LogsStatDps", Ui.Whole(r.DpsInCombat)), ink: Ui.Accent),
            Ui.Stat(L.T("LogsStatIn"), Ui.Short(r.DamageIn),
                note: r.PeakIn > 0 ? L.T("LogsStatPeak", Ui.Whole(r.PeakIn), r.PeakInAt.ToString("HH:mm:ss")) : null, ink: Ui.Incoming),
        };
        if (r.RepairIn > 0)
            tiles.Add(Ui.Stat(L.T("LogsStatRepIn"), Ui.Short(r.RepairIn),
                note: r.DamageIn > 0 ? L.T("LogsStatRepShare", $"{100.0 * r.RepairIn / r.DamageIn:0}") : null, ink: Ui.Live));
        if (r.RepairOut > 0) tiles.Add(Ui.Stat(L.T("LogsStatRepOut"), Ui.Short(r.RepairOut), ink: Ui.Live));
        if (r.TacklesOnUs > 0) tiles.Add(Ui.Stat(L.T("LogsStatTackled"), r.TacklesOnUs.ToString(), ink: Ui.Hold));
        if (r.CapDrainedFromUs > 0) tiles.Add(Ui.Stat(L.T("LogsStatNeuted"), Ui.Short(r.CapDrainedFromUs), L.T("AlertGj"), ink: Ui.Neut));
        if (r.JamsOnUs > 0) tiles.Add(Ui.Stat(L.T("LogsStatJammed"), r.JamsOnUs.ToString(), ink: Ui.Jam));
        if (r.TacklesByUs > 0) tiles.Add(Ui.Stat(L.T("LogsStatTackles"), r.TacklesByUs.ToString(), ink: Ui.Hold));
        if (r.CapDrainedByUs > 0) tiles.Add(Ui.Stat(L.T("LogsStatNeuts"), Ui.Short(r.CapDrainedByUs), L.T("AlertGj"), ink: Ui.Neut));
        if (r.JamsByUs > 0) tiles.Add(Ui.Stat(L.T("LogsStatJams"), r.JamsByUs.ToString(), ink: Ui.Jam));
        tiles.Add(Ui.Stat(L.T("LogsPilots").ToLower(), r.Pilots.Count.ToString(), note: RolesLine(r)));
        yield return Wide(Ui.PaneBlock(L.T("LogsTotals"), Ui.Stats(tiles.ToArray()), id: "logs.totals"));

        yield return Wide(Ui.PaneBlock(L.T("LogsOverTime"), Chart(r, minedOnly: false, deaths), id: "logs.chart"));

        if (deaths is { Rows.Count: > 0 })
        {
            var list = new StackPanel();
            foreach (var row in deaths.Rows) list.Children.Add(KillRow(row, session.Key));
            yield return Wide(Ui.PaneBlock(L.T("KillsBlock"), list, id: "logs.fight.kills"));
        }

        // The player's pilots by what they were there for: each role with its own numbers.
        foreach (var block in RoleBlocks(r)) yield return block;

        var enemies = Enemies(r);
        if (enemies.Count > 0)
        {
            var table = Ui.Table(
                new[] { new Ui.Column(L.T("LogsColEnemy"), Number: false), new(L.T("LogsColShip"), Number: false), new(L.T("LogsColToThem")), new(L.T("LogsColFromThem")) },
                enemies.Select(e => new Ui.Cell[]
                {
                    // His face when a kept killmail knows him, his initials otherwise.
                    new(e.Who.Name, Picture: WithPicture(FaceOf(PilotIdOf(e.Who.Name), e.Who.Name, 22), e.Who.Name, e.Who.Corp.Length > 0 ? "[" + e.Who.Corp + "]" : null)),
                    ShipIdOf(e.Who.Ship) is > 0 and var type
                        ? new Ui.Cell(e.Who.Ship, Picture: WithPicture(ShipIcon(type, 22), e.Who.Ship, null))
                        : new Ui.Cell(e.Who.Ship, Ui.Sub),
                    Ui.Whole(e.ToThem),
                    new(Ui.Whole(e.FromThem), e.FromThem > 0 ? Ui.Incoming : null),
                }));
            yield return Wide(Ui.PaneBlock(L.T("LogsEnemies"), table, id: "logs.enemies"));
        }

        if (r.Weapons.Count > 0)
            yield return Wide(Ui.PaneBlock(L.T("LogsWeapons"), Weapons(r), id: "logs.weapons"));
    }

    /// <summary>The capsuleers of a fight: shot by us, shooting at us, or both - one line each.</summary>
    internal static List<(ActorName Who, long ToThem, long FromThem)> Enemies(SessionReport r)
    {
        var all = new Dictionary<string, (ActorName Who, long To, long From)>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in r.Targets.Where(s => s.Who.Player))
            all[s.Who.Name] = (s.Who, s.Amount, 0);
        foreach (var s in r.Attackers.Where(s => s.Who.Player))
            all[s.Who.Name] = all.TryGetValue(s.Who.Name, out var had) ? (had.Who.Ship.Length > 0 ? had.Who : s.Who, had.To, s.Amount) : (s.Who, 0, s.Amount);
        return all.Values.OrderByDescending(e => e.To + e.From).Select(e => (e.Who, e.To, e.From)).ToList();
    }

    // ---- parts ------------------------------------------------------------------------

    /// <summary>A block across both columns: the totals, the chart, the tables.</summary>
    private static Border Wide(Border block)
    {
        BlockColumns.SetSpan(block, true);
        return block;
    }

    /// <param name="deaths">The kills and losses of a fight, marked over the lines; null for a session.</param>
    private UIElement Chart(SessionReport r, bool minedOnly, Killmails.Wall? deaths = null)
    {
        // Mining comes in cycles a minute apart: per step it is a saw, so it is
        // drawn as the hold filling up - what was mined so far.
        var total = 0.0;
        var series = minedOnly
            ? new List<ReportChart.Series> { new(r.MinedSeries.Select(v => total += v).ToList(), Ui.Ore, Filled: true) }
            : new List<ReportChart.Series>
            {
                new(r.OutSeries, Ui.Accent, Filled: true),
                new(r.InSeries, Ui.Incoming),
            };
        if (!minedOnly && r.RepairIn > 0) series.Add(new(r.RepairSeries, Ui.Live));

        var legend = new WrapPanel { Margin = new Thickness(0, 0, 0, Ui.Gap2) };
        void Key(string text, Brush ink)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, Ui.Gap3, 0) };
            row.Children.Add(new Border { Width = 10, Height = 3, Background = ink, CornerRadius = new CornerRadius(1.5), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 5, 0) });
            row.Children.Add(new TextBlock { Text = text, Foreground = Ui.Sub, FontSize = Ui.CaptionSize - 1 });
            legend.Children.Add(row);
        }
        if (minedOnly) Key(L.T("LogsKeyMined"), Ui.Ore);
        else
        {
            Key(L.T("LogsKeyOut"), Ui.Accent);
            Key(L.T("LogsKeyIn"), Ui.Incoming);
            if (r.RepairIn > 0) Key(L.T("LogsKeyRep"), Ui.Live);
        }

        var marks = deaths?.Rows.Select(d => new ReportChart.Mark(d.Kill.Time, d.Loss ? Ui.Loss : Ui.Live)).ToList();
        if (marks is { Count: > 0 })
        {
            if (deaths!.Kills > 0) Key(L.T("KillKill"), Ui.Live);
            if (deaths.Losses > 0) Key(L.T("KillLoss"), Ui.Loss);
        }

        var stack = new StackPanel();
        stack.Children.Add(legend);
        stack.Children.Add(new ReportChart(series, r.From, r.Bucket, marks: marks));
        if (!minedOnly && Lanes(r) is { Shown.Count: > 0 } lanes)
        {
            AutomationProperties.SetAutomationId(lanes, "logs.lanes");
            stack.Children.Add(lanes);
        }
        return stack;
    }

    private static UIElement Shares(IReadOnlyList<Share> shares, Brush ink) =>
        Ui.Bars(shares.Select(s => (s.Who.Name, (double)s.Amount, Ui.Whole(s.Amount))), ink, most: 6, restCaption: "LogsRest");

    private static UIElement Weapons(SessionReport r) => Ui.Table(
        new[] { new Ui.Column(L.T("LogsColWeapon"), Number: false), new(L.T("LogsColShots")), new(L.T("LogsColMissed")), new(L.T("LogsColDamage")), new(L.T("LogsColLanding"), Number: false) },
        r.Weapons.Select(w => new Ui.Cell[]
        {
            w.Name,
            Ui.Whole(w.Shots),
            w.Shots > 0 ? $"{100.0 * w.Misses / w.Shots:0}%" : "—",
            Ui.Whole(w.Damage),
            new("", Picture: Ui.Landing(w.Qualities, 120)),
        }));

    private static UIElement Ores(SessionReport r) => Ui.Table(
        new[] { new Ui.Column(L.T("LogsColOre"), Number: false), new(L.T("LogsColUnits")), new(L.T("UnitCubic")) },
        r.Ores.Select(o => new Ui.Cell[]
        {
            o.Name,
            Ui.Whole(o.Units),
            o.Cubic is { } m3 ? Ui.Whole(m3) : new Ui.Cell("?", Ui.Faint),
        }));

    private static UIElement Words(string name, string? under)
    {
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = name, Foreground = Ui.Ink, FontSize = Ui.CaptionSize, TextTrimming = TextTrimming.CharacterEllipsis });
        if (under is not null)
            stack.Children.Add(new TextBlock { Text = under, Foreground = Ui.Faint, FontSize = Ui.CaptionSize - 1 });
        return stack;
    }

    // ---- foot -----------------------------------------------------------------------

    private UIElement Foot(Session session, SessionReport report, bool fight)
    {
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        void Add(Button button)
        {
            if (buttons.Children.Count > 0) button.Margin = new Thickness(Ui.Gap2, 0, 0, 0);
            buttons.Children.Add(button);
        }

        if (NextOf(session) is not null)
        {
            var join = FootButton("", L.T(fight ? "LogsJoinFight" : "LogsJoinSession"), "logs.join");
            join.Click += (_, _) => JoinWithNext(session);
            Add(join);
        }
        if (session.Joined)
        {
            var split = FootButton("", L.T("LogsSplit"), "logs.split");
            split.Click += (_, _) => Split(session);
            Add(split);
        }
        var copy = FootButton("", L.T("LogsCopyText"), "logs.copy");
        copy.Click += (_, _) => CopyText(session, report, fight, copy);
        Add(copy);

        var hint = new TextBlock
        {
            Text = session.Scope == Session.FleetScope ? L.T("LogsFleetHint") : session.Joined ? L.T("LogsJoinedHint") : L.T("LogsBreakHint"),
            Foreground = Ui.Faint,
            FontSize = Ui.CaptionSize,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, Ui.Gap3, 0),
        };
        var dock = new DockPanel { LastChildFill = true, MinHeight = 30 };
        DockPanel.SetDock(buttons, Dock.Right);
        dock.Children.Add(buttons);
        dock.Children.Add(hint);
        return dock;
    }

    private static Button FootButton(string glyph, string text, string id)
    {
        var face = new StackPanel { Orientation = Orientation.Horizontal };
        var icon = Ui.Glyph(glyph, 12, Ui.Sub);
        icon.ClearValue(TextBlock.ForegroundProperty);
        icon.Margin = new Thickness(0, 1, Ui.Gap2, 0);
        face.Children.Add(icon);
        face.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        var button = Ui.Button("");
        button.Content = face;
        button.MinHeight = 30;
        AutomationProperties.SetAutomationId(button, id);
        AutomationProperties.SetName(button, text);
        return button;
    }

    /// <summary>The session as lines of text, for a chat or a note: the totals and the top of each list.</summary>
    private void CopyText(Session session, SessionReport r, bool fight, Button button)
    {
        var text = AsText(session, r, fight);
        try
        {
            Clipboard.SetText(text);
            DevLog.Note("logs", $"copied {(fight ? "fight" : "session")} {session.From:dd.MM HH:mm} as text, {text.Length} chars");
            if (button.Content is StackPanel face && face.Children[^1] is TextBlock words) words.Text = L.T("LogsCopied");
        }
        catch (Exception ex)
        {
            var code = Problems.LogSessions.Report("clipboard", ex);
            if (button.Content is StackPanel face && face.Children[^1] is TextBlock words) words.Text = L.T("LogsCopyFailed", code);
        }
    }

    /// <summary>"08.12 18:40–20:32"; with the seconds for a fight over in a few minutes - "13:00–13:00" says nothing.</summary>
    private static string Span(Session session) =>
        session.Length < TimeSpan.FromMinutes(5)
            ? $"{session.From:dd.MM HH:mm:ss}–{session.To:HH:mm:ss}"
            : $"{session.From:dd.MM HH:mm}–{session.To:HH:mm}";

    internal static string AsText(Session session, SessionReport r, bool fight)
    {
        var b = new StringBuilder();
        var together = session.Scope == Session.FleetScope;
        var who = fight ? (Places(session) is { Length: > 0 } place ? place : L.T("LogsFight"))
            : together ? L.T("LogsAllPilots") + " · " + L.T("LogsPilotsCount", session.Pilots.Count)
            : session.Pilot;
        b.AppendLine($"{who} · {Span(session)} · {Ui.Length(session.Length)}");
        if (!fight && Places(session) is { Length: > 0 } where) b.AppendLine(where);
        if (r.DamageOut > 0 || r.DamageIn > 0)
            b.AppendLine($"{L.T("LogsStatOut")}: {Ui.Whole(r.DamageOut)} · {L.T("LogsStatIn")}: {Ui.Whole(r.DamageIn)} · DPS {Ui.Whole(r.DpsInCombat)}");
        if (r.RepairIn > 0 || r.RepairOut > 0)
            b.AppendLine($"{L.T("LogsStatRepIn")}: {Ui.Whole(r.RepairIn)} · {L.T("LogsStatRepOut")}: {Ui.Whole(r.RepairOut)}");
        if (r.Bounty > 0) b.AppendLine($"{L.T("LogsStatBounty")}: {Ui.Whole(r.Bounty)} ISK");
        if (r.MinedUnits > 0) b.AppendLine($"{L.T("LogsStatMined")}: {Ui.Whole(r.MinedCubic)} {L.T("UnitCubic")} · {L.T("LogsStatUnits", Ui.Whole(r.MinedUnits))}");

        if (fight || together)
        {
            if (RolesLine(r) is { Length: > 0 } roles) b.AppendLine(roles);
            foreach (var p in r.Pilots)
                b.AppendLine($"  {p.Name}: {Ui.Whole(p.DamageOut)} / {Ui.Whole(p.DamageIn)} / {Ui.Whole(p.RepairOut)}");
        }
        foreach (var t in r.Targets.Take(5))
            b.AppendLine($"  → {t.Who.Name}: {Ui.Whole(t.Amount)}");
        foreach (var a in r.Attackers.Take(5))
            b.AppendLine($"  ← {a.Who.Name}: {Ui.Whole(a.Amount)}");
        foreach (var o in r.Ores.Take(5))
            b.AppendLine($"  {o.Name}: {Ui.Whole(o.Units)}");
        return b.ToString().TrimEnd();
    }
}
