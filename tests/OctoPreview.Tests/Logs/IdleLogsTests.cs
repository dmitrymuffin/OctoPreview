using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using OctoPreview.Logs;
using Xunit;

namespace OctoPreview.Tests.Logs;

/// <summary>
/// With no client running the log folders are left alone (owner 28.11: about
/// zero with EVE closed), and the first pass after a client appears finds
/// what is there.
/// </summary>
public sealed class IdleLogsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("octo-idle-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private static string Today => DateTime.UtcNow.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

    private string Log(string name, string listener = "Fake Pilot 17")
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path,
            "------------------------------------------------------------\r\n" +
            "  Gamelog\r\n" +
            $"  Listener: {listener}\r\n" +
            $"  Session Started: {DateTime.UtcNow:yyyy.MM.dd HH:mm:ss}\r\n" +
            "------------------------------------------------------------\r\n");
        return path;
    }

    [Fact]
    public void OneWalkFindsBothDaysAndNothingElse()
    {
        var yesterday = DateTime.UtcNow.AddDays(-1).ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        Log($"{Today}_101010_90000017.txt");
        Log($"{yesterday}_101010_90000024.txt");
        Log("20200101_101010_90000024.txt");
        Log($"{Today}_101010_90000017.log");
        File.WriteAllText(Path.Combine(_dir, $"Local_{Today}_101010_90000017.txt"), "");

        var found = LogFiles.StartingWith(_dir, LogFiles.LiveDays().Select(d => d + "_").ToArray())
            .Select(Path.GetFileName).OrderBy(n => n).ToArray();

        Assert.Equal(new[] { $"{yesterday}_101010_90000024.txt", $"{Today}_101010_90000017.txt" }.OrderBy(n => n), found);
    }

    [Fact]
    public void IdleReadsNothingAndWakingFindsTheLog()
    {
        using var watcher = new GameLogWatcher(_dir, TimeSpan.FromMilliseconds(20)) { Idle = true };
        var seen = new ConcurrentQueue<string>();
        watcher.CharacterSeen += seen.Enqueue;
        Log($"{Today}_101010_90000017.txt");

        watcher.Start();
        Thread.Sleep(600);
        Assert.Empty(seen);

        watcher.Idle = false;
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (seen.IsEmpty && DateTime.UtcNow < deadline) Thread.Sleep(20);
        Assert.Equal("Fake Pilot 17", Assert.Single(seen));
    }

    [Fact]
    public void AFileMetBeforeItsHeaderGetsItsPilotWhenTheHeaderComes()
    {
        // The game makes the file and writes the header a moment later. Met in
        // between, the file went by the id in its name for the whole session,
        // and its events were for a pilot no preview is called.
        var path = Path.Combine(_dir, $"{Today}_101010_90000017.txt");
        File.WriteAllText(path, "");

        using var watcher = new GameLogWatcher(_dir, TimeSpan.FromMilliseconds(20));
        var seen = new ConcurrentQueue<string>();
        watcher.CharacterSeen += seen.Enqueue;
        watcher.Start();

        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (seen.IsEmpty && DateTime.UtcNow < deadline) Thread.Sleep(20);
        Assert.Equal("90000017", Assert.Single(seen));

        Log($"{Today}_101010_90000017.txt");

        deadline = DateTime.UtcNow.AddSeconds(8);
        while (seen.Count < 2 && DateTime.UtcNow < deadline) Thread.Sleep(20);
        Assert.Equal(new[] { "90000017", "Fake Pilot 17" }, seen);
    }
}
