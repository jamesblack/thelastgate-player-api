using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SeenItems.Api.Catalogue;
using SeenItems.Api.Json;
using TheLastGate.Items.Seen;

namespace SeenItems.Tests;

[Collection("Postgres")]
public sealed class SearchParityTests(PostgresFixture postgres) : IAsyncLifetime
{
    private const string Server = "tlg.abyss.codes_5555";
    private const string Base = $"/v1/servers/{Server}/items";
    private const string WeaponValue = "Weapon Value";
    private const string Strength = "Strength";
    private const string Agility = "Agility";
    private const string ArmorValue = "Armor Value";

    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly string[] None = [];
    private static readonly string[] Whetstone = ["CanWhetstone"];
    private static readonly string[] Enchant = ["CanEnchant"];
    private static readonly string[] Soulstone = ["CanSoulstone"];
    private static readonly string[] Both = ["CanSoulstone", "CanEnchant"];

    // About 40 records the merge stores unchanged. Times are ordinals 1..80, each used once.
    private static readonly IReadOnlyList<SeenItem> Catalogue =
    [
        Item("Sword", 3, 40, Whetstone, (WeaponValue, 10), (Strength, 5)),
        Item("Lion's Sword of Strength", 5, 20, Both, (WeaponValue, 14), (Strength, 25)),
        Item("Lion's Sword of Strength", 12, 61, Soulstone, (WeaponValue, 14), (Strength, 8)),
        Item("Sword of Agility", 7, 33, Enchant, (WeaponValue, 12), (Agility, 6)),
        Item("Godly Sword", 9, 77, Both, (WeaponValue, 16), (Strength, 3), (Agility, 4), (Strength, 50)),
        Item("Fortem, Sword", 11, 52, Enchant, (WeaponValue, 18), ("Braveness", 4)),
        Item("Mus Viribus, Sword", 2, 70, Soulstone, (WeaponValue, 10), (Strength, 12)),
        Item("Ursa Bellum, Sword", 14, 45, Both, (WeaponValue, 20), (Agility, 9), (Strength, 9)),
        Item("Axe", 4, 30, Whetstone, (WeaponValue, 12)),
        Item("Bear's Axe of Battle", 16, 58, Enchant, (WeaponValue, 15), (Strength, 10)),
        Item("Owl's Axe of Wizardry", 18, 26, None, (WeaponValue, 11), ("Intuition", 7)),
        Item("Dagger", 1, 22, None, (WeaponValue, 6)),
        Item("Dagger", 6, 48, Enchant, (WeaponValue, 7), (Agility, 2)),
        Item("Dagger", 19, 66, Soulstone, (WeaponValue, 8), (Agility, 3)),
        Item("Angelic Dagger of Vigor", 21, 36, Both, (WeaponValue, 9), (Agility, 11)),
        Item("dragon scale", 23, 72, Soulstone, (ArmorValue, 20)),
        Item("Helmet", 8, 28, None, (ArmorValue, 5)),
        Item("Leather Boots", 25, 54, Enchant, (ArmorValue, 3), (Agility, 1)),
        Item("Kite Shield", 10, 24, None, (ArmorValue, 8)),
        Item("Kite Shield", 27, 63, Both, (ArmorValue, 9), (Strength, 10)),
        Item("Golden Ring", 13, 42, Enchant, (Strength, 4), (Agility, 4)),
        Item("Amulet of Spirits", 15, 57, Soulstone, ("Mana", 30)),
        Item("Cape", 17, 38, None, (ArmorValue, 2)),
        Item("Staff of the Adept", 29, 68, Enchant, (WeaponValue, 5), ("Mana", 20)),
        Item("Staff", 31, 46, None, (WeaponValue, 4)),
        Item("Iron Spear", 32, 74, Whetstone, (WeaponValue, 13), (Strength, 7)),
        Item("Wooden Club", 34, 50, None, (WeaponValue, 3)),
        Item("Short Bow", 35, 60, Soulstone, (WeaponValue, 9)),
        Item("Silver Necklace", 37, 44, Both, (Agility, 5)),
        Item("Torch", 39, 41, None, ("Glow", 5)),
        Item("Belt of Strength", 43, 76, Enchant, (ArmorValue, 1), (Strength, 6)),
        Item("Gloves", 47, 78, Soulstone, (ArmorValue, 3), (Agility, 7)),
        Item("Gloves", 49, 51, None, (ArmorValue, 2)),
        Item("Rabbit's Cape", 53, 55, Enchant, (ArmorValue, 4), (Agility, 8)),
        Item("Lepus Null, Cape", 56, 59, Both, (ArmorValue, 6), (Agility, 8)),
        Item("Lantern", 62, 64, None, ("Glow", 8)),
        Placeholder("The Ramsay", "Osiris", 65, 67),
        Placeholder("Mysterious Orb", "Gorn", 69, 71),
        Item("Ring of Power", 73, 75, Whetstone, (Strength, 15)),
        Item("Zweihander", 79, 80, None, (WeaponValue, 25), (Strength, 20)),
    ];

