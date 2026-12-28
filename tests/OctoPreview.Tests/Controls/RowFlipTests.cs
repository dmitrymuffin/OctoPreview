using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using OctoPreview.Controls;
using Xunit;

namespace OctoPreview.Tests.Controls;

/// <summary>
/// 29.11: at some window widths the notifications page laid itself out on
/// every frame - a whole core, the interface jumping, the system's mouse at
/// two frames a second. A setting row put its controls under its words when
/// the words had too little room; beside the controls the words wrapped, the
/// page grew a scrollbar, the scrollbar took the width, the controls went
/// under, the page got shorter, the scrollbar went, and round again.
///
/// Rows of the kind in a scroller only just too short for them, at every
/// width across the switch: each row has to come to rest.
/// </summary>
public sealed class RowFlipTests
{
    private static void Settle(Window window)
    {
        window.UpdateLayout();
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
        window.UpdateLayout();
    }

    private static List<Border> Controls(int count, out StackPanel rows)
    {
        rows = new StackPanel();
        var controls = new List<Border>();
        for (var i = 0; i < count; i++)
        {
            var control = new Border { Width = 260, Height = 24, Background = Brushes.Gray };
            controls.Add(control);
            rows.Children.Add(Ui.SettingLine(
                "A setting with a long enough name to wrap when it is squeezed",
                "And a line about it that wraps as well, a few times over, when the controls stand beside it.",
                control, first: i == 0));
        }
        return controls;
    }

    [Fact]
    public void ASettingRowComesToRestAtEveryWidth()
    {
        Sta.Run(() =>
        {
            var controls = Controls(6, out var rows);
            var scroller = new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            var window = new Window
            {
                Content = scroller, Width = 700, Height = 520, Left = -20000, Top = -20000,
                ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None,
            };
            window.Show();

            var restless = new List<string>();
            try
            {
                foreach (var height in new[] { 360.0, 420, 480, 540, 600 })
                for (var width = 380.0; width <= 560; width += 1)
                {
                    window.Height = height;
                    window.Width = width;
                    Settle(window);
                    var before = controls.Select(Grid.GetRow).ToArray();
                    var flips = 0;
                    for (var round = 0; round < 4; round++)
                    {
                        Settle(window);
                        var now = controls.Select(Grid.GetRow).ToArray();
                        if (!now.SequenceEqual(before)) flips++;
                        before = now;
                    }
                    if (flips > 0) restless.Add($"{width}x{height}: {flips}");
                }
            }
            finally { window.Close(); }

            Assert.Empty(restless);
        });
    }
}
