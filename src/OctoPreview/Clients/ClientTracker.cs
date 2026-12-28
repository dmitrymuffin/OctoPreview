using System;
using System.Collections.Generic;
using System.Linq;
using OctoPreview.Config;

namespace OctoPreview.Clients;

/// <summary>
/// Tracks EVE client windows specifically - the population the overlays, hotkeys
/// and log matching care about. General window listing lives in
/// <see cref="WindowEnumerator"/>; this is the EVE-shaped view of it.
/// </summary>
public sealed class ClientTracker
{
    private readonly Dictionary<IntPtr, EveClient> _clients = new();

    /// <summary>Raised when the set of live clients changes.</summary>
    public event Action? Changed;

    /// <summary>
    /// Raised for a client whose window is gone: crashed, or closed.
    ///
    /// The tool cannot tell those two apart - a window that is not there looks
    /// the same either way - but it can say which pilot was in it, and that is
    /// the part worth knowing when six clients are running and one of them
    /// quietly stopped existing.
    /// </summary>
    public event Action<EveClient>? Vanished;

    /// <summary>
    /// Raised when a client loses the game server, and again when it gets it
    /// back. The window turns the first into a sound and a red ring and the
    /// second into taking them away; nothing here knows about either.
    /// </summary>
    public event Action<EveClient>? ConnectionLost;
    public event Action<EveClient>? ConnectionRestored;

    /// <summary>
    /// Where the last-pilot-per-client memory is written down, so it outlives the
    /// tool. Optional: without it the memory simply lasts one session.
    /// </summary>
    private readonly AppConfig? _config;

    public ClientTracker() { }

    public ClientTracker(AppConfig config) { _config = config; }

    public IReadOnlyList<EveClient> Clients
    {
        get { lock (_clients) return _clients.Values.OrderBy(c => c.EffectiveCharacter).ToList(); }
    }

    /// <summary>
    /// Where the window list comes from. Real code never changes it; a test can,
    /// which is the only way to rehearse a logout without logging anybody out.
    /// </summary>
    public Func<List<WindowInfo>> Source { get; set; } = WindowEnumerator.Enumerate;

    /// <param name="laps">Where the parts of the pass are timed, when someone is timing it.</param>
    public void Refresh(Diagnostics.UiTiming.Laps? laps = null)
    {
        var found = Source();
        laps?.Mark("windows");
        bool changed = false;
        bool memoryChanged = false;
        List<EveClient>? gone = null;

        lock (_clients)
        {
            foreach (var stale in _clients.Keys
                         .Where(h => found.All(f => f.Handle != h)).ToList())
            {
                (gone ??= new()).Add(_clients[stale]);
                Diagnostics.DevLog.Note("client", $"- {Diagnostics.WindowFacts.Hex(stale)} pid {_clients[stale].ProcessId} '{_clients[stale].EffectiveCharacter}' is gone");
                _clients.Remove(stale);
                changed = true;
            }

            foreach (var window in found)
            {
                if (_clients.TryGetValue(window.Handle, out var existing))
                {
                    // Health is asked for every pass, title or no title: a client
                    // wedges and recovers without ever renaming its window, and a
                    // rotation reading a health from a minute ago would step over
                    // a window that came back, or into one that just went away.
                    if (Sample(existing)) changed = true;

                    if (existing.Title == window.Title) continue;

                    Diagnostics.DevLog.Note("client", $"~ {Diagnostics.WindowFacts.Hex(existing.Handle)} '{existing.Title}' -> '{window.Title}'");
                    existing.Title = window.Title;
                    existing.Character = window.Character;
                    if (Learn(existing)) memoryChanged = true;
                    changed = true;
                    continue;
                }

                var client = new EveClient
                {
                    Handle = window.Handle,
                    ProcessId = window.ProcessId,
                    StartedAt = window.StartedAt,
                    Title = window.Title,
                    Character = window.Character,
                };

                // A client already sitting on the character screen when the tool
                // starts has nothing in its title to go on. What it does have is a
                // process, and that is what the memory is filed under.
                client.LastCharacter = Recall(client);
                Sample(client);

                _clients[window.Handle] = client;
                Diagnostics.DevLog.Note("client", $"+ {Diagnostics.WindowFacts.Hex(client.Handle)} pid {client.ProcessId} '{client.Title}'" +
                                                  (client.LastCharacter.Length > 0 ? $", last seen as {client.LastCharacter}" : "") +
                                                  $", started {client.StartedAt:HH:mm:ss}, health {client.Health}");
                if (Learn(client)) memoryChanged = true;
                changed = true;
            }
        }

        laps?.Mark("health");
        SampleConnections();
        laps?.Mark("connections");

        // Outside the lock: a handler is free to look at the tracker, and one
        // that did so from in here would deadlock on the first Clients read.
        if (gone is not null)
            foreach (var client in gone) Vanished?.Invoke(client);

        if (memoryChanged) SaveMemory();
        if (changed) Changed?.Invoke();
    }

    /// <summary>
    /// Reads this window's health out of the shell, once per pass.
    /// </summary>
    /// <returns>True when it is not what it was, so the UI is told to repaint.</returns>
    private bool Sample(EveClient client)
    {
        var health = HealthSource is null ? WindowHealth.Of(client.Handle) : HealthSource(client);
        if (health == client.Health) return false;

        Diagnostics.DevLog.Note("client", $"{Diagnostics.WindowFacts.Hex(client.Handle)} '{client.EffectiveCharacter}' health {client.Health} -> {health}");
        client.Health = health;
        return true;
    }

    /// <summary>
    /// How the health of a window is decided. Real code never changes it; a test
    /// does, which is the only way to rehearse a wedged client without wedging one.
    /// </summary>
    public Func<EveClient, ClientHealth>? HealthSource { get; set; }

