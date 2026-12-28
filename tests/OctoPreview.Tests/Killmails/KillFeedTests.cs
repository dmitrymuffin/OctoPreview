using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using OctoPreview.Killmails;
using Xunit;

namespace OctoPreview.Tests.Killmails;

/// <summary>
/// One press of the wall's button (owner, 28.12): each of the player's pilots
/// asked of zKillboard, the names of what came asked of CCP, the lot kept.
/// With the switch off not one request leaves; a pilot whose answer has not
/// run out is not asked again; no network stops the asking at the first.
/// </summary>
public sealed class KillFeedTests
{
    private static readonly DateTime Now = new(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);

    private static readonly Dictionary<long, string> Pilots = new() { [90000001] = "Test Pilot", [90000002] = "Fake Pilot 2" };

    private sealed class Bench : IDisposable
    {
        private readonly TempFolder _folder = new("octo-feed");
        public FakeWeb Web { get; } = new();
        public KillStore Store { get; }
        public bool Allowed { get; set; } = true;
        public DateTime Clock { get; set; } = Now;
        public KillFeed Feed { get; }
        public string Path => _folder.File("killmails.json");

        public Bench(IReadOnlyDictionary<long, string>? pilots = null)
        {
            Store = new KillStore(Path);
            var http = new HttpClient(Web);
            Feed = new KillFeed(Store, () => Allowed, _ => pilots ?? Pilots,
                                new ZkillClient(http, (_, _) => Task.CompletedTask), http, () => Clock);
            Web.Answer = request => request.RequestUri!.Host == "esi.evetech.net"
                ? (HttpStatusCode.OK, FakeWeb.Names("91000001:character:Fake Hostile 1", "29990:inventory_type:Loki"))
                : request.RequestUri.AbsolutePath.Contains("/90000001/")
                    ? (HttpStatusCode.OK, FakeWeb.List(FakeWeb.Kill(11, Now.AddDays(-1), 91000001, 29990, attackers: new[] { (90000001L, 29986L, 500L, true) })))
                    : (HttpStatusCode.OK, FakeWeb.List(FakeWeb.Kill(12, Now.AddDays(-2), 90000002, 29986, attackers: new[] { (91000001L, 29990L, 700L, true) })));
        }

        public IEnumerable<string> Zkill => Web.Asked.Where(a => a.Contains("zkillboard.com"));
        public IEnumerable<string> Esi => Web.Asked.Where(a => a.Contains("esi.evetech.net"));

        public void Dispose() => _folder.Dispose();
    }

    [Fact]
    public async Task WithTheSwitchOffNotOneRequestLeaves()
    {
        using var bench = new Bench { Allowed = false };

        var result = await bench.Feed.Refresh();

        Assert.Empty(bench.Web.Asked);
        Assert.Same(FeedResult.Off, result);
        Assert.Empty(bench.Store.Kills);
    }

    [Fact]
    public async Task EveryPilotIsAskedThenTheNamesAndAllOfItIsKept()
    {
        using var bench = new Bench();
        var steps = new List<(int, int)>();

        var result = await bench.Feed.Refresh((done, of) => steps.Add((done, of)));

        Assert.Equal(new[]
        {
            "GET zkillboard.com/api/characterID/90000002/page/1/",       // by name: Fake Pilot 2, then Test Pilot
            "GET zkillboard.com/api/characterID/90000001/page/1/",
            "POST esi.evetech.net/latest/universe/names/",
        }, bench.Web.Asked);
        Assert.Equal(new FeedResult(Pilots: 2, Asked: 2, Fresh: 0, New: 2, Problem: null, NextFresh: null), result);
        Assert.Equal(new[] { (1, 2), (2, 2) }, steps);
        Assert.Equal("Fake Hostile 1", bench.Store.NameOf(91000001));
        Assert.Equal("Test Pilot", bench.Store.AskedOf(90000001)!.Name);

        var kept = new KillStore(bench.Path);                            // the file, read anew
        Assert.Equal(new long[] { 11, 12 }, kept.Kills.Select(k => k.Id));
        Assert.Equal("Loki", kept.NameOf(29990));
    }

