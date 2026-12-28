using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OctoPreview.Diagnostics;
using OctoPreview.Killmails;
using Xunit;

namespace OctoPreview.Tests.Killmails;

/// <summary>
/// Killmails from zKillboard (owner, 28.12: by pilot, no login), against a
/// server that answers as zKillboard does - no network: how one is read,
/// how far back a pilot is read, and what a refusal comes to.
/// </summary>
public sealed class KillmailTests
{
    private static readonly DateTime Now = new(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);

    private static ZkillClient Client(FakeWeb web, Action<TimeSpan>? waited = null) =>
        new(new HttpClient(web), (span, _) => { waited?.Invoke(span); return Task.CompletedTask; });

    [Fact]
    public void AKillmailIsReadWithWhatTheWallShows()
    {
        var text = FakeWeb.Kill(124000001, new DateTime(2026, 12, 19, 21, 13, 41, DateTimeKind.Utc), victim: 91000001, victimShip: 29990, value: 1.42e9,
            attackers: new[] { (90000001L, 29986L, 164210L, true), (0L, 30193L, 500L, false) });
        using var json = JsonDocument.Parse(text);

        var kill = Killmail.Read(json.RootElement)!;

        Assert.Equal(124000001, kill.Id);
        Assert.Equal(new DateTime(2026, 12, 19, 21, 13, 41, DateTimeKind.Utc), kill.Time);
        Assert.Equal(DateTimeKind.Utc, kill.Time.Kind);
        Assert.Equal(31000001, kill.SolarSystem);
        Assert.Equal(91000001, kill.Victim.Character);
        Assert.Equal(29990, kill.Victim.Ship);
        Assert.Equal(164710, kill.Victim.Damage);
        Assert.Equal(1.42e9, kill.Value);
        Assert.Equal(2, kill.Attackers.Count);
        Assert.True(kill.Attackers[0].FinalBlow);
        Assert.Equal(0, kill.Attackers[1].Character);                 // a rat: no pilot in it
        Assert.Equal("https://zkillboard.com/kill/124000001/", kill.Page);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"killmail_id\":5}")]
    [InlineData("{\"killmail_id\":5,\"victim\":{}}")]                                     // no time
    [InlineData("{\"killmail_id\":5,\"killmail_time\":\"soon\",\"victim\":{}}")]
    [InlineData("[1,2]")]
    public void WhatIsNotAKillmailIsLeftOut(string text)
    {
        using var json = JsonDocument.Parse(text);
        Assert.Null(Killmail.Read(json.RootElement));
    }

    [Fact]
    public async Task APilotIsAskedByIdAndOnlyThePeriodIsKept()
    {
        var web = new FakeWeb
        {
            Expires = new DateTimeOffset(Now.AddMinutes(27)),
            Answer = _ => (HttpStatusCode.OK, FakeWeb.List(
                FakeWeb.Kill(3, Now.AddDays(-1), 91000001, 29990),
                FakeWeb.Kill(2, Now.AddDays(-5), 90000001, 29986),
                FakeWeb.Kill(1, Now.AddDays(-40), 91000002, 29990))),
        };

        var answer = await Client(web).Of(90000001, Now.AddDays(-30));

        Assert.Equal(new[] { "GET zkillboard.com/api/characterID/90000001/page/1/" }, web.Asked);
        Assert.Equal(new long[] { 3, 2 }, answer.Kills.Select(k => k.Id));
        Assert.Equal(Now.AddMinutes(27), answer.FreshUntil);
        Assert.False(answer.Capped);
    }

    [Fact]
    public async Task FullPagesAreReadOnUntilOneReachesPastThePeriodAndNotFasterThanOneASecond()
    {
        string Page(int from, int days) => FakeWeb.List(Enumerable.Range(0, ZkillClient.PageSize)
            .Select(i => FakeWeb.Kill(from - i, Now.AddDays(-days).AddSeconds(-i), 91000001, 29990)).ToArray());
        var web = new FakeWeb
        {
            Answer = request => request.RequestUri!.AbsolutePath.EndsWith("/page/1/")
                ? (HttpStatusCode.OK, Page(1000, 1))
                : (HttpStatusCode.OK, FakeWeb.List(FakeWeb.Kill(5, Now.AddDays(-2), 91000001, 29990), FakeWeb.Kill(4, Now.AddDays(-31), 91000001, 29990))),
        };
        var waits = new List<TimeSpan>();

        var answer = await Client(web, waits.Add).Of(90000001, Now.AddDays(-30));

        Assert.Equal(2, web.Asked.Count);
        Assert.EndsWith("/page/2/", web.Asked[1]);
        Assert.Equal(ZkillClient.PageSize + 1, answer.Kills.Count);
        Assert.Single(waits);                                          // between the two, not before the first
        Assert.InRange(waits[0], TimeSpan.FromMilliseconds(500), ZkillClient.Between);
    }

    [Fact]
    public async Task APilotWithMoreThanTheToolReadsIsCapped()
    {
        var page = FakeWeb.List(Enumerable.Range(0, ZkillClient.PageSize).Select(i => FakeWeb.Kill(9000 - i, Now.AddHours(-1), 91000001, 29990)).ToArray());
        var web = new FakeWeb { Answer = _ => (HttpStatusCode.OK, page) };

        var answer = await Client(web).Of(90000001, Now.AddDays(-30));

        Assert.Equal(ZkillClient.MostPages, web.Asked.Count);
        Assert.True(answer.Capped);
    }

    [Theory]
    [InlineData(429, true)]
    [InlineData(503, true)]
    [InlineData(404, false)]
    public async Task ARefusalIsAProblemWithACodeAndTooManyStopsTheAsking(int status, bool stop)
    {
        var web = new FakeWeb { Answer = _ => ((HttpStatusCode)status, "") };

        var refused = await Assert.ThrowsAsync<ZkillException>(() => Client(web).Of(90000001, Now.AddDays(-30)));

        Assert.Same(Problems.KillsServer, refused.Problem);
        Assert.Equal(stop, refused.StopAsking);
        Assert.Contains(status.ToString(), refused.Message);
    }

    [Fact]
    public async Task AnAnswerThatIsNotAListIsUnreadableNotACrash()
    {
        var web = new FakeWeb { Answer = _ => (HttpStatusCode.OK, "{\"error\":\"nope\"}") };
        var odd = await Assert.ThrowsAsync<ZkillException>(() => Client(web).Of(90000001, Now.AddDays(-30)));
        Assert.Same(Problems.KillsUnreadable, odd.Problem);

        web.Answer = _ => (HttpStatusCode.OK, "<html>maintenance</html>");
        var broken = await Assert.ThrowsAsync<ZkillException>(() => Client(web).Of(90000001, Now.AddDays(-30)));
        Assert.Same(Problems.KillsUnreadable, broken.Problem);
    }

    private sealed class NoNetwork : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) =>
            throw new HttpRequestException("No such host is known.");
    }

    [Fact]
    public async Task NoNetworkIsItsOwnProblemAndStopsTheAsking()
    {
        var client = new ZkillClient(new HttpClient(new NoNetwork()), (_, _) => Task.CompletedTask);

        var failed = await Assert.ThrowsAsync<ZkillException>(() => client.Of(90000001, Now.AddDays(-30)));

        Assert.Same(Problems.KillsNetwork, failed.Problem);
        Assert.True(failed.StopAsking);
    }

    // ---- the names ----------------------------------------------------------------------

    [Fact]
    public async Task NamesOfEveryKindComeInOneRequest()
    {
        var web = new FakeWeb
        {
            Answer = _ => (HttpStatusCode.OK, FakeWeb.Names("91000001:character:Fake Hostile 1", "29990:inventory_type:Loki", "31000001:solar_system:J160410")),
        };

        var (names, unknown) = await UniverseNames.Fetch(new long[] { 91000001, 29990, 31000001, 29990, 0 }, new HttpClient(web));

        Assert.Equal(new[] { "POST esi.evetech.net/latest/universe/names/" }, web.Asked);
        Assert.Equal("[91000001,29990,31000001]", web.Bodies[0]);
        Assert.Equal(3, names.Count);
        Assert.Contains(names, n => n is { Id: 29990, Name: "Loki", Category: "inventory_type" });
        Assert.Empty(unknown);
    }

    [Fact]
    public async Task ANumberCcpDoesNotKnowIsFoundByHalvingAndLeftUnnamed()
    {
        // 666 is nobody: any list with it in is refused whole.
        var web = new FakeWeb();
        web.Answer = _ =>
        {
            var ids = JsonSerializer.Deserialize<List<long>>(web.Bodies[^1])!;
            return ids.Contains(666)
                ? (HttpStatusCode.NotFound, "{\"error\":\"Ensure all IDs are valid before resolving.\"}")
                : (HttpStatusCode.OK, FakeWeb.Names(ids.Select(id => $"{id}:character:Fake Pilot {id}").ToArray()));
        };

        var (names, unknown) = await UniverseNames.Fetch(new long[] { 1, 2, 666, 4 }, new HttpClient(web));

        Assert.Equal(new long[] { 1, 2, 4 }, names.Select(n => n.Id).OrderBy(id => id));
        Assert.Equal(new long[] { 666 }, unknown);                      // asked, and not to be asked again
        Assert.Equal(5, web.Asked.Count);                              // 4 → 2+2 → the bad pair → 1+1
    }

    [Fact]
    public async Task AnErrorOtherThanNotFoundIsNotAskedAgain()
    {
        var web = new FakeWeb { Answer = _ => (HttpStatusCode.BadGateway, "") };
        await Assert.ThrowsAsync<HttpRequestException>(() => UniverseNames.Fetch(new long[] { 1, 2, 3 }, new HttpClient(web)));
        Assert.Single(web.Asked);
    }

    [Fact]
    public async Task NothingIsAskedForNothing()
    {
        var web = new FakeWeb();
        Assert.Empty((await UniverseNames.Fetch(Array.Empty<long>(), new HttpClient(web))).Names);
        Assert.Empty(web.Asked);
    }
}
