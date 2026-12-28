using System;
using System.Collections.Generic;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using OctoPreview.Alerts;
using OctoPreview.Config;
using OctoPreview.Localization;

namespace OctoPreview.Preview;

/// <summary>
/// The readings as words - "PVP 820", "PVE 310", "LOGI 410", "DMG 510", "REP 300" - each in
/// its own colour. One place, so a tile's corner, a line of a list and the name
/// strip say the same thing in the same order.
/// </summary>
public static class ReadingText
{
    /// <summary>In the order they are written: what is happening to the pilot, then what they put out.</summary>
    public static readonly ReadingKind[] Order =
    {
        ReadingKind.Pvp, ReadingKind.Pve, ReadingKind.Heal, ReadingKind.NeutIn, ReadingKind.CapIn,
        ReadingKind.DamageOut, ReadingKind.RepsOut, ReadingKind.CapOut,
    };

    /// <summary>
    /// The colour each reading is written in: the player's own from the
    /// readings page, or the built-in one. Set by the host when the settings
    /// change; every surface that writes readings reads it.
    /// </summary>
    public static Func<ReadingKind, Color> Colour { get; set; } = IncomingColours.Of;

    private static readonly Dictionary<Color, Brush> Inks = new();

    private static Brush Ink(ReadingKind kind)
    {
        var colour = Colour(kind);
        if (!Inks.TryGetValue(colour, out var brush)) Inks[colour] = brush = Controls.Ui.Frozen(colour);
        return brush;
    }

    /// <summary>The label a reading is written with on the preview: PVP, NEUT, CAP...</summary>
    public static string Label(ReadingKind kind) => kind switch
    {
        ReadingKind.Pvp => "CaptionPvpDps",
        ReadingKind.Pve => "CaptionPveDps",
        ReadingKind.Heal => "CaptionHeal",
        ReadingKind.DamageOut => "CaptionDamageOut",
        ReadingKind.RepsOut => "CaptionRepsOut",
        ReadingKind.NeutIn => "CaptionNeutIn",
        ReadingKind.CapIn => "CaptionCapIn",
        _ => "CaptionCapOut",
    };

    /// <summary>The words for the readings that are not zero, in order, with the colour each is written in.</summary>
    public static IEnumerable<(string Text, Brush Ink)> Words(IncomingRates rates)
    {
        foreach (var kind in Order)
        {
            var value = rates.Of(kind);
            if (value > 0) yield return (L.T(Label(kind), value.ToString("N0")), Ink(kind));
        }
    }

    /// <summary>Writes the readings into a text block, one coloured run each, with the separator between them.</summary>
    public static void Write(TextBlock block, IncomingRates rates, string separator)
    {
        block.Inlines.Clear();

        var first = true;
        foreach (var (text, ink) in Words(rates))
        {
            if (!first) block.Inlines.Add(new Run(separator));
            block.Inlines.Add(new Run(text) { Foreground = ink });
            first = false;
        }
    }
}
