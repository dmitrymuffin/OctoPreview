using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using OctoPreview.Localization;

namespace OctoPreview.Controls;

/// <summary>
/// A colour as one small button: a dot of the colour in force and what it is -
/// "global color", "none", "#FFB03C" - and a card under it with the choices.
/// It was the palette itself, nine buttons wide, once per colour on every page
/// that has one: two such rows were a third of a pilot's settings, for
/// something set once.
///
/// The card says each choice in words or shows it big: "as above" and "none"
/// are rows with a tick, the colours are round swatches, and the colour of
/// one's own is typed or taken from the screen, both named. It opens towards
/// the room the window has - left of the button near the right edge, above it
/// near the bottom - so it never hangs out of the window, and it slides in
/// from the button rather than appearing.
/// </summary>
public sealed class ColourButton : Grid
{
    private const double CardWidth = 272;
    private const double Shade = 12;          // room round the card for its shadow
    private const double Gap = 4;              // between the button and the card

    private static readonly Brush Hover = Ui.Frozen(Color.FromArgb(0x16, 0xFF, 0xFF, 0xFF));
    private static readonly Brush Edge = Ui.Frozen(Color.FromArgb(150, 120, 128, 140));
    private static readonly Duration Quick = new(TimeSpan.FromMilliseconds(150));
    private static readonly IEasingFunction Out = new CubicEase { EasingMode = EasingMode.EaseOut };

    private readonly Button _open;
    private readonly Popup _popup = new() { Placement = PlacementMode.Custom, StaysOpen = false, AllowsTransparency = true };
    private readonly Border _card = new();
    private readonly TranslateTransform _slide = new();
    private readonly RotateTransform _turn = new();
    private readonly Border _dot = new() { Width = 14, Height = 14, CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _text = new() { FontSize = Ui.CaptionSize, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(Ui.Gap2, 0, Ui.Gap1, 0) };
    private readonly bool _inheritable;

    // the card's parts that change with the colour
    private readonly Border _inheritDot = new() { Width = 16, Height = 16, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), BorderBrush = Edge };
    private readonly TextBlock _inheritText = new() { FontSize = Ui.BodySize, VerticalAlignment = VerticalAlignment.Center };
    private readonly List<(Choice Item, Color? Colour, TextBlock Tick)> _rows = new();
    private readonly List<(Choice Item, Color Colour, Border Ring, TextBlock Tick)> _swatches = new();
    private readonly TextBox _hex = new();
    private bool _opensUp;
    private long _closedAt;

    private Color? _value;
    private Color _inherited = Colors.Transparent;
    private string _inheritedCaption = L.T("ColourInherit");

    /// <summary>Null: as the level above. A transparent colour: none.</summary>
    public event Action<Color?>? Picked;

