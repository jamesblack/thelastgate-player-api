using System.Diagnostics;
using Npgsql;
using SeenItems.Api.Catalogue;
using TheLastGate.Items.Seen;

namespace SeenItems.Tests;

[Collection("Postgres")]
public sealed class CatalogueWriterTests(PostgresFixture postgres) : IDisposable
{
    private const string Server = "tlg.abyss.codes_5555";

    private readonly NpgsqlDataSource db = NpgsqlDataSource.Create(postgres.ConnectionString);

    public void Dispose() => db.Dispose();

    [Fact]
    public async Task Merge_keeps_earliest_first_and_latest_last()
    {
        var early = Samples.With(Samples.PickAxe(), firstSeen: At("00:30"), lastSeen: At("02:00"));
        var late = Samples.With(Samples.PickAxe(), firstSeen: At("01:00"), lastSeen: At("03:00"));

        var forward = await MergedAsync([early], [late]);
        var backward = await MergedAsync([late], [early]);

        backward.AssertSameAs(forward);
        var row = Assert.Single(forward.Items);
        Assert.Equal(Utc(At("00:30")), row.FirstSeen);
        Assert.Equal(Utc(At("03:00")), row.LastSeen);
    }

    [Fact]
    public async Task Same_body_twice_is_unchanged()
    {
        SeenItem[] body =
        [
            Samples.PickAxe(), Samples.TestSword(), Samples.Ramsay(),
            Samples.With(Samples.PickAxe(), description: "Another pick axe.", blessings: ["Kwai"]),
        ];
        var once = await MergedAsync(body);

        await Writer().MergeAsync(Server, body, CancellationToken.None);

        (await TablesAsync()).AssertSameAs(once);
        Assert.Equal(4, once.Items.Count);
    }

    [Fact]
    public async Task Placeholder_then_plain_folds()
    {
        var placeholder = Placeholder(At("00:30"), At("05:00"));
        var plain = PlainRamsay(At("01:00"), At("02:00"));

        var tables = await MergedAsync([placeholder], [plain]);

        var row = Assert.Single(tables.Items);
        Assert.Equal(plain.Key, row.Key);
        Assert.Equal(Utc(At("00:30")), row.FirstSeen);
        Assert.Equal(Utc(At("02:00")), row.LastSeen);
        Assert.Equal([new BlessingRow(Server, "The Ramsay", "Osiris")], tables.Blessings);
        Assert.Equal(plain.Stats.Count, tables.Stats.Count);
    }

    [Fact]
    public async Task Plain_then_placeholder_adds_blessing_only()
    {
        var plain = PlainRamsay(At("01:00"), At("02:00"));
        var placeholder = Placeholder(At("00:30"), At("05:00"));

        var tables = await MergedAsync([plain], [placeholder]);

        var row = Assert.Single(tables.Items);
        Assert.Equal(plain.Key, row.Key);
        Assert.Equal(Utc(At("01:00")), row.FirstSeen);
        Assert.Equal(Utc(At("02:00")), row.LastSeen);
        Assert.Equal([new BlessingRow(Server, "The Ramsay", "Osiris")], tables.Blessings);
    }

    [Fact]
    public async Task Two_versions_stay_two_and_share_blessings()
    {
        var first = Samples.PickAxe();
        var second = Samples.With(first, description: "Another pick axe.", blessings: ["Kwai"]);

        var tables = await MergedAsync([first], [second]);

        Assert.Equal([first.Key, second.Key], tables.Items.Select(row => row.Key).Order(StringComparer.Ordinal));
        Assert.All(tables.Items, row => Assert.Equal("Pick-Axe", row.Name));
        Assert.Equal(
            [new BlessingRow(Server, "Pick-Axe", "Kwai"), new BlessingRow(Server, "Pick-Axe", "Osiris")],
            tables.Blessings);
        Assert.Equal(first.Stats.Count * 2, tables.Stats.Count);
    }

    [Fact]
    public async Task Sprite_follows_newest_and_null_never_overwrites()
    {
        var older = Sighting(At("01:00"), 10);
        var newer = Sighting(At("02:00"), 20);
        var newestWithoutSprite = Sighting(At("03:00"), null);

        var tables = await MergedAsync([older], [newer], [newestWithoutSprite], [older]);

        var row = Assert.Single(tables.Items);
        Assert.Equal(20, row.Sprite);
        Assert.Equal(Utc(At("03:00")), row.LastSeen);
    }

    [Fact]
    public async Task Sprite_survives_a_later_sighting_without_one()
    {
        var withSprite = Sighting(At("02:00"), 20);
        var withoutSprite = Sighting(At("03:00"), null);

        var forward = await MergedAsync([withSprite], [withoutSprite]);
        var backward = await MergedAsync([withoutSprite], [withSprite]);

        backward.AssertSameAs(forward);
        var row = Assert.Single(forward.Items);
        Assert.Equal((20, Utc(At("02:00")), Utc(At("03:00"))), (row.Sprite, row.SpriteSeen, row.LastSeen));
    }

