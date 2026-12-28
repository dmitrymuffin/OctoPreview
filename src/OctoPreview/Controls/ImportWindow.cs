using System;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using OctoPreview.Import;
using OctoPreview.Localization;

namespace OctoPreview.Controls;

/// <summary>
/// The import from EVE-O Preview or EVE-X Preview, as a window over the whole
/// program. One window for every way in (28.12): the first start, the profile
/// menu and Settings - the last two asked with a system message box before.
///
/// On the first start it asks one thing - import the setup, or skip. One
/// button for both tools (owner 28.12): the file says which it is from. Asked
/// for from the menu or Settings, it comes up with the file already chosen,
/// and without the welcome.
///
/// Before (to 28.12) the first start was a card on the previews page with
/// three ways to begin; the owner liked that it was there and not how it
/// looked. One question now, over everything, and nothing else can be pressed
/// until it is answered - by a button, by "Skip" or by Esc.
///
/// Two steps in the one window. The first is the choice. A file chosen and
/// read, the second says what it holds and what will be made of it, with
/// "Import" and "Back"; a file that cannot be read keeps the first step and
/// says why under the buttons. Either end is final: the window does not come
/// back, and the import stays under Settings.
/// </summary>
public sealed class ImportWindow : Grid
{
    private readonly Func<string?> _pick;
    private readonly Func<string, (ImportPlan? Plan, string? Failure)> _read;
    private readonly Action<ImportPlan> _take;
    private readonly ContentControl _step = new() { Focusable = false };
    private readonly TextBlock _failure = new()
    {
        Foreground = Ui.Ailing,
        FontSize = Ui.CaptionSize,
        TextWrapping = TextWrapping.Wrap,
        TextAlignment = TextAlignment.Center,
        Margin = new Thickness(0, Ui.Gap3, 0, 0),
        Visibility = Visibility.Collapsed,
    };
    private readonly bool _welcome;
    private bool _asking = true;

    private string Area => _welcome ? "first-run" : "import";

    /// <summary>Answered: true when a setup was brought over, false when skipped.</summary>
    public event Action<bool>? Closed;

    /// <param name="pick">Asks the player for the other tool's settings file; null when they let it go.</param>
    /// <param name="read">Reads the file: the plan, or why not.</param>
    /// <param name="take">Makes the profile of the plan the player agreed to.</param>
    /// <param name="welcome">The first start: the welcome, the question and "Skip". Off, the window is the import asked for.</param>
    /// <param name="file">A file already chosen, to read at once.</param>
    public ImportWindow(Func<string?> pick, Func<string, (ImportPlan? Plan, string? Failure)> read, Action<ImportPlan> take,
                        bool welcome = true, string? file = null)
    {
        _welcome = welcome;
        _pick = pick;
        _read = read;
        _take = take;
        AutomationProperties.SetAutomationId(this, "import.window");
        AutomationProperties.SetAutomationId(_failure, "import.failure");

        // Over everything, and taking every click: what is under it waits.
        Children.Add(new Border { Background = Ui.Scrim });

        // Glass like every pane, on a ground of its own: the glass shows the
        // backdrop, and what is under this window must not read through it.
        var card = new Border
        {
            Width = 480,
            Background = Ui.PageFill,
            CornerRadius = new CornerRadius(Glass.Radius),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(Ui.Gap6),
            Child = Glass.Make(new Border { Padding = new Thickness(28, 28, 28, 20), Child = _step }),
        };
        AutomationProperties.SetAutomationId(card, "import.card");
        Children.Add(card);

        // Tab stays inside, Esc is "Skip" on the first step and "Back" on the second.
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetDirectionalNavigation(this, KeyboardNavigationMode.Cycle);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            if (_asking || !_welcome) Skip(); else Ask();
        };

        Loaded += (_, _) =>
        {
            if (!Shell.Motion) return;
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
        };

