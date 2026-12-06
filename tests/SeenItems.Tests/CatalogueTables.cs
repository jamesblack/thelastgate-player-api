using Dapper;
using Npgsql;

namespace SeenItems.Tests;

public sealed record ItemRow(
    string Server,
    string Key,
    string Name,
    bool StatsKnown,
    string Description,
    string Effects,
    string OtherLines,
    string CanBe,
    DateTime FirstSeen,
    DateTime LastSeen,
    int? Sprite,
    string Prefix,
    string BaseName,
    string Suffix,
    int PrefixOrder,
    int SuffixOrder,
    DateTime? SpriteSeen);

public sealed record StatRow(
    string Server,
    string Key,
    short Position,
    string Name,
    string Kind,
    int Passive,
    int Active,
    int? Required,
    string RankName);

public sealed record BlessingRow(string Server, string Name, string God);

/// <summary>Every row of the catalogue tables, in a fixed order, for comparing whole states.</summary>
public sealed record CatalogueTables(
    IReadOnlyList<ItemRow> Items,
    IReadOnlyList<StatRow> Stats,
    IReadOnlyList<BlessingRow> Blessings)
{
    public static async Task<CatalogueTables> ReadAsync(string connectionString)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        var items = await connection.QueryAsync<ItemRow>(
            """
            SELECT server, key, name, stats_known AS StatsKnown, description, effects::text AS effects,
              other_lines::text AS OtherLines, can_be::text AS CanBe, first_seen AS FirstSeen,
              last_seen AS LastSeen, sprite, prefix, base_name AS BaseName, suffix, prefix_order AS PrefixOrder,
              suffix_order AS SuffixOrder, sprite_seen AS SpriteSeen
            FROM items ORDER BY server COLLATE "C", key COLLATE "C"
            """);
        var stats = await connection.QueryAsync<StatRow>(
            """
            SELECT server, key, position, name, kind, passive, active, required, rank_name AS RankName
            FROM item_stats ORDER BY server COLLATE "C", key COLLATE "C", position
            """);
        var blessings = await connection.QueryAsync<BlessingRow>(
            """
            SELECT server, name, god FROM name_blessings
            ORDER BY server COLLATE "C", name COLLATE "C", god COLLATE "C"
            """);
        return new CatalogueTables(items.ToList(), stats.ToList(), blessings.ToList());
    }

    public void AssertSameAs(CatalogueTables expected)
    {
        Assert.Equal(expected.Items, Items);
        Assert.Equal(expected.Stats, Stats);
        Assert.Equal(expected.Blessings, Blessings);
    }
}
