using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace OctoPreview.Tests.Killmails;

/// <summary>
/// zKillboard and CCP's API, answering from the test instead of the network:
/// what was asked is kept, in order, so a test can say "not one request".
/// </summary>
public sealed class FakeWeb : HttpMessageHandler
{
    public Func<HttpRequestMessage, (HttpStatusCode Status, string Body)> Answer { get; set; } = _ => (HttpStatusCode.NotFound, "");

    /// <summary>What the answers say about how long they stay the same.</summary>
    public DateTimeOffset? Expires { get; set; }

    public List<string> Asked { get; } = new();
    public List<string> Bodies { get; } = new();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        Asked.Add(request.Method + " " + request.RequestUri!.Host + request.RequestUri.AbsolutePath);
        Bodies.Add(request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancel));
        var (status, body) = Answer(request);
        var answer = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        if (Expires is { } until) answer.Content.Headers.Expires = until;
        return answer;
    }

    // ---- a killmail the way zKillboard writes one ------------------------------------

    /// <summary>One killmail of zKillboard's list: ESI's fields and the zkb block after them.</summary>
    public static string Kill(long id, DateTime time, long victim, long victimShip, double value = 1_000_000_000,
                              long system = 31000001, params (long Pilot, long Ship, long Damage, bool Final)[] attackers) =>
        "{\"attackers\":[" + string.Join(",", attackers.Select(a =>
            "{" + (a.Pilot > 0 ? $"\"character_id\":{a.Pilot},\"corporation_id\":98000002," : "") +
            $"\"damage_done\":{a.Damage},\"final_blow\":{(a.Final ? "true" : "false")},\"ship_type_id\":{a.Ship},\"weapon_type_id\":3001}}")) +
        $"],\"killmail_id\":{id},\"killmail_time\":\"{time:yyyy-MM-ddTHH:mm:ssZ}\",\"solar_system_id\":{system}," +
        "\"victim\":{" + (victim > 0 ? $"\"character_id\":{victim},\"corporation_id\":98000001," : "") +
        $"\"damage_taken\":{attackers.Sum(a => a.Damage)},\"items\":[{{\"flag\":5,\"item_type_id\":241,\"quantity_destroyed\":2}}],\"ship_type_id\":{victimShip}}}," +
        $"\"zkb\":{{\"hash\":\"abc\",\"totalValue\":{value.ToString(System.Globalization.CultureInfo.InvariantCulture)},\"npc\":false,\"solo\":false,\"a_new_field\":1}}}}";

    public static string List(params string[] kills) => "[" + string.Join(",", kills) + "]";

    /// <summary>CCP's names for numbers: "id:category:name".</summary>
    public static string Names(params string[] named) => "[" + string.Join(",", named.Select(n =>
    {
        var parts = n.Split(':', 3);
        return $"{{\"category\":\"{parts[1]}\",\"id\":{parts[0]},\"name\":\"{parts[2]}\"}}";
    })) + "]";
}
