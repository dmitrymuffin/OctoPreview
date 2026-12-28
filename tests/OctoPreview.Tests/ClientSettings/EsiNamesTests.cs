using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using OctoPreview.ClientSettings;
using Xunit;

namespace OctoPreview.Tests.ClientSettings;

/// <summary>
/// Names from CCP's API, against a server that answers as ESI does - no
/// network: all of them in one request, and one by one when that request is
/// refused for the whole list.
/// </summary>
public sealed class EsiNamesTests
{
    /// <summary>Answers by path, and remembers what it was asked.</summary>
    private sealed class FakeEsi : HttpMessageHandler
    {
        public Func<HttpRequestMessage, (HttpStatusCode, string)> Answer { get; init; } = _ => (HttpStatusCode.NotFound, "");
        public List<string> Asked { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Asked.Add(request.Method + " " + request.RequestUri!.AbsolutePath);
            var (status, body) = Answer(request);
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    [Fact]
    public async Task AllOfThemInOneRequestAndOnlyCharacters()
    {
        var esi = new FakeEsi
        {
            Answer = _ => (HttpStatusCode.OK,
                "[{\"category\":\"character\",\"id\":90000012,\"name\":\"Fake Pilot 12\"}," +
                "{\"category\":\"corporation\",\"id\":98000001,\"name\":\"Some Corp\"}]"),
        };

        var names = await EsiNames.Fetch(new[] { 90000012L, 98000001L, 90000012L }, new HttpClient(esi));

        Assert.Equal("Fake Pilot 12", names[90000012]);
        Assert.False(names.ContainsKey(98000001));                  // not a pilot: not a name for one
        Assert.Equal(new[] { "POST /latest/universe/names/" }, esi.Asked);
    }

    [Fact]
    public async Task OneByOneWhenTheWholeListIsRefused()
    {
        var esi = new FakeEsi
        {
            Answer = request => request.RequestUri!.AbsolutePath switch
            {
                "/latest/universe/names/"       => (HttpStatusCode.NotFound, "{\"error\":\"Ensure all IDs are valid before resolving\"}"),
                "/latest/characters/90000012/" => (HttpStatusCode.OK, "{\"name\":\"Fake Pilot 12\",\"corporation_id\":1}"),
                _                                => (HttpStatusCode.NotFound, "{\"error\":\"Character not found\"}"),
            },
        };

        var names = await EsiNames.Fetch(new[] { 90000012L, 1L }, new HttpClient(esi));

        Assert.Single(names);
        Assert.Equal("Fake Pilot 12", names[90000012]);
        Assert.Equal(3, esi.Asked.Count);                            // the list, then each id
    }

    [Fact]
    public async Task NothingAskedForNobody()
    {
        var esi = new FakeEsi();
        Assert.Empty(await EsiNames.Fetch(Array.Empty<long>(), new HttpClient(esi)));
        Assert.Empty(esi.Asked);
    }
}
