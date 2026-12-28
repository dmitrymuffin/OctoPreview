using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace OctoPreview.Config;

/// <summary>Every live figure a preview, its name bar or a compact line can show.</summary>
public enum ReadingKind
{
    Pvp,        // incoming damage from capsuleers
    Pve,        // incoming damage from rats
    Heal,       // incoming repair
    DamageOut,  // our damage
    RepsOut,    // our repair
    NeutIn,     // capacitor neutralised and drained from us, GJ/s
    CapIn,      // capacitor transferred to us, GJ/s
    CapOut,     // capacitor we transfer, GJ/s
}

/// <summary>Where one reading is shown, and in what colour.</summary>
public sealed class ReadingShow
{
    /// <summary>
    /// Fields this build does not know - written by a newer one - kept as they
    /// came and written back unchanged, so running an older build does not wipe
    /// them (16.11: build 116 took every account with it). See UnknownFieldsTests.
    /// </summary>
    [System.Text.Json.Serialization.JsonExtensionData]
    public System.Collections.Generic.Dictionary<string, System.Text.Json.JsonElement>? Unknown { get; set; }

    public bool Tile { get; set; }
    public bool Caption { get; set; }
    public bool Compact { get; set; }

    /// <summary>Its own colour, as #AARRGGBB, or empty for the reading's built-in one.</summary>
    public string Colour { get; set; } = "";
}

/// <summary>How the meter draws what is coming in.</summary>
public enum MeterModel
{
    /// <summary>The plain numbers, as the tool has always shown them.</summary>
    Numbers,

    /// <summary>One bar with zero in the middle: damage tips it one way, repair the other.</summary>
    Balance,

    /// <summary>Two separate bars, damage and repair, one over the other.</summary>
    Bars,
}

/// <summary>
/// The DPS meter: incoming PvP damage, incoming PvE damage and incoming repair,
/// and the pilot's own damage and reps given, per second, smoothed, per pilot.
/// Not alerts - numbers. Five switches for which, three for where: the name line under the picture, the corner of the
/// picture itself, and a wash over it in proportion. And a model for how they
/// are drawn, with two dials in plain words rather than the maths behind them.
/// </summary>
public sealed class ReadingsSettings
{
    /// <summary>
    /// Fields this build does not know - written by a newer one - kept as they
    /// came and written back unchanged, so running an older build does not wipe
    /// them (16.11: build 116 took every account with it). See UnknownFieldsTests.
    /// </summary>
    [System.Text.Json.Serialization.JsonExtensionData]
    public System.Collections.Generic.Dictionary<string, System.Text.Json.JsonElement>? Unknown { get; set; }

    /// <summary>
    /// Every reading, and where it goes: on the preview, in the name bar, on a
    /// compact line. A reading missing here takes its default - so a new one
    /// arrives in an old file with the defaults it was designed with.
    /// </summary>
    public Dictionary<ReadingKind, ReadingShow> Rows { get; set; } = new();

    /// <summary>Where a reading goes: its row, or the defaults it was designed with.</summary>
    public ReadingShow Row(ReadingKind kind) => Rows.TryGetValue(kind, out var row) ? row : Default(kind);

    /// <summary>The row to change: the stored one, made from the defaults the first time.</summary>
    public ReadingShow Edit(ReadingKind kind)
    {
        if (!Rows.TryGetValue(kind, out var row)) Rows[kind] = row = Default(kind);
        return row;
    }

    /// <summary>
    /// What a reading starts as. The damage both ways and the reps go on the
    /// preview and the compact line, none on the name bar - a figure there
    /// changed under the name every second and the strip flickered; a neut is
    /// worth seeing where the damage is; the capacitor chain is off until
    /// someone in one turns it on.
    /// </summary>
    public static ReadingShow Default(ReadingKind kind) => kind switch
    {
        ReadingKind.CapIn or ReadingKind.CapOut => new ReadingShow(),
        _ => new ReadingShow { Tile = true, Compact = true },
    };

    // The switches of builds before the rows: five for which, two for where,
    // the same "where" for every figure. Read once into the rows, then dropped.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? Pvp { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? Pve { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? Heal { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? DamageOut { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? RepsOut { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? InCaption { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? OnTile { get; set; }

    /// <summary>Turns the old switches into rows, once: each figure kept where it was shown.</summary>
    public void Normalise()
    {
        Rows ??= new();
        var legacy = Pvp ?? Pve ?? Heal ?? DamageOut ?? RepsOut ?? InCaption ?? OnTile;
        if (legacy is not null && Rows.Count == 0)
        {
            var tile = OnTile ?? true;
            var caption = InCaption ?? true;
            void From(ReadingKind kind, bool? on)
            {
                var shown = on ?? true;
                Rows[kind] = new ReadingShow { Tile = shown && tile, Caption = shown && caption, Compact = shown };
            }
            From(ReadingKind.Pvp, Pvp);
            From(ReadingKind.Pve, Pve);
            From(ReadingKind.Heal, Heal);
            From(ReadingKind.DamageOut, DamageOut);
            From(ReadingKind.RepsOut, RepsOut);
        }
        Pvp = Pve = Heal = DamageOut = RepsOut = InCaption = OnTile = null;
        foreach (var row in Rows.Values) row.Colour ??= "";
    }

    /// <summary>Off by default: a tile that is always a little red is a tile nobody looks at.</summary>
    public bool Tint { get; set; }

    /// <summary>Which of the three shapes the meter takes. Numbers is what everyone had before.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public MeterModel Model { get; set; } = MeterModel.Numbers;

    /// <summary>
    /// How fast the meter follows a change, 1-100: low is smooth and slow to move,
    /// high is quick and swings more. "Reaction: smooth to sharp" - the seconds
    /// behind it are shown beside the dial.
    /// </summary>
    public int Reaction { get; set; } = 45;

    /// <summary>
    /// What counts as a full bar, in damage or repair per second - the end of the
    /// scales. A number in the units the player already reads, so setting it is
    /// "my fights run about 1500 a second", not a curve exponent. Only the balance
    /// and the bars use it; the numbers never clip.
    /// </summary>
    public int FullScale { get; set; } = 1500;

    /// <summary>
    /// The reaction dial as what it sets: how many seconds back a reading
    /// looks (see <see cref="Alerts.LiveStats.Window"/>). Twenty at the smooth
    /// end, six at the sharp one, on a log scale so that each step of the
    /// slider feels like the same amount of change; about twelve where the
    /// dial starts - a few volleys of most weapons.
    /// </summary>
    [JsonIgnore]
    public TimeSpan Reactivity
    {
        get
        {
            var reaction = Math.Clamp(Reaction, 1, 100);
            return TimeSpan.FromSeconds(20.0 * Math.Pow(0.3, (reaction - 1) / 99.0));
        }
    }
}
