using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Automation.Provider;
using System.Windows.Automation.Peers;
using System.Windows.Automation;
using System.Windows.Media;
using OctoPreview.Config;
using OctoPreview.Localization;
using OctoPreview.Logs.Query;
using OctoPreview.Logs.Report;

namespace OctoPreview.Controls;

/// <summary>
/// The left pane: which period, which kinds of line, which pilots, and saving
/// the logs to a file; the button that reads the folder is in the page's head.
/// The search's chips are here too.
/// </summary>
public sealed partial class LogToolPanel
{
    private readonly ReportSettings _settings;
    private readonly Func<IReadOnlyList<string>> _knownPilots;
    private readonly Action _save;

    /// <summary>One row per pilot the tool has ever seen, ticked when chosen. None ticked means everyone.</summary>
    private readonly StackPanel _pilots = new();
    private readonly Dictionary<string, (Ui.ListRow Row, TextBlock Tick)> _pilotRows = new(StringComparer.OrdinalIgnoreCase);
    private readonly TextBlock _pilotsAll = Ui.Hint(L.T("ReportPilotsAll"), top: 2);

    /// <summary>The pilots' portraits, when the window has them.</summary>
    public Clients.Portraits? Faces { get; set; }

    /// <summary>Who is in the game now: their lamps are lit.</summary>
    public Func<IReadOnlyCollection<string>>? Live { get; set; }
    private readonly CheckBox _combat = new();
    private readonly CheckBox _mining = new();
    private readonly CheckBox _navigation = new();
    private readonly CheckBox _other = new();
    private readonly CheckBox _chat = new();
    /// <summary>The page's one main button: build the report.</summary>
    private readonly Button _refresh = Ui.Primary(new Button());
    private readonly Button _cancel = new();
    private readonly TextBlock _refreshNote = new();

    /// <summary>The two ends of "own dates". Shown under the period only while that is the period.</summary>
    private readonly WrapPanel _dates = new();
    private bool _busy;

    private readonly ColumnDefinition _navColumn = new() { Width = new GridLength(300) };

    private static readonly ReportPeriod[] Periods =
    {
        ReportPeriod.LastFight, ReportPeriod.Today, ReportPeriod.Yesterday, ReportPeriod.Week,
        ReportPeriod.Month, ReportPeriod.Quarter, ReportPeriod.Custom,
    };

    /// <summary>"Build report": the page's main button, shown in its head.</summary>
    public Button HeaderAction => _refresh;

    /// <summary>
    /// What the button and the line under the totals say. Called by the host,
    /// which is the only one who knows whether a build is running and what the
    /// last one came to.
    /// </summary>
    public void SetRefreshState(bool busy, string note)
    {
        _busy = busy;
        _cancel.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        _refreshNote.Text = note;
        Validate();
    }

    /// <summary>
    /// Whether the period is a period. The presets always are; "own dates"
    /// is one only when both ends are set and in order. Nothing is built
    /// otherwise, and the line beside the button says why.
    /// </summary>
    private bool PeriodIsSet()
    {
        if (_settings.Period != ReportPeriod.Custom) return true;

        var from = Moment(_range.From, _fromTime, endOfDay: false);
        var to = Moment(_range.To ?? _range.From, _toTime, endOfDay: true);
        return from is not null && to is not null && from < to;
    }

    private bool Custom => _settings.Period == ReportPeriod.Custom;

    private void Validate()
    {
        var ok = PeriodIsSet();
        _dates.Visibility = Custom ? Visibility.Visible : Visibility.Collapsed;
        _refresh.IsEnabled = !_busy && ok;
        _export.IsEnabled = !_exporting && ok;

        // The button itself says what it is waiting for. A note beside a grey
        // button is read second; the button is read first.
        _refresh.Content = L.T(_busy ? "LogRefreshing" : ok ? "LogRefresh" : "ReportPickDates");
        if (!ok && !_busy) _refreshNote.Text = "";
    }

    /// <summary>How far the running build has got. On the UI thread.</summary>
    public void SetProgress(int done, int total)
    {
        if (_busy) _refreshNote.Text = L.T("ReportProgress", done, total);
    }

