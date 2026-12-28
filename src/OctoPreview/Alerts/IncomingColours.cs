using System.Windows.Media;
using OctoPreview.Controls;

namespace OctoPreview.Alerts;

/// <summary>
/// The three colours of what is coming in on a pilot, the same wherever it is
/// said: the numbers in a tile's corner and on a line of a list, the meter's
/// fills, the proportional wash, and the notification of that kind when its
/// rule has no colour of its own.
///
/// Chosen to be told apart at a glance from the side of the eye: rats are an
/// orange nobody could call red, capsuleers are a red nobody could call orange,
/// and repair is a green that is good news and reads as such.
/// </summary>
public static class IncomingColours
{
    /// <summary>Damage from rats: a loud orange.</summary>
    public static readonly Color Pve = Color.FromRgb(255, 122, 0);

    /// <summary>Damage from capsuleers: blood red, kept bright enough to read on a dark picture.</summary>
    public static readonly Color Pvp = Color.FromRgb(230, 20, 38);

    /// <summary>Repair coming in: an easy green.</summary>
    public static readonly Color Heal = Color.FromRgb(96, 214, 128);

    /// <summary>
    /// The pilot's own damage: a cool sky blue, as far from the warm colours of
    /// being shot as the palette goes - hitting must never read as being hit.
    /// </summary>
    public static readonly Color DamageOut = Color.FromRgb(70, 190, 255);

    /// <summary>The reps the pilot gives: violet, a cousin of the blue, and nothing like the green of reps arriving.</summary>
    public static readonly Color RepsOut = Color.FromRgb(180, 150, 255);

    /// <summary>Capacitor neutralised from us: the yellow the neut notification has always worn.</summary>
    public static readonly Color Neut = Color.FromRgb(255, 220, 90);

    /// <summary>Capacitor coming in down a chain, and going out: a pale electric blue and a deeper one.</summary>
    public static readonly Color CapIn = Color.FromRgb(120, 175, 255);
    public static readonly Color CapOut = Color.FromRgb(80, 120, 230);

    /// <summary>The built-in colour of a reading.</summary>
    public static Color Of(Config.ReadingKind kind) => kind switch
    {
        Config.ReadingKind.Pvp => Pvp,
        Config.ReadingKind.Pve => Pve,
        Config.ReadingKind.Heal => Heal,
        Config.ReadingKind.DamageOut => DamageOut,
        Config.ReadingKind.RepsOut => RepsOut,
        Config.ReadingKind.NeutIn => Neut,
        Config.ReadingKind.CapIn => CapIn,
        _ => CapOut,
    };

    public static readonly Brush PveInk = Ui.Frozen(Pve);
    public static readonly Brush PvpInk = Ui.Frozen(Pvp);
    public static readonly Brush HealInk = Ui.Frozen(Heal);
}