    [Fact]
    public async Task Sprite_tie_takes_higher()
    {
        var low = Sighting(At("02:00"), 5);
        var high = Sighting(At("02:00"), 7);

        var forward = await MergedAsync([low], [high]);
        var backward = await MergedAsync([high], [low]);

        backward.AssertSameAs(forward);
        Assert.Equal(7, Assert.Single(forward.Items).Sprite);
    }

    [Theory]
    [InlineData("Lion's Sword of Strength", "Lion's", "Sword", "of Strength", 0, 4)]
    [InlineData("Leo Viribus, Sword", "Leo", "Sword", "Viribus", 0, 4)]
    [InlineData("Pick-Axe", "", "Pick-Axe", "", -1, -1)]
    [InlineData("Centurion's Steel Twohander of Resistin", "Centurion's", "Steel Twohander", "of Resisting", 8, 11)]
    public async Task Name_parts_recomputed(
        string name,
        string prefix,
        string baseName,
        string suffix,
        int prefixOrder,
        int suffixOrder)
    {
        var claimed = Samples.With(Samples.PickAxe(), name) with { Prefix = "X", BaseName = "X", Suffix = "X" };

        var row = Assert.Single((await MergedAsync([claimed])).Items);

        Assert.Equal(
            (prefix, baseName, suffix, prefixOrder, suffixOrder),
            (row.Prefix, row.BaseName, row.Suffix, row.PrefixOrder, row.SuffixOrder));
    }

    [Fact]
    public async Task Duplicate_key_in_one_upload()
    {
        var first = Sighting(At("01:00"), 10) with { FirstSeen = At("00:30") };
        var second = Sighting(At("02:00"), 20) with { FirstSeen = At("01:30") };
        var separately = await MergedAsync([first], [second]);

        var together = await MergedAsync([second, first]);

        together.AssertSameAs(separately);
        var row = Assert.Single(together.Items);
        Assert.Equal((Utc(At("00:30")), Utc(At("02:00")), 20), (row.FirstSeen, row.LastSeen, row.Sprite));
    }

    [Fact]
    public async Task Placeholder_and_plain_in_one_upload()
    {
        var placeholder = Placeholder(At("00:30"), At("05:00"));
        var plain = PlainRamsay(At("01:00"), At("02:00"));

        var forward = await MergedAsync([placeholder, plain]);
        var backward = await MergedAsync([plain, placeholder]);

        backward.AssertSameAs(forward);
        var row = Assert.Single(forward.Items);
        Assert.Equal(plain.Key, row.Key);
        Assert.Equal([new BlessingRow(Server, "The Ramsay", "Osiris")], forward.Blessings);
    }

    [Fact]
    public async Task Concurrent_placeholder_and_plain()
    {
        var placeholder = Placeholder(At("00:30"), At("05:00"));
        var plain = PlainRamsay(At("01:00"), At("02:00"));

        for (var round = 0; round < 20; round++)
        {
            await postgres.ResetAsync();

            await Task.WhenAll(
                Task.Run(() => Writer().MergeAsync(Server, [placeholder], CancellationToken.None)),
                Task.Run(() => Writer().MergeAsync(Server, [plain], CancellationToken.None)));

            var tables = await TablesAsync();
            var row = Assert.Single(tables.Items);
            Assert.Equal(plain.Key, row.Key);
            Assert.Equal([new BlessingRow(Server, "The Ramsay", "Osiris")], tables.Blessings);
        }
    }

    [Fact]
    public async Task Concurrent_fold_works_when_the_session_defaults_to_repeatable_read()
    {
        var connectionString = new NpgsqlConnectionStringBuilder(postgres.ConnectionString)
        {
            Options = @"-c default_transaction_isolation=repeatable\ read",
        }.ConnectionString;
        await using var repeatableRead = NpgsqlDataSource.Create(connectionString);
        await using (var show = repeatableRead.CreateCommand("SHOW default_transaction_isolation"))
        {
            Assert.Equal("repeatable read", await show.ExecuteScalarAsync());
        }

        var placeholder = Placeholder(At("00:30"), At("05:00"));
        var plain = PlainRamsay(At("01:00"), At("02:00"));

        await postgres.ResetAsync();

        // Holding the items table makes both merges start (and take their snapshots) before either can finish.
        await using var blocker = await db.OpenConnectionAsync();
        await using var hold = await blocker.BeginTransactionAsync();
        await using (var lockItems = new NpgsqlCommand("LOCK TABLE items IN EXCLUSIVE MODE", blocker, hold))
        {
            await lockItems.ExecuteNonQueryAsync();
        }

        var merges = Task.WhenAll(
            Task.Run(() =>
                new CatalogueWriter(repeatableRead).MergeAsync(Server, [placeholder], CancellationToken.None)),
            Task.Run(() => new CatalogueWriter(repeatableRead).MergeAsync(Server, [plain], CancellationToken.None)));
        await WaitForBlockedAsync(2);
        await hold.CommitAsync();
        await merges;

        var tables = await TablesAsync();
        var row = Assert.Single(tables.Items);
        Assert.Equal(plain.Key, row.Key);
        Assert.Equal([new BlessingRow(Server, "The Ramsay", "Osiris")], tables.Blessings);
    }

