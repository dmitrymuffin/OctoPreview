using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using OctoPreview.Localization;
using OctoPreview.Logs.Report;

namespace OctoPreview.Controls;

/// <summary>
/// The quick reports: a pilot, a period, and a button per question - how much
/// did I do, who shot me, who repaired me. One click reads the logs for that
/// pilot and period through the same report the block below builds; every
/// button after it, on the same pilot and period, answers from what is
/// already read.
/// </summary>
public sealed partial class LogToolPanel
{
    // The quick reports, one card each, under the page's one line of pilots
    // and period. A card is the button and, once the logs are read, the answer:
    // its total on it, its tables under the cards when it is picked. The block
    // used to have a pilot and a period of its own, a different pair from the
    // report's below it on the same page.
    private readonly UIElement _cards;
    private readonly Dictionary<QuickReport, (Border Face, TextBlock Value)> _cardParts = new();
    private QuickReport _quickShown = QuickReport.DamageOut;
    private readonly StackPanel _quickOut = new() { Margin = new Thickness(0, Ui.Gap3, 0, 0) };
    private readonly TextBlock _quickStatus = new() { Foreground = Ui.Sub, FontSize = Ui.BodySize, Margin = new Thickness(0, Ui.Gap3, 0, 0), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };

    /// <summary>What the cards are doing, or nothing - and then no empty line for it either.</summary>
    private void Status(string text)
    {
        _quickStatus.Text = text;
        _quickStatus.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        PaintHelp();
    }

    /// <summary>What the tiles are for, while there is nothing under them yet.</summary>
    private readonly TextBlock _quickHelp = Ui.Hint(L.T("QuickHelp"));

    private void PaintHelp() =>
        _quickHelp.Visibility = _quickOut.Children.Count == 0 && _quickStatus.Visibility != Visibility.Visible
            ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>A quick report asked for and waiting for its read to finish.</summary>
    private QuickReport? _quickPending;

    /// <summary>The filters the logs in hand were read for, if they hold combat: then every card can be answered without reading again.</summary>
    private string? _quickReadFor;
    private string? _quickAsking;

    /// <summary>The filters a full report was asked for, so the cards can use what it read.</summary>
    private string? _reportAsking;

    /// <summary>The pilots and the period as one string: equal strings, the same logs.</summary>
    private string FilterKey
    {
        get
        {
            var pilots = string.Join(",", _settings.Pilots.OrderBy(p => p, StringComparer.OrdinalIgnoreCase));
            var range = Custom ? $"{Moment(_range.From, _fromTime, false)}-{Moment(_range.To ?? _range.From, _toTime, true)}" : "";
            return $"{pilots}|{_settings.Period}|{range}";
        }
    }