    /// <summary>
    /// The pilots the period picker offers: the ones in the game now and the
    /// ones the last report saw. Called by the host when the roster changes.
    /// </summary>
    public void RefreshPilots()
    {
        var names = new SortedSet<string>(_knownPilots(), StringComparer.OrdinalIgnoreCase);
        foreach (var name in _indexProvider().Characters) names.Add(name);
        foreach (var name in _settings.Pilots) names.Add(name);
        var live = new HashSet<string>(Live?.Invoke() ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);

        // Same set as before: nothing to rebuild, and rebuilding would blink.
        if (_pilotRows.Count == names.Count && names.All(_pilotRows.ContainsKey))
        {
            foreach (var (name, (row, _)) in _pilotRows) row.Lamp!.Fill = live.Contains(name) ? Ui.Live : Ui.Sleeping;
            PaintPilots();
            return;
        }

        _pilots.Children.Clear();
        _pilotRows.Clear();

        foreach (var name in names)
        {
            var captured = name;
            var tick = Ui.Glyph("\uE73E", 12, Ui.Accent);
            tick.Margin = new Thickness(Ui.Gap2, 0, Ui.Gap1, 0);
            var row = Ui.ListItem(name, () => TogglePilot(captured), live.Contains(name) ? Ui.Live : Ui.Sleeping, trailing: tick, face: true);
            AutomationProperties.SetAutomationId(row.Root, "report.pilot");
            if (Faces?.Want(name, picture => row.ShowFace(picture)) is { } kept) row.ShowFace(kept);
            _pilotRows[name] = (row, tick);
            _pilots.Children.Add(row.Root);
        }
        PaintPilots();
    }

    private bool Chosen(string name) => _settings.Pilots.Contains(name, StringComparer.OrdinalIgnoreCase);

