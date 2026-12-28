using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;

namespace OctoPreview.Controls;

/// <summary>
/// The faces the window gives to stock controls: every button, plain and main. Set once as resources on the window, so a control built anywhere
/// inside it comes out looking like the rest.
/// </summary>
public static partial class Ui
{
    /// <summary>
    /// One face for every button in the window.
    ///
    /// The stock button is a light grey slab with a blue hover, drawn for a light
    /// theme; on this screen each one was a bright rectangle sitting on a dark
    /// page. This is the same shape as the fields and the tabs around it - a dark
    /// face, a hairline edge, three-pixel corners - so a button reads as part of
    /// the panel rather than something pasted onto it.
    /// </summary>
    public static Style ButtonStyle() => MakeButtonStyle(
        face: Color.FromRgb(42, 46, 54), over: Color.FromRgb(53, 58, 68), down: Color.FromRgb(33, 36, 43),
        edge: Color.FromRgb(62, 67, 77), lit: Color.FromRgb(88, 95, 108),
        ink: Color.FromRgb(214, 218, 226), bold: false);

    /// <summary>
    /// The face of the one button a page is for - build the report, copy the
    /// settings, add a group. Filled with the accent, so the eye lands on it
    /// first; every other button stays quiet. One per page, never more: two
    /// loud buttons are no loud button.
    /// </summary>
    public static Style PrimaryButtonStyle() => _primary ??= MakeButtonStyle(
        face: AccentColour, over: AccentOver, down: AccentDown,
        edge: AccentColour, lit: AccentOver,
        ink: OnAccentColour, bold: true);

    private static Style? _primary;

    /// <summary>
    /// The face of a button that throws something away for good - the yes to
    /// "delete this group?". Red, so it is not taken for the page's main button.
    /// </summary>
    public static Style DangerButtonStyle() => _danger ??= MakeButtonStyle(
        face: Color.FromRgb(196, 58, 58), over: Color.FromRgb(214, 74, 74), down: Color.FromRgb(170, 46, 46),
        edge: Color.FromRgb(196, 58, 58), lit: Color.FromRgb(230, 96, 96),
        ink: Colors.White, bold: true);

    private static Style? _danger;

    /// <summary>Makes a button the one that deletes. See <see cref="DangerButtonStyle"/>.</summary>
    public static T Dangerous<T>(T button) where T : Button
    {
        button.Style = DangerButtonStyle();
        return button;
    }

    /// <summary>Makes a button the page's main one. See <see cref="PrimaryButtonStyle"/>.</summary>
    public static T Primary<T>(T button) where T : Button
    {
        button.Style = PrimaryButtonStyle();
        return button;
    }

    /// <summary>
    /// Every text field's face: the field's own fill and edge, the control
    /// corner, and the edge in the accent while it has the keyboard. The stock
    /// template drew fields square beside round-cornered buttons.
    /// </summary>
    public static Style FieldStyle()
    {
        var frame = new FrameworkElementFactory(typeof(Border)) { Name = "frame" };
        frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(RadiusControl));
        frame.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        frame.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        frame.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
        frame.SetValue(UIElement.SnapsToDevicePixelsProperty, true);

        var host = new FrameworkElementFactory(typeof(ScrollViewer)) { Name = "PART_ContentHost" };
        host.SetValue(UIElement.FocusableProperty, false);
        host.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
        host.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
        frame.AppendChild(host);

        var template = new ControlTemplate(typeof(TextBox)) { VisualTree = frame };
        var focused = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
        focused.Setters.Add(new Setter(Border.BorderBrushProperty, Accent, "frame"));
        template.Triggers.Add(focused);
        var off = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        off.Setters.Add(new Setter(UIElement.OpacityProperty, 0.56, "frame"));
        template.Triggers.Add(off);

        var style = new Style(typeof(TextBox));
        style.Setters.Add(new Setter(Control.TemplateProperty, template));
        return style;
    }

    private static Style MakeButtonStyle(Color face, Color over, Color down, Color edge, Color lit, Color ink, bool bold)
    {
        var faceBrush = new SolidColorBrush(face);
        var overBrush = new SolidColorBrush(over);
        var downBrush = new SolidColorBrush(down);
        var edgeBrush = new SolidColorBrush(edge);
        var litBrush = new SolidColorBrush(lit);
        var inkBrush = new SolidColorBrush(ink);

        var shell = new FrameworkElementFactory(typeof(Border)) { Name = "shell" };
        shell.SetValue(Border.BackgroundProperty, faceBrush);
        shell.SetValue(Border.BorderBrushProperty, edgeBrush);
        shell.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        shell.SetValue(Border.CornerRadiusProperty, new CornerRadius(RadiusControl));
        shell.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));

        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        content.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        shell.AppendChild(content);

        var template = new ControlTemplate(typeof(Button)) { VisualTree = shell };

        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, overBrush, "shell"));
        hover.Setters.Add(new Setter(Border.BorderBrushProperty, litBrush, "shell"));
        template.Triggers.Add(hover);

        var pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
        pressed.Setters.Add(new Setter(Border.BackgroundProperty, downBrush, "shell"));
        template.Triggers.Add(pressed);

        // Disabled has to look disabled: the crop button is switched off whenever
        // the pilot it belongs to is not running, and a button that looks alive
        // while refusing to work reads as a fault. The same grey for the main
        // button too: an orange that cannot be pressed is a promise broken.
        var off = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        off.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(33, 36, 43)), "shell"));
        off.Setters.Add(new Setter(Border.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(62, 67, 77)), "shell"));
        off.Setters.Add(new Setter(TextElement.ForegroundProperty, new SolidColorBrush(Color.FromRgb(98, 104, 115))));
        template.Triggers.Add(off);

        var style = new Style(typeof(Button));
        style.Setters.Add(new Setter(Control.TemplateProperty, template));
        style.Setters.Add(new Setter(TextElement.ForegroundProperty, inkBrush));
        if (bold) style.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
        style.Setters.Add(new Setter(Control.FontSizeProperty, 12.0));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(12, 4, 12, 4)));
        style.Setters.Add(new Setter(UIElement.SnapsToDevicePixelsProperty, true));
        return style;
    }
}