    /// <param name="inheritable">False at the global level, which has nothing above it to inherit from.</param>
    /// <param name="title">What the colour is for, at the top of the card: "Backdrop", "Active frame".</param>
    public ColourButton(bool inheritable, string? title = null)
    {
        _inheritable = inheritable;
        HorizontalAlignment = HorizontalAlignment.Left;

        var chevron = new TextBlock
        {
            Text = "\uE70D", FontFamily = Ui.IconFont, FontSize = 9, Foreground = Ui.Sub,
            VerticalAlignment = VerticalAlignment.Center,
            RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = _turn,
        };
        var face = new StackPanel { Orientation = Orientation.Horizontal };
        face.Children.Add(_dot);
        face.Children.Add(_text);
        face.Children.Add(chevron);

        _open = Ui.Button("");
        _open.Content = face;
        _open.Padding = new Thickness(Ui.Gap2, 4, Ui.Gap2, 4);
        AutomationProperties.SetAutomationId(_open, "colour.open");
        // A press on the button while the card is open closes it - and the
        // card has already closed itself on that very press, being a click
        // outside it. So a close that just happened under the button is the
        // answer to this click, not a reason to open again.
        _open.Click += (_, _) =>
        {
            if (!_popup.IsOpen && Environment.TickCount64 - _closedAt < 300 && _open.IsMouseOver) return;
            _popup.IsOpen = !_popup.IsOpen;
        };
        Children.Add(_open);

        _card.Child = BuildCard(title);
        _card.Width = CardWidth;
        _card.Background = Ui.PopupFill;
        _card.BorderBrush = Ui.BlockEdge;
        _card.BorderThickness = new Thickness(1);
        _card.CornerRadius = new CornerRadius(8);
        _card.Padding = new Thickness(Ui.Gap2, Ui.Gap2, Ui.Gap2, Ui.Gap3);
        _card.Margin = new Thickness(Shade);
        _card.RenderTransform = _slide;
        _card.Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 2, Direction = 270, Opacity = 0.5, Color = Colors.Black };
        _card.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            _popup.IsOpen = false;
            _open.Focus();
            e.Handled = true;
        };

        _popup.Child = _card;
        _popup.PlacementTarget = _open;
        _popup.CustomPopupPlacementCallback = Place;
        _popup.Opened += (_, _) => Arrive();
        _popup.Closed += (_, _) => { _closedAt = Environment.TickCount64; Turn(0); };
        // The card goes with the page: another tab, another pilot, the window put away.
        IsVisibleChanged += (_, _) => { if (!IsVisible) _popup.IsOpen = false; };
        Children.Add(_popup);

        if (!inheritable) _value = Colors.Transparent;
        Paint();
    }

    /// <summary>Marks the colour in force, without raising anything.</summary>
    /// <summary>
    /// The face says the colour in force even when it is taken from above - its
    /// dot and its number - and the row it stands in says from where (see
    /// <see cref="OwnRow"/>). Off, the face says the source in words, as it did.
    /// </summary>
    public bool FaceSaysValue { get; set; }

    public void Show(Color? colour)
    {
        _value = colour;
        Paint();
    }

    /// <summary>What "as the level above" amounts to right now, and what that level is called.</summary>
    public void ShowInherited(Color effective, string caption)
    {
        _inherited = effective;
        _inheritedCaption = caption;
        Paint();
    }

    // ---- the card -------------------------------------------------------------

    private UIElement BuildCard(string? title)
    {
        var stack = new StackPanel();

        if (title is not null)
            stack.Children.Add(new TextBlock
            {
                Text = title, Foreground = Ui.Sub, FontSize = Ui.CaptionSize,
                Margin = new Thickness(Ui.Gap2, 2, 0, Ui.Gap2),
            });

        // "As above" and "none": words, so they cannot be taken for colours.
        if (_inheritable)
            stack.Children.Add(Row(_inheritDot, _inheritText, null, "colour.inherit"));

        var noneDot = new Border
        {
            Width = 16, Height = 16, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), BorderBrush = Ui.Sub,
            Child = new System.Windows.Shapes.Line { X1 = 3, Y1 = 12, X2 = 12, Y2 = 3, Stroke = Ui.Sub, StrokeThickness = 1.2 },
        };
        var noneText = new TextBlock { Text = L.T("ColourNone"), FontSize = Ui.BodySize, Foreground = Ui.Ink, VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(Row(noneDot, noneText, Colors.Transparent, "colour.none"));

        stack.Children.Add(Rule());

        // The colours: big round swatches, the one in force ringed and ticked.
        var swatches = new UniformGrid { Columns = ColourPicker.Palette.Length, Margin = new Thickness(Ui.Gap1, Ui.Gap1, Ui.Gap1, Ui.Gap1) };
        foreach (var colour in ColourPicker.Palette) swatches.Children.Add(Swatch(colour));
        stack.Children.Add(swatches);

        stack.Children.Add(Rule());

        // One's own: typed, or taken off the screen - both said in words.
        var own = new DockPanel { Margin = new Thickness(Ui.Gap2, Ui.Gap2, Ui.Gap1, 0), LastChildFill = true };
        var dropper = Ui.Button("");
        var dropFace = new StackPanel { Orientation = Orientation.Horizontal };
        dropFace.Children.Add(new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M14,3 L17,6 L10,13 L8,15 L5,15 L5,12 L7,10 Z M13,4 L16,7"),
            Stroke = Ui.Ink, StrokeThickness = 1.4, StrokeLineJoin = PenLineJoin.Round,
            Width = 20, Height = 18, VerticalAlignment = VerticalAlignment.Center,
        });
        dropFace.Children.Add(new TextBlock { Text = L.T("ColourFromScreen"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(Ui.Gap1, 0, 0, 0) });
        dropper.Content = dropFace;
        dropper.Padding = new Thickness(Ui.Gap2, 3, Ui.Gap2, 3);
        AutomationProperties.SetAutomationId(dropper, "colour.screen");
        AutomationProperties.SetName(dropper, L.T("ColourDropper"));
        dropper.Click += (_, _) =>
        {
            _popup.IsOpen = false;
            if (ScreenPicker.Pick() is { } picked) Choose(picked);
        };
        DockPanel.SetDock(dropper, Dock.Right);
        own.Children.Add(dropper);

        _hex.Background = Ui.FieldFill;
        _hex.Foreground = Ui.Ink;
        _hex.BorderBrush = Ui.FieldEdge;
        _hex.BorderThickness = new Thickness(1);
        _hex.Padding = new Thickness(6, 3, 6, 3);
        _hex.Margin = new Thickness(0, 0, Ui.Gap2, 0);
        _hex.FontFamily = new FontFamily("Consolas");
        _hex.VerticalContentAlignment = VerticalAlignment.Center;
        _hex.MaxLength = 7;
        AutomationProperties.SetAutomationId(_hex, "colour.hex");
        AutomationProperties.SetName(_hex, L.T("ColourOwn"));
        _hex.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            if (ParseHex(_hex.Text) is { } typed) Choose(typed);
            else _hex.BorderBrush = Ui.Frozen(Color.FromRgb(242, 95, 92));
            e.Handled = true;
        };
        _hex.TextChanged += (_, _) => _hex.BorderBrush = Ui.FieldEdge;
        var hexWords = new StackPanel();
        hexWords.Children.Add(new TextBlock { Text = L.T("ColourOwn"), Foreground = Ui.Sub, FontSize = Ui.CaptionSize, Margin = new Thickness(0, 0, 0, 2) });
        hexWords.Children.Add(_hex);
        own.Children.Add(hexWords);
        dropper.VerticalAlignment = VerticalAlignment.Bottom;
        stack.Children.Add(own);

        return stack;
    }

    private UIElement Row(UIElement mark, TextBlock words, Color? colour, string id)
    {
        var tick = Tick(Ui.Accent);
        var line = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(tick, Dock.Right);
        line.Children.Add(tick);
        if (mark is FrameworkElement placed) { placed.Margin = new Thickness(0, 0, Ui.Gap3, 0); placed.VerticalAlignment = VerticalAlignment.Center; }
        DockPanel.SetDock(mark, Dock.Left);
        line.Children.Add(mark);
        line.Children.Add(words);

        var item = new Choice(() => words.Text, () => Choose(colour))
        {
            Child = line,
            Height = 34,
            Padding = new Thickness(Ui.Gap2, 0, Ui.Gap2, 0),
            CornerRadius = new CornerRadius(5),
            Background = Brushes.Transparent,
        };
        AutomationProperties.SetAutomationId(item, id);
        item.MouseEnter += (_, _) => item.Background = Hover;
        item.MouseLeave += (_, _) => item.Background = Brushes.Transparent;
        _rows.Add((item, colour, tick));
        return item;
    }

    private UIElement Swatch(Color colour)
    {
        var tick = Tick(Ui.Frozen(Brightness(colour) > 150 ? Colors.Black : Colors.White));
        var fill = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Background = Ui.Frozen(colour), Child = tick };
        var ring = new Border
        {
            Width = 38, Height = 38, CornerRadius = new CornerRadius(19),
            BorderThickness = new Thickness(2), BorderBrush = Brushes.Transparent,
            Child = fill,
        };
        var grow = new ScaleTransform(1, 1);
        var name = $"#{colour.R:X2}{colour.G:X2}{colour.B:X2}";
        var item = new Choice(() => name, () => Choose(colour))
        {
            Child = ring,
            Background = Brushes.Transparent,
            Height = 42,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = grow,
        };
        AutomationProperties.SetAutomationId(item, "colour.swatch");
        item.MouseEnter += (_, _) => Grow(grow, 1.1);
        item.MouseLeave += (_, _) => Grow(grow, 1);
        _swatches.Add((item, colour, ring, tick));
        return item;
    }

    private static TextBlock Tick(Brush ink) => new()
    {
        Text = "\uE73E", FontFamily = Ui.IconFont, FontSize = 12, Foreground = ink,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        Visibility = Visibility.Hidden,
    };

    private static UIElement Rule() => new Border { Height = 1, Background = Ui.BlockEdge, Margin = new Thickness(Ui.Gap1, Ui.Gap2, Ui.Gap1, Ui.Gap2) };

    private void Choose(Color? colour)
    {
        _value = colour;
        Paint();
        _popup.IsOpen = false;
        Picked?.Invoke(colour);
    }

    // ---- what is shown ----------------------------------------------------------

    private void Paint()
    {
        Color? shown;
        string said;
        if (_value is null && _inheritable && FaceSaysValue)
        {
            shown = _inherited;
            said = _inherited.A > 0 ? $"#{_inherited.R:X2}{_inherited.G:X2}{_inherited.B:X2}" : L.T("ColourNone");
        }
        else if (_value is null && _inheritable) { shown = _inherited; said = _inheritedCaption; }
        else if (_value is not { A: > 0 } c) { shown = null; said = L.T("ColourNone"); }
        else { shown = c; said = $"#{c.R:X2}{c.G:X2}{c.B:X2}"; }

        _dot.Background = shown is { A: > 0 } fill ? Ui.Frozen(fill) : Brushes.Transparent;
        _dot.BorderBrush = shown is { A: > 0 } ? Brushes.Transparent : Ui.Sub;
        _text.Text = said;
        _text.Foreground = _value is null && _inheritable && !FaceSaysValue ? Ui.Sub : Ui.Ink;
        AutomationProperties.SetName(this, said);

        _inheritDot.Background = _inherited.A == 0 ? Brushes.Transparent : Ui.Frozen(_inherited);
        _inheritText.Text = _inheritedCaption;
        _inheritText.Foreground = Ui.Ink;

        foreach (var (_, colour, tick) in _rows)
        {
            var on = colour is null ? _value is null : _value is { A: 0 };
            tick.Visibility = on ? Visibility.Visible : Visibility.Hidden;
        }

        var custom = _value is { A: > 0 } v && !Array.Exists(ColourPicker.Palette, p => Close(p, v));
        foreach (var (_, colour, ring, tick) in _swatches)
        {
            var on = _value is { A: > 0 } chosen && Close(colour, chosen);
            ring.BorderBrush = on ? Brushes.White : Brushes.Transparent;
            tick.Visibility = on ? Visibility.Visible : Visibility.Hidden;
        }
        _hex.Text = custom ? said : "";
    }

    private static bool Close(Color a, Color b) =>
        Math.Abs(a.R - b.R) < 8 && Math.Abs(a.G - b.G) < 8 && Math.Abs(a.B - b.B) < 8;

    private static double Brightness(Color c) => 0.299 * c.R + 0.587 * c.G + 0.114 * c.B;

    /// <summary>"#ffb03c", "ffb03c", "#FB3": a colour; anything else: none.</summary>
    internal static Color? ParseHex(string text)
    {
        var t = text.Trim().TrimStart('#');
        if (t.Length == 3) t = string.Concat(t[0], t[0], t[1], t[1], t[2], t[2]);
        if (t.Length != 6 || !int.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb)) return null;
        return Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    }

    // ---- where it opens, and how ----------------------------------------------

    /// <summary>
    /// Under the button, its left edge on the button's - unless that would run
    /// past the window's right edge, then its right edge on the button's; above
    /// the button when the window has no room below. The sizes come in the
    /// popup's own units, so the scale is read off the button.
    /// </summary>
    private CustomPopupPlacement[] Place(Size popup, Size target, Point _)
    {
        var scale = _open.ActualWidth > 0 ? target.Width / _open.ActualWidth : 1;
        var shade = Shade * scale;
        var gap = Gap * scale;

        var x = -shade;
        var y = target.Height + gap - shade;
        _opensUp = false;

        if (Window.GetWindow(_open) is { } window && window.Content is UIElement root)
        {
            var at = _open.TranslatePoint(new Point(0, 0), root);
            var room = root.RenderSize;
            var width = popup.Width / scale - 2 * Shade;
            var height = popup.Height / scale - 2 * Shade;

            if (at.X + width > room.Width - Ui.Gap2)
                x = target.Width - popup.Width + shade;
            if (at.Y + _open.ActualHeight + Gap + height > room.Height - Ui.Gap2 && at.Y - Gap - height >= 0)
            {
                y = -popup.Height - gap + shade;
                _opensUp = true;
            }
        }
        return new[] { new CustomPopupPlacement(new Point(x, y), PopupPrimaryAxis.None) };
    }

    /// <summary>Slides a few pixels out of the button and fades in; the chevron turns over.</summary>
    private void Arrive()
    {
        Turn(180);
        if (!Shell.Motion) return;

        _card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Quick) { EasingFunction = Out });
        _slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(_opensUp ? 8 : -8, 0, Quick) { EasingFunction = Out });
    }

    private void Turn(double angle)
    {
        if (Shell.Motion) _turn.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(angle, Quick) { EasingFunction = Out });
        else _turn.Angle = angle;
    }

    private static void Grow(ScaleTransform scale, double to)
    {
        if (!Shell.Motion) { scale.ScaleX = scale.ScaleY = to; return; }
        var grow = new DoubleAnimation(to, new Duration(TimeSpan.FromMilliseconds(110))) { EasingFunction = Out };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
    }

    /// <summary>
    /// One choice on the card: clicked, or Space/Enter with focus on it - and an
    /// automation peer that says it is a button, as the palette's swatches do.
    /// </summary>
    private sealed class Choice : Border
    {
        private readonly Func<string> _name;
        private readonly Action _pick;

        public Choice(Func<string> name, Action pick)
        {
            _name = name;
            _pick = pick;
            Focusable = true;
            Cursor = Cursors.Hand;
            FocusVisualStyle = null;
            MouseLeftButtonUp += (_, _) => _pick();
            KeyDown += (_, e) =>
            {
                if (e.Key is not (Key.Space or Key.Enter)) return;
                _pick();
                e.Handled = true;
            };
            GotKeyboardFocus += (_, _) => BorderBrush = Ui.Sub;
            LostKeyboardFocus += (_, _) => BorderBrush = null;
            BorderThickness = new Thickness(1);
        }

        public void Activate() => _pick();

        protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

        private sealed class Peer : FrameworkElementAutomationPeer, IInvokeProvider
        {
            private readonly Choice _choice;
            public Peer(Choice choice) : base(choice) { _choice = choice; }
            protected override string GetClassNameCore() => "ColourChoice";
            protected override string GetNameCore() => _choice._name();
            protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;
            protected override bool IsContentElementCore() => true;
            protected override bool IsControlElementCore() => true;
            public override object? GetPattern(PatternInterface patternInterface) =>
                patternInterface == PatternInterface.Invoke ? this : base.GetPattern(patternInterface);
            public void Invoke() => _choice.Dispatcher.Invoke(() => _choice.Activate());
        }
    }
}
