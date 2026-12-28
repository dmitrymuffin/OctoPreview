using System;
using System.Collections.Generic;
using System.Windows.Media;
using OctoPreview.Alerts;
using OctoPreview.Preview;
using Xunit;

namespace OctoPreview.Tests.Preview;

/// <summary>
/// The rule the compact list is built on: the game may change what a line says
/// and never how much room the list takes.
///
/// It came from a question with a picture: a battleship lands on a pack of
/// twenty and switches on a smartbomb. That is twenty alerts in one second. A
/// list that opened a mirror for each of them would cover the screen at the
/// exact moment the player needs to see it - and would ask DWM for twenty
/// registrations at once besides, which is the failure that used to take the
/// tool down on the third crop. So an alarm gets a colour, a word and numbers.
/// Geometry moves for the hand only.
/// </summary>
public sealed class CompactListTests
{
    private static CompactRow Quiet(string name, bool inGame = true) =>
        new(name, name, new IntPtr(name.GetHashCode()), inGame, Active: false,
            Lamp: inGame ? RowLamp.Turning : RowLamp.Out, Role: Logi, Alert: null, Word: "", Readings: default);

    private static CompactRow Alarmed(string name) =>
        new(name, name, new IntPtr(name.GetHashCode()), InGame: true, Active: false,
            Lamp: RowLamp.Alarm, Role: Logi, Alert: Color.FromRgb(255, 70, 70), Word: "SCRAM", Readings: new OctoPreview.Alerts.IncomingRates(1200, 0, 0));

    [Fact]
    public void TwentyAlarmsAtOnceDoNotChangeTheSizeOfTheList()
    {
        Sta.Run(() =>
        {
            var names = new List<string>();
            for (var i = 1; i <= 20; i++) names.Add("Pilot " + i);

            var list = new CompactList { Left = -7000, Top = -7000 };
            list.Show();

            list.Show(Section(names.ConvertAll(n => Quiet(n))));
            list.UpdateLayout();
            var quiet = (list.ActualWidth, list.ActualHeight);

            // The smartbomb.
            list.Show(Section(names.ConvertAll(n => Alarmed(n))));
            list.UpdateLayout();

            // Caught here first: sized to its content the list was 145 wide in
            // peace and 240 the moment the words and numbers arrived, so a
            // fight moved it sideways under the cursor. The width is the
            // player's now, not the game's.
            Assert.Equal(quiet, (list.ActualWidth, list.ActualHeight));

            list.Close();
        });
    }

    [Fact]
    public void ALineIsWrittenToRatherThanRebuilt()
    {
        Sta.Run(() =>
        {
            var list = new CompactList { Left = -7000, Top = -7000 };
            list.Show();

            var rows = new List<CompactRow> { Quiet("Alpha"), Quiet("Bravo") };
            list.Show(Section(rows));
            list.UpdateLayout();

            // Hovering lives on the line's own element, so a repaint that threw
            // the line away would drop the hover the player is in the middle of.
            var before = Lines(list);

            // Not vacuously: if the walk below stops finding rows, the test
            // would pass by comparing nothing with nothing.
            Assert.Equal(2, before.Count);

            list.Show(Section(new List<CompactRow> { Alarmed("Alpha"), Quiet("Bravo", inGame: false) }));
            list.UpdateLayout();

            Assert.Equal(before, Lines(list));

            list.Close();
        });
    }

    [Fact]
    public void GroupsSharingAWindowKeepTheirOwnHeadersAndTheirOwnLines()
    {
        Sta.Run(() =>
        {
            var list = new CompactList { Left = -7000, Top = -7000 };
            list.Show();

            // The same pilot in both groups, which is the case that decides
            // whether a line belongs to a pilot or to a pilot in a rotation.
            list.Show(new List<CompactSection>
            {
                new("Belts", new List<CompactRow> { Quiet("Alpha"), Quiet("Bravo") }),
                new("Roam",  new List<CompactRow> { Quiet("Alpha") }),
            });
            list.UpdateLayout();

            var headers = Texts(list);
            Assert.Contains(headers, h => h.EndsWith("Belts [2]", StringComparison.Ordinal));
            Assert.Contains(headers, h => h.EndsWith("Roam [1]", StringComparison.Ordinal));

            // Three lines, not two: Alpha turns with both rotations and is a
            // line under each, the way two separate lists would have shown it.
            Assert.Equal(3, Rows(list));

            list.Close();
        });
    }

    /// <summary>The headers of a list, which carry the group name and its count.</summary>
    private static List<string> Texts(CompactList list)
    {
        var found = new List<string>();
        Walk(list);
        return found;

        void Walk(System.Windows.DependencyObject node)
        {
            var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(node);
            for (var i = 0; i < count; i++)
            {
                var child = System.Windows.Media.VisualTreeHelper.GetChild(node, i);
                if (child is System.Windows.Controls.Border header &&
                    System.Windows.Automation.AutomationProperties.GetAutomationId(header) == "list.header")
                    found.Add(System.Windows.Automation.AutomationProperties.GetName(header));

                Walk(child);
            }
        }
    }

