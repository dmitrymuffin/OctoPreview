using System;
using System.Collections.Generic;
using System.Linq;

namespace OctoPreview.ClientSettings;

/// <summary>
/// The reference's window layout with the receiving pilot's own chat windows
/// left where that pilot had them (owner, 08.12: «окна чата не трогать»).
///
/// Every chat channel is a window of its own in the pilot's file, under a name
/// like <c>chatchannel_local</c> or <c>chatchannel_player_…</c>: its place and
/// size, whether it is open, minimised, which stack it sits in. Those entries
/// are taken out of the reference's file and the receiver's put in. So is the
/// pilot's own list of channels in <c>ui</c> - it names the corporation's and
/// the alliance's channels, and the reference's would be somebody else's.
///
/// A stack holding only chat windows goes with them. A stack shared with other
/// windows stays the reference's; a receiver's chat window that sat in such a
/// stack, or in one whose number the reference uses for something else, comes
/// out of its stack and keeps its own place.
/// </summary>
public static class ChatWindows
{
    private static readonly string[] Prefixes = { "chatchannel_", "ChatInvitation_", "ChannelSettingsDlg_" };
    private static readonly string[] Names = { "ChatWindowStack", "invitestack", "XmppChatChannels" };

    private const string Windows = "windows";
    private const string Ui = "ui";
    private const string Stacks = "stacksWindows";

    private static MarshalNode Empty() => new() { Op = 0x16, Pairs = new() };

    /// <summary>Whether a window, by its name, is a chat's.</summary>
    public static bool IsChat(string window) =>
        Prefixes.Any(p => window.StartsWith(p, StringComparison.OrdinalIgnoreCase)) ||
        Names.Any(n => window.Equals(n, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The reference's file with the receiver's chat windows. Throws
    /// <see cref="FormatException"/> when either file cannot be read whole.
    /// </summary>
    public static byte[] Keep(byte[] reference, byte[] receiver)
    {
        var into = MarshalTree.Read(reference);
        var from = MarshalTree.Read(receiver);

        var intoWindows = into[Windows]?.Table();
        var fromWindows = from[Windows]?.Table();
        if (intoWindows is not null) KeepWindows(intoWindows, fromWindows ?? Empty());

        if (into[Ui]?.Table() is { } intoUi)
            Swap(intoUi, from[Ui]?.Table() ?? Empty(), key => key.StartsWith("chat", StringComparison.OrdinalIgnoreCase), (_, _) => true);

        var written = MarshalTree.Write(into);
        if (BlueMarshal.Problem(written) is { } problem) throw new FormatException("the composed file does not read back: " + problem);
        return written;
    }

    private static void KeepWindows(MarshalNode into, MarshalNode from)
    {
        var intoStacks = Members(into);
        var fromStacks = Members(from);

        bool ChatStack(Dictionary<string, List<string>> stacks, string key) =>
            stacks.TryGetValue(key, out var members) ? members.All(IsChat) : IsChat(key);

        // The reference keeps every stack that holds anything else.
        var kept = intoStacks.Keys.Where(s => !ChatStack(intoStacks, s)).ToHashSet(StringComparer.Ordinal);

        // A receiver's chat-only stack comes over unless its number is taken.
        var carried = fromStacks.Keys.Where(s => ChatStack(fromStacks, s) && !kept.Contains(s)).ToHashSet(StringComparer.Ordinal);

        bool IntoChat(string key) => intoStacks.ContainsKey(key) ? !kept.Contains(key) : IsChat(key);
        bool FromChat(string key) => fromStacks.ContainsKey(key) ? carried.Contains(key) : IsChat(key);

        foreach (var (name, entry) in Entries(into))
        {
            // Where the receiver has no such entry, the source's chat goes all the same.
            if (from[name]?.Table() is not { } source)
            {
                entry.Pairs!.RemoveAll(p => p.Key.Text() is { } key && IntoChat(key));
                continue;
            }

            Func<string, MarshalNode, bool> take = name == Stacks
                ? (_, value) => value.Text() is { } stack && carried.Contains(stack)
                : (_, _) => true;
            Swap(entry, source, IntoChat, take, FromChat);
        }
    }

    /// <summary>The stacks of a file and the windows in each, from <c>stacksWindows</c>.</summary>
    private static Dictionary<string, List<string>> Members(MarshalNode windows)
    {
        var stacks = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        if (windows[Stacks]?.Table() is not { Pairs: { } pairs }) return stacks;

        foreach (var (key, value) in pairs)
        {
            if (key.Text() is not { } window || value.Text() is not { } stack) continue;
            if (!stacks.TryGetValue(stack, out var members)) stacks[stack] = members = new();
            members.Add(window);
        }
        return stacks;
    }

    /// <summary>The dictionaries under <c>windows</c>, by name.</summary>
    private static IEnumerable<(string Name, MarshalNode Table)> Entries(MarshalNode windows)
    {
        foreach (var (key, value) in windows.Pairs!)
            if (key.Text() is { } name && value.Table() is { } table)
                yield return (name, table);
    }

    /// <summary>
    /// Takes the chat keys out of <paramref name="into"/> and puts in those of
    /// <paramref name="from"/> that are wanted and do not clash with a key left.
    /// </summary>
    private static void Swap(MarshalNode into, MarshalNode from, Func<string, bool> intoChat,
        Func<string, MarshalNode, bool> take, Func<string, bool>? fromChat = null)
    {
        fromChat ??= intoChat;
        var pairs = into.Pairs!;
        pairs.RemoveAll(p => p.Key.Text() is { } key && intoChat(key));

        var left = pairs.Select(p => p.Key.Text()).Where(k => k is not null).ToHashSet(StringComparer.Ordinal);
        foreach (var (key, value) in from.Pairs!)
            if (key.Text() is { } text && fromChat(text) && !left.Contains(text) && take(text, value))
                pairs.Add((key, value));
    }
}
