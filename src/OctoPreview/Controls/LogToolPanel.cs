using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using OctoPreview.Config;
using OctoPreview.Localization;
using OctoPreview.Logs.Index;
using OctoPreview.Logs.Query;
using OctoPreview.Logs.Report;

namespace OctoPreview.Controls;

/// <summary>
/// The Log tool: one expression, the whole folder, and the answer as you type.
///
/// The list is virtualised over the match array rather than over materialised rows.
/// Half a million hits is a normal result here - "show me every line" is a real
/// query - and building half a million objects to show forty of them is the
/// difference between a tool that opens instantly and one that hangs.
/// </summary>
/// <remarks>
/// Two panes, as on the rest of the logs page (owner, 08.12: the reports in the
/// common style): on the left what the report reads - period, kinds, pilots,
/// and saving the logs to a file - in LogToolPanel.Report.cs; on the right the
/// totals or the lines, under a switch in the pane's head, in
/// LogToolPanel.Panes.cs. This file is the frame, the query row and the
/// filters; the quick totals are in LogToolPanel.Quick.cs, the result list
/// with its selection and copying in LogToolPanel.Results.cs, and the search
/// itself in LogToolPanel.Search.cs.
/// </remarks>
public sealed partial class LogToolPanel : Grid
{
    private readonly Func<LogIndex> _indexProvider;
    private readonly QueryBox _box = new();
    private readonly ListBox _results = new();
    private readonly TextBlock _stats = new();
    private readonly TextBlock _hint = new();
    private readonly DispatcherTimer _debounce;

    /// <summary>The days of "own dates", picked as one span.</summary>
    private readonly RangePicker _range = new();

    private readonly HintBox _fromTime = new(L.T("TimeHint"), 62);
    private readonly HintBox _toTime = new(L.T("TimeHint"), 62);
    private readonly List<Chip> _chips = new();
    private CancellationTokenSource? _running;
    private readonly DispatcherTimer _sweep;
    private int _anchor = -1;
    private int _low = -1;
    private int _high = -1;

    /// <summary>Stops the controls writing back into the query while they are being
    /// filled in from it.</summary>
    private bool _syncing;

    // The query line, folded under "advanced search".
    private FrameworkElement? _queryRow;

    /// <summary>Raised when the player presses the button: build this.</summary>
    public event Action<ReportRequest>? BuildRequested;

    /// <summary>Raised when the player stops a build that is running.</summary>
    public event Action? CancelRequested;

