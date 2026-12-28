using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace OctoPreview.ClientSettings;

/// <summary>
/// Pilots' names from CCP's public API (ESI), for the ones the logs never
/// named: a settings file says only a number, and a pilot who never wrote a
/// log in the folder the tool reads stays "ID 90000012" on the transfer page.
///
/// Asked only when the player presses "learn the names", only for the pilots
/// without one, and kept for good in the config like every name the logs give
/// - so it is asked once. Nothing is sent but those character ids, which CCP
/// already knows; no login, no token. The second place the tool goes on the
/// network, beside the pictures (Clients/EveImages), and as narrow.
///
/// All of them in one request (/universe/names/); that answers 404 for the
/// whole list when one id is not a character any more, and then they are asked
/// one by one (/characters/{id}/), and the ones that fail are left unnamed.
/// </summary>
public static class EsiNames
{
    private const string Base = "https://esi.evetech.net/latest/";

    private sealed record Named(
        [property: JsonPropertyName("id")] long Id,
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("category")] string Category);

    private sealed record Character([property: JsonPropertyName("name")] string Name);

    private static readonly HttpClient Http = MakeClient();

    private static HttpClient MakeClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd(Branding.UserAgent);
        return http;
    }

    /// <summary>The names CCP gives for these ids - only those it knows as characters.</summary>
    /// <param name="client">For a test; the shared client otherwise.</param>
    public static async Task<Dictionary<long, string>> Fetch(IEnumerable<long> ids, HttpClient? client = null, CancellationToken cancel = default)
    {
        var http = client ?? Http;
        var wanted = ids.Where(id => id > 0).Distinct().ToList();
        var names = new Dictionary<long, string>();
        if (wanted.Count == 0) return names;

        Diagnostics.DevLog.Note("esi", $"asking names for {wanted.Count} pilot(s)");
        try
        {
            using var answer = await http.PostAsJsonAsync(Base + "universe/names/?datasource=tranquility", wanted, cancel);
            if (answer.IsSuccessStatusCode)
            {
                foreach (var one in await answer.Content.ReadFromJsonAsync<List<Named>>(cancellationToken: cancel) ?? new())
                    if (one.Category == "character" && one.Name.Length > 0) names[one.Id] = one.Name;
                Diagnostics.DevLog.Note("esi", $"named {names.Count} of {wanted.Count}");
                return names;
            }
            // One by one only for "not found" - one unknown id fails the whole
            // list. Anything else is the server's trouble, and asking it twenty
            // more times is twenty more failures against its error limit.
            if (answer.StatusCode != System.Net.HttpStatusCode.NotFound)
                throw new HttpRequestException($"ESI answered {(int)answer.StatusCode}", null, answer.StatusCode);
            Diagnostics.DevLog.Note("esi", "names in one go: 404, asking one by one");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            Diagnostics.DevLog.Note("esi", $"names in one go failed: {ex.Message}");
            // No network, a timeout, a server in trouble: said, not tried twenty more times.
            if (ex is not System.Text.Json.JsonException) throw;
        }

        foreach (var id in wanted)
        {
            try
            {
                var one = await http.GetFromJsonAsync<Character>(Base + $"characters/{id}/?datasource=tranquility", cancel);
                if (one?.Name is { Length: > 0 } name) names[id] = name;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                if (cancel.IsCancellationRequested) throw;
                Diagnostics.DevLog.Note("esi", $"no name for {id}: {ex.Message}");
            }
        }
        Diagnostics.DevLog.Note("esi", $"named {names.Count} of {wanted.Count}, one by one");
        return names;
    }
}
