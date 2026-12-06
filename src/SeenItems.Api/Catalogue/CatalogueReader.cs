using System.Text.Json;
using Dapper;
using Npgsql;
using SeenItems.Api.Json;
using SeenItems.Api.Search;
using TheLastGate.Items.Seen;

namespace SeenItems.Api.Catalogue;

/// <summary>One name's versions, newest-seen first.</summary>
public sealed record ItemRowDto(string Name, IReadOnlyList<SeenItem> Versions, bool MoreVersions);

/// <summary>Turns stored catalogue rows back into <see cref="SeenItem" /> records and rows.</summary>
public sealed class CatalogueReader(NpgsqlDataSource db)
{
    public const int MaxVersions = 50;

    private const string ItemColumns =
        "server, key, name, stats_known, description, effects::text AS effects, other_lines::text AS other_lines, "
        + "can_be::text AS can_be, first_seen, last_seen, sprite, prefix, base_name, suffix";

    private const string ByKey = "SELECT " + ItemColumns + " FROM items WHERE server = @Server AND key = @Key";

    // 51 = MaxVersions + 1, so a name with more versions than the cap is noticed.
    private const string VersionsOf =
        $"""
         SELECT {ItemColumns}
         FROM (
           SELECT *, row_number() OVER (
             PARTITION BY name ORDER BY stats_known DESC, last_seen DESC, key) AS rank
           FROM items
           WHERE server = @Server AND name = ANY(@Names)
         ) AS ranked
         WHERE rank <= 51
         ORDER BY name, rank
         """;

    private const string StatsOf =
        """
        SELECT key, name, kind, passive, active, required, rank_name
        FROM item_stats
        WHERE server = @Server AND key = ANY(@Keys)
        ORDER BY key, position
        """;

    private const string BlessingsOf =
        "SELECT name, god FROM name_blessings WHERE server = @Server AND name = ANY(@Names)";

    // Mirrors ItemQuery.Run: each name's head is its latest version with stats, and filters and sorting see only the
    // head. A stat's value is the passive of its first line with that name.
    private const string Matching =
        """
        WITH heads AS (
          SELECT DISTINCT ON (name) key, name, can_be, first_seen, last_seen, base_name, prefix_order, suffix_order
          FROM items
          WHERE server = @Server
          ORDER BY name, stats_known DESC, last_seen DESC, key
        ),
        matched AS (
          SELECT heads.*, (
              SELECT s.passive FROM item_stats s
              WHERE s.server = @Server AND s.key = heads.key AND s.name = @SortStat
              ORDER BY s.position LIMIT 1) AS sort_value
          FROM heads
          WHERE (@Text = '' OR strpos(upper(name), upper(@Text)) > 0)
            AND (NOT @Enchantable OR can_be @> '["CanEnchant"]')
            AND (NOT @Soulstoneable OR can_be @> '["CanSoulstone"]')
            AND NOT EXISTS (
              SELECT 1
              FROM unnest(@StatNames, @StatLeasts, @StatMosts) AS f(stat, least_value, most_value)
              WHERE NOT EXISTS (
                SELECT 1
                FROM (
                  SELECT s.passive FROM item_stats s
                  WHERE s.server = @Server AND s.key = heads.key AND s.name = f.stat
                  ORDER BY s.position LIMIT 1) AS v
                WHERE (f.least_value IS NULL OR v.passive >= f.least_value)
                  AND (f.most_value IS NULL OR v.passive <= f.most_value)))
        )
        SELECT (SELECT count(*) FROM matched) AS total,
          ARRAY(SELECT name FROM matched ORDER BY
        """;

    private const string Paged = ", name COLLATE \"C\" LIMIT @Limit OFFSET @Offset) AS names";

    // ItemQuery's CompareNames: base ignoring case, then suffix order, then prefix order.
    private const string NameAscending = "upper(base_name) COLLATE \"C\", suffix_order, prefix_order";

    private const string NameDescending =
        "upper(base_name) COLLATE \"C\" DESC, suffix_order DESC, prefix_order DESC";

    static CatalogueReader() => DefaultTypeMap.MatchNamesWithUnderscores = true;

    /// <summary>One page of the names matching the search, in ItemQuery's order, and how many names match.</summary>
    public async Task<(IReadOnlyList<string> Names, long Total)> SearchAsync(string server, SearchRequest search)
    {
        var filter = search.Filter;
        var bySort = search.SortBy switch
        {
            ItemQuery.ByName => search.Descending ? NameDescending : NameAscending,
            ItemQuery.ByLastSeen => search.Descending ? "last_seen DESC" : "last_seen",
            ItemQuery.ByFirstSeen => search.Descending ? "first_seen DESC" : "first_seen",
            // Items without the stat go last either way, and equal values fall back on the name, never flipped.
            _ => search.Descending
                ? "sort_value IS NULL, sort_value DESC, " + NameAscending
                : "sort_value IS NULL, sort_value, " + NameAscending,
        };
        var isStatSort = search.SortBy is not (ItemQuery.ByName or ItemQuery.ByLastSeen or ItemQuery.ByFirstSeen);

        await using var connection = await db.OpenConnectionAsync();
        var page = await connection.QuerySingleAsync<SearchPage>(
            Matching + " " + bySort + Paged,
            new
            {
                Server = server,
                Text = filter.Text.Trim(),
                filter.Enchantable,
                filter.Soulstoneable,
                StatNames = filter.Stats.Select(stat => stat.Stat).ToArray(),
                StatLeasts = filter.Stats.Select(stat => stat.Least).ToArray(),
                StatMosts = filter.Stats.Select(stat => stat.Most).ToArray(),
                SortStat = isStatSort ? search.SortBy : null,
                Limit = search.PageSize,
                Offset = (long)(search.Page - 1) * search.PageSize,
            });
        return (page.Names, page.Total);
    }