    /// <summary>How many lines the list is showing.</summary>
    private static int Rows(CompactList list)
    {
        var count = 0;
        Walk(list);
        return count;

        void Walk(System.Windows.DependencyObject node)
        {
            var children = System.Windows.Media.VisualTreeHelper.GetChildrenCount(node);
            for (var i = 0; i < children; i++)
            {
                var child = System.Windows.Media.VisualTreeHelper.GetChild(node, i);
                if (child is System.Windows.Controls.Border { Height: 22 }) count++;
                Walk(child);
            }
        }
    }

    /// <summary>One group's worth of lines, which is what a list held before groups could share one.</summary>
    private static List<CompactSection> Section(List<CompactRow> rows) =>
        new() { new CompactSection("Pack", rows) };

    /// <summary>The yellow a player would give their logistics pilots.</summary>
    private static readonly Color Logi = Color.FromRgb(255, 213, 74);

    [Fact]
    public void WhoAPilotIsSurvivesWhatIsHappeningToThem()
    {
        Sta.Run(() =>
        {
            var list = new CompactList { Left = -7000, Top = -7000 };
            list.Show();

            // A pack with logistics in it: the row says what they are by a band
            // down its left edge, and an alarm fills the row. Both at once is
            // the case this is for - "which of these twenty being shot is the
            // logi" is the question, and one background could not answer it.
            list.Show(Section(new List<CompactRow> { Alarmed("Alpha") }));
            list.UpdateLayout();

            Assert.Equal(Logi, Band(list));

            list.Close();
        });
    }

    /// <summary>The colour of the first row's role band.</summary>
    private static Color Band(CompactList list)
    {
        Color found = Colors.Transparent;
        Walk(list);
        return found;

        void Walk(System.Windows.DependencyObject node)
        {
            var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(node);
            for (var i = 0; i < count; i++)
            {
                var child = System.Windows.Media.VisualTreeHelper.GetChild(node, i);
                if (found == Colors.Transparent &&
                    child is System.Windows.Controls.Border { Width: 4, Background: SolidColorBrush brush })
                    found = brush.Color;

                Walk(child);
            }
        }
    }

    [Fact]
    public void TheBlinkReachesTheBarAcrossTheLine()
    {
        Sta.Run(() =>
        {
            var list = new CompactList { Left = -7000, Top = -7000 };
            list.Show();

            // The colour arrives carrying the beat in its alpha - the same beat
            // as the ring on a preview. It used to be dropped for a fixed fifth,
            // which threw the blink away without anybody noticing.
            var lit = Alarmed("Alpha") with { Alert = Color.FromArgb(255, 235, 80, 80) };
            var dim = Alarmed("Alpha") with { Alert = Color.FromArgb(40, 235, 80, 80) };

            list.Show(Section(new List<CompactRow> { lit }));
            list.UpdateLayout();
            var bright = RowFill(list);

            list.Show(Section(new List<CompactRow> { dim }));
            list.UpdateLayout();
            var faint = RowFill(list);

            Assert.True(bright > faint, $"blink lost: {bright} then {faint}");

            list.Close();
        });
    }

    /// <summary>The alpha of the first row's bar.</summary>
    private static byte RowFill(CompactList list)
    {
        byte found = 0;
        Walk(list);
        return found;

        void Walk(System.Windows.DependencyObject node)
        {
            var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(node);
            for (var i = 0; i < count; i++)
            {
                var child = System.Windows.Media.VisualTreeHelper.GetChild(node, i);
                if (found == 0 && child is System.Windows.Controls.Border { Height: 22, Background: SolidColorBrush brush })
                    found = brush.Color.A;

                Walk(child);
            }
        }
    }

    [Fact]
    public void WhatIsWorthActingOnIsToldFromWhatIsWorthKnowing()
    {
        // The lamp has one dot for two questions, so the ladder that already
        // decides which notification owns a tile decides its colour too:
        // losing the server, being held and a capsuleer shooting you are red,
        // and everything below them is amber.
        Assert.True(AlertEngine.IsAlarm("Disconnect"));
        Assert.True(AlertEngine.IsAlarm(AlertEngine.TackleScram));
        Assert.True(AlertEngine.IsAlarm(AlertEngine.TacklePoint));
        Assert.True(AlertEngine.IsAlarm(AlertEngine.DamageInPvp));

        Assert.False(AlertEngine.IsAlarm("Jammed"));
        Assert.False(AlertEngine.IsAlarm(AlertEngine.DamageInPve));
        Assert.False(AlertEngine.IsAlarm("RemoteRepairReceived"));
        Assert.False(AlertEngine.IsAlarm("HoldFull"));
    }

    /// <summary>The identity of each row element, so a rebuild can be told from a rewrite.</summary>
    private static List<int> Lines(CompactList list)
    {
        var found = new List<int>();
        Walk(list, found);
        return found;

        static void Walk(System.Windows.DependencyObject node, List<int> found)
        {
            var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(node);
            for (var i = 0; i < count; i++)
            {
                var child = System.Windows.Media.VisualTreeHelper.GetChild(node, i);
                if (child is System.Windows.Controls.Border { Height: 22 } row)
                    found.Add(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(row));

                Walk(child, found);
            }
        }
    }
}
