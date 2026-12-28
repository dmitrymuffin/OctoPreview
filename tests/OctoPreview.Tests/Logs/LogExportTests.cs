using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using OctoPreview.Logs;
using OctoPreview.Logs.Report;
using Xunit;

namespace OctoPreview.Tests.Logs;

/// <summary>
/// "Save logs to a file…": the period's lines of the chosen pilots, the files
/// as the game wrote them otherwise.
/// </summary>
public sealed class LogExportTests
{
    private static readonly DateTime From = new(2026, 11, 28, 21, 20, 0);
    private static readonly DateTime To = new(2026, 11, 29, 1, 5, 0);

    private static ReportRequest Ask(bool chat, params string[] pilots) =>
        new(From, To, pilots.Length == 0 ? null : new HashSet<string>(pilots, StringComparer.OrdinalIgnoreCase),
            ReportKinds.All, chat);

    private static string GameLog(string pilot, params string[] lines) =>
        "------------------------------------------------------------\r\n" +
        "  Gamelog\r\n" +
        $"  Listener: {pilot}\r\n" +
        "  Session Started: 2026.11.28 20:00:00\r\n" +
        "------------------------------------------------------------\r\n" +
        string.Concat(lines.Select(l => l + "\r\n"));

    private static void Seed(string root)
    {
        var game = Directory.CreateDirectory(Path.Combine(root, "Gamelogs")).FullName;
        var chat = Directory.CreateDirectory(Path.Combine(root, "Chatlogs")).FullName;

        File.WriteAllText(Path.Combine(game, "20261128_200000_111.txt"), GameLog("Fake Pilot 24",
            "[ 2026.11.28 20:10:00 ] (notify) before the period",
            "[ 2026.11.28 21:30:00 ] (combat) <b>500</b> from Cenotaph - Hits",
            "[ 2026.11.29 00:59:59 ] (combat) <b>120</b> to Lachesis - Hits",
            "[ 2026.11.29 01:05:00 ] (notify) the first moment after"), new UTF8Encoding(false));

        File.WriteAllText(Path.Combine(game, "20261128_200000_222.txt"), GameLog("Fake Pilot 14",
            "[ 2026.11.28 22:00:00 ] (combat) <b>300</b> from Ferox - Hits"), new UTF8Encoding(false));

        // Outside the period by its name: never opened.
        File.WriteAllText(Path.Combine(game, "20261120_200000_111.txt"), GameLog("Fake Pilot 24",
            "[ 2026.11.20 20:10:00 ] (notify) last week"), new UTF8Encoding(false));

        // Chat logs are UTF-16, as the game writes them.
        File.WriteAllText(Path.Combine(chat, "Local_20261128_200000_111.txt"),
            "\r\n\r\n---------------------------------------------------------------\r\n" +
            "  Channel ID:      local\r\n  Channel Name:    Local\r\n  Listener:        Fake Pilot 24\r\n" +
            "  Session started: 2026.11.28 20:00:00\r\n---------------------------------------------------------------\r\n\r\n" +
            "[ 2026.11.28 20:00:01 ] EVE System > Channel changed to Local : Jita\r\n" +
            "[ 2026.11.28 21:25:00 ] EVE System > Channel changed to Local : Fake Pilot 17\r\n",
            Encoding.Unicode);
    }

    private static Dictionary<string, string> Entries(string zip)
    {
        using var archive = ZipFile.OpenRead(zip);
        return archive.Entries.ToDictionary(e => e.FullName, e =>
        {
            using var reader = new StreamReader(e.Open(), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd();
        });
    }

    [Fact]
    public void TheChosenPilotsLinesOfThePeriodGoWithTheirHeader()
    {
        using var folder = new TempFolder("octo-export");
        Seed(folder.Path);
        var zip = Path.Combine(folder.Path, "out.zip");

        var result = LogExport.Export(LogFolders.Resolve(folder.Path), Ask(chat: false, "Fake Pilot 24"), zip);

        Assert.Equal(1, result.Files);
        Assert.Equal(2, result.Lines);
        Assert.Equal(new[] { "Fake Pilot 24" }, result.Pilots);

        var entries = Entries(zip);
        Assert.Equal(new[] { "Gamelogs/20261128_200000_111.txt", "about.txt" }, entries.Keys.OrderBy(k => k, StringComparer.Ordinal));

        var log = entries["Gamelogs/20261128_200000_111.txt"];
        Assert.Contains("Listener: Fake Pilot 24", log);
        Assert.Contains("from Cenotaph", log);
        Assert.Contains("to Lachesis", log);
        Assert.DoesNotContain("before the period", log);
        Assert.DoesNotContain("the first moment after", log);
        Assert.Contains("Fake Pilot 24", entries["about.txt"]);
    }

    [Fact]
    public void EveryoneAndTheChatWhenAskedAndTheChatStaysUtf16()
    {
        using var folder = new TempFolder("octo-export-chat");
        Seed(folder.Path);
        var zip = Path.Combine(folder.Path, "out.zip");

        var result = LogExport.Export(LogFolders.Resolve(folder.Path), Ask(chat: true), zip);

        Assert.Equal(3, result.Files);
        Assert.Equal(new[] { "Fake Pilot 14", "Fake Pilot 24" }, result.Pilots);

        var entries = Entries(zip);
        var local = entries["Chatlogs/Local_20261128_200000_111.txt"];
        Assert.Contains("Fake Pilot 17", local);
        Assert.DoesNotContain("Jita", local);

        using var archive = ZipFile.OpenRead(zip);
        using var raw = archive.GetEntry("Chatlogs/Local_20261128_200000_111.txt")!.Open();
        var bom = new byte[2];
        Assert.Equal(2, raw.Read(bom, 0, 2));
        Assert.Equal(new byte[] { 0xFF, 0xFE }, bom);
    }

    [Fact]
    public void NothingInThePeriodLeavesNoFile()
    {
        using var folder = new TempFolder("octo-export-none");
        Seed(folder.Path);
        var zip = Path.Combine(folder.Path, "out.zip");

        var result = LogExport.Export(LogFolders.Resolve(folder.Path), Ask(chat: true, "Nobody Here"), zip);

        Assert.Equal(0, result.Files);
        Assert.False(File.Exists(zip));
        Assert.False(File.Exists(zip + ".part"));
    }

    [Fact]
    public void TheNameSaysThePeriod() =>
        Assert.Equal("EVE-logs-2026-11-28-2120-2026-11-29-0105.zip", LogExport.SuggestedName(Ask(chat: false)));
}
