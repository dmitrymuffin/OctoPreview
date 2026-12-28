using System;
using System.Collections;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OctoPreview.Localization;
using OctoPreview.Logs.Index;

namespace OctoPreview.Controls;

/// <summary>
/// The result list: rows built only as they scroll into view, a sweep
/// selection with the mouse, and copying what was swept.
/// </summary>
public sealed partial class LogToolPanel
{
    private void BuildResults()
    {
        // A block of the pane, as the totals are: the list on the block's shade,
        // the block's hairline and corners round it.
        _results.Background = Brushes.Transparent;
        _results.BorderThickness = new Thickness(0);
        _results.Foreground = Ui.Ink;
        _results.ItemTemplate = BuildRowTemplate();
        _results.HorizontalContentAlignment = HorizontalAlignment.Stretch;

        ScrollViewer.SetHorizontalScrollBarVisibility(_results, ScrollBarVisibility.Disabled);
        VirtualizingPanel.SetIsVirtualizing(_results, true);
        VirtualizingPanel.SetVirtualizationMode(_results, VirtualizationMode.Recycling);
        VirtualizingPanel.SetScrollUnit(_results, ScrollUnit.Pixel);

        // Several lines at once is the normal case: what gets pasted into a chat is
        // a fight, not one hit.
        _results.SelectionMode = SelectionMode.Extended;
        _results.ContextMenu = BuildCopyMenu();
        _results.SelectionChanged += (_, _) => ShowSelection();

        // Press and sweep. A ListBox does not do this on its own - it selects
        // whatever was under the button going down and then ignores the rest of the
        // gesture, which leaves Shift and Ctrl as the only way to take more than one
        // line. Modifiers are left alone: with either held, the built-in behaviour
        // is what people already expect.
        _results.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.None) return;

            var index = IndexAt(e.GetPosition(_results));
            if (index < 0) return;

            _anchor = index;
            _low = _high = -1;
            Extend(index);

