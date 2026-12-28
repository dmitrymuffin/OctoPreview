using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OctoPreview.Clients;
using OctoPreview.Diagnostics;
using OctoPreview.Killmails;
using OctoPreview.Localization;
using OctoPreview.Logs.Report;
using OctoPreview.Logs.Sessions;

namespace OctoPreview.Controls;

/// <summary>
/// The wall of kills and losses, and the page of one kill (owner, 28.12: "a
/// board of our own"). The killmails come from zKillboard on a press of the
/// wall's button, by pilot, and only with the switch on; the page of a kill
/// puts beside the killmail what only the game's logs know - when the
/// shooting began, who held the victim, how much missed.
///
/// The wall is a pinned row above the fights; a fight lists the kills inside
/// it and marks them on its chart. Without a feed (a test, a build with the
/// part taken out) none of this is on the page.
/// </summary>
public sealed partial class LogsPanel
{
    /// <summary>The key of the wall's row among the picked ones.</summary>
    private const string WallKey = "wall";

    /// <summary>At most this many attackers in the table of a kill; the rest are counted under it.</summary>
    private const int MostAttackers = 40;

    private readonly KillFeed? _kills;
    private readonly Action<bool>? _allowKills;
    private readonly EveImages? _icons;

    private WallShow _wallShow = WallShow.All;
    private int _wallDays = 30;

    /// <summary>The kill on the page, and the row to go back to: the wall, or the fight it was opened from.</summary>
    private (Killmail Kill, string Back)? _openKill;

    private string _wallSaid = "";
    private TextBlock? _wallSaidText;
    private Button? _refresh;
    private int _storyGeneration;

