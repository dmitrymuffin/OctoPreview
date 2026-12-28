using System.Collections.Generic;
using System.Windows.Input;

namespace OctoPreview.Input;

/// <summary>
/// Tells a press of a mouse button from the echo of the one before it.
///
/// 13.12, the owner: the roll stepped over a pilot. The log had two presses
/// of Mouse4 34 ms apart - the window asked for by the first stood in front
/// for those 34 ms and the second took the roll on past it. Nobody presses a
/// thumb button twice in 34 ms: a worn switch does that by itself. So a press
/// of a button whose last press was taken, coming within <see cref="WithinMs"/>
/// of it, is that same press again: it is swallowed and does nothing.
///
/// 23.12, the owner again, "especially often today": 26 echoes caught and
/// some 17 let through in 1,143 presses. The button was listened to for nine
/// minutes, 103 presses. The switch bounces as it is let go: the echo came
/// 14, 18, 19 and 26 ms after the release, and from press to press that is
/// the time the button was held plus those - 45 to 58 ms here, more after a
/// longer hold. The window above cannot follow that, and the system's clock
/// it is read by moves in steps of 15.6 ms: 58 reads as 62.
///
/// So the release is watched as well. A press within
/// <see cref="AfterReleaseMs"/> of the release of the same button is the
/// switch closing again, however long the button had been held. A hand
/// rolling as fast as it can left 34 ms and more between letting go and
/// pressing again (80 ms and more from press to press). The valley between
/// 26 and 34 is narrow and comes from one evening on one mouse: every echo
/// and every press taken close after a release is written to the dev log with
/// both numbers, so it can be measured again.
///
/// That gap is read by a clock of our own, taken as the hook is called, and
/// the system's coarse one only bounds it: two of its readings
/// <see cref="SurelyApartMs"/> apart are more than 31 ms apart whatever ours
/// says, so two events that waited together behind a busy moment of this
/// program are not taken for an echo.
///
/// Only a button this tool took the press of is watched; the rest of the
/// mouse is the game's and is not touched.
/// </summary>
public sealed class ButtonBounce
{
    /// <summary>Two presses of one button closer than this are one press.</summary>
    public const int WithinMs = 60;

    /// <summary>A press this soon after the button was let go is the switch closing again.</summary>
    public const int AfterReleaseMs = 30;

    /// <summary>Three steps of the system's clock, as it reports them (46 or 47): the events were over 31 ms apart.</summary>
    public const int SurelyApartMs = 46;

    /// <summary>What a press of a button is to the last one taken: how long after it, how long after its release, and whether it is its echo.</summary>
    public readonly record struct Reading(int? SincePress, int? SinceRelease, bool Echo)
    {
        /// <summary>"58 ms after its last press, 18 ms after its release" - for the log.</summary>
        public string Said =>
            (SincePress is { } press ? $"{press} ms after its last press" : "no press before it")
            + (SinceRelease is { } release ? $", {release} ms after its release" : "");
    }

    private readonly Dictionary<MouseButton, uint> _taken = new();
    private readonly Dictionary<MouseButton, (uint Time, double At)> _released = new();

    /// <summary>
    /// Reads a press against the last one taken. <paramref name="time"/> is the
    /// system's, which wraps: the subtractions are unsigned so that a wrap
    /// between two readings is still a short gap. <paramref name="at"/> is our
    /// own clock, in milliseconds.
    /// </summary>
    public Reading Of(MouseButton button, uint time, double at)
    {
        int? sincePress = _taken.TryGetValue(button, out var last) ? Whole(unchecked(time - last)) : null;

        int? sinceRelease = null;
        var afterRelease = false;
        if (_released.TryGetValue(button, out var up))
        {
            var ours = at - up.At;
            var system = unchecked(time - up.Time);
            sinceRelease = ours < 0 ? 0 : ours > int.MaxValue ? int.MaxValue : (int)ours;
            afterRelease = ours < AfterReleaseMs && system < SurelyApartMs;
        }

        return new Reading(sincePress, sinceRelease, afterRelease || sincePress < WithinMs);
    }

    private static int Whole(uint gap) => gap > int.MaxValue ? int.MaxValue : (int)gap;

    /// <summary>A press of this button was taken at this time.</summary>
    public void Took(MouseButton button, uint time)
    {
        _taken[button] = time;
        _released.Remove(button);
    }

    /// <summary>
    /// The button was let go - after a press taken or after an echo of one: a
    /// switch that chatters on is still the one press, and a real press cannot
    /// come this soon after any release.
    /// </summary>
    public void Released(MouseButton button, uint time, double at) => _released[button] = (time, at);
}
