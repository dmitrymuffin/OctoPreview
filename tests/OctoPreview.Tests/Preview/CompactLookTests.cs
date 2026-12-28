using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using OctoPreview.Controls;
using OctoPreview.Preview;
using Xunit;

namespace OctoPreview.Tests.Preview;

/// <summary>
/// The list brought up to the previews it stands in for (28.12): the corners
/// the tiles have, the active frame's colour, a word for a window something is
/// wrong with, a lift under the pointer, "+N" past the bars that fit - and a
/// folded group that keeps its word between the beats of a blink.
/// </summary>
public sealed class CompactLookTests
{
    private static readonly Color Role = Color.FromRgb(55, 138, 221), Red = Color.FromRgb(255, 70, 70);

    private static CompactRow Row(string name, bool active = false, Color? frame = null, Color? alert = null, string word = "",
                                  RowLamp lamp = RowLamp.Turning, Color[]? stack = null,
                                  RowTrouble trouble = RowTrouble.None, string note = "") =>
        new(name, name, new IntPtr(name.GetHashCode()), true, active, lamp, Role, alert, word, default,
            Stack: stack, Frame: frame, Trouble: trouble, Note: note);

    private static void With(Action<CompactList> test) => Sta.Run(() =>
    {
        var motion = Shell.Motion;
        Shell.Motion = false;
        var list = new CompactList { Left = -7000, Top = -7000 };
        try
        {
            list.Show();
            test(list);
        }
        finally
        {
            list.Close();
            Shell.Motion = motion;
        }
    });

    private static void Show(CompactList list, bool folded, params CompactRow[] rows)
    {
        list.Show(new List<CompactSection> { new("Pack", rows, "g1", folded) });
        list.UpdateLayout();
    }

