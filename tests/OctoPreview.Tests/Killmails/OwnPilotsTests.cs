using System;
using System.IO;
using System.Linq;
using System.Text;
using OctoPreview.Killmails;
using OctoPreview.Tests.Logs;
using Xunit;

namespace OctoPreview.Tests.Killmails;

/// <summary>Whom zKillboard is asked about: the pilots with a game log in the period, by the id in its name.</summary>
public sealed class OwnPilotsTests
{
    private static readonly DateTime Day = new(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc);

    private static void Log(Corpus corpus, DateTime day, string id, string listener) =>
        File.WriteAllText(Path.Combine(corpus.Folders.Gamelogs, $"{day:yyyyMMdd}_183000_{id}.txt"),
            "------------------------------------------------------------\r\n  Gamelog\r\n" +
            $"  Listener: {listener}\r\n  Session Started: {day:yyyy.MM.dd} 18:30:00\r\n" +
            "------------------------------------------------------------\r\n", new UTF8Encoding(false));

    [Fact]
    public void OnlyPilotsWithALogInThePeriodAreAskedAbout()
    {
        using var corpus = new Corpus("octo-own");
        Log(corpus, Day.AddDays(-2), "90000001", "Test Pilot");
        Log(corpus, Day.AddDays(-29), "90000002", "Fake Pilot 2");
        Log(corpus, Day.AddDays(-45), "90000003", "Fake Pilot 3");                  // not in the game for a month and a half
        Log(corpus, Day.AddDays(-45), "90000001", "Test Pilot");
        File.WriteAllText(Path.Combine(corpus.Folders.Gamelogs, $"{Day:yyyyMMdd}_183000.txt"), "the login screen: no pilot");

        var pilots = OwnPilots.Active(corpus.Folders.Gamelogs, corpus.Folders.Chatlogs, Day.AddDays(-30));

        Assert.Equal(new long[] { 90000001, 90000002 }, pilots.Keys.OrderBy(id => id));
        Assert.Equal("Test Pilot", pilots[90000001]);
        Assert.Equal("Fake Pilot 2", pilots[90000002]);
    }

    [Fact]
    public void NoFolderIsNobody()
    {
        using var folder = new TempFolder("octo-own");
        Assert.Empty(OwnPilots.Active(Path.Combine(folder.Path, "Gamelogs"), Path.Combine(folder.Path, "Chatlogs"), Day));
    }
}
