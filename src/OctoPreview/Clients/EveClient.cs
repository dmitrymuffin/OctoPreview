using System;
using OctoPreview.Interop;

namespace OctoPreview.Clients;

/// <summary>One running EVE client window.</summary>
public sealed class EveClient
{
    public required IntPtr Handle { get; init; }
    public required uint ProcessId { get; init; }

    /// <summary>When the client process started - this is its launch order.</summary>
    public DateTime StartedAt { get; init; } = DateTime.MaxValue;

    /// <summary>
    /// Character name from the window title. Empty while the client sits on the
    /// character-select screen - the window still exists, nobody is flying it.
    /// </summary>
    public required string Character { get; set; }

    public bool HasCharacter => !string.IsNullOrWhiteSpace(Character);

    /// <summary>
    /// The last pilot seen in this window, kept after they log out.
    ///
    /// <see cref="Character"/> goes empty the moment the client drops back to the
    /// character screen, and with it went everything keyed on the pilot name: the
    /// saved preview position, the rotation slot, the hotkey. The window is still
    /// the same window and still the same account, so the tool keeps the name and
    /// carries on aiming at it. That is what makes it possible to log off, cycle
    /// the group hotkey through the character screens, and land on the one that
    /// wants logging back in.
    /// </summary>
    public string LastCharacter { get; set; } = "";

    /// <summary>
    /// Who this window counts as: whoever is flying it, or failing that whoever
    /// was flying it last. Everything that files things under a pilot name should
    /// use this rather than <see cref="Character"/>.
    /// </summary>
    public string EffectiveCharacter => HasCharacter ? Character : LastCharacter;

    /// <summary>True while the window is sitting on the character screen.</summary>
    public bool LoggedOut => !HasCharacter;

    /// <summary>
    /// Who is in the window: nobody ever, nobody now, or somebody. Derived
    /// rather than stored, because the two names it reads are the only truth
    /// there is about it and they are already kept up to date.
    /// </summary>
    public ClientPresence Presence =>
        HasCharacter                ? ClientPresence.Piloted
        : LastCharacter.Length > 0  ? ClientPresence.Remembered
        :                             ClientPresence.Blank;

    /// <summary>
    /// Whether the window can be used, as of the last refresh. Sampled by the
    /// tracker rather than read here, so that twenty clients cost one round of
    /// questions a second between them instead of one per reader.
    /// </summary>
    public ClientHealth Health { get; set; } = ClientHealth.Ok;

    /// <summary>
    /// Whether a rotation may land here: always. The owner's rule (06.12):
    /// a press switches to the window it names, whatever state it is in.
    ///
    /// Minimised: switching restores it, which is what the key was pressed for.
    /// Not answering: it comes forward as Windows' stand-in with its last
    /// frame, and is live the moment it thaws - IsHungAppWindow also said it of
    /// clients that were fine, and every press then walked a rotation with
    /// nobody in it. On another desktop: the press is the player asking for
    /// that pilot, and a rotation that silently steps over a pilot is the
    /// "roll does not work" report. Health labels the preview; it never
    /// decides where a press goes.
    /// </summary>
    public bool Reachable => true;

    /// <summary>Whether this client holds a connection to the game server right now.</summary>
    public bool GameConnected { get; set; }

    /// <summary>
    /// True once a game connection has been seen for this window at all.
    ///
    /// Everything about losing the server is gated on this. A client can be
    /// told to reach the server over 443, and from outside that is
    /// indistinguishable from the half-dozen ordinary web connections every
    /// client keeps to CCP's account and image services - so a window whose
    /// game connection was never seen is a window this tool says nothing
    /// about, rather than one it calls disconnected.
    /// </summary>
    public bool EverConnected { get; set; }

    /// <summary>Refreshes in a row with no game connection, after one had been seen.</summary>
    public int ConnectionMisses { get; set; }

    /// <summary>
    /// How many empty looks in a row - one a second - before the socket is called
    /// gone. A gate jump or a wormhole roll tears the connection down and builds it
    /// again, and that gap runs to several seconds on a slow node; three was inside
    /// it, so a roll painted the window as a disconnect and fired the alarm. Eight
    /// clears an ordinary session change, and a live gamelog line clears it outright
    /// (see NoteConnection), so a real drop - which stays down for minutes - is the
    /// only thing left that reaches it.
    /// </summary>
    public const int DropMisses = 8;

    /// <summary>
    /// The connection to the game server is gone, and has been for long enough
    /// that a session change is not the explanation.
    ///
    /// This is the fast half of noticing a disconnect. The slow half is the
    /// gamelog, which says so eventually: measured over a year of one player's
    /// logs, "the connection to the server was closed" lands between one and
    /// twenty-six minutes after the drop at downtime. The window meanwhile is
    /// not hung, not hidden and still titled with the pilot's name.
    /// </summary>
    public bool LostConnection => EverConnected && ConnectionMisses >= DropMisses;

    /// <summary>
    /// When the gamelog last said this client lost the server, if it has not
    /// said anything since.
    ///
    /// The window survives a disconnect and looks entirely normal from outside,
    /// so nothing else here can tell. Only the log knows, and only until the
    /// next line arrives from that pilot - which is the moment they are back.
    /// </summary>
    public DateTime? DisconnectedAt { get; set; }

    /// <summary>
    /// The server is gone, by either witness: the socket that is no longer
    /// there, or the log line that says so. The socket notices in seconds and
    /// the log takes minutes, so in practice the socket speaks first and the
    /// log confirms it.
    /// </summary>
    public bool Dropped => LostConnection || DisconnectedAt is not null;

    public string Title { get; set; } = "";

    public bool IsAlive => NativeMethods.IsWindow(Handle);

    /// <summary>
    /// DWM refuses to mirror a minimised window - the thumbnail simply goes blank.
    /// The UI uses this to explain the blank tile instead of looking broken.
    /// </summary>
    public bool IsMinimised => NativeMethods.IsIconic(Handle);

    public bool IsForeground => NativeMethods.GetForegroundWindow() == Handle;

    public override string ToString() => $"{Character} ({Handle.ToInt64():X})";
}
