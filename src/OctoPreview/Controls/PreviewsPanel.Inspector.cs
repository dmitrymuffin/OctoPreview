using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OctoPreview.Localization;

namespace OctoPreview.Controls;

/// <summary>
/// The inspector's frame: a head that says what is open - its face or icon, its
/// name, a line of facts - a foot with what is done to it, and between them the
/// blocks, two columns of them when the pane is wide enough, one when it is not.
///
/// It is built afresh when the pick changes, and again when something it says
/// changed elsewhere - never while a field in it is being typed into or a
/// slider in it is held. Values that move on their own, such as the overlay's
/// state, are rewritten in place on every tick by the view that shows them.
/// </summary>
public sealed partial class PreviewsPanel
{
    private readonly Border _inspectorHead = new() { Padding = new Thickness(Ui.PaneInset, 16, 150, 14) };
    private readonly ContentControl _inspectorFoot = new() { Focusable = false, IsTabStop = false };
    private readonly BlockColumns _inspectorBlocks = new() { ColumnWidth = 420, MaxColumns = 2, Gap = Ui.Gap3 };
    private ScrollViewer? _inspectorScroll;
    private string _inspectorSignature = "";

    /// <summary>What the view on show rewrites in place on every tick.</summary>
    private readonly List<Action> _inPlace = new();

    /// <summary>The name in the head is a field being typed into.</summary>
    private bool _renaming;

    private Border BuildInspector()
    {
        _inspectorBlocks.Margin = new Thickness(Ui.PaneInset, 2, Ui.ScrollGutter, 12);
        _inspectorScroll = Ui.PaneScroll(_inspectorBlocks);
        AutomationProperties.SetAutomationId(_inspectorScroll, "inspector.blocks");
        var pane = Ui.Pane(_inspectorHead, _inspectorScroll, _inspectorFoot);
        AutomationProperties.SetAutomationId(pane, "inspector");
        return pane;
    }

    private string InspectorSignature() => _pick switch
    {
        Pick.Accounts => AccountsSignature(),
        Pick.Pilot => PilotSignature(),
        Pick.Group => GroupSignature(),
        Pick.Profile => ProfileSignature(),
        Pick.Account => AccountSignature(),
        _ => AllSignature(),
    } + "|" + _config.Active.Id + "|" + _config.Active.Name + "|" + _config.DeveloperMode;

    /// <summary>On the tick: built again when what it says changed, and the moving values rewritten in place.</summary>
    private void RefreshInspector()
    {
        if (InspectorSignature() != _inspectorSignature && !Busy()) ShowInspector(fromTop: false);

        _syncing = true;
        try { foreach (var update in _inPlace) update(); }
        finally { _syncing = false; }
    }

    /// <summary>A field in the inspector is being typed into, or something in it is held: not the moment to build it again.</summary>
    private bool Busy()
    {
        if (_renaming) return true;
        if (Mouse.Captured is DependencyObject held && IsInside(held)) return true;
        return Keyboard.FocusedElement is TextBox typing && IsInside(typing);
    }

    private bool IsInside(DependencyObject element)
    {
        for (var at = element; at is not null; at = TreeWalk.ParentOf(at))
            if (ReferenceEquals(at, _inspectorScroll) || ReferenceEquals(at, _inspectorHead)) return true;
        return false;
    }