            // Element, not SubTree. With SubTree the capture hops to whichever row
            // the pointer is over, and the list gets LostMouseCapture the moment the
            // sweep starts moving - which killed the gesture on its first frame.
            Mouse.Capture(_results);
            _sweep.Start();
            e.Handled = true;
        };

        _results.PreviewMouseMove += (_, e) =>
        {
            if (_anchor < 0 || e.LeftButton != MouseButtonState.Pressed) return;

            var index = IndexAt(e.GetPosition(_results));
            if (index >= 0) Extend(index);
        };

        _results.PreviewMouseLeftButtonUp += (_, _) => EndSweep();
        _results.LostMouseCapture += (_, _) =>
        {
            // Only a real loss ends it; a capture we still hold is not one.
            if (!ReferenceEquals(Mouse.Captured, _results)) EndSweep();
        };

        // Tunnelling from the list itself, not a command binding on the panel.
        // Keyboard focus after a click sits on the realised row, and whether the
        // panel's InputBindings are consulted from there depends on how focus was
        // reached - which is exactly the kind of "works when I try it" that this
        // needs not to be. PreviewKeyDown on the list sees the key whenever focus
        // is anywhere inside the results, every time.
        _results.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.C || (Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
            Copy(textOnly: false);
            e.Handled = true;
        };

        var style = new Style(typeof(ListBoxItem));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0)));
        style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
        style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
        _results.ItemContainerStyle = style;

        _hint.Foreground = Ui.Faint;
        _hint.FontSize = Ui.BodySize;
        _hint.TextWrapping = TextWrapping.Wrap;
        _hint.TextAlignment = TextAlignment.Center;
        _hint.HorizontalAlignment = HorizontalAlignment.Center;
        _hint.VerticalAlignment = VerticalAlignment.Center;
        _hint.MaxWidth = 520;
        _hint.Text = L.T("ReportNone");

        var host = new Grid();
        host.Children.Add(_results);
        host.Children.Add(_hint);

        var block = new Border
        {
            Child = host,
            Background = Ui.BlockWash,
            BorderBrush = Ui.Hairline,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(Ui.RadiusBlock),
            Padding = new Thickness(0, Ui.Gap1, 0, Ui.Gap1),
        };
        SetRow(block, 3);
        _lines.Children.Add(block);
    }

    /// <summary>
    /// A grid, not a horizontal stack: TextTrimming only works against a bounded
    /// width, and the last child of a StackPanel is measured with infinity - so a
    /// long chat line would be clipped mid-glyph instead of ending in an ellipsis.
    /// </summary>
    private static DataTemplate BuildRowTemplate()
    {
        var row = new FrameworkElementFactory(typeof(Grid));

        void Column(GridLength width)
        {
            var definition = new FrameworkElementFactory(typeof(ColumnDefinition));
            definition.SetValue(ColumnDefinition.WidthProperty, width);
            row.AppendChild(definition);
        }

        Column(new GridLength(3));
        Column(new GridLength(118));
        Column(new GridLength(140));
        Column(new GridLength(86));
        Column(new GridLength(1, GridUnitType.Star));

        var bar = new FrameworkElementFactory(typeof(Border));
        bar.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding(nameof(LogRow.Accent)));
        bar.SetValue(ColumnProperty, 0);
        row.AppendChild(bar);

        row.AppendChild(Cell(nameof(LogRow.Time), 1, Ui.Faint, new Thickness(12, 2, 8, 2)));
        row.AppendChild(Cell(nameof(LogRow.Character), 2, Ui.Sub, new Thickness(0, 2, 8, 2)));
        row.AppendChild(Cell(nameof(LogRow.System), 3, Ui.Incoming, new Thickness(0, 2, 8, 2)));

        var text = new FrameworkElementFactory(typeof(HighlightTextBlock));
        text.SetBinding(HighlightTextBlock.SourceTextProperty, new System.Windows.Data.Binding(nameof(LogRow.Text)));
        text.SetBinding(HighlightTextBlock.TermsProperty, new System.Windows.Data.Binding(nameof(LogRow.Terms)));
        text.SetBinding(HighlightTextBlock.SpeakerProperty, new System.Windows.Data.Binding(nameof(LogRow.Actor)));
        text.SetValue(ColumnProperty, 4);
        text.SetValue(MarginProperty, new Thickness(0, 2, 8, 2));
        text.SetValue(TextBlock.FontSizeProperty, 12.0);
        text.SetValue(TextBlock.ForegroundProperty, Ui.Ink);
        text.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        row.AppendChild(text);

        return new DataTemplate { VisualTree = row };
    }

    private static FrameworkElementFactory Cell(string path, int column, Brush ink, Thickness margin)
    {
        var cell = new FrameworkElementFactory(typeof(TextBlock));
        cell.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(path));
        cell.SetValue(ColumnProperty, column);
        cell.SetValue(MarginProperty, margin);
        cell.SetValue(TextBlock.FontSizeProperty, 11.5);
        cell.SetValue(TextBlock.FontFamilyProperty, new FontFamily("Consolas, Cascadia Mono, Courier New"));
        cell.SetValue(TextBlock.ForegroundProperty, ink);
        cell.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        return cell;
    }

    /// <summary>Index of the row under a point in the list, or -1.</summary>
    private int IndexAt(Point at)
    {
        var row = TreeWalk.RowAt(_results, at);
        return row is null ? -1 : _results.ItemContainerGenerator.IndexFromContainer(row);
    }

    private void Sweep()
    {
        if (_anchor < 0) { EndSweep(); return; }

        if (Mouse.LeftButton != MouseButtonState.Pressed) { EndSweep(); return; }

        var at = Mouse.GetPosition(_results);
        var index = IndexAt(at);

        if (index >= 0) { Extend(index); return; }

        // Past an edge: run that way and drag the view along. The further out the
        // pointer is, the faster - creeping one row per tick turns selecting a
        // thousand lines into a minute of holding the button down.
        var count = (_results.ItemsSource as IList)?.Count ?? 0;
        if (count == 0) return;

        var over = at.Y < 0 ? -at.Y
                 : at.Y > _results.ActualHeight ? at.Y - _results.ActualHeight
                 : 0;
        if (over <= 0) return;

        var step = Math.Clamp(1 + (int)(over / 12), 1, 40);
        var edge = _low < 0 ? _anchor : (at.Y < 0 ? _low : _high);
        var next = Math.Clamp(at.Y < 0 ? edge - step : edge + step, 0, count - 1);

        Extend(next);
        _results.ScrollIntoView(_results.Items[next]);
    }

    private void EndSweep()
    {
        if (_anchor < 0 && !_sweep.IsEnabled) return;

        _anchor = -1;
        _sweep.Stop();
        if (ReferenceEquals(Mouse.Captured, _results)) Mouse.Capture(null);
    }

    /// <summary>
    /// Grows or shrinks the selection to cover anchor..index.
    ///
    /// Only the difference is touched. Rebuilding the whole run on every mouse move
    /// is fine for the forty rows on screen and hopeless once a sweep has scrolled
    /// through ten thousand.
    /// </summary>
    private void Extend(int index)
    {
        if (_results.ItemsSource is not IList source) return;

        // The list was replaced under a sweep in progress - a report finished
        // while the button was held: its row numbers belong to the old one.
        if (_anchor >= source.Count || index >= source.Count || _high >= source.Count) { EndSweep(); return; }

        var low = Math.Min(_anchor, index);
        var high = Math.Max(_anchor, index);

        if (low == _low && high == _high) return;

        if (_low < 0)
        {
            _results.SelectedItems.Clear();
            for (int i = low; i <= high; i++) _results.SelectedItems.Add(source[i]!);
        }
        else
        {
            for (int i = _low; i < low; i++) _results.SelectedItems.Remove(source[i]!);
            for (int i = high + 1; i <= _high; i++) _results.SelectedItems.Remove(source[i]!);
            for (int i = low; i < _low; i++) _results.SelectedItems.Add(source[i]!);
            for (int i = _high + 1; i <= high; i++) _results.SelectedItems.Add(source[i]!);
        }

        _low = low;
        _high = high;
    }

    /// <summary>Says how many lines are held and how to take them.</summary>
    private void ShowSelection()
    {
        var picked = _results.SelectedItems?.Count ?? 0;
        if (picked == 0) return;

        _stats.Text = L.T("SelectedRows", picked.ToString("N0"));
    }

    /// <summary>
    /// Copying is the point of a log tool that nobody can grep. Three ways out,
    /// because the three cases are genuinely different: a couple of lines for a
    /// chat, the bare messages when the timestamps are noise, and the whole result
    /// set when someone wants to keep it.
    /// </summary>
    private ContextMenu BuildCopyMenu()
    {
        var menu = new ContextMenu();

        var rows = new MenuItem { Header = L.T("CopyRows") + "\tCtrl+C" };
        rows.Click += (_, _) => Copy(textOnly: false);
        menu.Items.Add(rows);

        var text = new MenuItem { Header = L.T("CopyTextOnly") };
        text.Click += (_, _) => Copy(textOnly: true);
        menu.Items.Add(text);

        menu.Items.Add(new Separator());

        var all = new MenuItem();
        all.Click += (_, _) => CopyAll(textOnly: false);
        menu.Items.Add(all);

        // The count is only known once a search has run, so fill it in on opening.
        menu.Opened += (_, _) =>
            all.Header = L.T("CopyAll", (_results.Items?.Count ?? 0).ToString("N0"));

        return menu;
    }

    /// <summary>
    /// Copies the selection, or the whole result when nothing is selected.
    ///
    /// Falling through to "everything found" is the useful reading of an empty
    /// selection here: filtering down to what matters and then taking the lot is
    /// exactly how a fight ends up in a chat window.
    /// </summary>
    private void Copy(bool textOnly)
    {
        var picked = _results.SelectedItems;
        if (picked is null || picked.Count == 0) { CopyAll(textOnly); return; }

        // Selection comes back in the order it was gathered - a sweep upwards, a
        // fast one, Ctrl-clicks here and there - and the log reads in log order:
        // by place in the list, which is newest first, from the bottom up.
        var rows = new List<(int At, LogRow Row)>(picked.Count);
        var source = _results.ItemsSource as IList;
        foreach (var item in picked)
            if (item is LogRow row) rows.Add((source?.IndexOf(row) ?? rows.Count, row));
        rows.Sort((a, b) => b.At.CompareTo(a.At));

        var lines = new List<string>(rows.Count);
        foreach (var (_, row) in rows) lines.Add(Format(row, textOnly));
        Put(lines, lines.Count, lines.Count);
    }

    /// <summary>
    /// Everything the filter found, up to a ceiling. Half a million lines is a
    /// normal result here and no clipboard should be asked to hold it, so the cut
    /// is announced rather than made quietly.
    /// </summary>
    private void CopyAll(bool textOnly)
    {
        const int Ceiling = 5000;

        if (_results.ItemsSource is not IList source || source.Count == 0) return;

        var take = Math.Min(source.Count, Ceiling);
        var lines = new List<string>(take);
        for (int i = 0; i < take; i++)
            if (source[i] is LogRow row) lines.Add(Format(row, textOnly));

        lines.Reverse();
        Put(lines, take, source.Count);
    }

    private static string Format(LogRow row, bool textOnly)
    {
        var who = row.Actor.Length > 0 ? row.Actor + ": " : "";
        if (textOnly) return who + row.Text;

        var system = row.System.Length > 0 ? "  " + row.System : "";
        return $"{row.Stamp}  {row.Character}{system}  {who}{row.Text}";
    }

    private void Put(List<string> lines, int taken, int total)
    {
        if (lines.Count == 0) return;

        try { Clipboard.SetText(string.Join(Environment.NewLine, lines)); }
        catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); return; }        // another process owns the clipboard this instant

        _stats.Text = taken < total
            ? L.T("CopyCapped", taken.ToString("N0"), total.ToString("N0"))
            : L.T("CopiedRows", taken.ToString("N0"));
    }

    private void BuildStats()
    {
        _stats.Foreground = Ui.Sub;
        _stats.FontSize = Ui.BodySize;
        _stats.Margin = new Thickness(2, Ui.Gap2, 0, 0);
        _stats.TextWrapping = TextWrapping.Wrap;
        SetRow(_stats, 4);
        _lines.Children.Add(_stats);
    }

    /// <summary>
    /// The result list as WPF sees it: a read-only IList whose items do not exist
    /// until something asks for them. The ListBox realises about forty at a time,
    /// so a half-million-hit query costs forty small objects, not half a million.
    /// </summary>
    private sealed class RowSource : IList
    {
        private readonly LogIndex _index;
        private readonly List<int> _matches;
        private readonly string[] _terms;

        /// <summary>
        /// Rows built so far, kept so that the same position always hands back the
        /// same object.
        ///
        /// Selection is by reference: SelectedItems holds whatever the indexer
        /// returned, and a fresh LogRow on every call would mean the item a range
        /// selection adds is never the item the visible row is bound to. The array
        /// costs eight bytes a result and nothing at all for rows never looked at.
        /// </summary>
        private readonly LogRow?[] _built;

        /// <summary>
        /// Where each built row sits.
        ///
        /// Selector checks membership before it will accept anything into
        /// SelectedItems, and it asks this list. A linear scan would answer
        /// correctly and turn a sweep over ten thousand rows into ten thousand
        /// scans of ten thousand entries.
        /// </summary>
        private readonly Dictionary<LogRow, int> _positions = new(ReferenceComparer.Instance);

        public RowSource(LogIndex index, List<int> matches, string[] terms)
        {
            _index = index;
            _matches = matches;
            _terms = terms;
            _built = new LogRow?[matches.Count];
        }

        private sealed class ReferenceComparer : IEqualityComparer<LogRow>
        {
            public static readonly ReferenceComparer Instance = new();
            public bool Equals(LogRow? a, LogRow? b) => ReferenceEquals(a, b);
            public int GetHashCode(LogRow row) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(row);
        }

        public int Count => _matches.Count;
        public bool IsFixedSize => true;
        public bool IsReadOnly => true;
        public bool IsSynchronized => false;
        public object SyncRoot => this;

        public object? this[int position]
        {
            get
            {
                if (_built[position] is { } cached) return cached;

                var i = _matches[position];
                ref readonly var r = ref _index.Records[i];

                var when = new DateTime(r.Ticks);
                var row = new LogRow
                {
                    Time = when.ToString("MM-dd HH:mm:ss"),
                    Stamp = when.ToString("yyyy-MM-dd HH:mm:ss"),
                    Character = _index.NameOf(r.CharacterId),
                    System = _index.NameOf(r.SystemId),
                    Actor = r.Source == LogSource.Chat && r.Kind == RecordKind.Chat
                        ? _index.NameOf(r.ActorId)
                        : "",
                    Text = _index.TextOf(i),
                    Accent = AccentFor(r.Kind),
                    Terms = _terms,
                    Amount = r.Amount,
                };

                _positions[row] = position;
                return _built[position] = row;
            }
            set => throw new NotSupportedException();
        }

        public IEnumerator GetEnumerator()
        {
            for (int i = 0; i < _matches.Count; i++) yield return this[i]!;
        }

        public int IndexOf(object? value) =>
            value is LogRow row && _positions.TryGetValue(row, out var at) ? at : -1;

        // Not a formality: a Selector refuses to put anything into SelectedItems
        // that its source says it does not hold, and it asks here. Answering "no"
        // makes every range selection a silent no-op.
        public bool Contains(object? value) => IndexOf(value) >= 0;

        public void CopyTo(Array array, int index)
        {
            for (int i = 0; i < _matches.Count; i++) array.SetValue(this[i], index + i);
        }

        public int Add(object? value) => throw new NotSupportedException();
        public void Clear() => throw new NotSupportedException();
        public void Insert(int index, object? value) => throw new NotSupportedException();
        public void Remove(object? value) => throw new NotSupportedException();
        public void RemoveAt(int index) => throw new NotSupportedException();
    }
}
