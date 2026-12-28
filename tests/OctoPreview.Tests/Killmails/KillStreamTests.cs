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
/// The wall without the button (owner, 28.12: the live stream). zKillboard's
/// numbered files are read in order and the player's killmails picked out
/// here; nothing is asked with the switch off or with nobody in the game; and
/// zKillboard's rules for the stream are kept: the same number again after
/// "not yet", six seconds at least, and a full stop when it says "blocked".
/// </summary>
public sealed class KillStreamTests
{
    private static readonly DateTime Now = new(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);
    private const string Stream = "GET r2z2.zkillboard.com/ephemeral/";

    /// <summary>One file of the stream: the game's killmail under "esi", zKillboard's block and the moment it was published.</summary>
    public static string File(long sequence, long id, DateTime published, long victim, double value = 2e9, params long[] attackers) =>
        $"{{\"killmail_id\":{id},\"hash\":\"abc\",\"esi\":" +
        FakeWeb.Kill(id, published.AddSeconds(-40), victim, 29990, value: 1, attackers: attackers.Select((a, i) => (a, 29986L, 500L, i == 0)).ToArray()) +
        $",\"zkb\":{{\"totalValue\":{value.ToString(System.Globalization.CultureInfo.InvariantCulture)},\"npc\":false,\"labels\":[]}}," +
        $"\"uploaded_at\":{new DateTimeOffset(published).ToUnixTimeSeconds()},\"sequence_id\":{sequence}}}";

    private sealed class Bench : IDisposable
    {
        private readonly TempFolder _folder = new("octo-stream");
        public FakeWeb Web { get; } = new();
        public KillStore Store { get; }
        public KillFeed Feed { get; }
        public KillStream Reading { get; }
        public bool Allowed { get; set; } = true;
        public bool Playing { get; set; } = true;
        public DateTime Clock { get; set; } = Now;
        public List<TimeSpan> Waits { get; } = new();
        public int Told { get; private set; }
        public string Path => _folder.File("killmails.json");

        /// <summary>The files of the stream there are: number → text. A number not here is "not yet".</summary>
        public Dictionary<long, string> Files { get; } = new();
        public long Pointer { get; set; } = 500;

        public Bench((long Next, DateTime At)? kept = null)
        {
            Store = new KillStore(Path);
            if (kept is { } place) { Store.Place(place.Next, place.At); Store.Save(place.At); }
            var http = new HttpClient(Web);
            Feed = new KillFeed(Store, () => Allowed, _ => new Dictionary<long, string> { [90000001] = "Test Pilot" },
                                new ZkillClient(http, (_, _) => Task.CompletedTask), http, () => Clock);
            Feed.Changed += () => Told++;
            Reading = new KillStream(Feed, () => Playing, ids: null, http, (span, _) => { Waits.Add(span); return Task.CompletedTask; }, () => Clock);
            Web.Answer = Answer;
        }

        public Func<HttpRequestMessage, (HttpStatusCode, string)>? Instead { get; set; }

        private (HttpStatusCode, string) Answer(HttpRequestMessage request)
        {
            if (Instead?.Invoke(request) is { } other && other.Item1 != 0) return other;
            var uri = request.RequestUri!;
            if (uri.Host == "esi.evetech.net") return (HttpStatusCode.OK, FakeWeb.Names("91000001:character:Fake Hostile 1", "29990:inventory_type:Loki"));
            if (uri.Host == "zkillboard.com") return (HttpStatusCode.OK, "[]");
            if (uri.AbsolutePath.EndsWith("/sequence.json")) return (HttpStatusCode.OK, $"{{\"sequence\":{Pointer}}}");
            var number = long.Parse(System.IO.Path.GetFileNameWithoutExtension(uri.AbsolutePath));
            return Files.TryGetValue(number, out var file) ? (HttpStatusCode.OK, file) : (HttpStatusCode.NotFound, "");
        }