        Ask();
        if (file is not null) Take(file);
    }

    // ---- the first step: the choice --------------------------------------------------------

    private void Ask()
    {
        _asking = true;
        var body = new StackPanel();

        if (_welcome && Branding.Mark() is { } mark)
        {
            var picture = new Image
            {
                Source = mark,
                Width = 72, Height = 72,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, Ui.Gap4),
            };
            RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
            body.Children.Add(picture);
        }
        var title = Title(L.T(_welcome ? "FirstRunTitle" : "ImportSection"));
        title.Margin = new Thickness(0, 0, 0, _welcome ? 0 : Ui.Gap6 - 4);
        body.Children.Add(title);
        if (_welcome)
            body.Children.Add(new TextBlock
            {
                Text = L.T("FirstRunText"),
                Foreground = Ui.Sub,
                FontSize = Ui.BodySize,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, Ui.Gap2, 0, Ui.Gap6 - 4),
            });

        var first = Ui.Primary(Ui.Button(L.T("FirstRunImport")));
        first.Padding = new Thickness(28, 9, 28, 9);
        first.HorizontalAlignment = HorizontalAlignment.Center;
        AutomationProperties.SetAutomationId(first, "import.choose");
        first.Click += (_, _) => Choose();
        body.Children.Add(first);
        (_failure.Parent as Panel)?.Children.Remove(_failure);   // back from the second step: it sat in the last first one
        body.Children.Add(_failure);

        var skip = Ui.Button(L.T(_welcome ? "FirstRunSkip" : "Close"));
        AutomationProperties.SetAutomationId(skip, "import.skip");
        skip.Click += (_, _) => Skip();
        body.Children.Add(Foot(_welcome ? L.T("FirstRunLater") : "", skip));

        _step.Content = body;
        Dispatcher.BeginInvoke(() => first.Focus());
    }

    private void Choose()
    {
        _failure.Visibility = Visibility.Collapsed;
        Diagnostics.DevLog.Note(Area, "asked for the other tool's file");

        if (_pick() is not { } file)
        {
            Diagnostics.DevLog.Note(Area, "no file chosen");
            return;
        }
        Take(file);
    }

    /// <summary>Reads a chosen file: on to what it holds, or why not, under the button.</summary>
    private void Take(string file)
    {
        var (plan, failure) = _read(file);
        if (plan is null)
        {
            _failure.Text = failure ?? "";
            _failure.Visibility = Visibility.Visible;
            return;
        }

        Show(plan, file);
    }

    private void Skip()
    {
        Diagnostics.DevLog.Note(Area, _welcome ? "skipped" : "closed without an import");
        Closed?.Invoke(false);
    }

    // ---- the second step: what the file holds ----------------------------------------------

    private void Show(ImportPlan plan, string file)
    {
        _asking = false;
        var body = new StackPanel();

        var title = Title(L.T("FirstRunPlanTitle", plan.Source));
        title.TextAlignment = TextAlignment.Left;
        body.Children.Add(title);
        body.Children.Add(new TextBlock
        {
            Text = Path.GetFileName(file),
            Foreground = Ui.Faint,
            FontSize = Ui.CaptionSize,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 2, 0, Ui.Gap3),
        });

        // The same words the import under Settings asks with, line by line:
        // a line set in from the left is an item of the line above it.
        var lines = new StackPanel();
        foreach (var line in ForeignImport.Describe(plan).Split('\n'))
        {
            if (line.Length == 0) { lines.Children.Add(new Border { Height = Ui.Gap2 }); continue; }

            var item = line.StartsWith("  ", StringComparison.Ordinal);
            lines.Children.Add(new TextBlock
            {
                Text = item ? line.Trim().TrimStart('-').Trim() : line,
                Foreground = item ? Ui.Sub : Ui.Ink,
                FontSize = Ui.BodySize,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(item ? Ui.Gap3 : 0, 2, 0, 2),
            });
        }
        var list = new ScrollViewer
        {
            Content = lines,
            MaxHeight = 300,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
        };
        AutomationProperties.SetAutomationId(list, "import.plan");
        body.Children.Add(list);

        var take = Ui.Primary(Ui.Button(L.T("FirstRunTake")));
        AutomationProperties.SetAutomationId(take, "import.take");
        take.Margin = new Thickness(Ui.Gap2, 0, 0, 0);
        take.Click += (_, _) =>
        {
            Diagnostics.DevLog.Note(Area, $"imported from {plan.Source}: {plan.Previews.Count} previews, {plan.Groups.Count} groups");
            _take(plan);
            Closed?.Invoke(true);
        };

        // Asked for with a file in hand, there is no step to go back to: the way out is "Cancel".
        var back = Ui.Button(L.T(_welcome ? "FirstRunBack" : "Cancel"));
        AutomationProperties.SetAutomationId(back, "import.back");
        back.Click += (_, _) => { if (_welcome) Ask(); else Skip(); };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(back);
        buttons.Children.Add(take);
        body.Children.Add(Foot("", buttons));

        _step.Content = body;
        Dispatcher.BeginInvoke(() => take.Focus());
    }

    // ---- the parts ------------------------------------------------------------------------------

    private static TextBlock Title(string text) => new()
    {
        Text = text,
        Foreground = Brushes.White,
        FontSize = Ui.TitleSize,
        FontWeight = FontWeights.SemiBold,
        TextWrapping = TextWrapping.Wrap,
        TextAlignment = TextAlignment.Center,
    };

    /// <summary>The window's last line, under a hairline: quiet words on the left, the way out on the right.</summary>
    private static Border Foot(string words, UIElement right)
    {
        var line = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(right, Dock.Right);
        line.Children.Add(right);
        line.Children.Add(new TextBlock
        {
            Text = words,
            Foreground = Ui.Faint,
            FontSize = Ui.CaptionSize,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, Ui.Gap3, 0),
        });

        return new Border
        {
            Child = line,
            BorderBrush = Ui.Hairline,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(0, Ui.Gap3, 0, 0),
            Margin = new Thickness(0, Ui.Gap6 - 4, 0, 0),
        };
    }
}
