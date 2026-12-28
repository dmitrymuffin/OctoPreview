using System;
using System.Linq;
using OctoPreview.Clients;
using Xunit;

namespace OctoPreview.Tests.Clients;

/// <summary>
/// The list of clients that went: it notices, it forgets after a while, and it
/// takes back what it said when the pilot turns up again.
/// </summary>
public sealed class LostClientsTests
{
    private static readonly DateTime Noon = new(2026, 9, 30, 12, 0, 0);
    private static readonly string[] Nobody = Array.Empty<string>();

    [Fact]
    public void AClientThatWentIsListedNewestLast()
    {
        var lost = new LostClients();
        lost.Note("Fake Pilot 24", Noon);
        lost.Note("Fake Pilot 17", Noon.AddMinutes(1));

        Assert.Equal(new[] { "Fake Pilot 24", "Fake Pilot 17" }, lost.Recent(Noon.AddMinutes(2), Nobody).Select(l => l.Who));
    }

    [Fact]
    public void GoingTwiceIsOneLineAtTheLaterTime()
    {
        var lost = new LostClients();
        lost.Note("Fake Pilot 24", Noon);
        lost.Note("Fake Pilot 17", Noon.AddMinutes(1));
        lost.Note("fake pilot 24", Noon.AddMinutes(5));

        var recent = lost.Recent(Noon.AddMinutes(6), Nobody);

        Assert.Equal(new[] { "Fake Pilot 17", "fake pilot 24" }, recent.Select(l => l.Who));
        Assert.Equal(Noon.AddMinutes(5), recent[1].When);
    }

    [Fact]
    public void ItIsForgottenAfterAWhile()
    {
        var lost = new LostClients();
        lost.Note("Fake Pilot 24", Noon);

        Assert.Single(lost.Recent(Noon + LostClients.ShownFor, Nobody));
        Assert.Empty(lost.Recent(Noon + LostClients.ShownFor + TimeSpan.FromSeconds(1), Nobody));
    }

    [Fact]
    public void APilotWhoIsBackWasNotLostAfterAll()
    {
        var lost = new LostClients();
        lost.Note("Fake Pilot 24", Noon);
        lost.Note("Fake Pilot 17", Noon);

        // Relaunched and logged in again - and it stays taken back even if they leave the list of live clients later.
        Assert.Equal(new[] { "Fake Pilot 17" }, lost.Recent(Noon.AddMinutes(1), new[] { "FAKE PILOT 24", "" }).Select(l => l.Who));
        Assert.Equal(new[] { "Fake Pilot 17" }, lost.Recent(Noon.AddMinutes(2), Nobody).Select(l => l.Who));
    }
}