        public TimeSpan? Step() => Task.Run(() => Reading.Once()).GetAwaiter().GetResult();

        public IEnumerable<string> StreamAsked => Web.Asked.Where(a => a.StartsWith(Stream)).Select(a => a[Stream.Length..]);

        public void Dispose() => _folder.Dispose();
    }

    [Fact]
    public void WithTheSwitchOffNothingIsAskedAndItSleepsUntilWoken()
    {
        using var bench = new Bench { Allowed = false };

        Assert.Null(bench.Step());

        Assert.Empty(bench.Web.Asked);
        Assert.Equal(StreamState.Off, bench.Reading.State);
        Assert.False(System.IO.File.Exists(bench.Path));
    }

    [Fact]
    public void WithNobodyInTheGameNothingIsAsked()
    {
        using var bench = new Bench { Playing = false };

        Assert.Null(bench.Step());

        Assert.Empty(bench.Web.Asked);
        Assert.Equal(StreamState.Waiting, bench.Reading.State);
    }

    [Fact]
    public void TheFirstTimeItStartsAtThePointerAndBringsWhatWasMissedByPilot()
    {
        using var bench = new Bench();
        bench.Files[500] = File(500, 7001, Now.AddSeconds(-5), victim: 93000001, attackers: 93000002);

        var pause = bench.Step();

        Assert.Equal(new[]
        {
            Stream + "sequence.json",
            "GET zkillboard.com/api/characterID/90000001/page/1/",        // the gap, as the button would bring it
            Stream + "500.json",
        }, bench.Web.Asked);
        Assert.Equal(KillStream.Between, pause);
        Assert.Equal(501, bench.Reading.Next);
        Assert.Equal(StreamState.Live, bench.Reading.State);
        Assert.Empty(bench.Store.Kills);                                   // strangers: not the player's
    }

    [Fact]
    public void AKillmailWithThePlayersPilotIsKeptNamedAndTold()
    {
        using var bench = new Bench();
        bench.Files[500] = File(500, 7001, Now.AddSeconds(-5), victim: 93000001, attackers: 93000002);
        bench.Files[501] = File(501, 7002, Now.AddSeconds(-4), victim: 91000001, value: 1.42e9, attackers: new long[] { 93000002, 90000001 });
        bench.Files[502] = File(502, 7003, Now.AddSeconds(-3), victim: 90000001, value: 0.6e9, attackers: 91000001);
        bench.Step();
        var told = bench.Told;

        bench.Step();
        bench.Step();

        Assert.Equal(new long[] { 7003, 7002 }, bench.Store.Kills.Select(k => k.Id));
        Assert.Equal(1.42e9, bench.Store.Kills[1].Value);                   // zKillboard's value, from beside the killmail
        Assert.Equal("Fake Hostile 1", bench.Store.NameOf(91000001));
        Assert.True(bench.Told >= told + 2);

        var kept = new KillStore(bench.Path);                              // on disk, with the place
        Assert.Equal(2, kept.Kills.Count);
        Assert.Equal(503, kept.PlaceKept!.Next);
    }

    [Fact]
    public void NotYetIsTheSameNumberAgainSixSecondsLaterAndSlowerWhenTheGameIsQuiet()
    {
        using var bench = new Bench((500, Now.AddMinutes(-1)));

        var pauses = Enumerable.Range(0, 14).Select(_ => bench.Step()!.Value).ToList();

        Assert.All(bench.StreamAsked, asked => Assert.Equal("500.json", asked));       // never a later one, never the pointer
        Assert.Equal(14, bench.StreamAsked.Count());
        Assert.All(pauses.Take(5), p => Assert.Equal(KillStream.AtEdge, p));
        Assert.All(pauses, p => Assert.InRange(p, KillStream.AtEdge, KillStream.MostAtEdge));
        Assert.Equal(KillStream.MostAtEdge, pauses[^1]);
        Assert.Equal(StreamState.Live, bench.Reading.State);

        bench.Files[500] = File(500, 7001, Now, victim: 93000001, attackers: 93000002);
        Assert.Equal(KillStream.Between, bench.Step());
        Assert.Equal(KillStream.AtEdge, bench.Step());                      // 501 is not there yet: from six seconds again
    }