    [Fact]
    public async Task APilotWhoseAnswerHasNotRunOutIsNotAskedAgain()
    {
        using var bench = new Bench();
        bench.Web.Expires = new DateTimeOffset(Now.AddMinutes(40));
        await bench.Feed.Refresh();
        bench.Web.Asked.Clear();

        bench.Clock = Now.AddMinutes(10);
        var soon = await bench.Feed.Refresh();

        Assert.Empty(bench.Web.Asked);
        Assert.Equal(2, soon.Fresh);
        Assert.Equal(0, soon.Asked);
        Assert.Equal(Now.AddMinutes(40), soon.NextFresh);

        bench.Clock = Now.AddMinutes(41);
        var later = await bench.Feed.Refresh();

        Assert.Equal(2, bench.Zkill.Count());
        Assert.Empty(bench.Esi);                                         // named or known to be nameless: not asked twice
        Assert.Equal(2, later.Asked);
        Assert.Equal(0, later.New);
    }

    [Fact]
    public async Task ASecondPressReadsOnlyWhatIsNewWithTwoDaysOfOverlap()
    {
        using var bench = new Bench(new Dictionary<long, string> { [90000001] = "Test Pilot" });
        await bench.Feed.Refresh();

        // Ten days on. One from a day and a half before the last ask reached zKillboard late: inside
        // the overlap, taken. One from ten days before it is past the overlap: it was read then.
        bench.Clock = Now.AddDays(10);
        bench.Web.Answer = request => request.RequestUri!.Host == "esi.evetech.net"
            ? (HttpStatusCode.OK, "[]")
            : (HttpStatusCode.OK, FakeWeb.List(
                FakeWeb.Kill(21, Now.AddDays(9), 91000001, 29990, attackers: new[] { (90000001L, 29986L, 500L, true) }),
                FakeWeb.Kill(20, Now.AddDays(-1.5), 91000001, 29990, attackers: new[] { (90000001L, 29986L, 500L, true) }),
                FakeWeb.Kill(19, Now.AddDays(-10), 91000001, 29990, attackers: new[] { (90000001L, 29986L, 500L, true) })));

        var result = await bench.Feed.Refresh();

        Assert.Equal(2, result.New);
        Assert.Equal(new long[] { 21, 11, 20 }, bench.Store.Kills.Select(k => k.Id));
    }

    [Fact]
    public async Task NoNetworkStopsAtTheFirstPilotAndSaysSoWithACode()
    {
        using var bench = new Bench();
        bench.Web.Answer = _ => throw new HttpRequestException("No such host is known.");

        var result = await bench.Feed.Refresh();

        Assert.Single(bench.Web.Asked);
        Assert.Equal("KIL-01", result.Problem);
        Assert.Equal(0, result.Asked);
        Assert.Null(bench.Store.AskedOf(90000002));                      // not asked: asked next time
    }

    [Fact]
    public async Task OnePilotRefusedDoesNotLoseTheOthers()
    {
        using var bench = new Bench();
        var answer = bench.Web.Answer;
        bench.Web.Answer = request => request.RequestUri!.AbsolutePath.Contains("/90000002/") ? (HttpStatusCode.NotFound, "") : answer(request);

        var result = await bench.Feed.Refresh();

        Assert.Equal("KIL-02", result.Problem);
        Assert.Equal(1, result.Asked);
        Assert.Equal(new long[] { 11 }, bench.Store.Kills.Select(k => k.Id));
        Assert.Equal("Fake Hostile 1", bench.Store.NameOf(91000001));
    }

    [Fact]
    public async Task WithoutNamesFromCcpTheKillmailsAreStillKept()
    {
        using var bench = new Bench();
        var answer = bench.Web.Answer;
        bench.Web.Answer = request => request.RequestUri!.Host == "esi.evetech.net" ? (HttpStatusCode.BadGateway, "") : answer(request);

        var result = await bench.Feed.Refresh();

        Assert.Equal("KIL-05", result.Problem);
        Assert.Equal(2, result.New);
        Assert.Null(bench.Store.NameOf(91000001));
        Assert.Equal(2, new KillStore(bench.Path).Kills.Count);
    }

    [Fact]
    public async Task NobodyInTheGameIsNobodyToAskAbout()
    {
        using var bench = new Bench(new Dictionary<long, string>());

        var result = await bench.Feed.Refresh();

        Assert.Empty(bench.Web.Asked);
        Assert.Equal(0, result.Pilots);
    }
}