    /// <summary>Opens a page in the browser. A test sets its own, so nothing is opened.</summary>
    internal Action<string> OpenPage { get; set; } = address =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(address) { UseShellExecute = true });

    /// <summary>The player's pilots zKillboard was asked about: character id and name.</summary>
    private Dictionary<long, string> OwnPilots() =>
        _kills is null ? new() : _kills.Store.Pilots.ToDictionary(p => p.Key, p => p.Value.Name);

    private string NameOf(long id) => _kills?.Store.NameOf(id) ?? (id > 0 ? L.T("KillNoName", id) : "");

    /// <summary>A pilot by name; the type of what shot or died when there was no pilot in it.</summary>
    private string PartyName(KillParty party, IReadOnlyDictionary<long, string> own) =>
        party.Character > 0
            ? own.TryGetValue(party.Character, out var mine) ? mine : NameOf(party.Character)
            : NameOf(party.Ship);

    private Wall WallOf(WallShow show, DateTime from, DateTime to) =>
        Wall.Build(_kills!.Store.Kills, _kills.Store.Pilots.Keys.ToHashSet(), from, to, show);

    // ---- the row in the list ----------------------------------------------------------

    private Ui.ListRow WallRowItem()
    {
        var now = Clock();
        var wall = WallOf(WallShow.All, now.AddDays(-_wallDays), now.AddDays(1));
        var sub = _kills!.Allowed || wall.Kills + wall.Losses > 0
            ? L.T("KillWallSub", wall.Kills, wall.Losses)
            : L.T("KillWallOff");
        var icon = Ui.Glyph("\uE8FD", 14, Ui.Sub);
        icon.Width = 26;
        icon.TextAlignment = TextAlignment.Center;
        icon.VerticalAlignment = VerticalAlignment.Center;
        icon.Margin = new Thickness(0, 0, Ui.Gap2, 0);
        var row = Ui.IconItem(L.T("KillWall"), PickWall, icon, sub);
        AutomationProperties.SetAutomationId(row.Root, "logs.wall");
        return row;
    }

    private void PickWall()
    {
        _openKill = null;
        _picked[Mode.Pvp] = WallKey;
        DevLog.Note("kills", "the wall is open");
        PaintPicks();
        ShowWall();
    }

    // ---- the wall -----------------------------------------------------------------------

    private void ShowWall(bool top = true)
    {
        if (_kills is not { } feed) return;
        _killsShown = feed.Store.Count;
        var now = Clock();
        var wall = WallOf(_wallShow, now.AddDays(-_wallDays), now.AddDays(1));

        _inspectorHead.Child = WallHead(wall);
        _blocks.Children.Clear();
        if (!feed.Allowed) _blocks.Children.Add(Wide(OffBlock()));
        if (feed.Allowed || feed.Store.Count > 0) _blocks.Children.Add(Wide(WallBlock(wall)));
        _inspectorFoot.Content = WallFoot();
        if (top) _inspectorScroll?.ScrollToVerticalOffset(0);
    }

    // ---- the live wall ------------------------------------------------------------------

    private int _killsShown = -1;

    /// <summary>
    /// The feed's word that killmails came without a press, or that the live
    /// reading changed what it is doing - from its own thread.
    /// </summary>
    private void KillsCame()
    {
        if (Dispatcher.CheckAccess()) ShowKillsCame();
        else Dispatcher.BeginInvoke(() => ShowKillsCame());
    }

    private void ShowKillsCame()
    {
        if (_kills is not { } feed || _mode != Mode.Pvp || !_loaded) return;
        if (!IsVisible && !_inline) return;                 // shown anew when the page is opened
        if (feed.Busy) return;                              // a press is under way: it draws when it is done

        var onWall = _openKill is null && _picked.GetValueOrDefault(Mode.Pvp) == WallKey;
        if (feed.Store.Count != _killsShown)
        {
            _killsShown = feed.Store.Count;
            FillList();
            if (onWall) ShowWall(top: false);
            else PaintPicks();
        }
        else if (onWall) _inspectorFoot.Content = WallFoot();
    }

    /// <summary>What the live reading is doing, for the wall's foot; nothing with the switch off.</summary>
    private (string Text, Brush Ink)? LiveLine()
    {
        if (_kills is not { Allowed: true, Stream: { } stream }) return null;
        return stream.State switch
        {
            Killmails.StreamState.Live => (L.T("KillsLive"), Ui.Live),
            Killmails.StreamState.Behind => (L.T("KillsLiveBehind"), Ui.Sub),
            Killmails.StreamState.Waiting => (L.T("KillsLiveWaiting"), Ui.Sub),
            Killmails.StreamState.Trouble => (L.T("KillsLiveTrouble") + " " + L.T("ProblemCode", stream.Problem ?? ""), Ui.Loss),
            _ => null,
        };
    }

    private UIElement WallHead(Wall wall)
    {
        var name = new TextBlock
        {
            Text = L.T("KillWall"),
            Foreground = Brushes.White,
            FontSize = Ui.TitleSize,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        AutomationProperties.SetAutomationId(name, "logs.title");

        var facts = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
        if (_kills is { Allowed: false, Store.Count: 0 })
            facts.Children.Add(Fact(L.T("KillWallOff"), Ui.Sub));              // nothing was ever asked: no zeroes to show
        else
        {
            facts.Children.Add(Fact(L.T("KillWallKilled", wall.Kills, Ui.Short(wall.Killed)), Ui.Live));
            facts.Children.Add(Fact(L.T("KillWallLost", wall.Losses, Ui.Short(wall.Lost)), Ui.Loss));
        }

        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(name);
        words.Children.Add(facts);

        var icon = Ui.Tile("\uE8FD", Ui.Accent);
        icon.Margin = new Thickness(0, 0, 14, 0);
        var head = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(icon, Dock.Left);
        head.Children.Add(icon);
        head.Children.Add(words);
        return head;
    }

    private static TextBlock Fact(string text, Brush? ink = null) => new()
    {
        Text = text,
        Foreground = ink ?? Ui.Sub,
        FontSize = Ui.CaptionSize,
        Margin = new Thickness(0, 0, Ui.Gap3, 0),
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>With the switch off: what turning it on sends, in words, and the button that turns it on.</summary>
    private Border OffBlock()
    {
        var body = new StackPanel();
        var text = Ui.Hint(L.T("KillsOffText"), 0);
        body.Children.Add(text);

        if (_allowKills is not null)
        {
            var allow = Ui.Primary(Ui.Button(L.T("KillsAllow")));
            allow.HorizontalAlignment = HorizontalAlignment.Left;
            allow.Margin = new Thickness(0, Ui.Gap3, 0, 0);
            AutomationProperties.SetAutomationId(allow, "logs.kills.allow");
            allow.Click += (_, _) =>
            {
                DevLog.Note("kills", "killmails switched on from the wall");
                _allowKills(true);
                ShowWall();
                RefreshKills();
            };
            body.Children.Add(allow);
        }
        return Ui.PaneBlock(L.T("KillsOffTitle"), body, id: "logs.kills.off");
    }

    private Border WallBlock(Wall wall)
    {
        var body = new StackPanel();

        var (showPlate, show) = Ui.Segments("logs.wall.show",
            (L.T("KillShowAll"), _wallShow == WallShow.All), (L.T("KillShowKills"), _wallShow == WallShow.Kills), (L.T("KillShowLosses"), _wallShow == WallShow.Losses));
        var shows = new[] { WallShow.All, WallShow.Kills, WallShow.Losses };
        var showIds = new[] { "logs.wall.all", "logs.wall.kills", "logs.wall.losses" };
        for (var i = 0; i < show.Count; i++)
        {
            var pick = shows[i];
            AutomationProperties.SetAutomationId(show[i], showIds[i]);
            show[i].Checked += (_, _) =>
            {
                if (_wallShow == pick) return;
                _wallShow = pick;
                DevLog.Note("kills", $"the wall lists: {pick}");
                ShowWall();
            };
        }

        var (daysPlate, days) = Ui.Segments("logs.wall.days",
            (L.T("KillDay"), _wallDays == 1), (L.T("KillWeek"), _wallDays == 7), (L.T("KillMonth"), _wallDays == 30));
        var reach = new[] { 1, 7, 30 };
        var dayIds = new[] { "logs.wall.day", "logs.wall.week", "logs.wall.month" };
        for (var i = 0; i < days.Count; i++)
        {
            var pick = reach[i];
            AutomationProperties.SetAutomationId(days[i], dayIds[i]);
            days[i].Checked += (_, _) =>
            {
                if (_wallDays == pick) return;
                _wallDays = pick;
                DevLog.Note("kills", $"the wall reaches {pick} day(s) back");
                FillList();
                ShowWall();
            };
        }

        var filters = new WrapPanel { Margin = new Thickness(0, 0, 0, Ui.Gap2) };
        showPlate.Margin = new Thickness(0, 0, Ui.Gap2, Ui.Gap1);
        daysPlate.Margin = new Thickness(0, 0, 0, Ui.Gap1);
        filters.Children.Add(showPlate);
        filters.Children.Add(daysPlate);
        body.Children.Add(filters);

        if (wall.Rows.Count == 0)
            body.Children.Add(Ui.Hint(L.T(wall.Kills + wall.Losses == 0 ? "KillsNone" : "KillsNoneShown"), 4));
        foreach (var row in wall.Rows)
            body.Children.Add(KillRow(row, WallKey));

        return Ui.PaneBlock(L.T("KillsBlock"), body, id: "logs.wall.block");
    }

    private UIElement WallFoot()
    {
        _wallSaidText = new TextBlock
        {
            Text = _wallSaid.Length > 0 ? _wallSaid : LastAsked(),
            Foreground = Ui.Faint,
            FontSize = Ui.CaptionSize,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, Ui.Gap3, 0),
        };
        AutomationProperties.SetAutomationId(_wallSaidText, "logs.kills.said");

        var dock = new DockPanel { LastChildFill = true, MinHeight = 30 };
        if (LiveLine() is { } live)
        {
            var line = new TextBlock
            {
                Text = live.Text,
                Foreground = live.Ink,
                FontSize = Ui.CaptionSize,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, Ui.Gap3, 0),
            };
            AutomationProperties.SetAutomationId(line, "logs.kills.live");
            DockPanel.SetDock(line, Dock.Left);
            dock.Children.Add(line);
        }
        if (_kills!.Allowed)
        {
            _refresh = FootButton("\uE72C", L.T("KillsRefresh"), "logs.kills.refresh");
            _refresh.IsEnabled = !_kills.Busy;
            _refresh.Click += (_, _) => RefreshKills();
            DockPanel.SetDock(_refresh, Dock.Right);
            dock.Children.Add(_refresh);
        }
        else _refresh = null;
        dock.Children.Add(_wallSaidText);
        return dock;
    }

    /// <summary>"Source: zKillboard · asked at 21:40", from the newest ask among the pilots.</summary>
    private string LastAsked()
    {
        var pilots = _kills!.Store.Pilots;
        return pilots.Count == 0
            ? L.T("KillsSource") + " · " + L.T("KillsNever")
            : L.T("KillsSource") + " · " + L.T("KillsAskedAt", When(pilots.Values.Max(p => p.At)));
    }

    /// <summary>"today 21:13", "05.12 20:44" - EVE's clock, as everywhere in the section.</summary>
    private string When(DateTime moment)
    {
        var day = DayCaption(moment);
        return day + " " + moment.ToString("HH:mm");
    }

    private void SayOnWall(string text)
    {
        _wallSaid = text;
        if (_wallSaidText is not null) _wallSaidText.Text = text.Length > 0 ? text : LastAsked();
    }

    // ---- asking zKillboard --------------------------------------------------------------

    private void RefreshKills()
    {
        if (_kills is not { } feed || feed.Busy || !feed.Allowed) return;
        if (_refresh is not null) _refresh.IsEnabled = false;
        SayOnWall(L.T("KillsAsking", 0, 0));
        DevLog.Note("kills", "refresh pressed");

        void Progress(int done, int of)
        {
            if (_inline) return;
            Dispatcher.BeginInvoke(() => SayOnWall(L.T("KillsAsking", done, of)));
        }

        void Done(FeedResult result, string? failed)
        {
            if (ReferenceEquals(result, FeedResult.Off) && failed is null)
            {
                // The live wall was asking the same thing this moment: what it brings is shown when it is done.
                if (_refresh is not null) _refresh.IsEnabled = true;
                SayOnWall("");
                return;
            }
            var now = Clock();
            var said = failed is not null ? Problems.KillsUnreadable.Tell(L.T("KillsFailed"))
                : result.Pilots == 0 ? L.T("KillsNoPilots")
                : result.Problem is { } code ? L.T("KillsFailed") + " " + L.T("ProblemCode", code)
                : result.Asked == 0 && result.NextFresh is { } next ? L.T("KillsFresh", next.ToString("HH:mm"))
                : L.T("KillsDone", now.ToString("HH:mm"), result.New);
            _wallSaid = said;
            if (_mode != Mode.Pvp) return;
            FillList();
            if (_openKill is null && _picked.GetValueOrDefault(Mode.Pvp) == WallKey) ShowWall();
            else PaintPicks();
        }

        async Task<(FeedResult, string?)> Ask()
        {
            try { return (await feed.Refresh(Progress).ConfigureAwait(false), null); }
            catch (Exception ex) { return (FeedResult.Off, Problems.KillsUnreadable.Report("refresh", ex)); }
        }

        if (_inline)
        {
            var (result, failed) = Task.Run(Ask).GetAwaiter().GetResult();
            Done(result, failed);
        }
        else
        {
            Task.Run(async () =>
            {
                var (result, failed) = await Ask().ConfigureAwait(false);
                await Dispatcher.BeginInvoke(() => Done(result, failed));
            });
        }
    }

    // ---- one line of a wall ---------------------------------------------------------------

    private Border KillRow(WallRow row, string back)
    {
        var kill = row.Kill;
        var own = OwnPilots();
        var victim = PartyName(kill.Victim, own);
        var ink = row.Loss ? Ui.Loss : Ui.Live;

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        grid.Children.Add(new Border { Width = 3, CornerRadius = new CornerRadius(1.5), Background = ink, Margin = new Thickness(0, 2, Ui.Gap2, 2) });

        var icon = ShipWithFace(kill.Victim.Ship, kill.Victim.Character, victim, 32);
        icon.Margin = new Thickness(0, 0, Ui.Gap2 + 2, 0);
        Grid.SetColumn(icon, 1);
        grid.Children.Add(icon);

        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(new TextBlock { Text = victim, Foreground = Ui.Ink, FontSize = Ui.BodySize, TextTrimming = TextTrimming.CharacterEllipsis });
        var facts = new[]
        {
            kill.Victim.Character > 0 ? NameOf(kill.Victim.Ship) : "",
            NameOf(kill.Victim.Corporation),
            NameOf(kill.SolarSystem),
            When(kill.Time),
        };
        words.Children.Add(new TextBlock
        {
            Text = string.Join(" · ", facts.Where(f => f.Length > 0)),
            Foreground = Ui.Faint,
            FontSize = Ui.CaptionSize - 1,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        Grid.SetColumn(words, 2);
        grid.Children.Add(words);

        if (row.Ours.Count > 0)
        {
            var faces = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(Ui.Gap2, 0, 0, 0) };
            foreach (var id in row.Ours.Take(4))
            {
                if (!own.TryGetValue(id, out var pilot)) continue;
                var (holder, picture, lamp) = Ui.PilotFace(pilot, Brushes.Transparent, 20);
                lamp.Visibility = Visibility.Collapsed;
                holder.Margin = new Thickness(0, 0, 2, 0);
                void Put(ImageSource image) { picture.Fill = new ImageBrush(image) { Stretch = Stretch.UniformToFill }; picture.Visibility = Visibility.Visible; }
                if (_faces?.Want(pilot, Put) is { } kept) Put(kept);
                faces.Children.Add(holder);
            }
            Grid.SetColumn(faces, 3);
            grid.Children.Add(faces);
        }

        var value = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(Ui.Gap3, 0, 0, 0), MinWidth = 76 };
        value.Children.Add(new TextBlock { Text = Ui.Short(kill.Value), Foreground = ink, FontSize = Ui.CaptionSize, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Right });
        value.Children.Add(new TextBlock
        {
            Text = row.Loss ? L.T("KillLoss") : L.T("KillOurs", row.Ours.Count),
            Foreground = Ui.Faint,
            FontSize = Ui.CaptionSize - 1,
            HorizontalAlignment = HorizontalAlignment.Right,
        });
        Grid.SetColumn(value, 4);
        grid.Children.Add(value);

        var line = new Border
        {
            Child = grid,
            Background = Brushes.Transparent,
            CornerRadius = new CornerRadius(Ui.RadiusBlock),
            Padding = new Thickness(Ui.Gap2, 6, Ui.Gap2, 6),
            Margin = new Thickness(-Ui.Gap2, 0, -Ui.Gap2, 1),
            Cursor = Cursors.Hand,
            Focusable = true,
        };
        line.MouseEnter += (_, _) => line.Background = Ui.RowHoverWash;
        line.MouseLeave += (_, _) => line.Background = Brushes.Transparent;
        line.MouseLeftButtonUp += (_, _) => OpenKill(kill, back);
        line.KeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Space)) return;
            e.Handled = true;
            OpenKill(kill, back);
        };
        AutomationProperties.SetAutomationId(line, "logs.kill");
        AutomationProperties.SetName(line, victim);
        return line;
    }

    /// <summary>The ship's icon from CCP's image server, when pictures are on; an empty square until then.</summary>
    private Border ShipIcon(long type, double size)
    {
        var square = new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(Ui.RadiusControl),
            Background = Ui.FaceWash,
            BorderBrush = Ui.FaceEdge,
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
        };
        void Put(ImageSource image) => square.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
        if (_icons?.Want(type, Put) is { } kept) Put(kept);
        return square;
    }

    // ---- one kill ---------------------------------------------------------------------------

    private void OpenKill(Killmail kill, string back)
    {
        _openKill = (kill, back);
        DevLog.Note("kills", $"killmail {kill.Id} is open, {kill.Time:dd.MM HH:mm:ss}, attackers {kill.Attackers.Count}");
        PaintPicks();
        ShowKill(kill);
    }

    private void CloseKill()
    {
        if (_openKill is not { } open) return;
        _openKill = null;
        _picked[Mode.Pvp] = open.Back;
        PaintPicks();
        ShowPicked();
    }

    private void ShowKill(Killmail kill)
    {
        var own = OwnPilots();
        var loss = kill.Victim.Character > 0 && own.ContainsKey(kill.Victim.Character);

        _inspectorHead.Child = KillHead(kill, loss, own);
        _blocks.Children.Clear();
        _blocks.Children.Add(Wide(Ui.PaneBlock(L.T("KillFromLogs"), Ui.Hint(L.T("LogsReading"), 0), id: "logs.kill.story")));
        _inspectorFoot.Content = KillFoot(kill);
        _inspectorScroll?.ScrollToVerticalOffset(0);
        ReadStory(kill, own);
    }

    /// <summary>
    /// Reads the hour before the death out of the logs, on a thread of its
    /// own, and fills the page when done. The lists' own lines are not used:
    /// they reach a week back, and the wall a month.
    /// </summary>
    private void ReadStory(Killmail kill, Dictionary<long, string> own)
    {
        var generation = ++_storyGeneration;
        var store = _kills!.Store;
        var earlier = store.Kills
            .Where(k => k.Id != kill.Id && k.Victim.Character > 0 && k.Victim.Character == kill.Victim.Character
                        && k.Time <= kill.Time && k.Time > kill.Time - KillStory.Back)
            .Select(k => (DateTime?)k.Time).Max();

        (KillStory Story, string? Code) Read()
        {
            try
            {
                var request = new ReportRequest(kill.Time - KillStory.Back - TimeSpan.FromMinutes(1), kill.Time + KillStory.Slack + TimeSpan.FromSeconds(1),
                                                null, ReportKinds.Combat | ReportKinds.Other, IncludeChat: false);
                var index = new ReportBuilder(_folders).Build(request).Index;
                var story = KillStory.Build(index, kill, store.NameOf, own, earlier);
                DevLog.Note("kills", $"killmail {kill.Id}: {index.Count} line(s) of the hour, {story.Lines} about it, by logs {story.ByLogs}, by killmail {story.ByKillmail}, " +
                                     $"moments {story.Moments.Count}, tackles {story.Tackles}, drained {story.Drained}, jams {story.Jams}, repaired {story.Repaired}");
                return (story, null);
            }
            catch (Exception ex)
            {
                return (KillStory.Build(null, kill, store.NameOf, own, earlier), Problems.KillStoryFailed.Report(_folders.Gamelogs, ex));
            }
        }

        void Fill((KillStory Story, string? Code) read)
        {
            if (generation != _storyGeneration || _openKill?.Kill.Id != kill.Id || _mode != Mode.Pvp) return;
            _blocks.Children.Clear();
            foreach (var block in StoryBlocks(kill, read.Story, read.Code))
                _blocks.Children.Add(block);
        }

        if (_inline) Fill(Read());
        else Task.Run(() =>
        {
            var read = Read();
            Dispatcher.BeginInvoke(() => Fill(read));
        });
    }

    private UIElement KillHead(Killmail kill, bool loss, IReadOnlyDictionary<long, string> own)
    {
        var victim = PartyName(kill.Victim, own);
        var ship = kill.Victim.Character > 0 ? NameOf(kill.Victim.Ship) : "";
        var name = new TextBlock
        {
            Text = ship.Length > 0 ? victim + " · " + ship : victim,
            Foreground = Brushes.White,
            FontSize = Ui.TitleSize,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        AutomationProperties.SetAutomationId(name, "logs.title");

        var facts = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
        var pill = Ui.Pill(L.T(loss ? "KillLoss" : "KillKill"), loss ? Ui.PillKind.Plain : Ui.PillKind.Live);
        pill.Margin = new Thickness(0, 0, Ui.Gap3, 0);
        facts.Children.Add(pill);
        if (NameOf(kill.SolarSystem) is { Length: > 0 } system) facts.Children.Add(Fact(system));
        facts.Children.Add(Fact(kill.Time.ToString("dd.MM HH:mm:ss")));
        facts.Children.Add(Fact(Ui.Short(kill.Value) + " ISK", loss ? Ui.Loss : Ui.Live));
        var ours = kill.Attackers.Count(a => a.Character > 0 && own.ContainsKey(a.Character));
        facts.Children.Add(Fact(ours > 0 ? L.T("KillFactAttackers", kill.Attackers.Count, ours) : L.T("KillFactAttackersOnly", kill.Attackers.Count)));

        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(name);
        words.Children.Add(facts);

        var icon = ShipWithFace(kill.Victim.Ship, kill.Victim.Character, victim, 48);
        icon.VerticalAlignment = VerticalAlignment.Top;
        icon.Margin = new Thickness(0, 0, 14, 0);
        var head = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(icon, Dock.Left);
        head.Children.Add(icon);
        head.Children.Add(words);
        return head;
    }

    private IEnumerable<UIElement> StoryBlocks(Killmail kill, KillStory story, string? failed)
    {
        // ---- what the logs add ----
        var body = new StackPanel();
        if (failed is not null)
            body.Children.Add(Ui.Hint(L.T("LogsReadFailed", failed), 0));
        else if (!story.HasLogs)
            body.Children.Add(Ui.Hint(L.T("KillNoLogs"), 0));
        else
        {
            var tiles = new List<UIElement>();
            if (story.FirstShot is { } shot)
            {
                tiles.Add(Ui.Stat(L.T("KillFirstShot"), shot.ToString("HH:mm:ss"), note: story.FirstShooter));
                tiles.Add(Ui.Stat(L.T(story.Loss ? "KillToLoss" : "KillToDeath"), Ui.Clock(kill.Time > shot ? kill.Time - shot : TimeSpan.Zero)));
            }
            if (story.FirstTackle is { } tackle)
                tiles.Add(Ui.Stat(L.T(story.Loss ? "LogsStatTackled" : "KillTackle"), tackle.ToString("HH:mm:ss"),
                                  note: story.Tackler.Length > 0 ? story.Tackler + " · ×" + story.Tackles : "×" + story.Tackles, ink: Ui.Hold));
            if (story.ByLogs > 0)
                tiles.Add(Ui.Stat(L.T(story.Loss ? "KillDpsIn" : "KillDpsOut"), Ui.Whole(story.Dps), ink: story.Loss ? Ui.Incoming : Ui.Accent));
            if (story.Shots > 0)
                tiles.Add(Ui.Stat(L.T("LogsColMissed"), $"{100.0 * story.Misses / story.Shots:0}%", note: L.T("KillShots", story.Shots)));
            if (story.Loss && story.Repaired > 0)
                tiles.Add(Ui.Stat(L.T("LogsStatRepIn"), Ui.Short(story.Repaired), note: string.Join(", ", story.Repairers.Take(2).Select(r => r.Who)), ink: Ui.Live));
            if (story.Drained > 0)
                tiles.Add(Ui.Stat(L.T(story.Loss ? "LogsStatNeuted" : "KillNeutOut"), Ui.Short(story.Drained), L.T("AlertGj"), ink: Ui.Neut));
            if (story.Jams > 0)
                tiles.Add(Ui.Stat(L.T(story.Loss ? "LogsStatJammed" : "KillJamOut"), story.Jams.ToString(), ink: Ui.Jam));
            if (story.CapEmpty is { } empty)
                tiles.Add(Ui.Stat(L.T("KillCapEmpty"), empty.ToString("HH:mm:ss"), note: L.T("KillBeforeEnd", Ui.Clock(kill.Time > empty ? kill.Time - empty : TimeSpan.Zero)), ink: Ui.Ailing));
            if (story.Returned > 0)
                tiles.Add(Ui.Stat(L.T(story.Loss ? "KillReturned" : "KillReturnedKill"), Ui.Short(story.Returned), ink: story.Loss ? Ui.Accent : Ui.Incoming));
            body.Children.Add(Ui.Stats(tiles.ToArray()));

            var notes = new WrapPanel { Margin = new Thickness(0, Ui.Gap1, 0, 0) };
            if (!story.Loss && story.Ours > 0)
                notes.Children.Add(Fact(L.T("KillLogsOf", story.OursWithLogs, story.Ours)));
            if (story.Apart is { } apart)
                notes.Children.Add(Fact(apart < 0.005 ? L.T("KillAgree") : L.T("KillApart", (apart * 100).ToString(apart < 0.1 ? "0.0" : "0"))));
            if (notes.Children.Count > 0) body.Children.Add(notes);
        }
        yield return Wide(Ui.PaneBlock(L.T("KillFromLogs"), body, id: "logs.kill.story"));

        // ---- how it went: the moments in order ----
        if (story.HasLogs && story.Moments.Count > 0)
            yield return Wide(Ui.PaneBlock(L.T("KillMoments"), Moments(kill, story), id: "logs.kill.moments"));

        // ---- the damage as it built up, and what was done beside it ----
        if (story.HasLogs && story.ByLogs > 0 && story.Built.Count >= 2)
        {
            var hurt = story.Loss ? Ui.Incoming : Ui.Accent;
            var series = new List<ReportChart.Series> { new(story.Built, hurt, Filled: true) };
            var keys = new List<(string, Brush)> { (L.T(story.Loss ? "KillKeyTaken" : "KillKeyDealt"), hurt) };
            if (story.RepairBuilt.Count >= 2)
            {
                series.Add(new(story.RepairBuilt, Ui.Live));
                keys.Add((L.T("KillKeyRepaired"), Ui.Live));
            }
            var marks = new List<ReportChart.Mark> { new(kill.Time, story.Loss ? Ui.Loss : Ui.Live) };
            keys.Add((L.T(story.Loss ? "KillLoss" : "KillKill"), story.Loss ? Ui.Loss : Ui.Live));
            if (story.CapEmpty is { } empty)
            {
                marks.Add(new(empty, Ui.Ailing));
                keys.Add((L.T("KillCapEmpty"), Ui.Ailing));
            }

            var chart = new StackPanel();
            chart.Children.Add(Legend(keys));
            chart.Children.Add(new ReportChart(series, story.From, story.Step, marks: marks));
            var lanes = new ReportLanes(new[]
            {
                new ReportLanes.Lane(L.T(story.Loss ? "LogsStatTackled" : "KillTackle"), story.TackleSlots, Ui.Hold),
                new ReportLanes.Lane(L.T(story.Loss ? "LogsStatNeuted" : "KillNeutOut"), story.NeutSlots, Ui.Neut),
                new ReportLanes.Lane(L.T(story.Loss ? "LogsStatJammed" : "KillJamOut"), story.JamSlots, Ui.Jam),
                new ReportLanes.Lane(L.T("LogsStatRepIn"), story.RepairSlots, Ui.Live),
            });
            if (lanes.Shown.Count > 0)
            {
                AutomationProperties.SetAutomationId(lanes, "logs.kill.lanes");
                chart.Children.Add(lanes);
            }
            yield return Wide(Ui.PaneBlock(L.T(story.Loss ? "KillBuiltLoss" : "KillBuilt"), chart, id: "logs.kill.chart"));
        }

        // ---- the attackers ----
        yield return Wide(Ui.PaneBlock(L.T("KillAttackers"), Attackers(story), id: "logs.kill.attackers"));
    }

    /// <summary>The moments of a death as a table: when, what, who, and what it came to; the death itself last.</summary>
    private UIElement Moments(Killmail kill, KillStory story)
    {
        Ui.Cell[] Row(DateTime at, string what, Brush? ink, string who, string sum)
        {
            var since = at > story.From ? at - story.From : TimeSpan.Zero;

            // The time and what happened at it are one cell: the clock, how far in, and the word in its colour.
            var when = (FrameworkElement)Words(at.ToString("HH:mm:ss"), "+" + Ui.Clock(since));
            when.Width = 66;
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(when);
            line.Children.Add(new TextBlock { Text = what, Foreground = ink ?? Ui.Ink, FontSize = Ui.CaptionSize, VerticalAlignment = VerticalAlignment.Center });
            return new Ui.Cell[]
            {
                new(what, Picture: line),
                who.Length > 0 ? new Ui.Cell(who) : new Ui.Cell("—", Ui.Faint),
                sum.Length > 0 ? new Ui.Cell(sum) : new Ui.Cell("", Ui.Faint),
            };
        }

        var rows = new List<Ui.Cell[]>();
        foreach (var m in story.Moments)
        {
            var (what, ink, sum) = m.Kind switch
            {
                MomentKind.FirstShot => (L.T("KillFirstShot"), (Brush?)null, ""),
                MomentKind.Scram => (L.T("KillScram"), Ui.Hold, "×" + m.Times),
                MomentKind.Point => (L.T("KillPoint"), Ui.Hold, "×" + m.Times),
                MomentKind.Neut => (L.T("KillNeut"), Ui.Neut, Ui.Whole(m.Amount) + " " + L.T("AlertGj")),
                MomentKind.Jam => (L.T("KillJam"), Ui.Jam, "×" + m.Times),
                MomentKind.CapEmpty => (L.T("KillCapEmpty"), Ui.Ailing, ""),
                _ => (L.T("KillRepairs"), Ui.Live, Ui.Whole(m.Amount)),
            };
            rows.Add(Row(m.At, what, ink, m.Who, sum));
        }
        var final = story.Rows.FirstOrDefault(r => r.Party.FinalBlow);
        rows.Add(Row(kill.Time, L.T(story.Loss ? "KillLoss" : "KillKill"), story.Loss ? Ui.Loss : Ui.Live,
                     final is null ? "" : final.Name.Length > 0 ? final.Name : NameOf(final.Party.Character), Ui.Short(kill.Value) + " ISK"));

        return Ui.Table(
            new[]
            {
                new Ui.Column(L.T("KillColWhen"), Number: false), new Ui.Column(L.T("KillColWho"), Number: false), new Ui.Column(L.T("KillColSum")),
            },
            rows);
    }

    /// <summary>The attackers of a killmail with the logs beside them; past <see cref="MostAttackers"/> the rest open on a press.</summary>
    private UIElement Attackers(KillStory story)
    {
        var host = new ContentControl { Focusable = false, IsTabStop = false };

        void Show(bool all)
        {
            var shown = (all ? story.Rows : story.Rows.Take(MostAttackers)).ToList();
            var table = Ui.Table(
                new[]
                {
                    new Ui.Column(L.T("KillColWho"), Number: false),
                    new(L.T("KillColByMail")), new(L.T("KillColByLogs")), new(L.T("LogsColLanding")),
                },
                shown.Select(a =>
                {
                    // The ship, the corporation of a stranger and what he did go under the name:
                    // three numbers beside it are all a narrow window has room for.
                    var scrams = a.Tackles - a.Points;
                    var under = string.Join(" · ", new[]
                    {
                        a.Ship,
                        a.Ours ? "" : NameOf(a.Party.Corporation),
                        a.Party.FinalBlow ? L.T("KillFinal") : "",
                        scrams > 0 && a.Points > 0 ? L.T("KillTackle") : scrams > 0 ? L.T("KillScram") : a.Points > 0 ? L.T("KillPoint") : "",
                        a.Neuted > 0 ? L.T("KillNeut") + " " + Ui.Short(a.Neuted) + " " + L.T("AlertGj") : "",
                        a.Jams > 0 ? L.T("KillJam") + " ×" + a.Jams : "",
                    }.Where(s => s.Length > 0));
                    var name = a.Name.Length > 0 ? a.Name : NameOf(a.Party.Character);
                    return new Ui.Cell[]
                    {
                        new(name, Picture: WithPicture(ShipWithFace(a.Party.Ship, a.Party.Character, name, 28), name, under.Length > 0 ? under : null)),
                        Ui.Whole(a.Party.Damage),
                        a.ByLogs is { } logs ? Ui.Whole(logs) : new Ui.Cell("—", Ui.Faint),
                        a.Shots > 0 ? $"{100.0 * (a.Shots - a.Misses) / a.Shots:0}%" : new Ui.Cell("—", Ui.Faint),
                    };
                }));

            var body = new StackPanel();
            body.Children.Add(table);
            if (story.Rows.Count > MostAttackers)
            {
                var fold = all
                    ? Ui.FoldPress(L.T("LogsLess"), "\uE70E", () => Show(false), "logs.kill.less")
                    : Ui.FoldPress(L.T("KillMoreAttackers", story.Rows.Count - shown.Count), "\uE70D", () => Show(true), "logs.kill.more");
                fold.Margin = new Thickness(0, Ui.Gap2, 0, 0);
                body.Children.Add(fold);
            }
            host.Content = body;
        }

        Show(false);
        return host;
    }

    /// <summary>The keys of a chart: a short line of each ink and what it stands for.</summary>
    private static WrapPanel Legend(IEnumerable<(string Text, Brush Ink)> keys)
    {
        var legend = new WrapPanel { Margin = new Thickness(0, 0, 0, Ui.Gap2) };
        foreach (var (text, ink) in keys)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, Ui.Gap3, 0) };
            row.Children.Add(new Border { Width = 10, Height = 3, Background = ink, CornerRadius = new CornerRadius(1.5), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 5, 0) });
            row.Children.Add(new TextBlock { Text = text, Foreground = Ui.Sub, FontSize = Ui.CaptionSize - 1 });
            legend.Children.Add(row);
        }
        return legend;
    }

    private UIElement KillFoot(Killmail kill)
    {
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        var back = FootButton("\uE72B", L.T("KillBack"), "logs.kill.back");
        back.Click += (_, _) => CloseKill();
        buttons.Children.Add(back);

        var open = FootButton("\uE8A7", L.T("KillOpenZkill"), "logs.kill.open");
        open.Margin = new Thickness(Ui.Gap2, 0, 0, 0);
        open.Click += (_, _) =>
        {
            DevLog.Note("kills", $"opening {kill.Page} in the browser");
            try { OpenPage(kill.Page); }
            catch (Exception ex) { Problems.BrowserFailed.Report(kill.Page, ex); }
        };
        buttons.Children.Add(open);

        var hint = new TextBlock
        {
            Text = L.T("KillHint"),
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

    // ---- the kills of a fight ------------------------------------------------------------

    /// <summary>The kills and losses inside a fight's span, a little past its last shot: the death comes after it.</summary>
    private Wall? KillsOf(DateTime from, DateTime to) =>
        _kills is null ? null : WallOf(WallShow.All, from - KillStory.Slack, to + TimeSpan.FromMinutes(1));
}
