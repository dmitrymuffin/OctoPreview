using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using OctoPreview.ClientSettings;
using OctoPreview.Localization;

namespace OctoPreview.Controls;

/// <summary>
/// The three steps, left to right: from whom, to whom, what will happen.
/// </summary>
public sealed partial class ClientSettingsPanel
{
    /// <summary>The three steps' parts, for <see cref="LayoutSteps"/> to place by the page's width.</summary>
    private (FrameworkElement From, FrameworkElement To, FrameworkElement What)? _stepParts;

    /// <summary>
    /// Below this width the third column goes under the first two; below
    /// <see cref="StepsInOneBelow"/> everything is one column. Three fixed
    /// columns ran the third off the page on a laptop (16.11).
    /// </summary>
    private const double StepsInThreeFrom = 1000, StepsInOneBelow = 640;

    private void LayoutSteps(double width)
    {
        if (_stepParts is not { } parts || width <= 0) return;
        var mode = width >= StepsInThreeFrom ? 3 : width >= StepsInOneBelow ? 2 : 1;
        if (_stepsMode == mode && _steps.ColumnDefinitions.Count > 0) return;
        _stepsMode = mode;

        _steps.ColumnDefinitions.Clear();
        _steps.RowDefinitions.Clear();
        void Put(FrameworkElement part, int row, int column, int span)
        {
            Grid.SetRow(part, row);
            Grid.SetColumn(part, column);
            Grid.SetColumnSpan(part, span);
        }
        // The gap between cards is the left card's right margin: none for one at the page's right edge.
        parts.From.Margin = new Thickness(0, 0, mode == 1 ? 0 : 10, 12);
        parts.To.Margin = new Thickness(0, 0, mode == 3 ? 10 : 0, 12);
        switch (mode)
        {
            case 3:
                _steps.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(290) });
                _steps.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 300 });
                _steps.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(360) });
                Put(parts.From, 0, 0, 1);
                Put(parts.To, 0, 1, 1);
                Put(parts.What, 0, 2, 1);
                break;
            case 2:
                _steps.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                _steps.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });
                _steps.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                _steps.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Put(parts.From, 0, 0, 1);
                Put(parts.To, 0, 1, 1);
                Put(parts.What, 1, 0, 2);
                break;
            default:
                for (var i = 0; i < 3; i++) _steps.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Put(parts.From, 0, 0, 1);
                Put(parts.To, 1, 0, 1);
                Put(parts.What, 2, 0, 1);
                break;
        }
    }

    private int _stepsMode;

    private void FillSteps()
    {
        _steps.Children.Clear();
        _steps.ColumnDefinitions.Clear();
        _steps.RowDefinitions.Clear();
        _stepParts = null;
        _stepsMode = 0;

        if (!_ready)
        {
            _steps.Children.Add(Card(Ui.Hint(L.T("ClientSettingsSearching"), top: 0), right: 0));
            return;
        }

        if (_source is null || _target is null)
        {
            _steps.Children.Add(Card(Ui.Text(L.T("ClientSettingsNone", _root)), right: 0));
            return;
        }

        var from = Card(FromStep());
        var to = Card(ToStep());

        // The third column is the act and what goes with it: what to carry and
        // what will happen, then the standing order that does it again on its
        // own, then the copies to go back to - one column to read down, rather
        // than two cards under the steps that the page had to scroll to.
        var what = new StackPanel();
        what.Children.Add(Card(WhatStep(), right: 0));
        what.Children.Add(Card(SetBody(), right: 0));
        what.Children.Add(Card(RestoreBody(), right: 0));

        _steps.Children.Add(from);
        _steps.Children.Add(to);
        _steps.Children.Add(what);
        _stepParts = (from, to, what);
        LayoutSteps(_steps.ActualWidth > 0 ? _steps.ActualWidth : ActualWidth);
    }

    // ---- 1. from whom ------------------------------------------------------------

    /// <summary>
    /// The step's head, what is known about the one picked, and under them the
    /// list - as tall as the column is, which the list of receivers beside it
    /// decides. With a fixed height it stopped a third of the way down a long
    /// column and left the rest of the card empty.
    /// </summary>
    private Grid FromStep()
    {
        var step = new Grid();
        step.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        step.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var body = StepHead(L.T("ClientSettingsStepFrom"));
        step.Children.Add(body);

        // The pilots as a list of faces, the freshest settings on top: the one
        // set up the way you want is usually the one you just played. It was a
        // drop-down of thirty names, which is a memory test.
        var scoped = OpenedSet is { } set && set.SourceProfile == LayoutSets.TargetOf(set);
        var pilots = _source!.Characters
            .Where(c => !scoped || InScope(c.Id))
            .OrderByDescending(c => c.Modified)
            .ThenBy(c => NameOf(c.Id), StringComparer.OrdinalIgnoreCase)
            .ToList();

        var list = new StackPanel();
        foreach (var pilot in pilots) list.Children.Add(SourceRow(pilot));
        var fill = new FillHeight
        {
            Child = Ui.PassWheel(new ScrollViewer
            {
                Content = list,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            }),
            Margin = new Thickness(0, 12, 0, 0),
        };
        Grid.SetRow(fill, 1);
        step.Children.Add(fill);

        if (IsPack(_source)) body.Children.Add(Ui.Hint(L.T("ClientSettingsPackItem", _source.Installation, pilots.Count), top: 6));

        if (ReferenceCharacter() is { } file)
        {
            var account = IsPack(_source) ? ReferenceAccount()?.Id : AccountEvidence.Resolve(Memory, file.Id).Account;
            var line = Ui.Hint(AccountLine(file.Id, account), top: 8);
            if (account is null) line.Foreground = Ui.Ailing;
            body.Children.Add(line);

            // What the file holds is not spelt out - unless it cannot be read,
            // which is worth saying out loud: such a file is not copied.
            var holds = Holds(file, top: 4);
            if (ReferenceEquals(holds.Foreground, Ui.Ailing)) body.Children.Add(holds);

            if (account is null && !IsPack(_source))
            {
                var say = Link(L.T("ClientSettingsSetAccount"), () => AccountMenu(file.Id).IsOpen = true, quiet: true);
                say.FontSize = Ui.CaptionSize;
                say.Margin = new Thickness(0, 8, 0, 0);
                body.Children.Add(say);
            }
        }

        return step;
    }

    /// <summary>
    /// Takes all the height it is given, and asks for no more than
    /// <see cref="Shown"/>: a list in it fills a column another column made
    /// tall, without making the column taller itself.
    /// </summary>
    private sealed class FillHeight : Decorator
    {
        public double Shown { get; init; } = 330;

        protected override Size MeasureOverride(Size constraint)
        {
            if (Child is null) return default;
            Child.Measure(constraint);
            return new Size(Child.DesiredSize.Width, Math.Min(Child.DesiredSize.Height, Shown));
        }

        protected override Size ArrangeOverride(Size arrangeSize)
        {
            Child?.Arrange(new Rect(arrangeSize));
            return arrangeSize;
        }
    }

    /// <summary>
    /// One pilot to copy from: face, name, and when their settings were last
    /// saved. Not "last played": a copy from this page, or the standing order,
    /// writes the file too, and then every pilot it touched says the same time.
    /// Lit when chosen.
    /// </summary>
    private Button SourceRow(SettingsFile pilot)
    {
        var chosen = pilot.Id == _reference;
        var name = NameOf(pilot.Id);

        var face = Face(pilot.Id, name, 28);
        face.Margin = new Thickness(0, 0, Ui.Gap3, 0);

        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(new TextBlock { Text = name, Foreground = Ui.Ink, FontSize = Ui.BodySize, TextTrimming = TextTrimming.CharacterEllipsis });
        words.Children.Add(new TextBlock { Text = LastPlayed(pilot.Modified), Foreground = Ui.Sub, FontSize = Ui.CaptionSize });

        var line = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(face, Dock.Left);
        line.Children.Add(face);
        line.Children.Add(words);

        var row = new Border
        {
            Child = line,
            Padding = new Thickness(8, 4, 8, 4),
            Margin = new Thickness(0, 0, 4, 2),
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            Background = chosen ? Ui.RowFill : System.Windows.Media.Brushes.Transparent,
            BorderBrush = chosen ? Ui.Accent : System.Windows.Media.Brushes.Transparent,
        };
        if (!chosen)
        {
            row.MouseEnter += (_, _) => row.Background = Ui.RowFill;
            row.MouseLeave += (_, _) => row.Background = System.Windows.Media.Brushes.Transparent;
        }

        // A real button under it: Tab reaches it, Enter presses it, a reader hears the name.
        var bare = new ControlTemplate(typeof(Button)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
        var button = new Button { Content = row, Template = bare, Cursor = System.Windows.Input.Cursors.Hand, Focusable = true };
        AutomationProperties.SetAutomationId(button, "cs.from." + pilot.Id);
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => MakeReference(pilot.Id);
        return button;
    }

    /// <summary>A pilot's face: initials, and the portrait over them once it is here.</summary>
    private FrameworkElement Face(long pilot, string name, double size)
    {
        var face = new Grid { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
        face.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(size / 2),
            Background = Ui.RowFill,
            Child = new TextBlock
            {
                Text = Ui.Initials(name),
                Foreground = Ui.Sub,
                FontSize = Ui.MarkSize,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        });
        var picture = new System.Windows.Shapes.Ellipse { Visibility = Visibility.Collapsed };
        face.Children.Add(picture);
        void Show(System.Windows.Media.ImageSource image)
        {
            picture.Fill = new System.Windows.Media.ImageBrush(image) { Stretch = System.Windows.Media.Stretch.UniformToFill };
            picture.Visibility = Visibility.Visible;
        }
        if (!IsPack(_source) && Faces?.Want(pilot, Show) is { } kept) Show(kept);
        return face;
    }

    /// <summary>When a pilot's settings file was last written, as a player says it: "today 21:20", "3 days ago".</summary>
    internal static string LastPlayed(DateTime saved, DateTime? now = null)
    {
        var today = (now ?? DateTime.Now).Date;
        var days = (today - saved.Date).Days;
        return days switch
        {
            <= 0 => L.T("ClientSettingsPlayedToday", saved.ToString("HH:mm")),
            1    => L.T("ClientSettingsPlayedYesterday", saved.ToString("HH:mm")),
            < 60 => L.T("ClientSettingsPlayedDaysAgo", days),
            _    => L.T("ClientSettingsPlayedOn", saved.ToString("dd.MM.yyyy")),
        };
    }

    // ---- 2. to whom --------------------------------------------------------------

    private StackPanel ToStep()
    {
        var body = StepHead(L.T("ClientSettingsStepTo"));

        var pilots = _target!.Characters.Where(c => !IsReferenceHere(c.Id) && InScope(c.Id)).ToList();

        // --- quick ticks -----------------------------------------------------------
        // "All pilots" and every rotation: a press ticks them, a second press
        // unticks them and leaves the rest as it was, and a chip is lit while
        // all its pilots are ticked. "Nobody" went: "all", pressed again, is it.
        var quick = Ui.Row(top: 10);
        _chips.Clear();

        void Chip(string text, string id, IReadOnlyList<long> members)
        {
            if (members.Count == 0) return;
            var chip = Ui.Chip(text, members.All(_pilots.Contains));
            AutomationProperties.SetAutomationId(chip, id);
            chip.Checked += (_, _) => { if (!_syncingChips) Tick(members, true); };
            chip.Unchecked += (_, _) => { if (!_syncingChips) Tick(members, false); };
            chip.Margin = new Thickness(0, 0, 6, 6);
            _chips.Add((chip, members));
            quick.Children.Add(chip);
        }

        Chip(L.T(OpenedSet is null ? "ClientSettingsAllPilots" : "ClientSettingsWholeSet"), "cs.all", pilots.Select(c => c.Id).ToList());

        // A rotation is the usual answer to "which pilots". In a set it is the
        // set that answers.
        foreach (var group in OpenedSet is null ? _config.CharacterGroups : new())
        {
            // A member may be an account: its pilots are the group's too.
            var members = group.Members
                .SelectMany(member => Config.AppConfig.IsAccount(member) ? _config.AccountPilots(member) : new[] { member })
                .SelectMany(name => CharacterNames.IdsOf(name, _names))
                .Where(id => pilots.Any(c => c.Id == id))
                .Distinct()
                .ToList();
            Chip(L.Named(group.Name), "cs.group." + group.Id, members);
        }
        body.Children.Add(quick);

        // --- the pilots, by name -------------------------------------------------------
        // One list, by name: grouped by account it asked the player to think in
        // accounts, which is the one thing they cannot see. Which account a pilot
        // is on is on their "···", and the summary says what it means.
        foreach (var pilot in Sorted(pilots)) body.Children.Add(PilotLine(pilot.Id));

        if (pilots.Count == 0) body.Children.Add(Ui.Hint(L.T("ClientSettingsNobodyToReceive"), top: 10));

        return body;
    }

    /// <summary>The quick-tick chips of the second step, and whose ticks each one stands for.</summary>
    private readonly List<(CheckBox Chip, IReadOnlyList<long> Members)> _chips = new();
    private bool _syncingChips;

    private void Tick(IEnumerable<long> ids, bool on)
    {
        foreach (var id in ids.ToList())
            if (_ticks.TryGetValue(id, out var box)) box.IsChecked = on;
    }

    /// <summary>Lights the chips whose pilots are all ticked, without their ticking anyone.</summary>
    private void SyncChips()
    {
        _syncingChips = true;
        foreach (var (chip, members) in _chips) chip.IsChecked = members.All(_pilots.Contains);
        _syncingChips = false;
    }

    private List<SettingsFile> Sorted(IEnumerable<SettingsFile> pilots) =>
        pilots.OrderBy(c => NameOf(c.Id), StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>
    /// One pilot in the second step, drawn as the sources are: the tick, the
    /// face, the name and under it what is worth knowing - that their file is
    /// already the source's. The whole row is the tick's; the "..." at the end
    /// says which account they are on, or makes them the source.
    /// </summary>
    private Border PilotLine(long pilot)
    {
        var name = NameOf(pilot);
        var like = LikeReference(pilot);

        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(new TextBlock { Text = name, Foreground = like ? Ui.Sub : Ui.Ink, FontSize = Ui.BodySize, TextTrimming = TextTrimming.CharacterEllipsis });
        if (like)
        {
            var same = new TextBlock { Text = L.T("ClientSettingsAlreadyLike"), Foreground = Ui.Faint, FontSize = Ui.CaptionSize };
            AutomationProperties.SetAutomationId(same, "cs.like." + pilot);
            words.Children.Add(same);
        }
        else if (LayoutSets.Of(Memory, _target!.Key, pilot) is { } set && (OpenedSet is null || set.Own.Contains(pilot.ToString())))
        {
            // Among everybody, which set they are in; inside it, that they keep their own.
            var word = new TextBlock
            {
                Text = OpenedSet is null ? L.T("ClientSettingsInSet", set.Name) : L.T("ClientSettingsOwnLayout"),
                Foreground = Ui.Faint, FontSize = Ui.CaptionSize, TextTrimming = TextTrimming.CharacterEllipsis,
            };
            AutomationProperties.SetAutomationId(word, "cs.inset." + pilot);
            words.Children.Add(word);
        }

        var inside = new DockPanel { LastChildFill = true };
        var face = Face(pilot, name, 24);
        face.Margin = new Thickness(Ui.Gap1, 0, Ui.Gap2, 0);
        DockPanel.SetDock(face, Dock.Left);
        inside.Children.Add(face);
        inside.Children.Add(words);

        var box = Ui.MakeTick(new CheckBox
        {
            Content = inside,
            IsChecked = _pilots.Contains(pilot),
            VerticalAlignment = VerticalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        });
        AutomationProperties.SetAutomationId(box, "cs.tick.pilot." + pilot);
        AutomationProperties.SetName(box, name);
        box.Checked += (_, _) => { _pilots.Add(pilot); _toldWho = true; UpdateSummary(); };
        box.Unchecked += (_, _) => { _pilots.Remove(pilot); _toldWho = true; UpdateSummary(); };
        _ticks[pilot] = box;

        var menu = Link("···", () => AccountMenu(pilot).IsOpen = true, quiet: true);
        AutomationProperties.SetAutomationId(menu, "cs.pilot.menu." + pilot);

        var line = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(menu, Dock.Right);
        line.Children.Add(menu);
        line.Children.Add(box);

        var row = new Border { Child = line, Padding = new Thickness(Ui.Gap1, 3, Ui.Gap1, 3), CornerRadius = new CornerRadius(6), Background = System.Windows.Media.Brushes.Transparent };
        row.MouseEnter += (_, _) => row.Background = Ui.RowFill;
        row.MouseLeave += (_, _) => row.Background = System.Windows.Media.Brushes.Transparent;
        return row;
    }

    /// <summary>
    /// What can be said about a pilot from their row: make them the one to copy
    /// from, and which account they are on - the player's word outranks what the
    /// tool worked out, and "I do not know" drops the guess.
    /// </summary>
    private ContextMenu AccountMenu(long pilot)
    {
        var menu = new ContextMenu { Background = Ui.PopupFill, Foreground = Ui.Ink, BorderBrush = Ui.BlockEdge };

        if (_source?.Characters.Any(c => c.Id == pilot) == true && pilot != _reference)
        {
            var make = new MenuItem { Header = L.T("ClientSettingsMakeReference"), Foreground = Ui.Ink };
            make.Click += (_, _) => MakeReference(pilot);
            menu.Items.Add(make);
            menu.Items.Add(new Separator());
        }

        AddSetItems(menu, pilot);
        menu.Items.Add(new MenuItem { Header = L.T("ClientSettingsAccount"), IsEnabled = false, Foreground = Ui.Faint });

        var accounts = new[] { _source, _target }.Where(p => p is not null && !IsPack(p)).SelectMany(p => p!.Accounts)
            .DistinctBy(a => a.Id).OrderByDescending(a => a.Modified).ToList();
        var answer = AccountEvidence.Resolve(Memory, pilot);

        foreach (var account in accounts)
        {
            var item = new MenuItem
            {
                Header = AccountName(account, without: pilot),
                IsCheckable = true,
                IsChecked = answer.Account == account.Id,
                Foreground = Ui.Ink,
            };
            var id = account.Id;
            item.Click += (_, _) => SetAccount(pilot, id);
            menu.Items.Add(item);
        }

        var unknown = new MenuItem
        {
            Header = L.T("ClientSettingsWhoUnknown"),
            IsCheckable = true,
            IsChecked = answer.Account is null,
            Foreground = Ui.Ink,
        };
        unknown.Click += (_, _) => SetAccount(pilot, null);
        menu.Items.Add(unknown);

        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem
        {
            Header = answer.Source switch
            {
                AccountSource.Said   => L.T("ClientSettingsRefSaid"),
                AccountSource.Learnt => L.T("ClientSettingsRefLearnt", answer.Times),
                _                    => L.T("ClientSettingsWhoNone"),
            },
            IsEnabled = false,
            Foreground = Ui.Faint,
        });

        return menu;
    }

    /// <summary>
    /// The account a pilot is on in words: "same account as Fake Pilot 14" - a
    /// number alone means nothing to anyone - or the number when the pilot is
    /// alone on it, or that it is not known yet.
    /// </summary>
    private string AccountLine(long pilot, long? account)
    {
        if (account is not { } id) return L.T("ClientSettingsSubUnknown");

        var others = AccountEvidence.PilotsOf(Memory, id, Everyone().Select(c => c.Id))
            .Where(p => p != pilot)
            .Select(NameOf)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return others.Count switch
        {
            0 => L.T("ClientSettingsAccountId", id),
            1 => L.T("ClientSettingsSubWith", others[0]),
            _ => L.T("ClientSettingsSubWithMany", others[0], others.Count - 1),
        };
    }

    /// <summary>A word that acts when clicked: amber, or the faint of a quiet one.</summary>
    private static TextBlock Link(string text, Action click, bool quiet = false)
    {
        var link = new TextBlock
        {
            Text = text,
            Foreground = quiet ? Ui.Sub : Ui.Ailing,
            FontSize = quiet ? 13 : 11,
            Cursor = System.Windows.Input.Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 2, 0),
        };
        link.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
        return link;
    }

    // ---- 3. what happens ---------------------------------------------------------

    private StackPanel WhatStep()
    {
        var body = StepHead(L.T("ClientSettingsStepWhat"));

        // What to carry: the game keeps a pilot's settings in two files - the
        // windows are one, the overview, keys and sound the account's other.
        // They go whole, except that the windows can leave each pilot's chat
        // windows as they are. A line each says what is in it.
        var windows = Ui.SettingSwitch(L.T("ClientSettingsCarryWindows"), Memory.WithWindows);
        AutomationProperties.SetAutomationId(windows, "cs.with-windows");
        // The pilot's own chat windows can stay: a switch of the windows' half,
        // so it is only there to press while the windows are carried.
        var chat = Ui.SettingSwitch(L.T("ClientSettingsKeepChat"), Memory.KeepChat);
        AutomationProperties.SetAutomationId(chat, "cs.keep-chat");
        chat.IsEnabled = Memory.WithWindows;
        chat.Checked += (_, _) => { Memory.KeepChat = true; _save(); UpdateSummary(); };
        chat.Unchecked += (_, _) => { Memory.KeepChat = false; _save(); UpdateSummary(); };

        windows.Checked += (_, _) => { Memory.WithWindows = true; chat.IsEnabled = true; _save(); UpdateSummary(); };
        windows.Unchecked += (_, _) => { Memory.WithWindows = false; chat.IsEnabled = false; _save(); UpdateSummary(); };

        var account = Ui.SettingSwitch(L.T("ClientSettingsCarryAccount"), Memory.WithAccount);
        AutomationProperties.SetAutomationId(account, "cs.with-account");
        account.Checked += (_, _) => { Memory.WithAccount = true; _save(); UpdateSummary(); };
        account.Unchecked += (_, _) => { Memory.WithAccount = false; _save(); UpdateSummary(); };

        var carry = new StackPanel { Margin = new Thickness(0, 8, 0, 4) };
        carry.Children.Add(Ui.SettingLine(L.T("ClientSettingsCarryWindows"), L.T("ClientSettingsCarryWindowsLine"), windows, first: true));
        carry.Children.Add(Ui.SettingLine(L.T("ClientSettingsKeepChat"), L.T("ClientSettingsKeepChatLine"), chat));
        carry.Children.Add(Ui.SettingLine(L.T("ClientSettingsCarryAccount"), L.T("ClientSettingsCarryAccountLine"), account));
        body.Children.Add(carry);

        _summary = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        AutomationProperties.SetAutomationId(_summary, "cs.summary");
        body.Children.Add(_summary);


        if (_said.Length > 0)
        {
            var said = Ui.Text(_said);
            said.Margin = new Thickness(0, 12, 0, 0);
            said.Foreground = _saidBad ? Ui.Ailing : Ui.Live;
            body.Children.Add(said);
        }

        return body;
    }
}