    private static readonly Dictionary<string, ParityCase> Cases = new()
    {
        ["name asc"] = new ParityCase("", Filter(), ItemQuery.ByName, false),
        ["name desc"] = new ParityCase("sort=Name&order=desc", Filter(), ItemQuery.ByName, true),
        ["last seen asc"] = new ParityCase("sort=Last%20seen", Filter(), ItemQuery.ByLastSeen, false),
        ["last seen desc"] = new ParityCase("sort=Last%20seen&order=desc", Filter(), ItemQuery.ByLastSeen, true),
        ["first seen asc"] = new ParityCase("sort=First%20seen&order=asc", Filter(), ItemQuery.ByFirstSeen, false),
        ["first seen desc"] = new ParityCase("sort=First%20seen&order=desc", Filter(), ItemQuery.ByFirstSeen, true),
        ["weapon value asc"] = new ParityCase("sort=Weapon%20Value", Filter(), WeaponValue, false),
        ["weapon value desc"] = new ParityCase("sort=Weapon%20Value&order=desc", Filter(), WeaponValue, true),
        ["strength asc"] = new ParityCase("sort=Strength", Filter(), Strength, false),
        ["strength desc"] = new ParityCase("sort=Strength&order=desc", Filter(), Strength, true),
        ["text"] = new ParityCase("q=SWORD", Filter("SWORD"), ItemQuery.ByName, false),
        ["text trimmed"] = new ParityCase(
            "q=%20axe%20&sort=Last%20seen&order=desc",
            Filter(" axe "),
            ItemQuery.ByLastSeen,
            true),
        ["stat min"] = new ParityCase(
            "stat=Strength:10",
            Filter(stats: new StatFilter(Strength, 10, null)),
            ItemQuery.ByName,
            false),
        ["stat max"] = new ParityCase(
            "stat=Weapon%20Value::12&sort=Last%20seen&order=desc",
            Filter(stats: new StatFilter(WeaponValue, null, 12)),
            ItemQuery.ByLastSeen,
            true),
        ["stat bare, false flags"] = new ParityCase(
            "stat=Agility&enchantable=false&soulstoneable=false&sort=Agility&order=desc",
            Filter(stats: new StatFilter(Agility, null, null)),
            Agility,
            true),
        ["two stats"] = new ParityCase(
            "stat=Strength:1:20&stat=Weapon%20Value:10:&sort=Weapon%20Value&order=desc",
            Filter(stats: [new StatFilter(Strength, 1, 20), new StatFilter(WeaponValue, 10, null)]),
            WeaponValue,
            true),
        ["enchantable"] = new ParityCase("enchantable=true", Filter(enchantable: true), ItemQuery.ByName, false),
        ["soulstoneable"] = new ParityCase(
            "soulstoneable=true&sort=First%20seen&order=desc",
            Filter(soulstoneable: true),
            ItemQuery.ByFirstSeen,
            true),
        ["combination"] = new ParityCase(
            "q=a&enchantable=true&soulstoneable=true&stat=Agility:4&sort=Agility",
            Filter("a", true, true, new StatFilter(Agility, 4, null)),
            Agility,
            false),
    };

    private readonly ApiHarness api = new(postgres);

    public static TheoryData<string> CaseNames => new(Cases.Keys);

    public async Task InitializeAsync() => await postgres.ResetAsync();

    public Task DisposeAsync()
    {
        api.Dispose();
        return Task.CompletedTask;
    }

