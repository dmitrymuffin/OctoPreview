using System;

namespace OctoPreview.Diagnostics;

/// <summary>
/// How long after the player's hand a piece of input was acted on.
///
/// 02.12: two clicks on two different previews were handled 23-98 ms apart -
/// faster than a hand moves from one preview to the next - and the first one's
/// switch was overtaken before it landed, which the player saw as a window
/// skipped. Clicks queued behind a busy window thread, and a mouse that
/// double-fires, leave the same trace; only the clicks' own times tell them
/// apart. Windows stamps each input message with the tick it happened at
/// (InputEventArgs.Timestamp in WPF); the distance from now is the lag.
/// </summary>
public static class InputLag
{
    /// <summary>Milliseconds from the input's own stamp to now. Never negative; the tick wraps every 49 days.</summary>
    public static int Since(int timestamp) => Math.Max(0, unchecked(Environment.TickCount - timestamp));
}
