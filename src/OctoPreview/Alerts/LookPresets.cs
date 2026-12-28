using OctoPreview.Config;

namespace OctoPreview.Alerts;

/// <summary>
/// Three ready looks for a rule - quiet, noticeable, alarm - so that choosing
/// how a notification looks is one click, and the dozen fields behind it are
/// for whoever wants them. A preset sets how loud the look is: the tint, the
/// word, how it moves. It leaves alone what is the rule's own - its colour,
/// its word, how long it stays, its sound.
/// </summary>
public sealed record LookPreset(string Name, int Strength, bool Word, int WordScale, AlertLook.WordPlace At,
                                Blink Blink, int PeriodMs)
{
    public static readonly LookPreset Quiet      = new("LookQuiet", 20, false, 100, AlertLook.WordPlace.Top, Blink.Steady, AlertLook.MinPeriodMs);
    public static readonly LookPreset Noticeable = new("LookNoticeable", 40, true, 100, AlertLook.WordPlace.Top, Blink.Steady, AlertLook.MinPeriodMs);

    /// <summary>A pulse rather than a blink, and a slow one: loud without strobing a dozen previews at once.</summary>
    public static readonly LookPreset Alarm      = new("LookAlarm", 55, true, 130, AlertLook.WordPlace.Centre, Blink.Pulse, 1000);

    public static readonly LookPreset[] All = { Quiet, Noticeable, Alarm };

    /// <summary>Whether a look is this preset as it stands - so a rule set by hand to the same thing reads as it.</summary>
    public bool Matches(AlertLook look) =>
        look.Fill && look.FillStrength == Strength
        && look.Overlay == Word
        && (!Word || look.WordScale == WordScale && look.WordAt == At)
        && look.Blink == Blink
        && (Blink == Blink.Steady || look.PeriodMs == PeriodMs)
        && look.Row;

    public void ApplyTo(AlertLook look)
    {
        look.Fill = true;
        look.FillStrength = Strength;
        look.Overlay = Word;
        if (Word)
        {
            look.WordScale = WordScale;
            look.WordAt = At;
        }
        look.Blink = Blink;
        look.PeriodMs = PeriodMs;
        look.Row = true;
    }

    /// <summary>The preset a look is, or null for one of the player's own.</summary>
    public static LookPreset? Of(AlertLook look)
    {
        foreach (var preset in All)
            if (preset.Matches(look)) return preset;
        return null;
    }
}