    [Theory]
    [MemberData(nameof(CaseNames))]
    public async Task Search_matches_ItemQuery(string caseName)
    {
        var parity = Cases[caseName];
        var client = await UploadedAsync(Catalogue);
        var expected = ItemQuery.Run(Catalogue, parity.Filter, parity.Sort, parity.Descending);
        Assert.NotEmpty(expected);

        var page = await SearchAsync(client, Join(parity.Query, "pageSize=200"));

        Assert.Equal(expected.Count, page.Total);
        Assert.Equal(expected.Select(row => row.Item.Name), page.Rows.Select(row => row.Name));
        Assert.Equal(expected.Select(row => row.Item.Key), page.Rows.Select(row => row.Versions[0].Key));
        Assert.Equal(
            expected.Select(row => row.Versions.Select(version => version.Key).ToList()),
            page.Rows.Select(row => row.Versions.Select(version => version.Key).ToList()));
    }

    [Fact]
    public void Catalogue_is_free_of_ties_ItemQuery_would_order_arbitrarily()
    {
        Assert.Equal(Catalogue.Count, Catalogue.Select(item => item.Key).Distinct().Count());
        var times = Catalogue.SelectMany(item => new[] { item.FirstSeen, item.LastSeen }).ToList();
        Assert.Equal(times.Count, times.Distinct().Count());
        Assert.All(times, time => Assert.Equal(0, time.Ticks % 10));

        var names = Catalogue.Select(item => item.Name).Distinct().ToList();
        Assert.Equal(names.Count, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        var nameOrders = Catalogue
            .GroupBy(item => item.Name)
            .Select(group => group.First())
            .Select(item => (item.BaseName!.ToUpperInvariant(), SeenItemNames.SuffixOrder(item.Suffix!),
                SeenItemNames.PrefixOrder(item.Prefix!)))
            .ToList();
        Assert.Equal(nameOrders.Count, nameOrders.Distinct().Count());
        Assert.Contains(Catalogue, item => item.Prefix!.Length > 0 && item.Name.Contains(", "));
    }

    [Fact]
    public void No_stat_name_contains_a_colon() => Assert.DoesNotContain(ItemStatNames.All, name => name.Contains(':'));

    [Fact]
    public async Task Paging_is_stable()
    {
        var client = await UploadedAsync(Catalogue);
        const string query = "sort=Weapon%20Value&order=desc";

        var all = await SearchAsync(client, $"{query}&pageSize=200");
        var first = await SearchAsync(client, $"{query}&page=1&pageSize=10");
        var second = await SearchAsync(client, $"{query}&page=2&pageSize=10");

        Assert.Equal(
            all.Rows.Take(20).Select(row => row.Name),
            first.Rows.Concat(second.Rows).Select(row => row.Name));
        Assert.Equal((2, 10, all.Total), (second.Page, second.PageSize, second.Total));
    }

    [Fact]
    public async Task Page_past_the_end_is_empty_and_still_counts_the_matches()
    {
        var client = await UploadedAsync(Catalogue);
        var names = Catalogue.Select(item => item.Name).Distinct().Count();

        var page = await SearchAsync(client, "page=100");

        Assert.Empty(page.Rows);
        Assert.Equal((100, 100, names), (page.Page, page.PageSize, page.Total));
    }

    [Fact]
    public async Task Response_has_rows_page_page_size_and_total()
    {
        var client = await UploadedAsync(Catalogue);

        var response = await client.GetAsync(Base);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        var node = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(["rows", "page", "pageSize", "total"], node.EnumerateObject().Select(p => p.Name));
    }

    [Theory]
    [InlineData("%", "100% Sword")]
    [InlineData("_", "A_B")]
    [InlineData("%5C", "C\\D")]
    public async Task Text_is_literal(string q, string only)
    {
        var client = await UploadedAsync(
        [
            Item("100% Sword", 1, 2, None, (WeaponValue, 1)),
            Item("A_B", 3, 4, None, (WeaponValue, 1)),
            Item("C\\D", 5, 6, None, (WeaponValue, 1)),
            Item("AxB", 7, 8, None, (WeaponValue, 1)),
            Item("Sword", 9, 10, None, (WeaponValue, 1)),
        ]);

        var page = await SearchAsync(client, $"q={q}");

        Assert.Equal([only], page.Rows.Select(row => row.Name));
    }

    [Fact]
    public async Task Text_of_a_hundred_characters_is_allowed()
    {
        var client = api.CreateClient();

        var response = await client.GetAsync($"{Base}?q={new string('a', 100)}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Sixteen_stat_filters_are_allowed()
    {
        var client = await UploadedAsync(Catalogue);

        var response = await client.GetAsync($"{Base}?{string.Join('&', Enumerable.Repeat("stat=Strength", 16))}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("sort=Zap")]
    [InlineData(
        "q=aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData("sort=name")]
    [InlineData("stat=Strength:x")]
    [InlineData("stat=Strength::x")]
    [InlineData("stat=Strength:1:2:3")]
    [InlineData("stat=Strength:1.5")]
    [InlineData("stat=Zap")]
    [InlineData("stat=strength")]
    [InlineData("stat=")]
    [InlineData("pageSize=201")]
    [InlineData("pageSize=0")]
    [InlineData("pageSize=x")]
    [InlineData("page=0")]
    [InlineData("page=-1")]
    [InlineData("order=up")]
    [InlineData("enchantable=yes")]
    [InlineData("soulstoneable=1")]
    [InlineData("sort=Name&sort=Name")]
    [InlineData("q=a&q=b")]
    [InlineData("q=%00")]
    [InlineData("q=a%00b")]
    [InlineData(
        "stat=Strength&stat=Strength&stat=Strength&stat=Strength&stat=Strength&stat=Strength&stat=Strength"
        + "&stat=Strength&stat=Strength&stat=Strength&stat=Strength&stat=Strength&stat=Strength&stat=Strength"
        + "&stat=Strength&stat=Strength&stat=Strength")]
    public async Task Bad_parameters_are_400_with_an_error(string query)
    {
        var client = api.CreateClient();

        var response = await client.GetAsync($"{Base}?{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        var node = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(["error"], node.EnumerateObject().Select(p => p.Name));
        Assert.NotEmpty(node.GetProperty("error").GetString()!);
    }

    [Fact]
    public async Task Unknown_server_is_404()
    {
        var client = api.CreateClient();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/v1/servers/nope_1/items")).StatusCode);
    }

    private static ItemFilter Filter(
        string text = "",
        bool enchantable = false,
        bool soulstoneable = false,
        params StatFilter[] stats) =>
        new(text, stats, enchantable, soulstoneable);

    private static DateTimeOffset At(int ordinal) => T0.AddMinutes(ordinal).AddTicks(ordinal * 70L);

    private static SeenItem Item(
        string name,
        int first,
        int last,
        string[] canBe,
        params (string Name, int Value)[] stats)
    {
        var item = new SeenItem(
            "",
            name,
            true,
            $"Seen {first} to {last}.",
            stats.Select(stat => new SeenStat(stat.Name, "Plain", stat.Value, 0, null, "")).ToList(),
            [],
            [],
            canBe,
            [],
            At(first),
            At(last)).WithNameParts();
        return item with { Key = SeenItemKey.For(item) };
    }

    private static SeenItem Placeholder(string name, string blessing, int first, int last)
    {
        var item = new SeenItem("", name, false, "", [], [], [], [], [blessing], At(first), At(last)).WithNameParts();
        return item with { Key = SeenItemKey.For(item) };
    }

    private static string Join(string query, string more) => query.Length == 0 ? more : $"{query}&{more}";

    private static async Task<SearchPage> SearchAsync(HttpClient client, string query)
    {
        var response = await client.GetAsync($"{Base}?{query}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<SearchPage>(SeenJson.Options))!;
    }

    private async Task<HttpClient> UploadedAsync(IReadOnlyList<SeenItem> items)
    {
        var client = api.CreateClient();
        var response = await client.PostAsync(
            $"/v1/servers/{Server}/seen-items",
            ApiHarness.Json(ApiHarness.Envelope(items.ToArray())));
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(items.Count, result.GetProperty("accepted").GetInt32());
        return client;
    }

    private sealed record ParityCase(string Query, ItemFilter Filter, string Sort, bool Descending);

    private sealed record SearchPage(IReadOnlyList<ItemRowDto> Rows, int Page, int PageSize, int Total);
}