    public LogToolPanel(Func<LogIndex> indexProvider, ReportSettings settings,
                        Func<IReadOnlyList<string>> knownPilots, Action save)
    {
        _indexProvider = indexProvider;
        _settings = settings;
        _knownPilots = knownPilots;
        _save = save;

        ColumnDefinitions.Add(_navColumn);
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        _lines.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // query
        _lines.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // tags
        _lines.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // chips
        _lines.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _lines.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // stats

        BuildReportBlock();
        BuildQueryRow();
        BuildFilterRow();
        BuildChips();
        BuildResults();
        BuildStats();
        _cards = BuildCards();
        BuildViews();

        // The same left column as the sessions' list, so the page does not jump
        // when "Reports" is pressed.
        SizeChanged += (_, e) => _navColumn.Width = new GridLength(Math.Clamp(e.NewSize.Width * 0.30, 250, 340));

        _debounce = new DispatcherTimer(DispatcherPriority.Background)
        {
            // Long enough that a fast typist runs one search instead of nine, short
            // enough that it still feels like the list is following the keyboard.
            Interval = TimeSpan.FromMilliseconds(180),
        };
        _debounce.Tick += (_, _) => { _debounce.Stop(); Search(); };

        // While the button is held the pointer may sit still past the edge of the
        // list, and MouseMove says nothing then. The timer is what keeps the list
        // creeping under it.
        _sweep = new DispatcherTimer(DispatcherPriority.Input)
        {
            Interval = TimeSpan.FromMilliseconds(60),
        };
        _sweep.Tick += (_, _) => Sweep();

        // Ctrl+C as the command rather than a KeyDown handler: keyboard focus lands
        // on the realised row, not on the list, and a handler hung off the list only
        // sees the key if nothing in between swallows it first. The command reaches
        // it from anywhere inside the panel.
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Copy,
            (_, e) => { Copy(textOnly: false); e.Handled = true; }));
        InputBindings.Add(new KeyBinding(ApplicationCommands.Copy, Key.C, ModifierKeys.Control));

        _box.QueryChanged += _ =>
        {
            SyncFilters();
            _debounce.Stop();
            _debounce.Start();
        };
        _box.Submitted += () => { _debounce.Stop(); Search(); };
    }

    /// <summary>Called when a report has replaced the last one.</summary>
    public void IndexChanged() => Dispatcher.BeginInvoke(() =>
    {
        RefreshPilots();
        Search();
        QuickIndexChanged();
    });

    // ---- layout ------------------------------------------------------------

    // "Make a rule" stood beside the query until 16.11 and only posted the
    // query to the notification feed: no dead buttons (owner). It comes back
    // with a rule editor that makes the rule.
    private void BuildQueryRow()
    {
        var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        SetColumn(_box, 0);
        row.Children.Add(_box);

        SetRow(row, 0);
        _lines.Children.Add(row);
        _queryRow = row;
    }

    // ---- character and time slice ------------------------------------------

    /// <summary>
    /// The dropdown and the two date pickers write into the query text like
    /// everything else. Nothing here holds a condition of its own - a picker with
    /// private state would be a condition that vanishes when the expression is
    /// saved as a rule.
    /// </summary>
    private void BuildFilterRow()
    {
        // The tags: the player's own terms, always in view. The system field that
        // stood here is a tag now - a system's name, offered as it is typed.
        var row = BuildTagRow();
        SetRow(row, 1);
        _lines.Children.Add(row);
    }

    private HintBox Clock(HintBox box)
    {
        box.Margin = new Thickness(0, 0, 12, 4);
        box.VerticalAlignment = VerticalAlignment.Center;

        // On commit, not on every keystroke: rewriting the query halfway through
        // typing "09:3" would search a different hour.
        box.Committed += () => { if (!_syncing) WriteRange(); Validate(); };
        return box;
    }

    /// <summary>Turns whatever the four controls hold into since:/until: terms - under "own dates" only.</summary>
    private void WriteRange()
    {
        if (!Custom) return;

        var since = Moment(_range.From, _fromTime, endOfDay: false);
        var until = Moment(_range.To ?? _range.From, _toTime, endOfDay: true);

        Rewrite(q =>
        {
            q = QueryEdit.SetField(q, "since", since is null ? null : QueryLanguage.FormatMoment(since.Value));
            q = QueryEdit.SetField(q, "until", until is null ? null : QueryLanguage.FormatMoment(until.Value));
            return q;
        });
    }

    /// <summary>
    /// A date with no time means the whole day. For the upper bound that has to be
    /// the following midnight, or picking the same day at both ends would select
    /// nothing at all.
    /// </summary>
    private static DateTime? Moment(DateTime? date, HintBox time, bool endOfDay)
    {
        if (date is not { } day) return null;

        // "9:30", "21:05", or a bare hour. Not TimeSpan.TryParse: it reads a
        // bare number as DAYS, and "9" moved the picked date nine days on.
        var typed = time.Text.Trim();
        if (TimeSpan.TryParseExact(typed, new[] { "h\\:mm", "hh\\:mm" }, CultureInfo.InvariantCulture, out var clock)
            && clock < TimeSpan.FromDays(1))
            return day.Date + clock;
        if (int.TryParse(typed, NumberStyles.None, CultureInfo.InvariantCulture, out var hour) && hour is >= 0 and <= 23)
            return day.Date.AddHours(hour);

        return endOfDay ? day.Date.AddDays(1) : day.Date;
    }

    /// <summary>Fills the controls in from the query, without writing back.</summary>
    private void SyncFilters()
    {
        _syncing = true;
        try
        {
            var query = _box.Query;

            var from = Fill(_fromTime, QueryEdit.GetField(query, "since"), endOfDay: false);
            var to = Fill(_toTime, QueryEdit.GetField(query, "until"), endOfDay: true);
            _range.Set(from, to);
            ShowTags(query);

            foreach (var chip in _chips) chip.SetState(chip.StateOf(query));
        }
        finally { _syncing = false; }
    }

    /// <summary>The day a since:/until: term names, with its time put in the time field; null when there is none.</summary>
    private static DateTime? Fill(HintBox time, string? value, bool endOfDay)
    {
        var moment = value is null ? null : QueryLanguage.ParseMoment(value);
        if (moment is null)
        {
            time.Text = "";
            return null;
        }

        // The upper bound was written as the next midnight; show it back as the day
        // the player actually picked.
        var shown = endOfDay && moment.Value.TimeOfDay == TimeSpan.Zero
            ? moment.Value.AddDays(-1)
            : moment.Value;

        time.Text = shown.TimeOfDay == TimeSpan.Zero ? "" : shown.ToString("HH\\:mm");
        return shown.Date;
    }

    private void Rewrite(Func<string, string> edit)
    {
        _box.Query = edit(_box.Query);
    }
}
