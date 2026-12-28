using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using OctoPreview.Localization;

namespace OctoPreview.Controls;

/// <summary>
/// A span of days in two clicks: a button that reads "12.10 – 19.10", and under
/// it a month to click the first day and the last on - the days between light
/// up as the pointer moves. It was two date fields and two time fields side by
/// side, four controls for one question.
/// </summary>
public sealed class RangePicker : Grid
{
    private static readonly Brush DayHover = Ui.Frozen(Color.FromRgb(46, 50, 58));
    private static Brush InRange => _inRange ??= Ui.AccentTint(70);
    private static Brush? _inRange;

    private readonly Button _open;
    private readonly TextBlock _openText = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Popup _popup = new() { Placement = PlacementMode.Custom, StaysOpen = false, AllowsTransparency = true };
    private readonly TextBlock _month = new() { Foreground = Ui.Ink, FontSize = Ui.BodySize, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly UniformGrid _days = new() { Columns = 7, Rows = 6 };
    /// <summary>Today as the logs count days: EVE time. The days picked here are those days.</summary>
    private static DateTime Today => DateTime.UtcNow.Date;

    private DateTime _shownMonth = Today;
    private DateTime? _hover;

    /// <summary>The first day of the span, or null.</summary>
    public DateTime? From { get; private set; }

    /// <summary>The last day of the span, the same as <see cref="From"/> for one day, or null while only the first is picked.</summary>
    public DateTime? To { get; private set; }

    /// <summary>The span changed by the player's hand: both ends picked, or cleared.</summary>
    public event Action? Changed;

    public RangePicker()
    {
        var face = new StackPanel { Orientation = Orientation.Horizontal };
        face.Children.Add(new TextBlock { Text = "\uE787", FontFamily = Ui.IconFont, FontSize = 13, Foreground = Ui.Sub, Margin = new Thickness(0, 0, Ui.Gap2, 0), VerticalAlignment = VerticalAlignment.Center });
        face.Children.Add(_openText);
        _open = Ui.Button("");
        _open.Content = face;
        AutomationProperties.SetAutomationId(_open, "range.open");
        _open.Click += (_, _) =>
        {
            _shownMonth = (From ?? Today).Date;
            Draw();
            _popup.IsOpen = true;
        };
        Children.Add(_open);

        _popup.PlacementTarget = _open;

        // Under the button's left edge, always. "Bottom" follows the Windows
        // setting for which hand menus open to, and on a right-handed tablet
        // setting it hung the month off to the left of the button.
        _popup.CustomPopupPlacementCallback = (_, target, _) =>
            new[] { new CustomPopupPlacement(new Point(0, target.Height), PopupPrimaryAxis.Horizontal) };
        _popup.Child = BuildMonth();
        Children.Add(_popup);
        ShowCaption();
    }

    /// <summary>Puts a span in without raising <see cref="Changed"/> - when the query says it.</summary>
    public void Set(DateTime? from, DateTime? to)
    {
        From = from?.Date;
        To = to?.Date;
        ShowCaption();
        Draw();
    }

    private void ShowCaption()
    {
        static string Day(DateTime d) => d.ToString("dd.MM", CultureInfo.InvariantCulture);
        _openText.Text = From is { } from
            ? To is { } to && to != from ? $"{Day(from)} – {Day(to)}" : Day(from)
            : L.T("RangePick");
        _openText.Foreground = From is null ? Ui.Sub : Ui.Ink;
    }

    private UIElement BuildMonth()
    {
        var head = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, Ui.Gap2) };
        var back = Ui.SmallButton("‹");
        back.Click += (_, _) => { _shownMonth = _shownMonth.AddMonths(-1); Draw(); };
        var ahead = Ui.SmallButton("›");
        ahead.Click += (_, _) => { _shownMonth = _shownMonth.AddMonths(1); Draw(); };
        DockPanel.SetDock(back, Dock.Left);
        DockPanel.SetDock(ahead, Dock.Right);
        head.Children.Add(back);
        head.Children.Add(ahead);
        head.Children.Add(_month);

        // Monday first, as the clock on the logs is read in Europe and Russia.
        var names = new UniformGrid { Columns = 7, Margin = new Thickness(0, 0, 0, Ui.Gap1) };
        var culture = L.Current == Localization.Language.Russian ? new CultureInfo("ru-RU") : CultureInfo.InvariantCulture;
        for (var i = 0; i < 7; i++)
        {
            var day = (DayOfWeek)((i + 1) % 7);
            names.Children.Add(new TextBlock { Text = culture.DateTimeFormat.GetShortestDayName(day), Foreground = Ui.Faint, FontSize = Ui.CaptionSize, HorizontalAlignment = HorizontalAlignment.Center });
        }

