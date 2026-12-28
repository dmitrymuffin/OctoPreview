using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using OctoPreview.Diagnostics;

namespace OctoPreview.Killmails;

/// <summary>
/// What the numbers in a killmail are called - pilots, corporations, ships,
/// weapons, systems - from CCP's public API (ESI), all kinds in one request.
/// Only the numbers go out, and they are zKillboard's own, public ones; no
/// login. Asked once per number: the names are kept with the killmails.
///
/// CCP answers 404 for the whole list when one number in it is nothing it
/// knows (a deleted character). The list is then halved and each half asked
/// again, down to the one number at fault, which stays unnamed.
/// </summary>
public static class UniverseNames
{
    private const string Address = "https://esi.evetech.net/latest/universe/names/?datasource=tranquility";

    /// <summary>CCP takes up to a thousand to a request; half of that keeps a refused list cheap to halve.</summary>
    public const int AtOnce = 500;

    /// <summary>However many halves a bad list takes, no more requests than this for one press.</summary>
    public const int MostRequests = 40;

    public sealed record Named(
        [property: JsonPropertyName("id")] long Id,
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("category")] string Category);

    private static readonly HttpClient Shared = MakeClient();

    private static HttpClient MakeClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd(Branding.UserAgent);
        return http;
    }

    /// <summary>What CCP said.</summary>
    /// <param name="Names">The numbers it has a name for.</param>
    /// <param name="Unknown">The numbers it was asked about and has no name for: not worth asking again.</param>
    public sealed record Answer(List<Named> Names, List<long> Unknown);

    /// <summary>The names CCP has for these numbers, and which of them it does not know.</summary>
    /// <exception cref="HttpRequestException">No network, or an error other than "not found".</exception>
    public static async Task<Answer> Fetch(IEnumerable<long> ids, HttpClient? client = null, CancellationToken cancel = default)
    {
        var http = client ?? Shared;
        var wanted = ids.Where(id => id > 0).Distinct().ToList();
        var names = new List<Named>();
        var nameless = new List<long>();
        if (wanted.Count == 0) return new Answer(names, nameless);

        var lists = new Queue<List<long>>();
        for (var at = 0; at < wanted.Count; at += AtOnce)
            lists.Enqueue(wanted.GetRange(at, Math.Min(AtOnce, wanted.Count - at)));

        var asked = 0;
        while (lists.Count > 0 && asked < MostRequests)
        {
            var list = lists.Dequeue();
            asked++;
            using var answer = await http.PostAsJsonAsync(Address, list, cancel).ConfigureAwait(false);
            if (answer.IsSuccessStatusCode)
            {
                var given = new HashSet<long>();
                foreach (var one in await answer.Content.ReadFromJsonAsync<List<Named>>(cancellationToken: cancel).ConfigureAwait(false) ?? new())
                    if (one.Name is { Length: > 0 } && given.Add(one.Id)) names.Add(one);
                nameless.AddRange(list.Where(id => !given.Contains(id)));
                continue;
            }
            if (answer.StatusCode != HttpStatusCode.NotFound)
                throw new HttpRequestException($"ESI answered {(int)answer.StatusCode}", null, answer.StatusCode);

            if (list.Count == 1) { nameless.Add(list[0]); continue; }
            lists.Enqueue(list.GetRange(0, list.Count / 2));
            lists.Enqueue(list.GetRange(list.Count / 2, list.Count - list.Count / 2));
        }

        DevLog.Note("kills", $"names: {names.Count} of {wanted.Count} in {asked} request(s)" +
                             (nameless.Count > 0 ? $", {nameless.Count} unknown to CCP" : "") + (lists.Count > 0 ? ", stopped at the limit of requests" : ""));
        return new Answer(names, nameless);
    }
}
