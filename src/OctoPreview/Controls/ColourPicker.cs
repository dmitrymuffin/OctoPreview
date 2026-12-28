using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OctoPreview.Localization;

namespace OctoPreview.Controls;

/// <summary>
/// Five swatches, "none", a dropper - and "inherit" where there is something
/// to inherit from.
///
/// Five rather than a full dialog: a preview frame is two pixels wide and read
/// out of the corner of an eye while something is shooting at you, so it wants
/// one of a handful of colours that are told apart instantly. The dropper is
/// the escape hatch for anyone who wants exactly the amber of their overview.
/// </summary>
public sealed class ColourPicker : WrapPanel
{
    /// <summary>Chosen to stay apart at two pixels on a dark screen and on top of the game.</summary>
    internal static readonly Color[] Palette =
    {
        Color.FromRgb(242,  95,  92),   // coral
        Color.FromRgb(255, 176,  60),   // amber - the tool's own accent
        Color.FromRgb( 74, 222, 128),   // mint
        Color.FromRgb( 56, 189, 248),   // sky
        Color.FromRgb(167, 139, 250),   // lavender
    };

    private static readonly Brush Edge = Ui.Frozen(Color.FromArgb(150, 120, 128, 140));
    private static readonly Brush Chosen = Ui.Frozen(Color.FromRgb(255, 255, 255));
    private static readonly Brush Caption = Ui.Frozen(Color.FromRgb(150, 156, 168));

    /// <summary>What a swatch stands for.</summary>
    private enum Role { Inherit, None, Colour, Dropper }

    private readonly List<(Swatch Control, Role Role, Color Colour)> _swatches = new();
    private Swatch? _dropper;

    /// <summary>The "inherit" chip's parts: a dot in the colour that would apply, and where it comes from.</summary>
    private Border? _inheritDot;
    private TextBlock? _inheritText;

    /// <summary>
    /// One clickable colour.
    ///
    /// A bare Border draws fine and is invisible to everything else: no focus, no
    /// keyboard, nothing for a screen reader or an automation tool to take hold of.
    /// The same lesson as the filter chips, and the same fix - it is a control, so
    /// it has to behave like one.
    /// </summary>
    private sealed class Swatch : Border
    {
        private readonly Action _pick;

        public string Label { get; }

        public Swatch(string label, Action pick)
        {
            Label = label;
            _pick = pick;

            Focusable = true;
            Cursor = Cursors.Hand;
            AutomationProperties.SetName(this, label);

            MouseLeftButtonUp += (_, _) => _pick();
            KeyDown += (_, e) =>
            {
                if (e.Key is not (Key.Space or Key.Enter)) return;
                _pick();
                e.Handled = true;
            };
        }

        public void Activate() => _pick();

        protected override AutomationPeer OnCreateAutomationPeer() => new SwatchPeer(this);

        private sealed class SwatchPeer : FrameworkElementAutomationPeer, IInvokeProvider
        {
            private readonly Swatch _swatch;

            public SwatchPeer(Swatch swatch) : base(swatch) { _swatch = swatch; }

            protected override string GetClassNameCore() => "Swatch";
            protected override string GetNameCore() => _swatch.Label;
            protected override AutomationControlType GetAutomationControlTypeCore() =>
                AutomationControlType.Button;

            protected override bool IsContentElementCore() => true;
            protected override bool IsControlElementCore() => true;

            public override object? GetPattern(PatternInterface patternInterface) =>
                patternInterface == PatternInterface.Invoke ? this : base.GetPattern(patternInterface);

            public void Invoke() => _swatch.Dispatcher.Invoke(() => _swatch.Activate());
        }
    }

    /// <summary>
    /// Raised when a choice is made. Null means "inherit from the level above";
    /// a transparent colour means "none".
    /// </summary>
    public event Action<Color?>? Picked;

    /// <param name="inheritable">
    /// False at the global level, which has nothing above it to inherit from.
    /// </param>
    public ColourPicker(bool inheritable)
    {
        Margin = new Thickness(0, 0, 0, 4);

        if (inheritable) Add(Role.Inherit, default, L.T("ColourInherit"));
        Add(Role.None, Colors.Transparent, L.T("ColourNone"));
        foreach (var colour in Palette) Add(Role.Colour, colour, null);
        Add(Role.Dropper, default, null);
    }

