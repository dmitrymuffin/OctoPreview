using System;

namespace OctoPreview.Logs;

/// <summary>
/// Whether a running client is writing a log at all.
///
/// The client has checkboxes for its logs, and with them off the game writes
/// nothing. Every alert this tool has comes from those files, so a player who
/// unticked them - or never ticked them - gets a tool that is running, watching,
/// green in the status line, and silent for ever. That is the worst failure this
/// thing has: it does not look like a failure.
///
/// The test is not "no lines lately", which is what peace and quiet looks like,
/// but "this pilot has no log newer than the client they are sitting in". A
/// gamelog is created when a character logs in, so the newest file for a pilot
/// who is in a client right now cannot be older than that client.
///
/// Pure, clock supplied, because every interesting case here is a matter of
/// which of three times is earliest.
/// </summary>
public static class LogSilence
{
    /// <summary>
    /// How long a client is given before it is expected to have a log.
    ///
    /// A client is a client from the moment its window carries a character's
    /// name, and the file appears within a moment of that - but a minute costs
    /// nothing and spares a warning that would flash on every login.
    /// </summary>
    public static readonly TimeSpan Grace = TimeSpan.FromMinutes(1);

    /// <summary>
    /// True when this client is running with a pilot in it and no log to show
    /// for it.
    /// </summary>
    /// <param name="startedAt">When the client process started. Local, as the shell reports it.</param>
    /// <param name="openedAt">When that pilot's newest log was opened, UTC, or null if they have none.</param>
    /// <param name="now">Local now.</param>
    public static bool IsSilent(DateTime startedAt, DateTime? openedAt, DateTime now)
    {
        // Unknown start time - the window enumerator could not open the process.
        // Nothing can be concluded from a comparison with MaxValue.
        if (startedAt == DateTime.MaxValue) return false;

        if (now - startedAt < Grace) return false;

        // Older than the scan can see. A client left logged in over the weekend
        // has a log from Friday, and "older than I can see" must not be read as
        // "never written" - that would put a red warning on the one setup that
        // has been running longest.
        if (now - startedAt > GameLogWatcher.ScanWindow) return false;

        if (openedAt is null) return true;

        return openedAt.Value < startedAt.ToUniversalTime();
    }
}
