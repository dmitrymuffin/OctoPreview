using System;
using System.IO;
using System.Text;
using OctoPreview.Logs;

namespace OctoPreview.Tests.Logs;

/// <summary>
/// A folder of logs shaped the way EVE shapes one, so the tests exercise the
/// two encodings and the two file names for real.
///
/// Gamelogs are UTF-8 without a BOM and named by date and character id.
/// Chatlogs are UTF-16 LE with a file BOM, put the channel first in the name,
/// and repeat a BOM in front of every message line. Every one of those has
/// broken the reader at some point, so none of them is simulated away here.
/// </summary>
public sealed class Corpus : IDisposable
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);
    private static readonly Encoding Utf16 = new UnicodeEncoding(bigEndian: false, byteOrderMark: true);

    private readonly TempFolder _dir;

    public LogFolders Folders { get; }

    public Corpus(string prefix = "octo-logs")
    {
        _dir = new TempFolder(prefix);
        Folders = LogFolders.Resolve(_dir.Path);

        Directory.CreateDirectory(Folders.Gamelogs);
        Directory.CreateDirectory(Folders.Chatlogs);
    }

    public string GamelogPath(DateTime day, string charId = "123") =>
        Path.Combine(Folders.Gamelogs, $"{day:yyyyMMdd}_100000_{charId}.txt");

    public string ChatlogPath(DateTime day, string channel = "Local") =>
        Path.Combine(Folders.Chatlogs, $"{channel}_{day:yyyyMMdd}_100000_123.txt");

    /// <summary>A damage line, complete with the colour markup the client writes.</summary>
    public const string Damage =
        "<color=0xffcc0000><b>120</b> <color=0x77ffffff><font size=10>from</font> " +
        "<b><color=0xffffffff>Rat One</b><font size=10><color=0x77ffffff> - Small Gun - Hits";

    public string WriteGamelog(DateTime day, string body, string listener = "Test Pilot", string charId = "123")
    {
        var path = GamelogPath(day, charId);
        File.WriteAllText(path,
            "------------------------------------------------------------\r\n" +
            "  Gamelog\r\n" +
            $"  Listener: {listener}\r\n" +
            $"  Session Started: {day:yyyy.MM.dd} 10:00:00\r\n" +
            "------------------------------------------------------------\r\n" +
            body,
            Utf8NoBom);
        return path;
    }

    /// <summary>A gamelog of <paramref name="lines"/> identical notify lines, one per second.</summary>
    public string WriteGamelogLines(DateTime day, int lines, string charId = "123")
    {
        var sb = new StringBuilder();
        for (var i = 0; i < lines; i++)
            sb.Append($"[ {day:yyyy.MM.dd} 10:00:{i:00} ] (notify) Following Fleet Boss in warp\r\n");

        return WriteGamelog(day, sb.ToString(), charId: charId);
    }

    public string WriteChatlog(DateTime day, string body, string channel = "Local")
    {
        var path = ChatlogPath(day, channel);
        File.WriteAllText(path,
            "---------------------------------------------\r\n" +
            $"  Channel ID:      {channel.ToLowerInvariant()}\r\n" +
            $"  Channel Name:    {channel}\r\n" +
            "  Listener:        Test Pilot\r\n" +
            $"  Session started: {day:yyyy.MM.dd} 10:00:00\r\n" +
            "---------------------------------------------\r\n" +
            body,
            Utf16);
        return path;
    }

    /// <summary>A chatlog whose banner names a system, then that many messages.</summary>
    public string WriteChatlogLines(DateTime day, int lines, string system = "Jita", string channel = "Local")
    {
        var sb = new StringBuilder();
        sb.Append($"﻿[ {day:yyyy.MM.dd} 10:00:00 ] EVE System > Channel changed to {channel} : {system}\r\n");
        for (var i = 0; i < lines; i++)
            sb.Append($"﻿[ {day:yyyy.MM.dd} 10:00:{i + 1:00} ] Some Guy > hello {i}\r\n");

        return WriteChatlog(day, sb.ToString(), channel);
    }

    public static void AppendGame(string path, string text) => File.AppendAllText(path, text, Utf8NoBom);
    public static void AppendChat(string path, string text) => File.AppendAllText(path, text, Utf16);

    public void Dispose() => _dir.Dispose();
}
