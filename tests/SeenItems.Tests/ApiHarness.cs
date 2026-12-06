using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using SeenItems.Api.Json;
using TheLastGate.Items.Seen;

namespace SeenItems.Tests;

/// <summary>Runs the API against the test Postgres and builds upload requests.</summary>
public sealed class ApiHarness(PostgresFixture postgres) : IDisposable
{
    private readonly List<WebApplicationFactory<Program>> factories = [];

    public void Dispose()
    {
        foreach (var factory in factories) factory.Dispose();
    }

    public HttpClient CreateClient(
        string? environment = null,
        Action<IServiceCollection>? configure = null,
        params (string Key, string Value)[] settings)
    {
        var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Catalogue", postgres.ConnectionString);
            if (environment is not null) builder.UseEnvironment(environment);
            if (configure is not null) builder.ConfigureServices(configure);
            foreach (var (key, value) in settings) builder.UseSetting(key, value);
        });
        factories.Add(factory);
        return factory.CreateClient();
    }

    public static JsonNode ToNode(SeenItem item) => JsonSerializer.SerializeToNode(item, SeenJson.Options)!;

    public static string Envelope(params SeenItem[] items) => Envelope(items.Select(ToNode).ToArray());

    public static string Envelope(params JsonNode[] items) =>
        new JsonObject
            { ["version"] = 1, ["data"] = new JsonObject { ["items"] = new JsonArray(items) } }.ToJsonString();

    public static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");
}
