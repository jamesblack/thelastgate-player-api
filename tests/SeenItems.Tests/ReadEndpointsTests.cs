using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using SeenItems.Api.Catalogue;
using SeenItems.Api.Json;
using TheLastGate.Items.Seen;

namespace SeenItems.Tests;

[Collection("Postgres")]
public sealed class ReadEndpointsTests(PostgresFixture postgres) : IAsyncLifetime
{
    private const string Server = "tlg.abyss.codes_5555";
    private const string Base = $"/v1/servers/{Server}/items";

    private readonly ApiHarness api = new(postgres);

    public async Task InitializeAsync() => await postgres.ResetAsync();

    public Task DisposeAsync()
    {
        api.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Uploaded_item_reads_back_by_key_with_times_truncated_to_microseconds()
    {
        var client = await UploadedAsync(Samples.PickAxe());
        var sent = Samples.PickAxe();

        var response = await client.GetAsync($"{Base}/{sent.Key}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        var got = (await response.Content.ReadFromJsonAsync<SeenItem>(SeenJson.Options))!;
        Assert.Equal(sent.Key, got.Key);
        Assert.Equal(sent.Name, got.Name);
        Assert.Equal(sent.StatsKnown, got.StatsKnown);
        Assert.Equal(sent.Description, got.Description);
        Assert.Equal(sent.Stats, got.Stats);
        Assert.Equal(sent.Effects, got.Effects);
        Assert.Equal(sent.OtherLines, got.OtherLines);
        Assert.Equal(sent.CanBe, got.CanBe);
        Assert.Equal(sent.Blessings, got.Blessings);
        Assert.Equal(Truncated(sent.FirstSeen), got.FirstSeen);
        Assert.Equal(Truncated(sent.LastSeen), got.LastSeen);
        Assert.Equal(TimeSpan.Zero, got.LastSeen.Offset);
        Assert.Equal(sent.Sprite, got.Sprite);
        Assert.Equal(sent.Prefix, got.Prefix);
        Assert.Equal(sent.BaseName, got.BaseName);
        Assert.Equal(sent.Suffix, got.Suffix);
    }

    [Fact]
    public async Task Served_json_has_no_internal_columns()
    {
        var client = await UploadedAsync(Samples.PickAxe());

        var text = await client.GetStringAsync($"{Base}/{Samples.PickAxe().Key}");

        Assert.DoesNotContain("spriteSeen", text);
        Assert.DoesNotContain("Order", text);
    }

    [Fact]
    public async Task By_name_gives_versions_newest_first_each_with_the_names_blessings()
    {
        var older = Samples.With(
            Samples.TestSword(),
            description: "Older.",
            lastSeen: DateTimeOffset.Parse("2026-12-06T01:00:00Z"));
        var newer = Samples.With(
            Samples.TestSword(),
            description: "Newer.",
            lastSeen: DateTimeOffset.Parse("2026-12-06T02:00:00Z"));
        var placeholder = Samples.With(Samples.Ramsay(), "Test Sword", blessings: ["Gorn", "Skua"]);
        var client = await UploadedAsync(older, newer, placeholder);

        var response = await client.GetAsync($"{Base}/by-name/Test%20Sword");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var row = (await response.Content.ReadFromJsonAsync<ItemRowDto>(SeenJson.Options))!;
        Assert.Equal("Test Sword", row.Name);
        Assert.False(row.MoreVersions);
        Assert.Equal([newer.Key, older.Key], row.Versions.Select(v => v.Key));
        Assert.All(row.Versions, v => Assert.Equal(["Gorn", "Skua"], v.Blessings));
    }

    [Fact]
    public async Task Row_json_has_name_versions_and_more_versions()
    {
        var client = await UploadedAsync(Samples.PickAxe());

        var node = await client.GetFromJsonAsync<JsonElement>($"{Base}/by-name/Pick-Axe");

        Assert.Equal(
            ["name", "versions", "moreVersions"],
            node.EnumerateObject().Select(p => p.Name));
    }

    [Fact]
    public async Task By_name_matches_case_sensitively()
    {
        var client = await UploadedAsync(Samples.PickAxe());

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Base}/by-name/pick-axe")).StatusCode);
    }

    [Fact]
    public async Task Fifty_one_versions_give_fifty_and_more_versions()
    {
        var versions = Enumerable.Range(0, 51)
            .Select(i => Samples.With(Samples.TestSword(), description: $"Version {i}"))
            .ToArray();
        var client = await UploadedAsync(versions);

        var row = (await client.GetFromJsonAsync<ItemRowDto>($"{Base}/by-name/Test%20Sword", SeenJson.Options))!;

        Assert.Equal(50, row.Versions.Count);
        Assert.True(row.MoreVersions);
    }

    [Fact]
    public async Task Placeholder_only_name_reads_back_as_a_row_with_unknown_stats()
    {
        var client = await UploadedAsync(Samples.Ramsay());

        var row = (await client.GetFromJsonAsync<ItemRowDto>($"{Base}/by-name/The%20Ramsay", SeenJson.Options))!;

        Assert.False(row.Versions[0].StatsKnown);
        Assert.Equal(["Osiris"], row.Versions[0].Blessings);
    }

    [Fact]
    public async Task Rows_follow_the_given_names_and_skip_unknown_ones()
    {
        await UploadedAsync(Samples.PickAxe(), Samples.Ramsay(), Samples.TestSword());
        var reader = new CatalogueReader(NpgsqlDataSource.Create(postgres.ConnectionString));

        var rows = await reader.RowsAsync(Server, ["Test Sword", "Nothing", "Pick-Axe", "The Ramsay"]);

        Assert.Equal(["Test Sword", "Pick-Axe", "The Ramsay"], rows.Select(r => r.Name));
    }

    [Theory]
    [InlineData("/v1/servers/nope_1/items/by-name/Pick-Axe")]
    [InlineData($"{Base}/by-name/Nothing")]
    [InlineData($"{Base}/by-name/aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData($"{Base}/0000000000000000000000000000000000000000000000000000000000000000")]
    [InlineData($"{Base}/not-a-key")]
    [InlineData($"{Base}/BC7E31978E28BBDBE47594173F9A2FD2852B351E21D93703F40D2FDFCA5E5566")]
    [InlineData("/v1/servers/nope_1/items/bc7e31978e28bbdbe47594173f9a2fd2852b351e21d93703f40d2fdfca5e5566")]
    public async Task Unknown_server_key_or_name_is_404_with_nosniff(string url)
    {
        var client = await UploadedAsync(Samples.PickAxe());

        var response = await client.GetAsync(url);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
    }

    // The test server's URL decoder throws on %00 in a path, so this one runs on Kestrel, which answers 400 itself
    // before routing. The by-name guard against NUL stays as a second line.
    [Fact]
    public async Task Nul_in_a_name_is_rejected_before_routing()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.UseSetting("ConnectionStrings:Catalogue", postgres.ConnectionString));
        factory.UseKestrel(0);
        factory.StartServer();
        var client = factory.CreateClient();

        var response = await client.GetAsync($"{Base}/by-name/Pick%00Axe");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Health_is_ok_when_the_database_answers()
    {
        var client = api.CreateClient();

        var response = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("""{"status":"ok"}""", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Health_is_unavailable_without_details_when_the_database_is_down()
    {
        var client = api.CreateClient(
            "Development",
            services => services.AddSingleton(
                NpgsqlDataSource.Create("Host=127.0.0.1;Port=1;Timeout=1;Username=x;Password=x;Database=x")));

        var response = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("""{"status":"unavailable"}""", await response.Content.ReadAsStringAsync());
    }

    private async Task<HttpClient> UploadedAsync(params SeenItem[] items)
    {
        var client = api.CreateClient();
        var response = await client.PostAsync(
            $"/v1/servers/{Server}/seen-items",
            ApiHarness.Json(ApiHarness.Envelope(items)));
        response.EnsureSuccessStatusCode();
        return client;
    }

    private static DateTimeOffset Truncated(DateTimeOffset time) =>
        new(time.UtcDateTime.AddTicks(-(time.UtcDateTime.Ticks % 10)), TimeSpan.Zero);
}
