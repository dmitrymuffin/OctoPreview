using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using OctoPreview.Diagnostics;
using OctoPreview.Localization;

namespace OctoPreview.Controls;

/// <summary>
/// The right pane: the totals or the lines, under a switch in its head. The
/// totals are the quick reports - a tile each, the picked one's tables under
/// them; the lines are the search over everything the full report read. The
/// foot says what the last read came to, and stops one that is running.
/// </summary>
public sealed partial class LogToolPanel
{
    /// <summary>The lines: the query, the tags, the chips, the list and what it came to.</summary>
    private readonly Grid _lines = new();

    private ScrollViewer _totals = null!;
    private RadioButton _totalsView = null!;
    private RadioButton _linesView = null!;
    private bool? _showingLines;

    private void BuildViews()
    {
        var (plate, views) = Ui.Segments("report.view", (L.T("QuickTotals"), true), (L.T("ReportLines"), false));
        _totalsView = views[0];
        _linesView = views[1];
        AutomationProperties.SetAutomationId(_totalsView, "report.totals");
        AutomationProperties.SetAutomationId(_linesView, "report.lines");
        _totalsView.Checked += (_, _) => ShowLines(false);
        _linesView.Checked += (_, _) => ShowLines(true);
        var head = new Border { Child = plate, Height = 40, Margin = new Thickness(Ui.PaneInset, 4, Ui.PaneInset, 0) };

        var totals = new StackPanel { Margin = new Thickness(Ui.PaneInset, Ui.Gap1, Ui.PaneInset, Ui.PaneInset) };
        totals.Children.Add(_cards);
        totals.Children.Add(_quickStatus);
        _quickHelp.Margin = new Thickness(0, Ui.Gap3, 0, 0);
        totals.Children.Add(_quickHelp);
        totals.Children.Add(_quickOut);
        _totals = Ui.PaneScroll(totals);

        _lines.Margin = new Thickness(Ui.PaneInset, Ui.Gap1, Ui.PaneInset, Ui.Gap3);

        var body = new Grid();
        body.Children.Add(_totals);
        body.Children.Add(_lines);

        _cancel.Content = L.T("ReportCancel");
        _cancel.Padding = new Thickness(10, 3, 10, 3);
        _cancel.Margin = new Thickness(Ui.Gap2, 0, 0, 0);
        _cancel.VerticalAlignment = VerticalAlignment.Center;
        _cancel.Visibility = Visibility.Collapsed;
        AutomationProperties.SetAutomationId(_cancel, "report.cancel");
        _cancel.Click += (_, _) => CancelRequested?.Invoke();

        _refreshNote.Foreground = Ui.Faint;
        _refreshNote.FontSize = Ui.CaptionSize;
        _refreshNote.TextWrapping = TextWrapping.Wrap;
        _refreshNote.VerticalAlignment = VerticalAlignment.Center;

        var foot = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_cancel, Dock.Right);
        foot.Children.Add(_cancel);
        foot.Children.Add(_refreshNote);

        var pane = Ui.Pane(head, body, foot);
        AutomationProperties.SetAutomationId(pane, "report.view");
        SetColumn(pane, 1);
        Children.Add(pane);

        ShowLines(false);
    }

    /// <summary>The lines in the right pane, or the totals.</summary>
    private void ShowLines(bool lines)
    {
        if (_showingLines == lines) return;
        _showingLines = lines;
        _lines.Visibility = lines ? Visibility.Visible : Visibility.Collapsed;
        _totals.Visibility = lines ? Visibility.Collapsed : Visibility.Visible;
        _linesView.IsChecked = lines;
        _totalsView.IsChecked = !lines;
        DevLog.Note("report", lines ? "view: lines" : "view: totals");
    }
}