    [Fact]
    public void AKeptPlaceOfTheLastHourIsWalkedOnFromWithoutThePointerOrThePilots()
    {
        using var bench = new Bench((480, Now.AddMinutes(-50)));
        bench.Files[480] = File(480, 6990, Now.AddMinutes(-49), victim: 91000001, attackers: 90000001);
        bench.Files[481] = File(481, 6991, Now.AddMinutes(-48), victim: 93000001, attackers: 93000002);

        bench.Step();
        bench.Step();

        Assert.Equal(new[] { "480.json", "481.json" }, bench.StreamAsked);
        Assert.DoesNotContain(bench.Web.Asked, a => a.Contains("zkillboard.com/api/"));
        Assert.Equal(StreamState.Behind, bench.Reading.State);              // these were published long ago
        Assert.Equal(new long[] { 6990 }, bench.Store.Kills.Select(k => k.Id));   // what came while the tool was closed
    }

    [Fact]
    public void AnOldKeptPlaceIsDroppedForThePointer()
    {
        using var bench = new Bench((100, Now.AddHours(-5)));

        bench.Step();

        Assert.Equal(new[] { "sequence.json", "500.json" }, bench.StreamAsked);
        Assert.Contains(bench.Web.Asked, a => a.Contains("zkillboard.com/api/characterID/90000001/"));
    }

    [Fact]
    public void BlockedStopsEveryRequestForAsLongAsTheySay()
    {
        using var bench = new Bench((500, Now.AddMinutes(-1)));
        bench.Instead = request => request.RequestUri!.Host.StartsWith("r2z2") ? ((HttpStatusCode)429, "{\"error\":\"temporarily_blocked\"}") : default;

        var pause = bench.Step()!.Value;

        Assert.InRange(pause, TimeSpan.FromMinutes(15), TimeSpan.FromHours(6));
        Assert.Equal(StreamState.Trouble, bench.Reading.State);
        Assert.Equal("KIL-08", bench.Reading.Problem);
        Assert.Single(bench.Web.Asked);

        var again = bench.Step()!.Value;                                    // still blocked: longer
        Assert.True(again > pause);
        Assert.Equal(new[] { "500.json", "500.json" }, bench.StreamAsked);
    }

    [Fact]
    public void RetryAfterIsHonouredWhenItIsLongerThanOurOwnWait()
    {
        using var bench = new Bench((500, Now.AddMinutes(-1)));
        var web = new RetryLater(TimeSpan.FromHours(1));
        var http = new HttpClient(web);
        var reading = new KillStream(bench.Feed, () => true, ids: null, http, (_, _) => Task.CompletedTask, () => Now);

        var pause = Task.Run(() => reading.Once()).GetAwaiter().GetResult();

        Assert.Equal(TimeSpan.FromHours(1), pause);
    }

