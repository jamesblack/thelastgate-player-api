using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using SeenItems.Api.Catalogue;
using SeenItems.Api.Upload;
using TheLastGate.Items.Seen;

namespace SeenItems.Tests;

[Collection("Postgres")]
public sealed class UploadEndpointTests(PostgresFixture postgres) : IAsyncLifetime
{
    private const string Server = "tlg.abyss.codes_5555";
    private const string Url = $"/v1/servers/{Server}/seen-items";

    private readonly ApiHarness api = new(postgres);

    public async Task InitializeAsync() => await postgres.ResetAsync();

    public Task DisposeAsync()
    {
        api.Dispose();
        return Task.CompletedTask;
    }

    private HttpClient CreateClient(
        string? environment = null,
        Action<IServiceCollection>? configure = null,
        params (string Key, string Value)[] settings) => api.CreateClient(environment, configure, settings);

    private static JsonNode ToNode(SeenItem item) => ApiHarness.ToNode(item);

    private static string Envelope(params SeenItem[] items) => ApiHarness.Envelope(items);

    private static string Envelope(params JsonNode[] items) => ApiHarness.Envelope(items);

    private static StringContent Json(string json) => ApiHarness.Json(json);

    [Fact]
    public async Task Valid_upload_is_accepted_and_stored()
    {
        var response = await CreateClient()
            .PostAsync(Url, Json(Envelope(Samples.PickAxe(), Samples.Ramsay(), Samples.TestSword())));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        var body = await response.Content.ReadFromJsonAsync<JsonNode>();
        Assert.Equal(3, (int)body!["accepted"]!);
        Assert.Empty(body["rejected"]!.AsArray());
        Assert.True(DateTimeOffset.TryParse((string)body["receivedAt"]!, out var received));
        Assert.Equal(TimeSpan.Zero, received.Offset);
        Assert.Equal(3, await StoredCountAsync());
    }

    [Fact]
    public async Task Key_mismatch_rejects_only_that_record()
    {
        var bad = Samples.TestSword() with { Name = "Other Sword" };

        var response = await CreateClient().PostAsync(Url, Json(Envelope(Samples.PickAxe(), bad, Samples.Ramsay())));

        var body = await response.Content.ReadFromJsonAsync<JsonNode>();
        Assert.Equal(2, (int)body!["accepted"]!);
        var rejection = Assert.Single(body["rejected"]!.AsArray());
        Assert.Equal(bad.Key, (string)rejection!["key"]!);
        Assert.Equal("key mismatch", (string)rejection["reason"]!);
        Assert.Equal(2, await StoredCountAsync());
        Assert.Equal(0, await StoredCountAsync(bad.Key));
    }

    [Fact]
    public async Task Wrong_json_type_rejects_only_that_record()
    {
        var broken = ToNode(Samples.TestSword());
        broken["stats"]![0]!["passive"] = "x";

        var response = await CreateClient()
            .PostAsync(Url, Json(Envelope(ToNode(Samples.PickAxe()), broken, ToNode(Samples.Ramsay()))));

        var body = await response.Content.ReadFromJsonAsync<JsonNode>();
        Assert.Equal(2, (int)body!["accepted"]!);
        var rejection = Assert.Single(body["rejected"]!.AsArray());
        Assert.Equal(Samples.TestSword().Key, (string)rejection!["key"]!);
        Assert.Equal("malformed", (string)rejection["reason"]!);
        Assert.Equal(2, await StoredCountAsync());
    }

    [Fact]
    public async Task Null_and_non_object_elements_are_malformed_with_null_key()
    {
        var json = """{"version":1,"data":{"items":[null,5,"x",[],""" + ToNode(Samples.PickAxe()).ToJsonString()
            + "]}}";

        var response = await CreateClient().PostAsync(Url, Json(json));

        var body = await response.Content.ReadFromJsonAsync<JsonNode>();
        Assert.Equal(1, (int)body!["accepted"]!);
        var rejected = body["rejected"]!.AsArray();
        Assert.Equal(4, rejected.Count);
        Assert.All(
            rejected,
            r =>
            {
                Assert.Null(r!["key"]);
                Assert.Equal("malformed", (string)r["reason"]!);
            });
    }

    [Theory]
    [InlineData("name", true)]
    [InlineData("key", false)]
    public async Task Lone_surrogate_rejects_only_that_record(string field, bool keyEchoed)
    {
        var broken = ToNode(Samples.PickAxe());
        broken[field] = "LONE-SURROGATE";
        var json = Envelope(ToNode(Samples.Ramsay()), broken).Replace("LONE-SURROGATE", "\\uD800");

        var response = await CreateClient().PostAsync(Url, Json(json));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonNode>();
        Assert.Equal(1, (int)body!["accepted"]!);
        var rejection = Assert.Single(body["rejected"]!.AsArray());
        Assert.Equal(keyEchoed ? Samples.PickAxe().Key : null, (string?)rejection!["key"]);
        Assert.Equal("malformed", (string)rejection["reason"]!);
        Assert.Equal(1, await StoredCountAsync());
    }