    /// <summary>Builds what the pick asks for.</summary>
    private void ShowInspector(bool fromTop)
    {
        var offset = fromTop ? 0 : _inspectorScroll?.VerticalOffset ?? 0;
        _inspectorSignature = InspectorSignature();
        _inPlace.Clear();
        _dial = null;
        _paintPlacement = null;

        var view = _pick switch
        {
            Pick.Accounts => AccountsView(),
            Pick.Pilot => PilotView(),
            Pick.Group when _group is not null => GroupView(_group),
            Pick.Profile when _profile is not null => ProfileView(_profile),
            Pick.Account => AccountView(),
            _ => AllView(),
        };

        _inspectorHead.Child = view.Head;
        _inspectorFoot.Content = view.Foot;
        _inspectorBlocks.Children.Clear();
        foreach (var block in view.Blocks) _inspectorBlocks.Children.Add(block);

        if (_inspectorScroll is { } scroll)
        {
            scroll.ScrollToVerticalOffset(offset);
            if (offset > 0) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => scroll.ScrollToVerticalOffset(offset));
        }
    }

    /// <summary>What the inspector shows for one pick.</summary>
    private sealed record View(UIElement Head, IReadOnlyList<UIElement> Blocks, UIElement Foot);

    // ---- the head -----------------------------------------------------------------

    /// <summary>
    /// The head: the face or icon, the name - with a pencil that turns it into a
    /// field when the thing can be renamed - and the line of facts under it.
    /// </summary>
    private UIElement Head(UIElement? icon, string title, IEnumerable<UIElement> facts, Action<string>? rename = null, string id = "inspector.title")
    {
        var name = new TextBlock
        {
            Text = title,
            Foreground = Brushes.White,
            FontSize = Ui.TitleSize,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetAutomationId(name, id);

        // The pencil stands right after the name, not at the far end of the
        // line (20.11). The name still trims on a narrow page: it may take the
        // line's width less the pencil's, set whenever the line is measured -
        // in a stack alone it was measured endless and simply clipped away.
        var titleLine = new Grid { Height = 30 };
        name.HorizontalAlignment = HorizontalAlignment.Left;
        if (rename is not null && _renaming)
        {
            var field = new TextBox
            {
                Text = title,
                MaxWidth = 360,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                FontSize = 16,
                FontWeight = FontWeights.SemiBold,
                Background = Ui.FieldFill,
                Foreground = Ui.FieldInk,
                CaretBrush = Ui.Ink,
                BorderBrush = Ui.Accent,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(6, 1, 6, 1),
                VerticalAlignment = VerticalAlignment.Center,
            };
            AutomationProperties.SetAutomationId(field, "inspector.rename");
            AutomationProperties.SetName(field, L.T("RenameField"));
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(field, true);
            var done = false;
            void Finish(bool keep)
            {
                if (done) return;
                done = true;
                _renaming = false;
                var typed = field.Text.Trim();
                if (keep && typed.Length > 0 && typed != title) rename(typed);
                ShowInspector(fromTop: false);
            }
            field.KeyDown += (_, e) =>
            {
                if (e.Key is not (Key.Enter or Key.Escape)) return;
                e.Handled = true;
                Finish(keep: e.Key == Key.Enter);
            };
            field.LostKeyboardFocus += (_, _) => Dispatcher.BeginInvoke(() => Finish(keep: true));
            titleLine.Children.Add(field);
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                field.Focus();
                field.SelectAll();
            });
        }
        else
        {
            if (rename is null)
            {
                titleLine.Children.Add(name);
            }
            else
            {
                var pencil = Ui.GhostIcon("\uE70F", L.T("Rename"), "inspector.pencil");
                pencil.Margin = new Thickness(Ui.Gap1 + 2, 2, 0, 0);
                System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(pencil, true);
                pencil.Click += (_, _) => StartRename();

                var together = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
                together.Children.Add(name);
                together.Children.Add(pencil);
                titleLine.Children.Add(together);
                titleLine.SizeChanged += (_, e) =>
                    name.MaxWidth = Math.Max(0, e.NewSize.Width - pencil.ActualWidth - pencil.Margin.Left - pencil.Margin.Right);
                pencil.SizeChanged += (_, _) =>
                    name.MaxWidth = Math.Max(0, titleLine.ActualWidth - pencil.ActualWidth - pencil.Margin.Left - pencil.Margin.Right);
            }
        }

        var sub = new WrapPanel { Margin = new Thickness(0, 2, 0, 0), MinHeight = 18 };
        foreach (var fact in facts)
        {
            if (fact is FrameworkElement placed) placed.Margin = new Thickness(0, 0, Ui.Gap3, 0);
            sub.Children.Add(fact);
        }

        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(titleLine);
        words.Children.Add(sub);

        var head = new DockPanel { LastChildFill = true };
        if (icon is not null)
        {
            if (icon is FrameworkElement placedIcon) placedIcon.Margin = new Thickness(0, 0, 14, 0);
            DockPanel.SetDock(icon, Dock.Left);
            head.Children.Add(icon);
        }
        head.Children.Add(words);
        return head;
    }

    /// <summary>The name in the head becomes a field, ready to type.</summary>
    private void StartRename()
    {
        _renaming = true;
        ShowInspector(fromTop: false);
    }

    /// <summary>One fact on the head's second line, in the ink it needs.</summary>
    private static TextBlock Fact(string text, Brush? ink = null) => new()
    {
        Text = text,
        Foreground = ink ?? Ui.Sub,
        FontSize = Ui.CaptionSize,
        TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center,
    };

    // ---- the foot -------------------------------------------------------------------

    /// <summary>The foot: a line of what to expect on the left, the buttons on the right.</summary>
    private static UIElement Foot(string hint, params UIElement[] buttons)
    {
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var button in buttons)
        {
            if (button is FrameworkElement placed) placed.Margin = new Thickness(Ui.Gap2, 0, 0, 0);
            right.Children.Add(button);
        }
        var words = new TextBlock
        {
            Text = hint,
            Foreground = Ui.Faint,
            FontSize = Ui.CaptionSize,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var dock = new DockPanel { LastChildFill = true, MinHeight = 30 };
        DockPanel.SetDock(right, Dock.Right);
        dock.Children.Add(right);
        dock.Children.Add(words);
        return dock;
    }

    /// <summary>A button of the foot: an icon and words.</summary>
    private static Button FootButton(string glyph, string text, string id)
    {
        var face = new StackPanel { Orientation = Orientation.Horizontal };
        if (glyph.Length > 0)
        {
            // In the button's own ink: red on a button that deletes, dark on the main one.
            var icon = Ui.Glyph(glyph, 12, Ui.Sub);
            icon.ClearValue(TextBlock.ForegroundProperty);
            icon.Margin = new Thickness(0, 1, Ui.Gap2, 0);
            face.Children.Add(icon);
        }
        face.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        var button = Ui.Button("");
        button.Content = face;
        button.MinHeight = 30;
        AutomationProperties.SetAutomationId(button, id);
        AutomationProperties.SetName(button, text);
        return button;
    }

    /// <summary>A foot button that throws something away: the words in the danger's red.</summary>
    private static Button DangerFootButton(string glyph, string text, string id)
    {
        var button = FootButton(glyph, text, id);
        button.Foreground = Ui.Danger;
        return button;
    }

    // ---- blocks -------------------------------------------------------------------------

    /// <summary>A block whose values the profile in force keeps: the profile's mark after its name.</summary>
    /// <summary>Scrolls the inspector to a block and lights its edge for a moment, once it is laid out.</summary>
    private void BringBlockIntoView(string id)
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            var block = _inspectorBlocks.Children.OfType<FrameworkElement>()
                .FirstOrDefault(b => AutomationProperties.GetAutomationId(b) == id);
            if (block is null || _inspectorScroll is not { } scroll) return;

            try
            {
                var top = block.TranslatePoint(new Point(0, 0), _inspectorBlocks).Y;
                scroll.ScrollToVerticalOffset(Math.Max(0, top - 4));
            }
            catch (InvalidOperationException) { return; }

            if (block is Border edge)
            {
                var rest = edge.BorderBrush;
                edge.BorderBrush = Ui.Accent;
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1400) };
                timer.Tick += (_, _) => { timer.Stop(); edge.BorderBrush = rest; };
                timer.Start();
            }
        });
    }

    /// <summary>A small button inside a block.</summary>
    private static Button SmallButton(string text, string? id = null)
    {
        var button = Ui.Button(text);
        button.Padding = new Thickness(10, 3, 10, 3);
        button.HorizontalAlignment = HorizontalAlignment.Left;
        if (id is not null) AutomationProperties.SetAutomationId(button, id);
        return button;
    }

    /// <summary>A wrapped line of explanation.</summary>
    private static TextBlock Explain(string text, double top = 6) => Ui.Hint(text, top);
}