    private sealed class RetryLater : HttpMessageHandler
    {
        private readonly TimeSpan _after;
        public RetryLater(TimeSpan after) => _after = after;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, System.Threading.CancellationToken cancel)
        {
            var answer = new HttpResponseMessage((HttpStatusCode)429) { Content = new StringContent("{}") };
            answer.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(_after);
            return Task.FromResult(answer);
        }
    }

    [Fact]
    public void NoNetworkIsTroubleThatGrowsAndEndsWithTheFirstAnswer()
    {
        using var bench = new Bench((500, Now.AddMinutes(-1)));
        bench.Instead = _ => throw new HttpRequestException("No such host is known.");

        var first = bench.Step()!.Value;
        var second = bench.Step()!.Value;

        Assert.Equal(TimeSpan.FromSeconds(30), first);
        Assert.True(second > first);
        Assert.Equal("KIL-01", bench.Reading.Problem);
        Assert.Equal(StreamState.Trouble, bench.Reading.State);

        bench.Instead = null;
        bench.Files[500] = File(500, 7001, Now, victim: 93000001, attackers: 93000002);
        bench.Step();

        Assert.Equal(StreamState.Live, bench.Reading.State);
        Assert.Null(bench.Reading.Problem);
    }

    [Fact]
    public void AFileThatDoesNotReadIsSteppedOver()
    {
        using var bench = new Bench((500, Now.AddMinutes(-1)));
        bench.Files[500] = "<html>oops</html>";
        bench.Files[501] = "{\"sequence_id\":501}";                         // no killmail in it
        bench.Files[502] = File(502, 7003, Now, victim: 90000001, attackers: 91000001);

        bench.Step(); bench.Step(); bench.Step();

        Assert.Equal(new[] { "500.json", "501.json", "502.json" }, bench.StreamAsked);
        Assert.Equal(new long[] { 7003 }, bench.Store.Kills.Select(k => k.Id));
    }

    [Fact]
    public void SwitchedOffInTheMiddleItStopsAndKeepsThePlace()
    {
        using var bench = new Bench((500, Now.AddMinutes(-1)));
        bench.Files[500] = File(500, 7001, Now, victim: 93000001, attackers: 93000002);
        bench.Step();

        bench.Allowed = false;
        Assert.Null(bench.Step());
        Assert.Null(bench.Step());

        Assert.Single(bench.Web.Asked);
        Assert.Equal(StreamState.Off, bench.Reading.State);
        Assert.Equal(501, new KillStore(bench.Path).PlaceKept!.Next);

        // On again a little later: on from where it stopped.
        bench.Allowed = true;
        bench.Clock = Now.AddMinutes(20);
        bench.Step();
        Assert.Equal(new[] { "500.json", "501.json" }, bench.StreamAsked);
    }

    [Fact]
    public void HalfAnHourOfNothingIsOneLookAtThePointerAndOnFromItOnlyIfItIsWellPast()
    {
        using var bench = new Bench((500, Now.AddMinutes(-1)));
        bench.Step();                                                       // 500: not yet
        bench.Clock = Now.AddMinutes(31);
        bench.Pointer = 520;                                                // within one move of the pointer: stay

        bench.Step();
        Assert.Equal(500, bench.Reading.Next);
        Assert.Equal(1, bench.StreamAsked.Count(a => a == "sequence.json"));

        bench.Clock = Now.AddMinutes(40);
        bench.Step();
        Assert.Equal(1, bench.StreamAsked.Count(a => a == "sequence.json"));  // not polled

        bench.Clock = Now.AddMinutes(62);
        bench.Pointer = 900;                                                // the files went on without 500
        bench.Step();
        Assert.Equal(900, bench.Reading.Next);
    }

    [Fact]
    public void TheNewestFileOfTheStreamIsReadAsItIsPublished()
    {
        var text = File(101191925, 140788928, Now, victim: 91000001, value: 3.5e8, attackers: new long[] { 90000001, 90000002 });
        using var json = System.Text.Json.JsonDocument.Parse(text);

        var (kill, published) = Killmail.ReadPublished(json.RootElement);

        Assert.Equal(140788928, kill!.Id);
        Assert.Equal(3.5e8, kill.Value);
        Assert.Equal(2, kill.Attackers.Count);
        Assert.Equal(Now, published);

        using var empty = System.Text.Json.JsonDocument.Parse("{\"uploaded_at\":1798392855}");
        Assert.Null(Killmail.ReadPublished(empty.RootElement).Kill);
        using var list = System.Text.Json.JsonDocument.Parse("[]");
        Assert.Equal((null, null), Killmail.ReadPublished(list.RootElement));
    }
}
