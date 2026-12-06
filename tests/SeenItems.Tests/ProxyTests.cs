using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using SeenItems.Api.Upload;

namespace SeenItems.Tests;

[Collection("Postgres")]
public sealed class ProxyTests(PostgresFixture postgres) : IDisposable
{
    private readonly ApiHarness api = new(postgres);

    public void Dispose() => api.Dispose();

    [Theory]
    [InlineData("203.0.113.5", "203.0.113.5")]
    [InlineData("::ffff:203.0.113.5", "203.0.113.5")]
    [InlineData("2001:db8:1:2:aaaa::1", "2001:db8:1:2::")]
    [InlineData("2001:db8:1:2:bbbb:cccc:dddd:eeee", "2001:db8:1:2::")]
    public void Clients_are_keyed_by_address_and_ipv6_by_slash_64(string address, string key) =>
        Assert.Equal(IPAddress.Parse(key), ClientKey.For(IPAddress.Parse(address)));

    [Fact]
    public void A_missing_address_shares_one_key() => Assert.Equal(IPAddress.None, ClientKey.For(null));

    [Fact]
    public async Task Behind_the_proxy_each_forwarded_client_has_its_own_limit()
    {
        await postgres.ResetAsync();
        var client = ClientFrom("127.0.0.1");

        Assert.Equal(HttpStatusCode.OK, await Upload(client, "203.0.113.1"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await Upload(client, "203.0.113.1"));
        Assert.Equal(HttpStatusCode.OK, await Upload(client, "203.0.113.2"));
    }

    [Fact]
    public async Task Forwarded_headers_from_an_unknown_peer_are_ignored()
    {
        await postgres.ResetAsync();
        var client = ClientFrom("198.51.100.7");

        Assert.Equal(HttpStatusCode.OK, await Upload(client, "203.0.113.1"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await Upload(client, "203.0.113.2"));
    }

    [Fact]
    public async Task A_configured_proxy_address_is_trusted()
    {
        await postgres.ResetAsync();
        var client = ClientFrom("172.20.0.5", ("Proxy:KnownProxies:0", "172.20.0.5"));

        Assert.Equal(HttpStatusCode.OK, await Upload(client, "203.0.113.1"));
        Assert.Equal(HttpStatusCode.OK, await Upload(client, "203.0.113.2"));
    }

    [Fact]
    public async Task A_configured_proxy_network_is_trusted()
    {
        await postgres.ResetAsync();
        var client = ClientFrom("10.0.1.7", ("Proxy:KnownNetworks:0", "10.0.0.0/8"));

        Assert.Equal(HttpStatusCode.OK, await Upload(client, "203.0.113.1"));
        Assert.Equal(HttpStatusCode.OK, await Upload(client, "203.0.113.2"));
    }

    [Fact]
    public async Task A_configured_client_header_names_the_client()
    {
        await postgres.ResetAsync();
        var client = ClientFrom(
            "10.0.1.7",
            ("Proxy:KnownNetworks:0", "10.0.0.0/8"),
            ("Proxy:ClientHeader", "X-Client-IP"));

        // Traefik has replaced X-Forwarded-For with Caddy's address; Caddy's own header carries the player.
        Assert.Equal(HttpStatusCode.OK, await Upload(client, "172.18.0.1", ("X-Client-IP", "203.0.113.1")));
        Assert.Equal(HttpStatusCode.OK, await Upload(client, "172.18.0.1", ("X-Client-IP", "203.0.113.2")));
        Assert.Equal(
            HttpStatusCode.TooManyRequests,
            await Upload(client, "172.18.0.1", ("X-Client-IP", "203.0.113.1")));
    }

    private HttpClient ClientFrom(string peer, params (string Key, string Value)[] settings) =>
        api.CreateClient(
            configure: services => services.AddSingleton<IStartupFilter>(new PeerAddress(IPAddress.Parse(peer))),
            settings: [("RateLimit:PermitLimit", "1"), .. settings]);

    private static async Task<HttpStatusCode> Upload(
        HttpClient client,
        string forwardedFor,
        params (string Name, string Value)[] headers)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/servers/tlg.abyss.codes_5555/seen-items")
        {
            Content = ApiHarness.Json(ApiHarness.Envelope(Samples.PickAxe())),
        };
        request.Headers.Add("X-Forwarded-For", forwardedFor);
        foreach (var (name, value) in headers) request.Headers.Add(name, value);
        return (await client.SendAsync(request)).StatusCode;
    }

    // The test server has no socket, so this stands in for the peer that connected: Caddy, or a stranger.
    private sealed class PeerAddress(IPAddress peer) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                context.Connection.RemoteIpAddress = peer;
                return nextMiddleware();
            });
            next(app);
        };
    }
}
