using System;

namespace OctoPreview.Logs;

/// <summary>Whether one of a pilot's logs is being read.</summary>
public enum LogState
{
    /// <summary>There is a file for this session and the tool reads it.</summary>
    Read,

    /// <summary>Too early to say - the client is a minute old - or too late: it has run longer than the scan looks back.</summary>
    Waiting,

    /// <summary>The client has run past the grace and no file of this session exists.</summary>
    Missing,
}

/// <summary>A pilot in a client, and the state of the two logs everything here is read from.</summary>
/// <param name="Game">The game log: every notification and reading.</param>
/// <param name="Local">The Local chat log: the current system, the only source after a wormhole.</param>
public sealed record PilotLogs(string Character, LogState Game, LogState Local)
{
    /// <summary>Something the player should hear about.</summary>
    public bool Wrong => Game == LogState.Missing || Local == LogState.Missing;
}

/// <summary>
/// The check behind "is every log being read": for each pilot in a client,
/// whether the game log and the Local chat log of this session are there.
///
/// Before 08.11 only the game log was checked, and only as a count in the
/// status line. A tester's Local log was never found - chat logging off, or a
/// file named in a language the tool does not look for - and the tool said
/// nothing: the system on his preview simply stopped at the last gate, and
/// every wormhole after it went unseen. Both logs follow the same rule, the one
/// in <see cref="LogSilence"/>: the file of a session is created when the pilot
/// logs in, so a client running for a minute with no file newer than itself is
/// not writing one.
/// </summary>
public static class LogCheck
{
    /// <param name="startedAt">When the client process started. Local, as the shell reports it.</param>
    /// <param name="gameOpened">When the pilot's newest game log was opened, UTC, or null.</param>
    /// <param name="localOpened">When the pilot's newest Local log was opened, UTC, or null.</param>
    /// <param name="now">Local now.</param>
    public static PilotLogs For(string character, DateTime startedAt, DateTime? gameOpened, DateTime? localOpened, DateTime now) =>
        new(character, State(startedAt, gameOpened, now), State(startedAt, localOpened, now));

    private static LogState State(DateTime startedAt, DateTime? openedAt, DateTime now)
    {
        if (LogSilence.IsSilent(startedAt, openedAt, now)) return LogState.Missing;

        // Not silent can still mean "nothing seen yet": inside the first minute,
        // or a client older than the scan. A file from before this client
        // started is not this session's, and is not reading anything new.
        if (openedAt is null) return LogState.Waiting;
        if (startedAt != DateTime.MaxValue && openedAt.Value < startedAt.ToUniversalTime()) return LogState.Waiting;
        return LogState.Read;
    }
}
