using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace OctoPreview.Logs.Sessions;

/// <summary>
/// How much room a unit of what was mined takes, in m³. The log says "You mined
/// 125 units of Gneiss IV-Grade"; the hold fills by volume, and volume is what
/// a miner compares. Kept here rather than asked of ESI: the list is short,
/// changes once in years, and asking would be a network exception for a number.
///
/// The grades ("II-Grade", "Concentrated", "Dense") are the same rock and the
/// same volume, so the grade is cut off before the look-up. What is not in the
/// table has no volume - its units are still counted, its m³ shown as unknown.
/// </summary>
public static class Ores
{
    private static readonly Dictionary<string, double> Volume = new(StringComparer.OrdinalIgnoreCase)
    {
        // gas: wormhole fullerenes, then the k-space boosters
        ["Fullerite-C50"] = 1, ["Fullerite-C60"] = 1, ["Fullerite-C70"] = 1, ["Fullerite-C72"] = 2,
        ["Fullerite-C84"] = 2, ["Fullerite-C28"] = 2, ["Fullerite-C32"] = 5, ["Fullerite-C320"] = 5,
        ["Fullerite-C540"] = 10,
        ["Amber Cytoserocin"] = 10, ["Azure Cytoserocin"] = 10, ["Celadon Cytoserocin"] = 10,
        ["Golden Cytoserocin"] = 10, ["Lime Cytoserocin"] = 10, ["Malachite Cytoserocin"] = 10,
        ["Vermillion Cytoserocin"] = 10, ["Viridian Cytoserocin"] = 10,
        ["Amber Mykoserocin"] = 10, ["Azure Mykoserocin"] = 10, ["Celadon Mykoserocin"] = 10,
        ["Golden Mykoserocin"] = 10, ["Lime Mykoserocin"] = 10, ["Malachite Mykoserocin"] = 10,
        ["Vermillion Mykoserocin"] = 10, ["Viridian Mykoserocin"] = 10,

        // asteroid ore
        ["Veldspar"] = 0.1, ["Scordite"] = 0.15, ["Pyroxeres"] = 0.3, ["Plagioclase"] = 0.35,
        ["Omber"] = 0.6, ["Kernite"] = 1.2, ["Jaspet"] = 2, ["Hemorphite"] = 3, ["Hedbergite"] = 3,
        ["Gneiss"] = 5, ["Dark Ochre"] = 8, ["Crokite"] = 16, ["Spodumain"] = 16, ["Bistot"] = 16,
        ["Arkonor"] = 16, ["Mercoxit"] = 40,

        // moon ore
        ["Bitumens"] = 10, ["Coesite"] = 10, ["Sylvite"] = 10, ["Zeolites"] = 10,
        ["Cobaltite"] = 10, ["Euxenite"] = 10, ["Scheelite"] = 10, ["Titanite"] = 10,
        ["Chromite"] = 10, ["Otavite"] = 10, ["Sperrylite"] = 10, ["Vanadinite"] = 10,
        ["Carnotite"] = 10, ["Cinnabar"] = 10, ["Pollucite"] = 10, ["Zircon"] = 10,
        ["Loparite"] = 10, ["Monazite"] = 10, ["Xenotime"] = 10, ["Ytterbite"] = 10,

        // ice
        ["Blue Ice"] = 1000, ["Clear Icicle"] = 1000, ["Dark Glitter"] = 1000, ["Enriched Clear Icicle"] = 1000,
        ["Gelidus"] = 1000, ["Glacial Mass"] = 1000, ["Glare Crust"] = 1000, ["Krystallos"] = 1000,
        ["Pristine White Glaze"] = 1000, ["Smooth Glacial Mass"] = 1000, ["Thick Blue Ice"] = 1000,
        ["White Glaze"] = 1000,
    };

    // "Gneiss IV-Grade", "Concentrated Veldspar", "Glossy Scordite" - the grade
    // words before and after the rock's own name.
    private static readonly Regex Grade = new(
        @"^(?:Concentrated|Dense|Condensed|Massive|Glossy|Solid|Viscous|Luminous|Iridescent|Pellucid|Fiery|Obsidian|Onyx|Vivid|Radiant|Sharp|Crystalline|Pure|Pristine|Prismatic|Lustrous|Bright|Gleaming|Triclinic|Monoclinic|Magma|Golden|Silvery|Azure|Rich|Prime|Brimful|Glistening|Twinkling|Shimmering|Copious|Lavish|Bountiful|Replete|Shining|Glowing|Splendid|Resplendent|Abundant|Radiant)\s+|\s+(?:I{1,3}|IV|V)-Grade$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>m³ of one unit, or null when the table does not know it.</summary>
    public static double? VolumeOf(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var trimmed = name.Trim();
        if (Volume.TryGetValue(trimmed, out var direct)) return direct;

        var rock = Grade.Replace(trimmed, "").Trim();
        return Volume.TryGetValue(rock, out var graded) ? graded : null;
    }
}