    private void Add(Role role, Color colour, string? caption)
    {
        var label = role switch
        {
            Role.Colour => Describe(colour),
            Role.Dropper => L.T("ColourDropper"),
            _ => caption!,
        };

        var swatch = new Swatch(label, () => Choose(role, colour))
        {
            Background = role == Role.Colour ? Ui.Frozen(colour) : Brushes.Transparent,
            BorderBrush = Edge,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Width = caption is null ? 24 : double.NaN,
            Height = 22,
            Margin = new Thickness(0, 0, 4, 4),
            Padding = caption is null ? new Thickness(0) : new Thickness(8, 0, 8, 0),
        };

        if (caption is not null)
        {
            var text = new TextBlock
            {
                Text = caption,
                Foreground = Caption,
                FontSize = Ui.CaptionSize,
                VerticalAlignment = VerticalAlignment.Center,
            };

            if (role == Role.Inherit)
            {
                // "Inherit" on its own says nothing about what will be inherited.
                // So the chip carries the answer: a dot in the colour that would
                // apply, and a caption naming the level it comes from - the
                // group, or the global one - filled in by ShowInherited.
                _inheritDot = new Border
                {
                    Width = 10,
                    Height = 10,
                    CornerRadius = new CornerRadius(5),
                    BorderBrush = Edge,
                    BorderThickness = new Thickness(1),
                    Margin = new Thickness(0, 0, 8, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                _inheritText = text;

                var row = new StackPanel { Orientation = Orientation.Horizontal };
                row.Children.Add(_inheritDot);
                row.Children.Add(text);
                swatch.Child = row;
            }
            else
            {
                swatch.Child = text;
            }
        }

        if (role == Role.Dropper)
        {
            // An eyedropper, drawn rather than shipped: a tilted tube with a tip.
            swatch.Child = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M14,3 L17,6 L10,13 L8,15 L5,15 L5,12 L7,10 Z M13,4 L16,7"),
                Stroke = Caption,
                StrokeThickness = 1.4,
                StrokeLineJoin = PenLineJoin.Round,
                Width = 20,
                Height = 18,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            _dropper = swatch;
        }

        _swatches.Add((swatch, role, colour));
        Children.Add(swatch);
    }

    private void Choose(Role role, Color colour)
    {
        switch (role)
        {
            case Role.Inherit:
                Picked?.Invoke(null);
                break;

            case Role.None:
                Picked?.Invoke(Colors.Transparent);
                break;

            case Role.Colour:
                Picked?.Invoke(colour);
                break;

            case Role.Dropper:
                if (ScreenPicker.Pick() is { } picked) Picked?.Invoke(picked);
                break;
        }
    }

    /// <summary>
    /// Says what "inherit" would amount to right now: the colour, and the level
    /// it comes from ("as global", "as group Main"). A transparent colour means
    /// the level above says "none", and the dot is drawn empty.
    /// </summary>
    public void ShowInherited(Color effective, string caption)
    {
        if (_inheritDot is null || _inheritText is null) return;

        _inheritDot.Background = effective.A == 0 ? Brushes.Transparent : Ui.Frozen(effective);
        _inheritText.Text = caption;
    }

    /// <summary>
    /// Marks which choice is in force, without raising anything. A colour that is
    /// not one of the five shows on the dropper itself, so what was picked from
    /// the screen is still visible as chosen.
    /// </summary>
    public void Show(Color? colour)
    {
        var custom = colour is { A: > 0 } c && !Array.Exists(Palette, p => Close(p, c));

        foreach (var (swatch, role, own) in _swatches)
        {
            var on = role switch
            {
                Role.Inherit => colour is null,
                Role.None    => colour is { A: 0 },
                Role.Colour  => colour is { A: > 0 } chosen && Close(own, chosen),
                _            => custom,
            };

            swatch.BorderBrush = on ? Chosen : Edge;
            swatch.BorderThickness = new Thickness(on ? 2 : 1);
        }

        if (_dropper is not null)
            _dropper.Background = custom ? Ui.Frozen(colour!.Value) : Brushes.Transparent;
    }

    /// <summary>
    /// Swatches are compared loosely: a colour written to the config and parsed back
    /// is the same colour, but an older build may have rounded the alpha.
    /// </summary>
    private static bool Close(Color a, Color b) =>
        Math.Abs(a.R - b.R) < 8 && Math.Abs(a.G - b.G) < 8 && Math.Abs(a.B - b.B) < 8;

    private static string Describe(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
}