    private async Task WaitForBlockedAsync(int count)
    {
        await using var command = db.CreateCommand("SELECT count(*) FROM pg_locks WHERE NOT granted");
        for (var attempt = 0; attempt < 500; attempt++)
        {
            if ((long)(await command.ExecuteScalarAsync())! >= count) return;
            await Task.Delay(10);
        }

        throw new TimeoutException($"{count} merges never blocked.");
    }

    [Fact]
    public async Task Upload_of_20000_names_fits_the_lock_table_in_reasonable_time()
    {
        var items = Enumerable.Range(0, 20_000)
            .Select(i => Samples.With(Samples.PickAxe(), $"Item {i:D5}"))
            .ToArray();
        await postgres.ResetAsync();

        var timer = Stopwatch.StartNew();
        await Writer().MergeAsync(Server, items, CancellationToken.None);
        timer.Stop();

        var tables = await TablesAsync();
        Assert.Equal(
            items.Select(item => item.Name).Order(StringComparer.Ordinal),
            tables.Items.Select(row => row.Name).Order(StringComparer.Ordinal));
        Assert.Equal(items.Length * Samples.PickAxe().Stats.Count, tables.Stats.Count);
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(60), $"The merge took {timer.Elapsed}.");
    }

    [Fact]
    public async Task Offsets_normalised()
    {
        // 02:00 at +02:00 is midnight UTC, half an hour before the other sighting.
        var east = Samples.With(
            Samples.PickAxe(),
            firstSeen: DateTimeOffset.Parse("2026-12-06T02:00:00+02:00"),
            lastSeen: At("03:00"));
        var utc = Samples.With(Samples.PickAxe(), firstSeen: At("00:30"), lastSeen: At("03:00"));

        var forward = await MergedAsync([east], [utc]);
        var backward = await MergedAsync([utc], [east]);

        backward.AssertSameAs(forward);
        Assert.Equal(new DateTime(2026, 12, 6, 0, 0, 0, DateTimeKind.Utc), Assert.Single(forward.Items).FirstSeen);
    }

    [Fact]
    public async Task Seven_digit_times_are_truncated_to_the_microsecond()
    {
        var item = Samples.With(
            Samples.PickAxe(),
            firstSeen: DateTimeOffset.Parse("2026-12-06T00:45:54.1234567+00:00"),
            lastSeen: DateTimeOffset.Parse("2026-12-06T00:45:54.1234569+00:00"));

        var row = Assert.Single((await MergedAsync([item])).Items);

        var stored = DateTimeOffset.Parse("2026-12-06T00:45:54.123456+00:00").UtcDateTime;
        Assert.Equal((stored, stored), (row.FirstSeen, row.LastSeen));
    }

    private static DateTimeOffset At(string time) => DateTimeOffset.Parse($"2026-12-06T{time}:00.123456+00:00");

    // Postgres keeps microseconds, so a 7th fractional digit is dropped.
    private static DateTime Utc(DateTimeOffset time) =>
        new(time.UtcTicks - time.UtcTicks % 10, DateTimeKind.Utc);

    private static SeenItem Placeholder(DateTimeOffset firstSeen, DateTimeOffset lastSeen) =>
        Samples.Ramsay() with { FirstSeen = firstSeen, LastSeen = lastSeen };

    private static SeenItem PlainRamsay(DateTimeOffset firstSeen, DateTimeOffset lastSeen) =>
        Samples.With(Samples.PickAxe(), "The Ramsay", blessings: [], firstSeen: firstSeen, lastSeen: lastSeen);

    private static SeenItem Sighting(DateTimeOffset lastSeen, int? sprite) =>
        Samples.PickAxe() with { FirstSeen = At("00:00"), LastSeen = lastSeen, Sprite = sprite };

    private CatalogueWriter Writer() => new(db);

    private Task<CatalogueTables> TablesAsync() => CatalogueTables.ReadAsync(postgres.ConnectionString);

    /// <summary>Starts from an empty catalogue, merges each upload in turn and reads the result.</summary>
    private async Task<CatalogueTables> MergedAsync(params SeenItem[][] uploads)
    {
        await postgres.ResetAsync();
        foreach (var upload in uploads)
        {
            await Writer().MergeAsync(Server, upload, CancellationToken.None);
        }

        return await TablesAsync();
    }
}
