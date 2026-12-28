using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OctoPreview.Preview;
using Xunit;

namespace OctoPreview.Tests.Preview;

/// <summary>
/// A group folded into its header: one strip instead of its lines, and the
/// loudest thing under it still on show, so folding a group away never hides a
/// scram. Only the hand folds it; an alert changes what the strip says, never
/// how much room it takes.
/// </summary>
public sealed class CompactFoldTests
{
    private static readonly Color Logi = Color.FromRgb(255, 213, 74);

    private static CompactRow Quiet(string name) =>
        new(name, name, new IntPtr(name.GetHashCode()), true, Active: false,
            Lamp: RowLamp.Turning, Role: Logi, Alert: null, Word: "", Readings: default);

    private static CompactRow Lit(string name, string word, RowLamp lamp) =>
        new(name, name, new IntPtr(name.GetHashCode()), InGame: true, Active: false,
            Lamp: lamp, Role: Logi, Alert: Color.FromRgb(255, 70, 70), Word: word, Readings: default,
            Stack: new[] { Color.FromRgb(255, 70, 70) });

    private static List<CompactSection> Pack(bool folded, params CompactRow[] rows) =>
        new() { new CompactSection("Pack", rows, Id: "g1", Folded: folded) };

    /// <summary>The lines on show: the borders of a line's height that are visible.</summary>
    private static int ShownLines(DependencyObject node)
    {
        var count = 0;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            if (child is Border { Height: 22, Visibility: Visibility.Visible }) count++;
            count += ShownLines(child);
        }
        return count;
    }

    private static string HeaderText(DependencyObject node)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            if (child is Border header && System.Windows.Automation.AutomationProperties.GetAutomationId(header) == "list.header")
                return System.Windows.Automation.AutomationProperties.GetName(header);
            if (HeaderText(child) is { Length: > 0 } found) return found;
        }
        return "";
    }

    [Fact]
    public void FoldedIsTheHeaderAlone()
    {
        Sta.Run(() =>
        {
            var list = new CompactList { Left = -7000, Top = -7000 };
            list.Show();

            var rows = new[] { Quiet("Alpha"), Quiet("Bravo"), Quiet("Charlie") };
            list.Show(Pack(false, rows));
            list.UpdateLayout();
            var open = list.ActualHeight;
            Assert.Equal(3, ShownLines(list));

            list.Show(Pack(true, rows));
            list.UpdateLayout();
            Assert.Equal(0, ShownLines(list));
            Assert.True(list.ActualHeight < open - 3 * 20, $"{list.ActualHeight} against {open}");
            Assert.StartsWith("Pack [3]", HeaderText(list));

            // Opened again: the same lines come back.
            list.Show(Pack(false, rows));
            list.UpdateLayout();
            Assert.Equal(3, ShownLines(list));
            Assert.Equal(open, list.ActualHeight);

            list.Close();
        });
    }

    [Fact]
    public void AFoldedGroupStillSaysItsLoudestAndDoesNotGrowForIt()
    {
        Sta.Run(() =>
        {
            var list = new CompactList { Left = -7000, Top = -7000 };
            list.Show();

            list.Show(Pack(true, Quiet("Alpha"), Quiet("Bravo"), Quiet("Charlie")));
            list.UpdateLayout();
            var quiet = (list.ActualWidth, list.ActualHeight);

            // A notice on Alpha, a scram on Charlie: the scram is what the strip says.
            list.Show(Pack(true, Lit("Alpha", "REPS", RowLamp.Notice), Quiet("Bravo"), Lit("Charlie", "SCRAM", RowLamp.Alarm)));
            list.UpdateLayout();

            var header = HeaderText(list);
            Assert.Contains("SCRAM", header);
            Assert.Contains("Charlie", header);
            Assert.DoesNotContain("REPS", header);
            Assert.Equal(quiet, (list.ActualWidth, list.ActualHeight));

            list.Close();
        });
    }

    [Fact]
    public void AClickOnTheHeaderAsksToFoldItsGroup()
    {
        Sta.Run(() =>
        {
            var list = new CompactList { Left = -7000, Top = -7000 };
            list.Show();
            list.Show(Pack(false, Quiet("Alpha")));
            list.UpdateLayout();

            var asked = new List<string>();
            list.FoldToggled += asked.Add;

            var header = FindHeader(list)!;
            header.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(
                System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left)
            {
                RoutedEvent = UIElement.MouseLeftButtonUpEvent,
            });

            Assert.Equal(new[] { "g1" }, asked);
            list.Close();
        });
    }

    private static Border? FindHeader(DependencyObject node)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            if (child is Border border && System.Windows.Automation.AutomationProperties.GetAutomationId(border) == "list.header") return border;
            if (FindHeader(child) is { } found) return found;
        }
        return null;
    }
}
