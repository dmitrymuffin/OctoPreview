using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OctoPreview.Clients;

namespace OctoPreview.Controls;

/// <summary>
/// The icon a notification rule wears in the list: the EVE module the event is
/// about - the scrambler for a scram, the neutraliser for a neut - with a small
/// arrow in its corner for which way it goes, at us or from us.
///
/// Only in the list of rules, never on a preview: there is no room on a tile,
/// and what goes there needs thinking of its own. The module pictures come from
/// CCP's image server through <see cref="EveImages"/>, kept on disk; an event
/// that is not a module (damage, a wormhole closing, a lost connection) has a
/// drawn icon, and so has a module whose picture is not here - switch off, no
/// network.
/// </summary>
public static class RuleIcons
{
    public enum Way { None, AtUs, FromUs }

    /// <param name="TypeId">The module's type id on the image server, or 0 for an event that is not a module.</param>
    /// <param name="Glyph">The drawn icon (Segoe Fluent Icons): the event's own, or the stand-in for a module.</param>
    public readonly record struct Look(long TypeId, string Glyph, Color Ink, Way Way);

    /// <summary>A module whose picture is not here yet: a chip.</summary>
    private const string ModuleGlyph = "\uE950";

    private static readonly Color Plain = Color.FromRgb(154, 161, 173);

    /// <summary>The look of a rule, by its kind. Kinds this does not know get a bell.</summary>
    public static Look For(string kind) => kind switch
    {
        "TackleScram"          => new(448, ModuleGlyph, Plain, Way.AtUs),        // Warp Scrambler II
        "TacklePoint"          => new(3244, ModuleGlyph, Plain, Way.AtUs),       // Warp Disruptor II
        "DamageInPvp"          => new(0, "\uE7C8", Alerts.IncomingColours.Pvp, Way.AtUs),
        "DamageInPve"          => new(0, "\uE7C8", Alerts.IncomingColours.Pve, Way.AtUs),
        "RemoteRepairReceived" => new(26914, ModuleGlyph, Plain, Way.AtUs),      // Large Remote Armor Repairer II
        "CapTransferReceived"  => new(12102, ModuleGlyph, Plain, Way.AtUs),      // Large Remote Capacitor Transmitter II
        "Decloak"              => new(11578, ModuleGlyph, Plain, Way.None),      // Covert Ops Cloaking Device II
        "Jammed"               => new(2567, ModuleGlyph, Plain, Way.AtUs),       // Multispectral ECM II
        "JamByUs"              => new(2567, ModuleGlyph, Plain, Way.FromUs),
        "CapDrainedFromUs"     => new(12271, ModuleGlyph, Plain, Way.AtUs),      // Heavy Energy Neutralizer II
        "HoldFull"             => new(1319, ModuleGlyph, Plain, Way.None),       // Expanded Cargohold II
        "Depleted"             => new(1230, ModuleGlyph, Plain, Way.None),       // Veldspar
        "WormholeCollapsed"    => new(0, "\uE9F3", Color.FromRgb(120, 160, 255), Way.None),
        "Disconnect"           => new(0, "\uEB5E", Color.FromRgb(255, 90, 90), Way.None),
        "NotShooting"          => new(0, "\uE7C8", Color.FromRgb(230, 170, 60), Way.FromUs),
        "Intel"                => new(0, "\uE8BD", Color.FromRgb(255, 140, 50), Way.None),            // a message
        _                      => new(0, "\uEA8F", Ui.AccentColour, Way.None),
    };

    public const double BoxSize = 30;

    /// <summary>The badge's arrows, Segoe Fluent Icons: down for at us, up for from us.</summary>
    internal const string ArrowDown = "\uE74B", ArrowUp = "\uE74A";

    private static readonly Brush BoxFill = Ui.Frozen(Color.FromRgb(35, 38, 45));
    private static readonly Brush BoxEdge = Ui.Frozen(Color.FromRgb(48, 52, 61));
    private static readonly Brush AtUsFill = Ui.Frozen(Color.FromRgb(255, 107, 107));
    private static readonly Brush FromUsFill = Ui.Frozen(Color.FromRgb(70, 190, 255));
    private static readonly Brush ArrowInk = Ui.Frozen(Color.FromRgb(17, 17, 17));

    /// <summary>
    /// The icon, ready for a row: a rounded square with the module or the drawn
    /// icon in it, and the arrow badge on its corner when the event has a way.
    /// </summary>
    public static FrameworkElement Build(string kind, EveImages? images)
    {
        var look = For(kind);

        var drawn = new TextBlock
        {
            Text = look.Glyph,
            FontFamily = Ui.IconFont,
            FontSize = 16,
            Foreground = Ui.Frozen(look.Ink),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var picture = new Image { Width = 26, Height = 26, Visibility = Visibility.Collapsed };
        RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);

        void Show(ImageSource source)
        {
            picture.Source = source;
            picture.Visibility = Visibility.Visible;
            drawn.Visibility = Visibility.Collapsed;
        }

        if (look.TypeId > 0 && images?.Want(look.TypeId, Show) is { } kept) Show(kept);

        var inner = new Grid();
        inner.Children.Add(drawn);
        inner.Children.Add(picture);

        var box = new Border
        {
            Width = BoxSize,
            Height = BoxSize,
            CornerRadius = new CornerRadius(Ui.RadiusBlock),
            Background = BoxFill,
            BorderBrush = BoxEdge,
            BorderThickness = new Thickness(1),
            Child = inner,
        };

        var holder = new Grid { Width = BoxSize, Height = BoxSize, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        holder.Children.Add(box);

        if (look.Way != Way.None)
        {
            holder.Children.Add(new Border
            {
                Width = 15,
                Height = 15,
                CornerRadius = new CornerRadius(Ui.RadiusBlock),
                Background = look.Way == Way.AtUs ? AtUsFill : FromUsFill,
                BorderBrush = Ui.PageFill,
                BorderThickness = new Thickness(2),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, -5, -5),
                // Straight arrows from the icon font: a diagonal one at this
                // size read as a dash. Down is at us, up is from us.
                Child = new TextBlock
                {
                    Text = look.Way == Way.AtUs ? ArrowDown : ArrowUp,
                    FontFamily = Ui.IconFont,
                    FontSize = 8,
                    FontWeight = FontWeights.Bold,
                    Foreground = ArrowInk,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            });
        }

        return holder;
    }
}
