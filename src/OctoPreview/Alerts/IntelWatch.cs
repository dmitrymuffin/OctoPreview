using System;
using System.Collections.Generic;
using System.Linq;
using OctoPreview.Config;
using OctoPreview.Logs;

namespace OctoPreview.Alerts;

/// <summary>
/// Turns a line of an intel channel into a notification, when it names one of
/// the systems on the player's list. Owner 15.12: for nullsec - the channel
/// and the systems are the player's to pick, the reaction is a rule like any
/// other.
///
/// What it reads is the channel's chat log, which the game client writes for
/// the player: a person typed the line, and the tool only makes a sound for
/// whoever is at the computer. Nothing is sent anywhere and nothing is read
/// off the screen or out of the client.
///
/// One message, one sound: every client with the channel open writes its own
/// copy of the line, so the first copy is the notification and the rest are
/// <see cref="LogEvent.Echo"/> - they may still paint their own pilot's
/// preview. Copies need not agree on the second: each client stamps the line
/// itself. Pure: the clock comes in from outside.
/// </summary>
public sealed class IntelWatch
{
    /// <summary>The rule's name, and the kind of the event it answers to.</summary>
    public const string Rule = nameof(EventKind.Intel);

    /// <summary>How long a line is remembered, to know its copies by. Copies arrive within a second or two.</summary>
    private static readonly TimeSpan Remembered = TimeSpan.FromMinutes(2);

    /// <summary>
    /// How far apart two clients may stamp the same message. In the owner's
    /// logs (16.12) 6 messages of 46 were a second apart and none further.
    /// </summary>
    private static readonly TimeSpan StampSpread = TimeSpan.FromSeconds(2);

    /// <summary>A message and the clients whose copy of it has been read, each with the stamp it gave.</summary>
    private sealed record Message(string Channel, string Sender, string Text, DateTime When, DateTime Read)
    {
        public Dictionary<string, DateTime> Copies { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private readonly List<Message> _heard = new();

    /// <summary>Why a line came to nothing, for the diagnostic log; empty when it did not.</summary>
    public string Dropped { get; private set; } = "";

    /// <summary>How the last line that made an event wrote its system, when not as the list has it; empty otherwise. For the diagnostic log.</summary>
    public string Written { get; private set; } = "";

    /// <summary>The rule's channels, each once: what the chat watcher is asked to follow. Empty while the rule is off or has nothing to look for.</summary>
    public static IReadOnlyList<string> ChannelsOf(IEnumerable<AlertRule> rules)
    {
        var rule = rules.FirstOrDefault(r => string.Equals(r.Kind, Rule, StringComparison.OrdinalIgnoreCase));
        if (rule is not { Enabled: true } || rule.Systems is not { Count: > 0 } || rule.Channels is not { Count: > 0 })
            return Array.Empty<string>();
        return rule.Channels.Where(c => c.Length > 0).Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// The event a line makes, or null: another channel, no system of the list
    /// in it, or "clear". <paramref name="rule"/> is the intel rule as it
    /// stands; whether it is on is the engine's to decide, as for every rule.
    /// </summary>
    public LogEvent? Hear(ChatLogWatcher.ChannelSaid line, AlertRule rule, DateTime now)
    {
        Dropped = "";
        Written = "";
        if (rule.Channels is null || !rule.Channels.Contains(line.Channel, StringComparer.Ordinal)) return null;

        var found = IntelMatch.Find(line.Text, rule.Systems, rule.NearSpelling ?? true);
        if (found is null) return null;
        var system = found.Value.System;
        if (!string.Equals(found.Value.Written, system, StringComparison.OrdinalIgnoreCase)) Written = found.Value.Written;

        if ((rule.IgnoreClear ?? true) && IntelMatch.SaysClear(line.Text))
        {
            Dropped = $"{system} said clear";
            return null;
        }

        var echo = IsCopy(line, now);

        return new LogEvent
        {
            Timestamp = line.When,
            Character = line.Listener,
            Kind = EventKind.Intel,
            Text = line.Text,
            Actor = line.Sender,
            Module = system,
            Channel = line.Channel,
            Echo = echo,
        };
    }

    /// <summary>
    /// Whether the line is another client's copy of a message already heard,
    /// remembering it either way.
    ///
    /// One client writes a message once, so the same words from a client that
    /// already has them are a new message, unless the stamp is the same too:
    /// then it is the file read again. Of several messages a copy could belong
    /// to, it belongs to the one stamped nearest.
    /// </summary>
    private bool IsCopy(ChatLogWatcher.ChannelSaid line, DateTime now)
    {
        _heard.RemoveAll(m => now - m.Read > Remembered);

        var same = _heard.Where(m => m.Channel == line.Channel && m.Sender == line.Sender && m.Text == line.Text).ToList();
        if (same.Any(m => m.Copies.TryGetValue(line.Listener, out var stamp) && stamp == line.When)) return true;

        var message = same
            .Where(m => !m.Copies.ContainsKey(line.Listener) && (m.When - line.When).Duration() <= StampSpread)
            .MinBy(m => (m.When - line.When).Duration());

        var copy = message is not null;
        if (message is null) _heard.Add(message = new Message(line.Channel, line.Sender, line.Text, line.When, now));
        message.Copies[line.Listener] = line.When;
        return copy;
    }
}