    [Theory]
    [InlineData("""{"version":2,"data":{"items":[]}}""")]
    [InlineData("""{"version":1,"data":{}}""")]
    [InlineData("""{"version":1}""")]
    [InlineData("""not json""")]
    public async Task Malformed_envelope_is_400(string body)
    {
        var response = await CreateClient().PostAsync(Url, Json(body));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, await StoredCountAsync());
    }

    [Fact]
    public async Task Unknown_server_is_404_and_stores_nothing()
    {
        var response =
            await CreateClient().PostAsync("/v1/servers/nope_1/seen-items", Json(Envelope(Samples.PickAxe())));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(0, await StoredCountAsync());
    }

    [Fact]
    public async Task Body_over_5_MiB_after_decompression_is_413()
    {
        var json = "{\"version\":1,\"data\":{\"items\":[]},\"pad\":\"" + new string('a', 6 * 1024 * 1024) + "\"}";

        var response = await CreateClient().PostAsync(Url, Gzip(json));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Fact]
    public async Task More_than_20000_records_is_413()
    {
        var json = """{"version":1,"data":{"items":[""" + string.Join(',', Enumerable.Repeat("{}", 20_001)) + "]}}";

        var response = await CreateClient().PostAsync(Url, Json(json));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Fact]
    public async Task Gzip_body_is_accepted()
    {
        var response = await CreateClient().PostAsync(Url, Gzip(Envelope(Samples.PickAxe(), Samples.Ramsay())));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonNode>();
        Assert.Equal(2, (int)body!["accepted"]!);
        Assert.Equal(2, await StoredCountAsync());
    }

    [Fact]
    public async Task Upload_over_the_rate_limit_is_429()
    {
        var client = CreateClient(settings: ("RateLimit:PermitLimit", "2"));
        var body = Envelope(Samples.PickAxe());

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync(Url, Json(body))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync(Url, Json(body))).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PostAsync(Url, Json(body))).StatusCode);
    }

    [Fact]
    public async Task Plain_body_over_5_MiB_is_413_from_the_reader()
    {
        await using var body = new MemoryStream(
            Encoding.UTF8.GetBytes(
                "{\"version\":1,\"data\":{\"items\":[]},\"pad\":\"" + new string('a', 6 * 1024 * 1024) + "\"}"));

        var e = await Assert.ThrowsAsync<UploadException>(() => UploadReader.ReadAsync(body, CancellationToken.None));

        Assert.Equal(413, e.StatusCode);
    }

    [Fact]
    public async Task Kestrel_body_limit_error_is_413_json()
    {
        var client = CreateClient(
            configure: services => services.AddTransient<IStartupFilter, ThrowingBodyFilter>());

        var response = await client.PostAsync(Url, Json(Envelope(Samples.PickAxe())));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Database_failure_is_a_bare_500_even_in_Development()
    {
        var client = CreateClient(
            "Development",
            services => services.AddSingleton(
                new CatalogueWriter(
                    NpgsqlDataSource.Create("Host=127.0.0.1;Port=1;Timeout=1;Username=x;Password=x;Database=x"))));

        var response = await client.PostAsync(Url, Json(Envelope(Samples.PickAxe())));

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync();
        Assert.Equal("""{"error":"internal error"}""", text);
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
    }

    [Fact]
    public async Task Rejected_key_is_echoed_only_when_it_looks_like_a_key()
    {
        var html = Samples.TestSword() with { Key = "<b>not a key</b>" };
        var upper = Samples.TestSword() with { Key = Samples.TestSword().Key.ToUpperInvariant() };
        var newline = Samples.TestSword() with { Key = Samples.TestSword().Key + "\n" };
        var mismatch = Samples.TestSword() with { Name = "Other Sword" };

        var response = await CreateClient().PostAsync(Url, Json(Envelope(html, upper, newline, mismatch)));

        var body = await response.Content.ReadFromJsonAsync<JsonNode>();
        Assert.Equal(
            [null, null, null, mismatch.Key],
            body!["rejected"]!.AsArray().Select(rejection => (string?)rejection!["key"]));
    }

    [Fact]
    public void Startup_without_a_connection_string_names_the_setting()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.UseEnvironment("Production"));

        var e = Record.Exception(() => factory.CreateClient());

        Assert.Contains("ConnectionStrings__Catalogue", e?.ToString());
    }

    private async Task<long> StoredCountAsync(string? key = null)
    {
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM items WHERE @key::text IS NULL OR key = @key",
            connection);
        command.Parameters.AddWithValue("key", (object?)key ?? DBNull.Value);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private static ByteArrayContent Gzip(string json)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Fastest))
        {
            gzip.Write(Encoding.UTF8.GetBytes(json));
        }

        var content = new ByteArrayContent(output.ToArray());
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        content.Headers.ContentEncoding.Add("gzip");
        return content;
    }

    private sealed class ThrowingBodyFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                context.Request.Body = new ThrowingStream();
                return nextMiddleware();
            });
            next(app);
        };
    }

    private sealed class ThrowingStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) =>
            throw new BadHttpRequestException("too large", StatusCodes.Status413PayloadTooLarge);

        public override int Read(byte[] buffer, int offset, int count) =>
            throw new BadHttpRequestException("too large", StatusCodes.Status413PayloadTooLarge);

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
