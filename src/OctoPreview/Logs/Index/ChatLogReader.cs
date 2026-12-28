using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace OctoPreview.Logs.Index;

/// <summary>One parsed chat line.</summary>
public readonly record struct ChatLine(DateTime When, string Sender, string Text, bool FromSystem);

/// <summary>
/// Reads EVE chatlogs, which are nothing like gamelogs.
///
/// Three traps, all of them silent:
///  * the file is UTF-16 LE, not UTF-8;
///  * every single message line is prefixed with its own U+FEFF, so a naive
///    regex anchored at '[' matches nothing at all and the file looks empty;
///  * the channel NAME is localised ("Локальный") while the channel ID is not
///    ("local"), so anything that keys off the name breaks the moment the client
///    language changes. Key off the id.
///
/// Line by line rather than file by file: the builder reads only the bytes the
/// game appended since it last looked, so it hands single lines in here.
/// </summary>
public static class ChatLogReader
{
    private static readonly Regex LineRe = new(
        @"^\[\s*(?<ts>\d{4}\.\d{2}\.\d{2}\s+\d{2}:\d{2}:\d{2})\s*\]\s*(?<who>[^>]{1,80}?)\s*>\s?(?<text>.*)$",
        RegexOptions.Compiled);

    private static readonly Regex HeaderRe = new(
        @"^\s*(?<key>Channel ID|Channel Name|Listener)\s*:\s*(?<val>.*?)\s*$",
        RegexOptions.Compiled);

    // The client writes its own name in the player's language. Two seen in this
    // corpus; the first line of a Local file is always the channel banner anyway,
    // which is the fallback when a fifth language shows up.
    private static bool IsSystemSender(string who) =>
        who is "EVE System" or "Система EVE" or "EVE-System" or "Sistema EVE" or "EVE系统";

    /// <summary>The per-line BOM and the line ending, gone.</summary>
    public static string Clean(string raw) => raw.Trim('\r', '﻿', ' ', '\t');

    /// <summary>Header of a chatlog file. All keys are English even on a localised client.</summary>
    public sealed class Header
    {
        public string ChannelId { get; set; } = "";
        public string ChannelName { get; set; } = "";
        public string Listener { get; set; } = "";

        /// <summary>
        /// Language-independent channel key. "Локальный" and "Local" are both
        /// `local`, which is what makes a saved filter survive a client language
        /// change.
        /// </summary>
        public string ChannelKey
        {
            get
            {
                var id = ChannelId;
                if (id.Equals("local", StringComparison.OrdinalIgnoreCase)) return "local";
                if (id.StartsWith("corp_", StringComparison.OrdinalIgnoreCase))     return "corp";
                if (id.StartsWith("alliance_", StringComparison.OrdinalIgnoreCase)) return "alliance";
                if (id.StartsWith("fleet_", StringComparison.OrdinalIgnoreCase))    return "fleet";
                return ChannelName.Length > 0 ? ChannelName : id;
            }
        }
    }

    /// <summary>Folds one line from above the first message into the header. False if it was not one.</summary>
    public static bool TryParseHeader(string line, Header header)
    {
        var h = HeaderRe.Match(line);
        if (!h.Success) return false;

        var value = h.Groups["val"].Value;
        switch (h.Groups["key"].Value)
        {
            case "Channel ID":   header.ChannelId = value;   break;
            case "Channel Name": header.ChannelName = value; break;
            case "Listener":     header.Listener = value;    break;
        }
        return true;
    }

    /// <summary>
    /// One message line. <paramref name="first"/> is true for the first message a
    /// file ever carried: that one is the channel banner whatever its sender says.
    /// </summary>
    public static bool TryParseLine(string line, bool first, out ChatLine parsed)
    {
        parsed = default;

        var m = LineRe.Match(line);
        if (!m.Success) return false;
        if (!DateTime.TryParseExact(m.Groups["ts"].Value, "yyyy.MM.dd HH:mm:ss",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var when))
            return false;

        var who = m.Groups["who"].Value;
        parsed = new ChatLine(when, who, m.Groups["text"].Value.Trim(), IsSystemSender(who) || first);
        return true;
    }

    /// <summary>
    /// The banner EVE writes when Local switches, and nothing else:
    /// "Channel changed to Local : J000000" / "Канал изменен на Локальный: J000000*".
    /// The trailing star is the client's marker for a localised name, not part of it.
    ///
    /// The words before the colon are matched, not just the colon. "EVE System"
    /// writes other lines in Local too - "Unknown command: /x", "Usage: ...",
    /// "Connection to chat server lost" - and taking whatever followed the last
    /// colon of any of them put "/x" where the system belongs.
    /// </summary>
    private static readonly Regex BannerRe = new(
        @"^(?:Channel changed to Local|Канал измен[её]н на Локальный)\s*:\s*(?<system>[^:]{1,40}?)\*?\s*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static string? SystemFromBanner(string text)
    {
        var m = BannerRe.Match(text.Trim());
        if (!m.Success) return null;

        var system = m.Groups["system"].Value.Trim();
        return system.Length == 0 ? null : system;
    }
}
