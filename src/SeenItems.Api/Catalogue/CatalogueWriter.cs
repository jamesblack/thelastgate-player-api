using System.Data;
using System.Data.Common;
using System.Text.Json;
using Dapper;
using Npgsql;
using SeenItems.Api.Json;
using TheLastGate.Items.Seen;

namespace SeenItems.Api.Catalogue;

/// <summary>Merges validated records into one server's catalogue, following the guide's section 6.</summary>
public sealed class CatalogueWriter(NpgsqlDataSource db)
{
    // Serialises every upload's work on one name, so a placeholder and its plain item can't race past each other.
    // Names are locked in at most 256 hash buckets, so a large upload fits Postgres's lock table; names sharing a
    // bucket only wait for each other. All of an upload's locks are taken at once in bucket order, so two uploads
    // can't wait on each other.
    private const string LockNames =
        """
        SELECT pg_advisory_xact_lock(b)
        FROM (SELECT DISTINCT hashtextextended(@Server || chr(29) || n, 0) & 255 AS b FROM unnest(@Names) AS n) AS locks
        ORDER BY b
        """;

    private const string AddBlessing =
        "INSERT INTO name_blessings (server, name, god) VALUES (@Server, @Name, @God) ON CONFLICT DO NOTHING";

    private const string Columns =
        "INSERT INTO items (server, key, name, stats_known, description, effects, other_lines, can_be, first_seen, "
        + "last_seen, sprite, prefix, base_name, suffix, prefix_order, suffix_order, sprite_seen) ";

    // The stored sprite is the one from the latest sighting that had a sprite, and the higher one on a tie.
    private const string TakeSprite =
        "EXCLUDED.sprite IS NOT NULL AND (items.sprite_seen IS NULL OR EXCLUDED.sprite_seen > items.sprite_seen "
        + "OR (EXCLUDED.sprite_seen = items.sprite_seen AND EXCLUDED.sprite > items.sprite))";

    private const string Upsert =
        $"""
          ON CONFLICT (server, key) DO UPDATE SET
           first_seen = LEAST(items.first_seen, EXCLUDED.first_seen),
           last_seen = GREATEST(items.last_seen, EXCLUDED.last_seen),
           sprite = CASE WHEN {TakeSprite} THEN EXCLUDED.sprite ELSE items.sprite END,
           sprite_seen = CASE WHEN {TakeSprite} THEN EXCLUDED.sprite_seen ELSE items.sprite_seen END
         """;

    // A placeholder is only stored while its name has no record with stats.
    private const string UpsertPlaceholder =
        Columns
        + """
          SELECT @Server, @Key, @Name, @StatsKnown, @Description, CAST(@Effects AS jsonb), CAST(@OtherLines AS jsonb),
            CAST(@CanBe AS jsonb), @FirstSeen, @LastSeen, @Sprite, @Prefix, @BaseName, @Suffix, @PrefixOrder,
            @SuffixOrder, @SpriteSeen
          WHERE NOT EXISTS (SELECT 1 FROM items WHERE server = @Server AND name = @Name AND stats_known)
          """
        + Upsert;

    // A record with stats folds in its name's placeholders, taking the earliest firstSeen among them.
    private const string UpsertPlain =
        """
        WITH folded AS (
          DELETE FROM items WHERE server = @Server AND name = @Name AND NOT stats_known RETURNING first_seen
        )

        """
        + Columns
        + """
          SELECT @Server, @Key, @Name, @StatsKnown, @Description, CAST(@Effects AS jsonb), CAST(@OtherLines AS jsonb),
            CAST(@CanBe AS jsonb), LEAST(@FirstSeen, (SELECT min(first_seen) FROM folded)), @LastSeen, @Sprite,
            @Prefix, @BaseName, @Suffix, @PrefixOrder, @SuffixOrder, @SpriteSeen
          """
        + Upsert;

    private const string AddStats =
        """
        INSERT INTO item_stats (server, key, position, name, kind, passive, active, required, rank_name)
        SELECT @Server, @Key, s.position - 1, s.name, s.kind, s.passive, s.active, s.required, s.rank_name
        FROM unnest(@Names, @Kinds, @Passives, @Actives, @Requireds, @RankNames)
          WITH ORDINALITY AS s(name, kind, passive, active, required, rank_name, position)
        ON CONFLICT DO NOTHING
        """;

    /// <summary>Merges one upload in a single transaction.</summary>
    public async Task MergeAsync(string server, IReadOnlyList<SeenItem> items, CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        // The name locks only work if each statement after them takes a fresh snapshot.
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);

        await connection.ExecuteAsync(
            new CommandDefinition(
                LockNames,
                new { Server = server, Names = items.Select(item => item.Name).ToArray() },
                transaction,
                cancellationToken: ct));

        // One record at a time, because one multi-row INSERT can't touch the same row twice.
        var ordered = items
            .OrderBy(item => item.Name, StringComparer.Ordinal)
            .ThenBy(item => item.Key, StringComparer.Ordinal);
        foreach (var item in ordered)
        {
            await MergeAsync(transaction, server, item, ct);
        }

        await transaction.CommitAsync(ct);
    }

    private static async Task MergeAsync(DbTransaction transaction, string server, SeenItem item, CancellationToken ct)
    {
        var connection = transaction.Connection!;

        Task<int> Run(string sql, object parameters) =>
            connection.ExecuteAsync(new CommandDefinition(sql, parameters, transaction, cancellationToken: ct));

        foreach (var god in item.Blessings)
        {
            await Run(AddBlessing, new { Server = server, item.Name, God = god });
        }

        var row = Row(server, item);
        if (!item.StatsKnown)
        {
            await Run(UpsertPlaceholder, row);
            return;
        }

        await Run(UpsertPlain, row);
        await Run(
            AddStats,
            new
            {
                Server = server,
                item.Key,
                Names = item.Stats.Select(stat => stat.Name).ToArray(),
                Kinds = item.Stats.Select(stat => stat.Kind).ToArray(),
                Passives = item.Stats.Select(stat => stat.Passive).ToArray(),
                Actives = item.Stats.Select(stat => stat.Active).ToArray(),
                Requireds = item.Stats.Select(stat => stat.Required).ToArray(),
                RankNames = item.Stats.Select(stat => stat.RankName).ToArray(),
            });
    }

    // Name parts are always Core's, never the uploaded ones. Npgsql only writes timestamptz with a zero offset.
    private static object Row(string server, SeenItem item)
    {
        var parts = SeenItemNames.Split(item.Name);
        return new
        {
            Server = server,
            item.Key,
            item.Name,
            item.StatsKnown,
            item.Description,
            Effects = JsonSerializer.Serialize(item.Effects, SeenJson.Options),
            OtherLines = JsonSerializer.Serialize(item.OtherLines, SeenJson.Options),
            CanBe = JsonSerializer.Serialize(item.CanBe, SeenJson.Options),
            FirstSeen = item.FirstSeen.ToUniversalTime(),
            LastSeen = item.LastSeen.ToUniversalTime(),
            item.Sprite,
            SpriteSeen = item.Sprite is null ? (DateTimeOffset?)null : item.LastSeen.ToUniversalTime(),
            parts.Prefix,
            parts.BaseName,
            parts.Suffix,
            PrefixOrder = SeenItemNames.PrefixOrder(parts.Prefix),
            SuffixOrder = SeenItemNames.SuffixOrder(parts.Suffix),
        };
    }
}