    /// <summary>
    /// A tile per quick report, as the totals of a session are: the question
    /// small above, the answer under it once the logs are read. The picked one
    /// wears the accent's edge.
    /// </summary>
    private UIElement BuildCards()
    {
        var tiles = new List<UIElement>();
        foreach (var kind in Enum.GetValues<QuickReport>())
        {
            var value = new TextBlock { Text = "—", Foreground = Ui.Ink, FontSize = Ui.TitleSize - 1, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
            var face = new Border
            {
                Background = Ui.BlockWash,
                BorderBrush = Ui.Hairline,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(Ui.RadiusBlock),
                Padding = new Thickness(Ui.Gap3, Ui.Gap2, Ui.Gap3, Ui.Gap2),
                Child = new StackPanel
                {
                    Children =
                    {
                        new TextBlock { Text = L.T("Quick" + kind), Foreground = Ui.Sub, FontSize = Ui.CaptionSize - 1, TextTrimming = TextTrimming.CharacterEllipsis },
                        value,
                    },
                },
            };

            // A real button under the tile: it can be reached with Tab and pressed
            // with Enter, and a screen reader hears what it is.
            var bare = new ControlTemplate(typeof(Button)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
            var card = new Button { Content = face, Template = bare, Cursor = System.Windows.Input.Cursors.Hand, Margin = new Thickness(0, 0, Ui.Gap2, Ui.Gap2) };
            AutomationProperties.SetAutomationId(card, "quick." + kind);
            AutomationProperties.SetName(card, L.T("Quick" + kind));
            var captured = kind;
            card.Click += (_, _) => AskQuick(captured);
            face.MouseEnter += (_, _) => face.Background = Ui.RowHoverWash;
            face.MouseLeave += (_, _) => face.Background = Ui.BlockWash;

            _cardParts[kind] = (face, value);
            tiles.Add(card);
        }
        PaintCards();
        return Ui.Stats(tiles.ToArray());
    }

    /// <summary>The picked card lit, once there is something to show on it.</summary>
    private void PaintCards()
    {
        foreach (var (kind, (face, _)) in _cardParts)
        {
            var lit = kind == _quickShown && _quickReadFor is not null && _quickReadFor == FilterKey;
            face.BorderBrush = lit ? Ui.Accent : Ui.Hairline;
        }
    }

    /// <summary>The pilots or the period changed: the numbers on the cards were for something else.</summary>
    private void FiltersChanged()
    {
        if (_quickReadFor == FilterKey) { ShowQuick(_quickShown); return; }
        foreach (var (_, value) in _cardParts.Values) value.Text = "—";
        _quickOut.Children.Clear();
        Status("");
        PaintCards();
    }

    private IReadOnlyCollection<string>? SelectedPilots => _settings.Pilots.Count == 0 ? null : _settings.Pilots;

    /// <summary>
    /// A card was pressed. The logs are read once, for the filters as they
    /// stand and for combat only; after that every card is the same read
    /// counted another way.
    /// </summary>
    private void AskQuick(QuickReport kind)
    {
        _quickShown = kind;
        PaintCards();
        ShowLines(false);

        var context = FilterKey;
        if (_quickReadFor == context)
        {
            ShowQuick(kind);
            return;
        }
        if (_busy) return;
        if (!PeriodIsSet())
        {
            Status(L.T("ReportNeedsDates"));
            return;
        }

        _quickPending = kind;
        _quickAsking = context;
        _reportAsking = null;
        _quickReadFor = null;
        _quickOut.Children.Clear();
        Status(L.T("QuickBuilding"));
        Diagnostics.DevLog.Note("report", $"quick {kind}: {(SelectedPilots is null ? "all" : string.Join(",", SelectedPilots))}, {_settings.Period}");
        BuildRequested?.Invoke(Request() with { Kinds = ReportKinds.Combat, IncludeChat = false });
    }

    private void QuickIndexChanged()
    {
        if (_quickPending is null)
        {
            // Read by the full report: if it holds combat and was for these
            // filters, the cards can count it; otherwise it is not theirs.
            _quickReadFor = _reportAsking;
            _reportAsking = null;
            if (_quickReadFor is not null && _quickReadFor == FilterKey) ShowQuick(_quickShown);
            else FiltersChanged();
            return;
        }

        // The card picked last, not the one the read was started for; and only
        // if the filters are still the ones it was read for - with a pilot
        // ticked meanwhile the header named two and the numbers held one.
        _quickPending = null;
        _quickReadFor = _quickAsking;
        if (_quickReadFor == FilterKey) ShowQuick(_quickShown);
        else FiltersChanged();
    }

    /// <summary>Counts every card from the logs in hand, and opens the tables of the one picked.</summary>
    private void ShowQuick(QuickReport kind)
    {
        _quickShown = kind;
        _quickOut.Children.Clear();
        var index = _indexProvider();
        var pilots = SelectedPilots;

        (DateTime From, DateTime To)? window = null;
        if (_settings.Period == ReportPeriod.LastFight)
        {
            window = QuickReports.LastFight(index, pilots);
            if (window is null)
            {
                foreach (var (_, value) in _cardParts.Values) value.Text = "—";
                Status(L.T("QuickNoFight"));
                PaintCards();
                return;
            }
        }

        QuickSummary? shown = null;
        foreach (var (each, (_, value)) in _cardParts)
        {
            var summary = QuickReports.Build(index, each, pilots, window);
            value.Text = summary.Empty ? "—" : QuickReports.Amount(summary);
            if (each == kind) shown = summary;
        }
        _quickReadFor ??= FilterKey;
        PaintCards();

        var picked = shown ?? QuickReports.Build(index, kind, pilots, window);
        Status("");
        Diagnostics.DevLog.Note("report", $"quick {kind} shown: {picked.Lines} lines, total {picked.Total}");

        var head = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, Ui.Gap3) };
        var copy = Ui.Button(L.T("QuickCopy"));
        copy.VerticalAlignment = VerticalAlignment.Top;
        AutomationProperties.SetAutomationId(copy, "quick.copy");
        copy.Click += (_, _) =>
        {
            try { Clipboard.SetText(picked.ToText()); }
            catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); }
        };
        DockPanel.SetDock(copy, Dock.Right);
        head.Children.Add(copy);

        var titles = new StackPanel();
        titles.Children.Add(new TextBlock { Text = QuickReports.Header(picked), Foreground = Ui.Ink, FontSize = Ui.BodySize, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        titles.Children.Add(new TextBlock
        {
            Text = picked.Empty ? L.T("QuickNothing") : QuickReports.Totals(picked),
            Foreground = picked.Empty ? Ui.Sub : Ui.Accent,
            FontSize = Ui.BodySize,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 0),
        });
        head.Children.Add(titles);
        _quickOut.Children.Add(head);

        PaintHelp();
        if (picked.Empty) return;
        var blocks = new BlockColumns { ColumnWidth = 420, MaxColumns = 2, Gap = Ui.Gap3 };
        foreach (var table in picked.Tables) blocks.Children.Add(QuickTableView(table));
        _quickOut.Children.Add(blocks);
    }

    /// <summary>A table of a summary as a block of the pane: its caption, the column heads, the rows - numbers to the right.</summary>
    private static UIElement QuickTableView(QuickTable table)
    {
        var columns = table.Columns.Select((c, i) => new Ui.Column(c, Number: i > 0)).ToArray();
        var rows = table.Rows.Select(r => r.Select(text => (Ui.Cell)text).ToArray());

        var body = new StackPanel();
        body.Children.Add(Ui.Table(columns, rows));
        if (table.More > 0) body.Children.Add(Ui.Hint(L.T("QuickMore", table.More)));
        return Ui.PaneBlock(table.Caption, body);
    }
}
