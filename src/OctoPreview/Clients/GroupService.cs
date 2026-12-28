using System;
using System.Collections.Generic;
using System.Linq;
using OctoPreview.Config;
using OctoPreview.Interop;

namespace OctoPreview.Clients;

public enum GroupKind
{
    /// <summary>Rotation follows the client slot, whoever is logged into it.</summary>
    Client,

    /// <summary>Rotation follows the named pilot, in whichever client they are.</summary>
    Character,
}

/// <summary>One row in the roster or in a group's member list.</summary>
public sealed record RosterEntry(string Key, string Title, string Subtitle, EveClient? Client)
{
    /// <summary>False for a group member whose client or character is not running now.</summary>
    public bool IsRunning => Client is not null;
}

/// <summary>
/// Turns hotkey groups into something that can actually be cycled.
///
/// The two kinds differ only in what a member key means, so everything else -
/// building the roster, resolving members, stepping the rotation - is shared:
///
///   Character group - key is the pilot name. Survives restarts and follows the
///                     pilot even if they are launched in a different client.
///   Client group    - key is the launch-order slot ("1" is the first client
///                     started). Follows the window, so swapping which character
///                     is logged into an account leaves the rotation alone.
/// </summary>
public sealed class GroupService
{
    private readonly ClientTracker _tracker;
    private readonly AppConfig _config;

    public GroupService(ClientTracker tracker, AppConfig config)
    {
        _tracker = tracker;
        _config = config;
    }

    /// <summary>
    /// Running characters first, then everyone else this tool has ever seen.
    ///
    /// A rotation is usually built for alts that are not all logged in at the
    /// time, so the list has to offer characters from memory too. Remembering
    /// happens here, as a side effect of looking at who is running.
    /// </summary>
    private List<EveClient> ByLaunchOrder() =>
        _tracker.Clients.OrderBy(c => c.StartedAt).ThenBy(c => c.ProcessId).ToList();