    /// <summary>The chosen pilots lit and ticked; with none, the line that says it is everyone.</summary>
    private void PaintPilots()
    {
        foreach (var (name, (row, tick)) in _pilotRows)
        {
            var on = Chosen(name);
            row.Paint(on);
            tick.Visibility = on ? Visibility.Visible : Visibility.Hidden;
        }
        _pilotsAll.Visibility = _settings.Pilots.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void TogglePilot(string name)
    {
        var at = _settings.Pilots.FindIndex(p => string.Equals(p, name, StringComparison.OrdinalIgnoreCase));
        if (at >= 0) _settings.Pilots.RemoveAt(at);
        else _settings.Pilots.Add(name);
        _save();

        PaintPilots();
        FiltersChanged();
    }

    /// <summary>
    /// What the controls ask for, as a request. "Own dates" takes the two date
    /// fields below, which the search also reads - so the report and the
    /// search agree on the period without being told twice. Both empty means
    /// everything there is.
    /// </summary>
    public ReportRequest Request()
    {
        var period = _settings.Period;
        DateTime from, to;

        if (period.Range(DateTime.UtcNow) is { } range)
        {
            (from, to) = range;
        }
        else
        {
            // Both ends, always. An open end would mean "everything there is",
            // and on a folder of years that is the gigabyte the report exists
            // to never read by accident. The button stays off until both are set.
            from = Moment(_range.From, _fromTime, endOfDay: false) ?? throw new InvalidOperationException("no start date");
            to   = Moment(_range.To ?? _range.From, _toTime, endOfDay: true)   ?? throw new InvalidOperationException("no end date");
        }

        // Lit chips are the pilots; no lit chip is everyone.
        var pilots = _settings.Pilots.Count == 0
            ? null
            : new HashSet<string>(_settings.Pilots, StringComparer.OrdinalIgnoreCase);

        var kinds = ReportKinds.None;
        if (_combat.IsChecked == true)     kinds |= ReportKinds.Combat;
        if (_mining.IsChecked == true)     kinds |= ReportKinds.Mining;
        if (_navigation.IsChecked == true) kinds |= ReportKinds.Navigation;
        if (_other.IsChecked == true)      kinds |= ReportKinds.Other;

        return new ReportRequest(from, to, pilots, kinds, _chat.IsChecked == true);
    }

    /// <summary>
    /// The left pane: what the report reads. The period first - it is what
    /// changes most - then the kinds of line, then the pilots, who can be many;
    /// saving the logs to a file in its foot. The build button is in the head.
    /// </summary>
    private void BuildReportBlock()
    {
        var body = new StackPanel { Margin = new Thickness(Ui.Gap2, 0, Ui.ScrollGutter, Ui.Gap3) };

        // ---- the period: one of a few, as chips ------------------------------------
        body.Children.Add(Ui.ListSection(L.T("ReportPeriod"), first: true));
        var periods = new WrapPanel { Margin = new Thickness(4, 0, 0, 0) };
        foreach (var period in Periods)
        {
            var choice = Ui.MakeChip(new RadioButton
            {
                GroupName = "log-period",
                Content = L.T("Period" + period),
                IsChecked = _settings.Period == period,
                Margin = new Thickness(0, 0, Ui.Gap1 + 2, Ui.Gap1 + 2),
            });
            AutomationProperties.SetAutomationId(choice, "period." + period);
            var captured = period;
            choice.Checked += (_, _) =>
            {
                _settings.Period = captured;
                _save();

                // The dates only mean something under "own dates"; anywhere else
                // they would quietly narrow the search inside a preset report.
                if (Custom) WriteRange();
                else Rewrite(q => QueryEdit.SetField(QueryEdit.SetField(q, "since", null), "until", null));

                Validate();
                FiltersChanged();
            };
            periods.Children.Add(choice);
        }
        body.Children.Add(periods);

        // Under the period, and only for "own dates": one span of days, two
        // clicks on a month, and a time at either end for whoever needs it. A
        // date with no time means the whole day.
        _dates.Margin = new Thickness(4, Ui.Gap1, 0, 0);
        _range.VerticalAlignment = VerticalAlignment.Center;
        _range.Margin = new Thickness(0, 0, Ui.Gap3, 4);
        _range.Changed += () => { if (!_syncing) WriteRange(); Validate(); FiltersChanged(); };
        _dates.Children.Add(_range);
        var times = new WrapPanel();
        times.Children.Add(Ui.InlineCaption(L.T("RangeFromTime")));
        times.Children.Add(Clock(_fromTime));
        times.Children.Add(Ui.InlineCaption(L.T("RangeToTime")));
        times.Children.Add(Clock(_toTime));
        _dates.Children.Add(times);
        body.Children.Add(_dates);

        // ---- the kinds of line the full report reads ---------------------------------
        body.Children.Add(Ui.ListSection(L.T("ReportInclude"), first: false));
        var kinds = new WrapPanel { Margin = new Thickness(4, 0, 0, 0) };
        foreach (var (box, caption, kind) in new[]
                 {
                     (_combat, "KindsCombat", ReportKinds.Combat),
                     (_mining, "KindsMining", ReportKinds.Mining),
                     (_navigation, "KindsNavigation", ReportKinds.Navigation),
                     (_other, "KindsOther", ReportKinds.Other),
                 })
        {
            box.Content = L.T(caption);
            box.IsChecked = (_settings.Kinds & kind) != 0;
            Ui.MakeChip(box);
            box.Margin = new Thickness(0, 0, Ui.Gap1 + 2, Ui.Gap1 + 2);
            var captured = kind;
            box.Checked   += (_, _) => { _settings.Kinds |= captured; _save(); };
            box.Unchecked += (_, _) => { _settings.Kinds &= ~captured; _save(); };
            kinds.Children.Add(box);
        }

        _chat.Content = L.T("KindsChat");
        _chat.IsChecked = _settings.IncludeChat;
        Ui.MakeChip(_chat);
        _chat.Margin = new Thickness(0, 0, Ui.Gap1 + 2, Ui.Gap1 + 2);
        _chat.Checked   += (_, _) => { _settings.IncludeChat = true;  _save(); };
        _chat.Unchecked += (_, _) => { _settings.IncludeChat = false; _save(); };
        kinds.Children.Add(_chat);
        body.Children.Add(kinds);

        // ---- the pilots: every one the tool has ever seen, ticked when chosen ------
        // A dropdown could hold one; a fleet report wants three.
        body.Children.Add(Ui.ListSection(L.T("ReportPilots"), first: false));
        body.Children.Add(_pilots);
        _pilotsAll.Margin = new Thickness(4, 2, 0, 0);
        body.Children.Add(_pilotsAll);

        var title = new TextBlock
        {
            Text = L.T("ReportSection"),
            Foreground = Ui.Ink,
            FontSize = Ui.BodySize,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var head = new Border { Child = title, Height = 40, Margin = new Thickness(Ui.PaneInset, 4, Ui.PaneInset, 0) };

        _refresh.Click += (_, _) =>
        {
            if (!PeriodIsSet()) return;
            _reportAsking = (_settings.Kinds & ReportKinds.Combat) != 0 ? FilterKey : null;
            _quickPending = null;
            ShowLines(true);
            BuildRequested?.Invoke(Request());
        };

        var navigator = Ui.Pane(head, Ui.PaneScroll(body), BuildExportRow());
        navigator.Margin = new Thickness(0, 0, Ui.PaneGap, 0);
        AutomationProperties.SetAutomationId(navigator, "report.settings");
        Children.Add(navigator);

        RefreshPilots();
        Validate();
    }

    // ---- chips --------------------------------------------------------------

    /// <summary>What a quick filter is doing to the query.</summary>
    private enum ChipState
    {
        Off,

        /// <summary>Its value is in the field: show me these.</summary>
        Included,

        /// <summary>Its value is in the negated field: show me anything but these.</summary>
        Excluded,
    }

    /// <summary>
    /// A quick filter that shows what it is doing.
    ///
    /// Left click wants a kind, right click refuses one. The two are opposite ends
    /// of the same switch rather than separate controls, because that is how they
    /// read in the query as well: kind:decloak against -kind:decloak.
    ///
    /// Built out of a Border rather than a ToggleButton because the whole point is
    /// the colour: a themed button keeps its own background, and the pressed state
    /// ends up as a barely visible outline. Shaped like the character cards in the
    /// group builder so that two places in the same window that both mean "a thing
    /// you click" do not look like they came from different programs.
    /// </summary>
    private sealed class Chip : Border
    {
        private readonly TextBlock _label = new();
        private readonly TextBlock _tick = new() { Text = "\uE73E", FontFamily = Ui.IconFont, FontSize = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        private readonly Border _dot = new() { Width = 7, Height = 7, CornerRadius = new CornerRadius(3.5), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        private readonly Brush _wash;
        private readonly Brush _colour;
        private readonly Brush _muted;
        private readonly Action _include;
        private readonly Action _exclude;
        private ChipState _state = ChipState.Off;
        private bool _hovered;

        public string Caption { get; }

        /// <summary>Reads the query and says what this filter is doing in it.</summary>
        public Func<string, ChipState> StateOf { get; }

        public Chip(string caption, Func<string, ChipState> stateOf, Brush colour,
                    Action include, Action exclude)
        {
            Caption = caption;
            StateOf = stateOf;
            _colour = colour;
            _include = include;
            _exclude = exclude;

            _muted = colour is SolidColorBrush solid ? Faded(solid.Color) : colour;
            _wash = colour is SolidColorBrush tint ? Ui.Frozen(Color.FromArgb(0x2A, tint.Color.R, tint.Color.G, tint.Color.B)) : Ui.RowFill;

            // The chips of the rest of the window: a rounded outline, the words,
            // and when on a tick and a wash of its colour. A filter's colour stays
            // as a dot before its word; a pilot, in the accent, needs none.
            _label.Text = caption;
            _label.FontSize = Ui.CaptionSize;
            _label.VerticalAlignment = VerticalAlignment.Center;
            _dot.Background = colour;
            _dot.Visibility = ReferenceEquals(colour, Ui.Accent) ? Visibility.Collapsed : Visibility.Visible;
            var face = new StackPanel { Orientation = Orientation.Horizontal };
            face.Children.Add(_tick);
            face.Children.Add(_dot);
            face.Children.Add(_label);
            Child = face;

            CornerRadius = new CornerRadius(12);
            BorderThickness = new Thickness(1);
            Padding = new Thickness(10, 3, 10, 3);
            Margin = new Thickness(0, 0, Ui.Gap1 + 2, Ui.Gap1 + 2);
            Cursor = System.Windows.Input.Cursors.Hand;

            // A hand-drawn control still has to be a control: focusable, operable
            // from the keyboard, and visible to anything reading the window.
            Focusable = true;
            AutomationProperties.SetName(this, caption);

            MouseEnter += (_, _) => { _hovered = true; Paint(); };
            MouseLeave += (_, _) => { _hovered = false; Paint(); };
            MouseLeftButtonUp += (_, _) => _include();
            MouseRightButtonUp += (_, e) => { _exclude(); e.Handled = true; };
            KeyDown += (_, e) =>
            {
                if (e.Key is not (System.Windows.Input.Key.Space or System.Windows.Input.Key.Enter)) return;

                // Shift is the keyboard's right button here.
                if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) _exclude();
                else _include();

                e.Handled = true;
            };

            Paint();
        }

        private static Brush Faded(Color c)
        {
            var b = new SolidColorBrush(Color.FromArgb(150, c.R, c.G, c.B));
            b.Freeze();
            return b;
        }

        public void SetState(ChipState state)
        {
            if (_state == state) return;
            _state = state;
            Paint();
        }

        private void Paint()
        {
            _tick.Visibility = _state == ChipState.Included ? Visibility.Visible : Visibility.Collapsed;
            _tick.Foreground = _colour;
            _label.TextDecorations = _state == ChipState.Excluded ? TextDecorations.Strikethrough : null;
            Opacity = 1.0;

            switch (_state)
            {
                case ChipState.Included:
                    Background = _wash;
                    BorderBrush = _colour;
                    _label.Foreground = Ui.Ink;
                    return;

                case ChipState.Excluded:
                    // Struck through and dimmed: the eye reads "not this" before it
                    // reads the word.
                    Background = Brushes.Transparent;
                    BorderBrush = _muted;
                    _label.Foreground = _muted;
                    return;

                default:
                    Background = Brushes.Transparent;
                    BorderBrush = _hovered ? Ui.Sub : Ui.FieldEdge;
                    _label.Foreground = _hovered ? Ui.Ink : Ui.Sub;
                    return;
            }
        }
    }

    /// <summary>
    /// The chips exist so that nobody has to learn the syntax to get value out of
    /// the box. Clicking one writes the expression it stands for, which is also how
    /// the syntax gets taught: you see what your click turned into.
    /// </summary>
    private void BuildChips()
    {
        var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };

        // Kind chips share one kind: term and add themselves to its comma list, so
        // switching two of them on means "either", which is what a person clicking
        // two filters means. Two separate kind: terms would be an AND, and nothing
        // is both damage and a decloak. Exclusions gather the same way in -kind:,
        // where a comma list reads as "none of these".
        void Kind(string caption, string value, Brush colour)
        {
            var chip = new Chip(caption,
                q => QueryEdit.HasFieldValue(q, "kind", value) ? ChipState.Included
                   : QueryEdit.HasFieldValue(q, "kind", value, negated: true) ? ChipState.Excluded
                   : ChipState.Off,
                colour,
                () => Rewrite(q => QueryEdit.ToggleFieldValue(q, "kind", value)),
                () => Rewrite(q => QueryEdit.ToggleFieldValue(q, "kind", value, negated: true)));

            _chips.Add(chip);
            chips.Children.Add(chip);
        }

        Kind(L.T("ChipDamageIn"),  "damage-in",    ColDamageIn);
        Kind(L.T("ChipDamageOut"), "damage-out",   ColDamageOut);
        Kind(L.T("ChipRepIn"),     "rep-in",       ColLogi);
        Kind(L.T("ChipRepOut"),    "rep-out",      ColLogiOut);
        Kind(L.T("ChipTackle"),    "tackle-on-us", ColTackle);
        Kind(L.T("ChipDecloak"),   "decloak",      ColDecloak);
        Kind(L.T("ChipMove"),      "move",         ColMove);
        Kind(L.T("ChipMining"),    "mining",       ColMining);
        Kind(L.T("ChipChat"),      "chat",         ColChat);

        // The query language - char: kind: who: - behind a button: it is how the
        // chips work, and it is worth having, but it is not what the page is for.
        var advanced = Ui.SmallButton(AdvancedCaption());
        advanced.Margin = new Thickness(8, 0, 0, 4);
        advanced.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetAutomationId(advanced, "log.advanced");
        advanced.Click += (_, _) =>
        {
            _advanced = !_advanced;
            ShowAdvanced();
            advanced.Content = AdvancedCaption();
        };
        chips.Children.Add(advanced);

        SetRow(chips, 2);
        _lines.Children.Add(chips);
        ShowAdvanced();
    }

    /// <summary>The query box and the system field are open.</summary>
    private bool _advanced;

    private string AdvancedCaption() => L.T("AdvancedSearch") + (_advanced ? "  ▴" : "  ▾");

    private void ShowAdvanced()
    {
        var shown = _advanced ? Visibility.Visible : Visibility.Collapsed;
        if (_queryRow is not null) _queryRow.Visibility = shown;
    }
}