    /// <summary>
    /// Which processes hold a connection to the game server. Real code never
    /// changes it; a test does, which is the only way to rehearse a downtime.
    /// </summary>
    public Func<HashSet<uint>>? ConnectionSource { get; set; }

    /// <summary>
    /// Notes which clients still have the server, once per pass.
    ///
    /// One question for the whole machine rather than one per client: the
    /// table is a few kilobytes, and twenty clients would otherwise be twenty
    /// round trips a second on exactly the machines this has to be gentle with.
    /// </summary>
    private void SampleConnections()
    {
        HashSet<uint> connected;
        try { connected = ConnectionSource is null ? GameConnection.Connected() : ConnectionSource(); }
        catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); return; }

        List<EveClient>? lost = null;
        List<EveClient>? back = null;

        lock (_clients)
        {
            foreach (var client in _clients.Values)
            {
                var was = client.LostConnection;
                var on = connected.Contains(client.ProcessId);
                client.GameConnected = on;

                if (on)
                {
                    client.EverConnected = true;
                    client.ConnectionMisses = 0;

                    // Back on the server. Whatever the log said last is history.
                    client.DisconnectedAt = null;
                }
                else if (client.EverConnected && client.ConnectionMisses < int.MaxValue)
                {
                    // A jump or a session change closes the socket for a moment,
                    // so one empty look is not a disconnect. Three in a row is.
                    client.ConnectionMisses++;
                }

                if (Diagnostics.DevLog.Enabled && client.ConnectionMisses > 0)
                    Diagnostics.DevLog.Note("conn", $"{client.EffectiveCharacter} socket misses={client.ConnectionMisses} dropped={client.LostConnection}");

                if (client.LostConnection == was) continue;
                (client.LostConnection ? lost ??= new() : back ??= new()).Add(client);

                if (Diagnostics.DevLog.Enabled)
                    Diagnostics.DevLog.Note("conn", $"{client.EffectiveCharacter} dropped -> {client.LostConnection}");
            }
        }

        // Outside the lock, for the same reason as Vanished.
        if (lost is not null) foreach (var c in lost) ConnectionLost?.Invoke(c);
        if (back is not null) foreach (var c in back) ConnectionRestored?.Invoke(c);
    }

    /// <summary>
    /// Notes who is flying a window, and takes that name away from any other
    /// window still remembering it.
    ///
    /// The theft matters: log a pilot out of one client and into another and both
    /// windows would otherwise answer to the name, so the hotkey would land on
    /// whichever came first in a dictionary. A pilot is in one place at a time.
    /// </summary>
    private bool Learn(EveClient client)
    {
        if (!client.HasCharacter) return false;
        if (string.Equals(client.LastCharacter, client.Character, StringComparison.OrdinalIgnoreCase))
            return false;

        client.LastCharacter = client.Character;

        foreach (var other in _clients.Values)
        {
            if (ReferenceEquals(other, client)) continue;
            if (!other.LastCharacter.Equals(client.Character, StringComparison.OrdinalIgnoreCase)) continue;

            other.LastCharacter = "";
        }

        return true;
    }

    /// <summary>
    /// What the config remembers about a window the tool is seeing for the first
    /// time. Empty for one that already has somebody in it: that name has not been
    /// learned yet, and pretending otherwise makes <see cref="Learn"/> think there
    /// is nothing new to write down.
    /// </summary>
    private string Recall(EveClient client)
    {
        if (client.HasCharacter || _config is null) return "";

        var note = _config.ClientMemories.FirstOrDefault(
            m => m.ProcessId == client.ProcessId && m.StartedAt == client.StartedAt);

        return note?.Character ?? "";
    }

    private void SaveMemory()
    {
        if (_config is null) return;

        _config.ClientMemories = _clients.Values
            .Where(c => c.LastCharacter.Length > 0)
            .Select(c => new ClientMemory
            {
                ProcessId = c.ProcessId,
                StartedAt = c.StartedAt,
                Character = c.LastCharacter,
            })
            .ToList();

        _config.TrySave();
    }

    /// <summary>
    /// The window a pilot is in, or - failing that - the window they were last in,
    /// provided nobody is flying it now.
    ///
    /// The order is the whole point. Somebody actually logged in always wins; a
    /// remembered name is only ever consulted for a window sitting empty on the
    /// character screen. So the hotkey never steers to a stale memory while the
    /// real thing is running, and it still has somewhere to go after a logout.
    /// </summary>
    public EveClient? ByCharacter(string character)
    {
        if (string.IsNullOrWhiteSpace(character)) return null;

        lock (_clients)
        {
            var live = _clients.Values.FirstOrDefault(
                c => c.HasCharacter && c.Character.Equals(character, StringComparison.OrdinalIgnoreCase));

            if (live is not null) return live;

            return _clients.Values.FirstOrDefault(
                c => c.LoggedOut && c.LastCharacter.Equals(character, StringComparison.OrdinalIgnoreCase));
        }
    }

    public static bool Focus(EveClient client) => WindowSwitcher.Focus(client.Handle);

    /// <summary>
    /// Focuses the client after the currently focused one, wrapping around.
    /// </summary>
    /// <returns>The client brought forward, or null if there were none.</returns>
    public EveClient? FocusNext(int direction = 1)
    {
        var list = Clients;
        if (list.Count == 0) return null;

        var current = ForegroundState.Front();
        var index = list.ToList().FindIndex(c => c.Handle == current);

        var next = index < 0 ? 0 : ((index + direction) % list.Count + list.Count) % list.Count;

        var target = list[next];
        WindowSwitcher.Focus(target.Handle, direction > 0 ? "next client" : "previous client");
        return target;
    }
}