    public async Task<SeenItem?> ByKeyAsync(string server, string key)
    {
        await using var connection = await db.OpenConnectionAsync();
        var row = await connection.QuerySingleOrDefaultAsync<ItemRecord>(ByKey, new { Server = server, Key = key });
        return row is null ? null : (await HydrateAsync(connection, server, [row]))[0];
    }

    public async Task<ItemRowDto?> ByNameAsync(string server, string name) =>
        (await RowsAsync(server, [name])).FirstOrDefault();

    /// <summary>Rows in the order of <paramref name="names" />; names with no items are skipped.</summary>
    public async Task<IReadOnlyList<ItemRowDto>> RowsAsync(string server, IReadOnlyList<string> names)
    {
        var distinct = names.Distinct(StringComparer.Ordinal).ToArray();
        if (distinct.Length == 0)
        {
            return [];
        }

        await using var connection = await db.OpenConnectionAsync();
        var stored = (await connection.QueryAsync<ItemRecord>(VersionsOf, new { Server = server, Names = distinct }))
            .AsList();
        var versionsByName = (await HydrateAsync(connection, server, stored))
            .GroupBy(item => item.Name, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.Ordinal);

        var rows = new List<ItemRowDto>();
        foreach (var name in distinct)
        {
            if (versionsByName.TryGetValue(name, out var versions))
            {
                rows.Add(new ItemRowDto(name, versions.Take(MaxVersions).ToList(), versions.Count > MaxVersions));
            }
        }

        return rows;
    }

    // Stats and blessings for all the stored items, in two set-based queries.
    private static async Task<List<SeenItem>> HydrateAsync(
        NpgsqlConnection connection,
        string server,
        IReadOnlyList<ItemRecord> stored)
    {
        var keys = stored.Select(item => item.Key).ToArray();
        var names = stored.Select(item => item.Name).Distinct(StringComparer.Ordinal).ToArray();

        var stats = (await connection.QueryAsync<StatRecord>(StatsOf, new { Server = server, Keys = keys }))
            .ToLookup(stat => stat.Key, StringComparer.Ordinal);
        var blessings = (await connection.QueryAsync<BlessingRecord>(
                BlessingsOf,
                new { Server = server, Names = names }))
            .GroupBy(blessing => blessing.Name, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<string>)group.Select(blessing => blessing.God)
                    .Order(StringComparer.Ordinal)
                    .ToList(),
                StringComparer.Ordinal);

        return stored.Select(item => new SeenItem(
                item.Key,
                item.Name,
                item.StatsKnown,
                item.Description,
                stats[item.Key]
                    .Select(stat => new SeenStat(
                        stat.Name,
                        stat.Kind,
                        stat.Passive,
                        stat.Active,
                        stat.Required,
                        stat.RankName))
                    .ToList(),
                Strings(item.Effects),
                Strings(item.OtherLines),
                Strings(item.CanBe),
                blessings.GetValueOrDefault(item.Name, []),
                Utc(item.FirstSeen),
                Utc(item.LastSeen),
                item.Sprite,
                item.Prefix,
                item.BaseName,
                item.Suffix))
            .ToList();
    }

    private static IReadOnlyList<string> Strings(string json) =>
        JsonSerializer.Deserialize<List<string>>(json, SeenJson.Options) ?? [];

    // Npgsql reads timestamptz as a UTC DateTime.
    private static DateTimeOffset Utc(DateTime time) => new(DateTime.SpecifyKind(time, DateTimeKind.Utc));

    private sealed class ItemRecord
    {
        public string Key { get; init; } = "";
        public string Name { get; init; } = "";
        public bool StatsKnown { get; init; }
        public string Description { get; init; } = "";
        public string Effects { get; init; } = "[]";
        public string OtherLines { get; init; } = "[]";
        public string CanBe { get; init; } = "[]";
        public DateTime FirstSeen { get; init; }
        public DateTime LastSeen { get; init; }
        public int? Sprite { get; init; }
        public string Prefix { get; init; } = "";
        public string BaseName { get; init; } = "";
        public string Suffix { get; init; } = "";
    }

    private sealed class StatRecord
    {
        public string Key { get; init; } = "";
        public string Name { get; init; } = "";
        public string Kind { get; init; } = "";
        public int Passive { get; init; }
        public int Active { get; init; }
        public int? Required { get; init; }
        public string RankName { get; init; } = "";
    }

    private sealed class SearchPage
    {
        public long Total { get; init; }
        public string[] Names { get; init; } = [];
    }

    private sealed class BlessingRecord
    {
        public string Name { get; init; } = "";
        public string God { get; init; } = "";
    }
}