    public IReadOnlyList<RosterEntry> Roster(GroupKind kind)
    {
        if (kind == GroupKind.Client)
        {
            return ByLaunchOrder()
                .Select((client, index) => new RosterEntry(
                    Key: (index + 1).ToString(),
                    Title: $"Client {index + 1}",
                    Subtitle: client.EffectiveCharacter,
                    Client: client))
                .ToList();
        }

        // A client on the character screen still counts, as long as the tool knows
        // who was in it: that is the window the player wants to click through to
        // when logging back in, and the rotation is how they get there.
        var running = _tracker.Clients
            .Where(c => c.EffectiveCharacter.Length > 0)
            .OrderBy(c => c.EffectiveCharacter, StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var client in running) Remember(client.EffectiveCharacter);

        var entries = running
            .Select(client => new RosterEntry(
                client.EffectiveCharacter,
                client.EffectiveCharacter,
                client.LoggedOut ? "logged out" : "",
                client))
            .ToList();

        entries.AddRange(_config.KnownCharacters
            .Where(name => running.All(
                c => !c.EffectiveCharacter.Equals(name, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .Select(name => new RosterEntry(name, name, "offline", null)));

        return entries;
    }

    private void Remember(string character)
    {
        if (string.IsNullOrWhiteSpace(character)) return;

        if (_config.KnownCharacters.Any(
                n => n.Equals(character, StringComparison.OrdinalIgnoreCase)))
            return;

        _config.KnownCharacters.Add(character);
    }

    /// <summary>Forgets a pilot: the remembered list, the groups, the account; see <see cref="AppConfig.ForgetPilot"/>.</summary>
    public void Forget(string character) => _config.ForgetPilot(character);

    public EveClient? Resolve(GroupKind kind, string key)
    {
        if (kind == GroupKind.Character) return AppConfig.IsAccount(key)
            ? ResolveAccount(_config, _tracker.Clients, key)
            : _tracker.ByCharacter(key);

        if (!int.TryParse(key, out var slot) || slot < 1) return null;

        var ordered = ByLaunchOrder();
        return slot <= ordered.Count ? ordered[slot - 1] : null;
    }

    internal static EveClient? ResolveAccount(AppConfig config, IEnumerable<EveClient> clients, string account)
    {
        var matches = clients.Where(c => config.AccountKey(c.EffectiveCharacter) == account)
            .OrderBy(c => c.LoggedOut).Take(2).ToArray();
        if (matches.Length == 1 || matches.Length == 2 && !matches[0].LoggedOut && matches[1].LoggedOut)
            return matches[0];
        return null;
    }

    /// <summary>How a member should read in the group list, running or not.</summary>
    public RosterEntry Describe(GroupKind kind, string key)
    {
        var client = Resolve(kind, key);

        if (kind == GroupKind.Character)
            return new RosterEntry(key, key, client is null ? "not running" : "", client);

        return new RosterEntry(
            key,
            $"Client {key}",
            client?.EffectiveCharacter ?? "not running",
            client);
    }

    /// <summary>
    /// Steps one place through a group and focuses whatever lands there.
    ///
    /// Members that are not running are skipped rather than counted, so a rotation
    /// built for six accounts still works sensibly when only three are up.
    /// </summary>
    /// <summary>
    /// Where each rotation last sent the player. Keyed by group instance.
    /// </summary>
    private readonly Dictionary<HotkeyGroup, Sent> _position = new();

    /// <summary>Where a rotation last sent the player, and when.</summary>
    internal sealed record Sent(string Key, DateTime At);

    /// <summary>
    /// How long a switch is trusted over what Windows reports. The shell takes
    /// tens of milliseconds to move the foreground, and a busy client can take
    /// far longer to answer; a player checking twenty ships presses faster than
    /// either. Within this window the rotation steps from where it sent the
    /// player, not from where the OS has got to.
    /// </summary>
    private static readonly TimeSpan InFlight = TimeSpan.FromSeconds(1.5);

    /// <summary>
    /// Advances the rotation one place and reports where it lands, WITHOUT
    /// focusing anything. The caller paints its highlight first and then switches:
    /// doing it the other way round means painting after this process has already
    /// handed the foreground away, which is visibly later.
    /// </summary>
    /// <returns>The client to switch to, or null if the group has nobody available.</returns>
    public EveClient? Advance(HotkeyGroup group, GroupKind kind, int direction)
    {
        // Skipped members are out of the rotation entirely - not counted, not
        // landed on. That is the difference between the checkbox and removal:
        // the member keeps its place in the list for when it is wanted again.
        // Every live client is landed on, whatever its health - not answering,
        // minimised, on another desktop; see EveClient.Reachable.
        // An account member is found by asking every client's pilot whose
        // account they are on: once per pilot for the whole press, not once
        // per member (AppConfig.RememberAccounts).
        using var accounts = _config.RememberAccounts();
        var live = group.Members
            .Where(key => !group.IsSkipped(key))
            .Select(key => (Key: key, Client: Resolve(kind, key)))
            .Where(entry => entry.Client is { Reachable: true })
            .Select(entry => (entry.Key, Client: entry.Client!))
            .ToList();

        _position.TryGetValue(group, out var last);
        var was = last;
        var foreground = ForegroundState.Front();

        // A group that starts over does so whenever its roll begins: the press
        // before this one was another group's (or this is the first of the
        // session). Decided by the press, not by the window in front - groups
        // share pilots, and coming back from PI ALL on a pilot who is in this
        // group too is still coming back.
        var fresh = !group.ResumeWhereLeft && !ReferenceEquals(_lastGroup, group);
        _lastGroup = group;

        var target = Step(live, direction, ref last, foreground, DateTime.UtcNow, group.ResumeWhereLeft, fresh);
        if (last is not null) _position[group] = last;

        // The whole decision on one line: who was in the rotation, where the
        // step started, where it went. A press that lands on the window already
        // in front, or on nobody, is diagnosed from here rather than guessed at.
        if (Diagnostics.DevLog.Enabled)
        {
            var members = string.Join(", ", live.Select(e => e.Client.EffectiveCharacter.Length > 0 ? e.Client.EffectiveCharacter : e.Key));
            var skipped = group.Members.Count(group.IsSkipped);
            var unreachable = group.Members.Count(key => !group.IsSkipped(key) && Resolve(kind, key) is { Reachable: false });
            var from = was is null ? "-" : $"{was.Key}@{(DateTime.UtcNow - was.At).TotalMilliseconds:F0}ms";
            Diagnostics.DevLog.Note("rotate",
                $"{group.Name} {(direction > 0 ? "next" : "prev")}: front={Diagnostics.WindowFacts.Hex(foreground)} " +
                $"live=[{members}] skipped={skipped} unreachable={unreachable} last={from} " +
                $"-> {(target is null ? "nobody" : target.EffectiveCharacter.Length > 0 ? target.EffectiveCharacter : Diagnostics.WindowFacts.Hex(target.Handle))}");
        }
        return target;
    }

    /// <summary>The group whose press came last: a roll of another group begins when it changes.</summary>
    private HotkeyGroup? _lastGroup;

    /// <summary>Where the login-screen rotation last sent the player, by window handle.</summary>
    private Sent? _blankPosition;

    /// <summary>The clients nobody has logged into yet, in launch order.</summary>
    public IReadOnlyList<EveClient> Blanks() =>
        ByLaunchOrder().Where(c => c.EffectiveCharacter.Length == 0 && c.Reachable).ToList();

    /// <summary>
    /// Steps through the login screens. They have no names, so the rotation is
    /// keyed by window handle and lives only as long as the windows do - which
    /// is exactly as long as anyone needs it.
    /// </summary>
    public EveClient? AdvanceBlank(int direction)
    {
        _lastGroup = null;
        var live = Blanks().Select(c => (Key: c.Handle.ToInt64().ToString(), Client: c)).ToList();
        return Step(live, direction, ref _blankPosition, ForegroundState.Front(), DateTime.UtcNow, resume: true);
    }

    /// <summary>
    /// One step through a rotation. Pure: the foreground window and the clock
    /// come in as arguments, so the arithmetic can be exercised without either.
    ///
    /// Where the step starts is the whole question. The foreground window is
    /// the truth when the player has been looking at it for a while; while a
    /// switch is still in flight it is a lie - it is where the player was, and
    /// stepping from there sends them to the same window twice, which reads as
    /// a press that did nothing and a window that got skipped. So for a moment
    /// after each press the rotation steps from where it sent the player, and
    /// only once that moment has passed does it defer to the OS again - which
    /// is also what lets a click on some other client restart the rotation
    /// from there.
    /// </summary>
    /// <param name="resume">
    /// Whether coming back from a window outside the rotation carries on from
    /// where it last sent the player, or starts over. A press while the last
    /// one is still in flight carries on either way.
    /// </param>
    /// <param name="fresh">The roll begins here and starts over: from the first pilot, whoever is in front.</param>
    internal static EveClient? Step(List<(string Key, EveClient Client)> live, int direction, ref Sent? last,
                                    IntPtr foreground, DateTime now, bool resume = true, bool fresh = false)
    {
        if (live.Count == 0) return null;

        var index = fresh ? -1 : live.FindIndex(entry => entry.Client.Handle == foreground);

        if (!fresh && last is { } sent)
        {
            var inFlight = now - sent.At < InFlight;
            var remembered = live.FindIndex(entry => entry.Key == sent.Key);

            // Either the OS has not caught up yet, or the front window is not in
            // this rotation at all (an alt-tab to the browser, a dialog, another
            // group): continue from where this rotation actually was - unless
            // the group asked to start over when it is come back to.
            if (remembered >= 0 && (inFlight || (index < 0 && resume))) index = remembered;
        }

        var next = index < 0
            ? (direction > 0 ? 0 : live.Count - 1)
            : ((index + direction) % live.Count + live.Count) % live.Count;

        var target = live[next];
        last = new Sent(target.Key, now);
        return target.Client;
    }
}