        var foot = new DockPanel { LastChildFill = true, Margin = new Thickness(0, Ui.Gap2, 0, 0) };
        var clear = Ui.SmallButton(L.T("RangeClear"));
        clear.Click += (_, _) => { Set(null, null); Changed?.Invoke(); };
        DockPanel.SetDock(clear, Dock.Left);
        foot.Children.Add(clear);
        var hint = new TextBlock { Text = L.T("RangeHowTo"), Foreground = Ui.Faint, FontSize = Ui.CaptionSize, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(Ui.Gap2, 0, 0, 0), TextWrapping = TextWrapping.Wrap };
        foot.Children.Add(hint);

        var body = new StackPanel { Width = 7 * 34 };
        body.Children.Add(head);
        body.Children.Add(names);
        body.Children.Add(_days);
        body.Children.Add(foot);

        return new Border
        {
            Child = body,
            Background = Ui.PopupFill,
            BorderBrush = Ui.BlockEdge,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(Ui.Gap3),
            Margin = new Thickness(0, Ui.Gap1, 0, 0),
        };
    }

    private void Draw()
    {
        var culture = L.Current == Localization.Language.Russian ? new CultureInfo("ru-RU") : CultureInfo.InvariantCulture;
        _month.Text = culture.TextInfo.ToTitleCase(culture.DateTimeFormat.GetMonthName(_shownMonth.Month)) + " " + _shownMonth.Year.ToString(CultureInfo.InvariantCulture);

        _days.Children.Clear();
        var first = new DateTime(_shownMonth.Year, _shownMonth.Month, 1);
        var lead = ((int)first.DayOfWeek + 6) % 7;
        var start = first.AddDays(-lead);

        // While only the first end is picked, the span follows the pointer.
        var a = From;
        var b = To ?? (From is not null ? _hover : null);
        if (a is { } x && b is { } y && y < x) (a, b) = (y, x);

        for (var i = 0; i < 42; i++)
        {
            var day = start.AddDays(i);
            var inMonth = day.Month == _shownMonth.Month;
            var end = day == a || day == b;
            var between = a is { } lo && b is { } hi && day > lo && day < hi;

            var text = new TextBlock
            {
                Text = day.Day.ToString(CultureInfo.InvariantCulture),
                Foreground = end ? Brushes.Black : inMonth ? Ui.Ink : Ui.Faint,
                FontWeight = end ? FontWeights.SemiBold : FontWeights.Normal,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var cell = new Border
            {
                Child = text,
                Height = 28,
                Margin = new Thickness(1),
                CornerRadius = new CornerRadius(5),
                Background = end ? Ui.Accent : between ? InRange : Brushes.Transparent,
                BorderBrush = day == Today && !end ? Ui.Sub : Brushes.Transparent,
                BorderThickness = new Thickness(1),
                Cursor = System.Windows.Input.Cursors.Hand,
            };
            var captured = day;
            cell.MouseEnter += (_, _) =>
            {
                // Draw() rebuilds every cell, and the new one under a still pointer
                // is entered at once: without the check it redrew without end.
                if (From is not null && To is null) { if (_hover == captured) return; _hover = captured; Draw(); }
                else if (!end && !between) cell.Background = DayHover;
            };
            cell.MouseLeave += (_, _) => { if (From is null || To is not null) cell.Background = end ? Ui.Accent : between ? InRange : Brushes.Transparent; };
            cell.MouseLeftButtonUp += (_, _) => Click(captured);
            AutomationProperties.SetName(cell, captured.ToString("d", culture));
            _days.Children.Add(cell);
        }
    }

    /// <summary>The first click starts a span, the second ends it - in either order.</summary>
    internal void Click(DateTime day)
    {
        if (From is null || To is not null)
        {
            From = day.Date;
            To = null;
            ShowCaption();
            Draw();
            return;
        }

        var (lo, hi) = day < From ? (day.Date, From.Value) : (From.Value, day.Date);
        From = lo;
        To = hi;
        _hover = null;
        ShowCaption();
        Draw();
        _popup.IsOpen = false;
        Changed?.Invoke();
    }
}