    private static IEnumerable<T> All<T>(DependencyObject node) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            if (child is T hit) yield return hit;
            foreach (var deeper in All<T>(child)) yield return deeper;
        }
    }

    /// <summary>What a text block says, whether it was given a string or runs.</summary>
    private static string Said(TextBlock text) =>
        text.Text.Length > 0 ? text.Text : string.Concat(text.Inlines.OfType<Run>().Select(r => r.Text));

    private static Border Line(CompactList list, string name) =>
        All<Border>(list).First(b => b.Height == 22 && All<TextBlock>(b).Any(t => Said(t).StartsWith(name, StringComparison.Ordinal)));

    private static Border Header(CompactList list) =>
        All<Border>(list).Single(b => AutomationProperties.GetAutomationId(b) == "list.header");

    private static Color Edge(Border border) => ((SolidColorBrush)border.BorderBrush).Color;

    private static Color Ground(Border border) => ((SolidColorBrush)border.Background).Color;

    [Fact]
    public void TheListHasThePreviewsCornersAndGivesThemUpWithTheSameSwitch() => With(list =>
    {
        Show(list, false, Row("Fake Pilot 1"), Row("Fake Pilot 2", alert: Red, word: "SCRAM", lamp: RowLamp.Alarm, stack: new[] { Red }));

        var frame = (Border)list.Content;
        Assert.Equal(ThumbnailWindow.CornerRadiusRound, frame.CornerRadius.TopLeft);
        Assert.Equal(Brushes.Transparent, list.Background);
        Assert.True(Ground(frame).A == 255, "the frame carries the fill");

        // The lines are cut to the frame's inner curve: the lit last line stays inside the corner.
        var clip = Assert.IsType<RectangleGeometry>(((FrameworkElement)frame.Child).Clip);
        Assert.Equal(ThumbnailWindow.CornerRadiusRound - 2, clip.RadiusX);
        Assert.Equal(((FrameworkElement)frame.Child).ActualHeight, clip.Rect.Height);

        list.RoundCorners = false;
        Assert.Equal(0, frame.CornerRadius.TopLeft);
        Assert.Null(((FrameworkElement)frame.Child).Clip);
    });

    [Fact]
    public void WhoeverIsInFrontIsOutlinedInTheirActiveFramesColour() => With(list =>
    {
        var green = Color.FromRgb(40, 200, 90);
        Show(list, false, Row("Fake Pilot 1", active: true, frame: green), Row("Fake Pilot 2", frame: Colors.White), Row("Fake Pilot 3"));
        Assert.Equal(green, Edge(Line(list, "Fake Pilot 1")));
        Assert.Equal(0, Edge(Line(list, "Fake Pilot 2")).A);

        // The step of a roll: the outline moves, in the next pilot's colour.
        list.MarkActive(new IntPtr("Fake Pilot 2".GetHashCode()));
        Assert.Equal(0, Edge(Line(list, "Fake Pilot 1")).A);
        Assert.Equal(Colors.White, Edge(Line(list, "Fake Pilot 2")));

        // No colour came with the line: the tool's own.
        list.MarkActive(new IntPtr("Fake Pilot 3".GetHashCode()));
        Assert.Equal(Ui.AccentColour, Edge(Line(list, "Fake Pilot 3")));

        // Folded, the header wears it - in the colour of the pilot under it.
        Show(list, true, Row("Fake Pilot 1", active: true, frame: green), Row("Fake Pilot 2", frame: Colors.White));
        Assert.Equal(green, Edge(Header(list)));
        list.MarkActive(new IntPtr("Fake Pilot 2".GetHashCode()));
        Assert.Equal(Colors.White, Edge(Header(list)));
    });

    [Fact]
    public void AFoldedGroupKeepsItsWordBetweenTheBeatsOfABlink() => With(list =>
    {
        Show(list, true, Row("Fake Pilot 1"), Row("Fake Pilot 2", alert: Red, word: "SCRAM", lamp: RowLamp.Alarm, stack: new[] { Red }));
        Assert.Equal("Pack [2] \u00B7 SCRAM \u2014 Fake Pilot 2", AutomationProperties.GetName(Header(list)));
        Assert.True(Ground(Header(list)).A > 0);
        var size = (list.ActualWidth, list.ActualHeight);

        // The off-beat: the colour is gone, the alarm is not.
        Show(list, true, Row("Fake Pilot 1"), Row("Fake Pilot 2", alert: null, word: "SCRAM", lamp: RowLamp.Alarm, stack: new[] { Red }));
        Assert.Equal("Pack [2] \u00B7 SCRAM \u2014 Fake Pilot 2", AutomationProperties.GetName(Header(list)));
        Assert.Equal(0, Ground(Header(list)).A);
        Assert.Equal(size, (list.ActualWidth, list.ActualHeight));

        // Quiet again: the name and the count, nothing else.
        Show(list, true, Row("Fake Pilot 1"), Row("Fake Pilot 2"));
        Assert.Equal("Pack [2]", AutomationProperties.GetName(Header(list)));
        Assert.Equal(new[] { "\uE76C", "Pack", "2", "" }, All<TextBlock>(Header(list)).Select(t => t.Text));
    });

    [Fact]
    public void TheChevronLiesOnAFoldedGroupAndPointsDownOnAnOpenOne() => With(list =>
    {
        Show(list, false, Row("Fake Pilot 1"));
        RotateTransform Turn() => (RotateTransform)All<TextBlock>(Header(list)).First().RenderTransform;
        Assert.Equal(90, Turn().Angle);

        Show(list, true, Row("Fake Pilot 1"));
        Assert.Equal(0, Turn().Angle);
    });

    [Fact]
    public void TheLineUnderThePointerIsLiftedAndAnAlertStillTakesTheLine() => With(list =>
    {
        Show(list, false, Row("Fake Pilot 1"), Row("Fake Pilot 2", alert: Red, word: "SCRAM", lamp: RowLamp.Alarm, stack: new[] { Red }));
        var quiet = Line(list, "Fake Pilot 1");
        var lit = Line(list, "Fake Pilot 2");
        var alert = Ground(lit);
        Assert.Equal(0, Ground(quiet).A);

        void Pointer(Border line, RoutedEvent what) =>
            line.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = what });

        Pointer(quiet, UIElement.MouseEnterEvent);
        Pointer(lit, UIElement.MouseEnterEvent);
        Assert.True(Ground(quiet).A is > 0 and < 40, "a lift, not a fill");
        Assert.Equal(alert, Ground(lit));

        // The next frame writes the lines again and the lift is still there.
        Show(list, false, Row("Fake Pilot 1"), Row("Fake Pilot 2", alert: Red, word: "SCRAM", lamp: RowLamp.Alarm, stack: new[] { Red }));
        Assert.True(Ground(quiet).A > 0);

        Pointer(quiet, UIElement.MouseLeaveEvent);
        Assert.Equal(0, Ground(quiet).A);
    });

    [Fact]
    public void AWindowInTroubleSaysSoAfterTheNameAndALostServerIsRed() => With(list =>
    {
        Show(list, false,
            Row("Fake Pilot 1", trouble: RowTrouble.Dropped, note: "disconnected"),
            Row("Fake Pilot 2", trouble: RowTrouble.Window, note: "not responding"),
            Row("Fake Pilot 3"));

        TextBlock Name(string pilot) => All<TextBlock>(Line(list, pilot)).First(t => Said(t).StartsWith(pilot, StringComparison.Ordinal));
        Color Lamp(string pilot) => ((SolidColorBrush)All<Ellipse>(Line(list, pilot)).Single().Fill).Color;
        Color Of(Brush brush) => ((SolidColorBrush)brush).Color;

        var dropped = Name("Fake Pilot 1").Inlines.OfType<Run>().ToList();
        Assert.Equal(new[] { "Fake Pilot 1", " (disconnected)" }, dropped.Select(r => r.Text));
        Assert.Equal(Of(Ui.Danger), Of(dropped[1].Foreground));
        Assert.Equal(Of(Ui.Danger), Lamp("Fake Pilot 1"));

        var hung = Name("Fake Pilot 2").Inlines.OfType<Run>().ToList();
        Assert.Equal(" (not responding)", hung[1].Text);
        Assert.Equal(Of(Ui.Sub), Of(hung[1].Foreground));
        Assert.Equal(Of(Ui.Live), Lamp("Fake Pilot 2"));

        Assert.Equal("Fake Pilot 3", Name("Fake Pilot 3").Text);

        // It answers again: the word goes, and nothing about the list's size has changed for either.
        var size = (list.ActualWidth, list.ActualHeight);
        Show(list, false, Row("Fake Pilot 1"), Row("Fake Pilot 2"), Row("Fake Pilot 3"));
        Assert.Equal("Fake Pilot 1", Name("Fake Pilot 1").Text);
        Assert.Equal(Of(Ui.Live), Lamp("Fake Pilot 1"));
        Assert.Equal(size, (list.ActualWidth, list.ActualHeight));
    });

    [Fact]
    public void MoreNotificationsThanBarsFitEndInACount() => With(list =>
    {
        var six = Enumerable.Repeat(Red, 6).ToArray();
        Show(list, false, Row("Fake Pilot 1", alert: Red, word: "SCRAM", lamp: RowLamp.Alarm, stack: six));
        Assert.Equal(6, All<Rectangle>(Line(list, "Fake Pilot 1")).Count(r => r.Width == 3 && r.Height == 12));
        Assert.DoesNotContain(All<TextBlock>(Line(list, "Fake Pilot 1")), t => t.Text.StartsWith("+", StringComparison.Ordinal));

        var nine = Enumerable.Repeat(Red, 9).ToArray();
        Show(list, false, Row("Fake Pilot 1", alert: Red, word: "SCRAM", lamp: RowLamp.Alarm, stack: nine));
        Assert.Equal(4, All<Rectangle>(Line(list, "Fake Pilot 1")).Count(r => r.Width == 3 && r.Height == 12));
        Assert.Contains(All<TextBlock>(Line(list, "Fake Pilot 1")), t => t.Text == "+5");
    });
}
