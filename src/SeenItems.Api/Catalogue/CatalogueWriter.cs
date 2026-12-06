using System.Data;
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

    // Statements per round trip.
    private const int BatchSize = 1000;

    private const string AddBlessings =
        """
        INSERT INTO name_blessings (server, name, god)
        SELECT @Server, b.name, b.god FROM unnest(@Names, @Gods) AS b(name, god)
        ON CONFLICT DO NOTHING
        """;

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

    // A key's stats are part of the key, so every record with that key brings the same stats.
    private const string AddStats =
        """
        INSERT INTO item_stats (server, key, position, name, kind, passive, active, required, rank_name)
        SELECT @Server, s.key, s.position, s.name, s.kind, s.passive, s.active, s.required, s.rank_name
        FROM unnest(@Keys, @Positions, @Names, @Kinds, @Passives, @Actives, @Requireds, @RankNames)
          AS s(key, position, name, kind, passive, active, required, rank_name)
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

        Task<int> Run(string sql, object parameters) =>
            connection.ExecuteAsync(new CommandDefinition(sql, parameters, transaction, cancellationToken: ct));

        var blessings = items.SelectMany(item => item.Blessings.Select(god => (item.Name, God: god))).ToArray();
        await Run(
            AddBlessings,
            new
            {
                Server = server,
                Names = blessings.Select(blessing => blessing.Name).ToArray(),
                Gods = blessings.Select(blessing => blessing.God).ToArray(),
            });

        // One record at a time, because one multi-row INSERT can't touch the same row twice. The statements are sent
        // in batches to save round trips, and a batch runs them in order, each seeing the ones before.
        var ordered = items
            .OrderBy(item => item.Name, StringComparer.Ordinal)
            .ThenBy(item => item.Key, StringComparer.Ordinal);
        await using var batch = new NpgsqlBatch(connection, transaction);
        foreach (var item in ordered)
        {
            var command = new NpgsqlBatchCommand(item.StatsKnown ? UpsertPlain : UpsertPlaceholder);
            command.Parameters.AddRange(Row(server, item));
            batch.BatchCommands.Add(command);
            if (batch.BatchCommands.Count >= BatchSize)
            {
                await batch.ExecuteNonQueryAsync(ct);
                batch.BatchCommands.Clear();
            }
        }

        if (batch.BatchCommands.Count > 0)
        {
            await batch.ExecuteNonQueryAsync(ct);
        }

        // Only records with stats are kept with their key, so these all have a row.
        var stats = items
            .Where(item => item.StatsKnown)
            .SelectMany(item =>
                item.Stats.Select((stat, position) => (item.Key, Position: (short)position, Stat: stat)))
            .ToArray();
        await Run(
            AddStats,
            new
            {
                Server = server,
                Keys = stats.Select(row => row.Key).ToArray(),
                Positions = stats.Select(row => row.Position).ToArray(),
                Names = stats.Select(row => row.Stat.Name).ToArray(),
                Kinds = stats.Select(row => row.Stat.Kind).ToArray(),
                Passives = stats.Select(row => row.Stat.Passive).ToArray(),
                Actives = stats.Select(row => row.Stat.Active).ToArray(),
                Requireds = stats.Select(row => row.Stat.Required).ToArray(),
                RankNames = stats.Select(row => row.Stat.RankName).ToArray(),
            });

        await transaction.CommitAsync(ct);
    }

    // Typed, so a null still has its column's type.
    private static NpgsqlParameter<T> P<T>(string name, T value) => new(name, value);

    // Name parts are always Core's, never the uploaded ones. Npgsql only writes timestamptz with a zero offset.
    private static NpgsqlParameter[] Row(string server, SeenItem item)
    {
        var parts = SeenItemNames.Split(item.Name);
        return
        [
            P("Server", server),
            P("Key", item.Key),
            P("Name", item.Name),
            P("StatsKnown", item.StatsKnown),
            P("Description", item.Description),
            P("Effects", JsonSerializer.Serialize(item.Effects, SeenJson.Options)),
            P("OtherLines", JsonSerializer.Serialize(item.OtherLines, SeenJson.Options)),
            P("CanBe", JsonSerializer.Serialize(item.CanBe, SeenJson.Options)),
            P("FirstSeen", item.FirstSeen.ToUniversalTime()),
            P("LastSeen", item.LastSeen.ToUniversalTime()),
            P("Sprite", item.Sprite),
            P<DateTimeOffset?>("SpriteSeen", item.Sprite is null ? null : item.LastSeen.ToUniversalTime()),
            P("Prefix", parts.Prefix),
            P("BaseName", parts.BaseName),
            P("Suffix", parts.Suffix),
            P("PrefixOrder", SeenItemNames.PrefixOrder(parts.Prefix)),
            P("SuffixOrder", SeenItemNames.SuffixOrder(parts.Suffix)),
        ];
    }
}
