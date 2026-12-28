using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OctoPreview.Diagnostics;

namespace OctoPreview.Killmails;

/// <summary>What zKillboard said about one pilot.</summary>
/// <param name="Kills">Every killmail from <c>since</c> on, kills and losses alike.</param>
/// <param name="FreshUntil">Until when zKillboard will give the same answer: asking sooner is a request for nothing.</param>
/// <param name="Capped">There were more pages than the tool reads; the oldest are missing.</param>
public sealed record ZkillAnswer(IReadOnlyList<Killmail> Kills, DateTime? FreshUntil, int Pages, bool Capped);

/// <summary>zKillboard did not give the killmails: which <see cref="Problem"/>, and whether asking on is pointless.</summary>
public sealed class ZkillException : Exception
{
    public Problem Problem { get; }

    /// <summary>No network, or the server said "too many": the next pilot would fail the same way.</summary>
    public bool StopAsking { get; }

    public ZkillException(Problem problem, string detail, bool stopAsking, Exception? inner = null) : base(detail, inner)
    {
        Problem = problem;
        StopAsking = stopAsking;
    }
}

/// <summary>
/// A pilot's killmails from zKillboard's public API - no login, no key. The
/// third place the tool goes on the network (owner, 28.12), and only when the
/// player presses the wall's button with the switch on: what goes out is the
/// pilot's character id in the address and the tool's own name in the
/// User-Agent, as zKillboard asks of every client. Nothing from the logs.
///
/// Its manners, from zKillboard's own page: a User-Agent that says who is
/// asking, gzip, requests spaced apart, and nothing asked again before the
/// answer it gave has run out (the caller keeps <see cref="ZkillAnswer.FreshUntil"/>).
/// </summary>
public sealed class ZkillClient
{
    private const string Base = "https://zkillboard.com/api/";

    /// <summary>zKillboard gives this many to a page, newest first.</summary>
    public const int PageSize = 200;

    /// <summary>No pilot is read further back than this many pages on one press.</summary>
    public const int MostPages = 10;

    /// <summary>At least this long between two requests, whoever they are about.</summary>
    public static readonly TimeSpan Between = TimeSpan.FromSeconds(1);

    private static readonly HttpClient Shared = MakeClient();

    /// <summary>The one client every request to zKillboard goes through: the tool's User-Agent, packed answers.</summary>
    internal static HttpClient Web => Shared;

    private static HttpClient MakeClient()
    {
        var http = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
        {
            Timeout = TimeSpan.FromSeconds(20),
        };
        http.DefaultRequestHeaders.UserAgent.ParseAdd(Branding.UserAgent);
        return http;
    }

    private readonly HttpClient _http;
    private readonly Func<TimeSpan, CancellationToken, Task> _wait;
    private readonly Stopwatch _sinceLast = new();

    /// <param name="http">For a test; the shared client otherwise.</param>
    /// <param name="wait">For a test, which has no second to spare between two requests.</param>
    public ZkillClient(HttpClient? http = null, Func<TimeSpan, CancellationToken, Task>? wait = null)
    {
        _http = http ?? Shared;
        _wait = wait ?? Task.Delay;
    }

    /// <summary>
    /// Every killmail of a pilot from <paramref name="since"/> on. Pages are
    /// read newest first until one reaches back past it, or comes short.
    /// </summary>
    /// <exception cref="ZkillException">No network, an error from the server, or an answer that does not read.</exception>
    public async Task<ZkillAnswer> Of(long character, DateTime since, CancellationToken cancel = default)
    {
        var kills = new List<Killmail>();
        DateTime? fresh = null;
        var page = 0;
        var capped = false;

        while (true)
        {
            page++;
            var (some, expires) = await Page(character, page, cancel).ConfigureAwait(false);
            if (page == 1) fresh = expires;

            var past = false;
            foreach (var kill in some)
            {
                if (kill.Time >= since) kills.Add(kill);
                else past = true;
            }
            if (some.Count < PageSize || past) break;
            if (page >= MostPages) { capped = true; break; }
        }

        DevLog.Note("kills", $"pilot {character}: {kills.Count} killmail(s) since {since:dd.MM HH:mm} in {page} page(s)" +
                             (capped ? " - more than the tool reads" : "") + (fresh is { } f ? $", the same until {f:HH:mm}" : ""));
        return new ZkillAnswer(kills, fresh, page, capped);
    }

    private async Task<(List<Killmail> Kills, DateTime? Expires)> Page(long character, int page, CancellationToken cancel)
    {
        if (_sinceLast.IsRunning && _sinceLast.Elapsed < Between)
            await _wait(Between - _sinceLast.Elapsed, cancel).ConfigureAwait(false);

        var address = $"{Base}characterID/{character}/page/{page}/";
        try
        {
            using var answer = await _http.GetAsync(address, cancel).ConfigureAwait(false);
            _sinceLast.Restart();
            if (!answer.IsSuccessStatusCode)
            {
                var status = (int)answer.StatusCode;
                // "Too many" and the server's own trouble will be the same for the next pilot.
                throw new ZkillException(Problems.KillsServer, $"zKillboard answered {status} for pilot {character}, page {page}",
                                         stopAsking: status == 429 || status >= 500);
            }

            var body = await answer.Content.ReadAsByteArrayAsync(cancel).ConfigureAwait(false);
            var kills = new List<Killmail>();
            using (var json = JsonDocument.Parse(body))
            {
                if (json.RootElement.ValueKind != JsonValueKind.Array)
                    throw new ZkillException(Problems.KillsUnreadable, $"not a list for pilot {character}, page {page}: {json.RootElement.ValueKind}", stopAsking: false);
                foreach (var one in json.RootElement.EnumerateArray())
                    if (Killmail.Read(one) is { } kill) kills.Add(kill);
            }
            return (kills, answer.Content.Headers.Expires?.UtcDateTime);
        }
        catch (JsonException ex)
        {
            throw new ZkillException(Problems.KillsUnreadable, $"pilot {character}, page {page}", stopAsking: false, ex);
        }
        catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException && !cancel.IsCancellationRequested)
        {
            _sinceLast.Restart();
            throw new ZkillException(Problems.KillsNetwork, $"pilot {character}, page {page}", stopAsking: true, ex);
        }
    }
}
