using Npgsql;
using SeenItems.Api.Catalogue;

namespace SeenItems.Tests;

[Collection("Postgres")]
public sealed class SchemaTests(PostgresFixture postgres)
{
    private const string Key = "bc7e31978e28bbdbe47594173f9a2fd2852b351e21d93703f40d2fdfca5e5566";

    [Fact]
    public void Migrates_empty_database()
    {
        Migrator.Run(postgres.ConnectionString);
        Migrator.Run(postgres.ConnectionString);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(40)]
    [InlineData(500)]
    public async Task Stat_names_of_0_to_500_characters_are_accepted(int length)
    {
        await postgres.ResetAsync();
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync();
        var sql =
            $"INSERT INTO items VALUES ('s', '{Key}', 'Pick-Axe', true, '', '[]', '[]', '[]', now(), now(), NULL, '', 'Pick-Axe', '', 0, 0);"
            + $"INSERT INTO item_stats VALUES ('s', '{Key}', 0, '{new string('a', length)}', 'Plain', 0, 0, NULL, '')";
        await using var command = new NpgsqlCommand(sql, connection);

        Assert.Equal(2, await command.ExecuteNonQueryAsync());
    }

    [Theory]
    [MemberData(nameof(BadRows))]
    public async Task Check_constraints_reject_bad_rows(string sql)
    {
        await postgres.ResetAsync();
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);

        var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());

        Assert.Equal("23514", error.SqlState);
    }

    public static TheoryData<string> BadRows() => new()
    {
        Item(new string('a', 40), "NULL"),
        Item("Pick-Axe", "-1", "now()"),
        Item("Pick-Axe", "5"),
        Item("Pick-Axe", "NULL", "now()"),
        $"INSERT INTO items VALUES ('s', '{Key}', 'Pick-Axe', true, '', '[]', '[]', '[]', now(), now(), NULL, '', 'Pick-Axe', '', 0, 0);"
        + $"INSERT INTO item_stats VALUES ('s', '{Key}', 0, 'Agility', 'Big', 0, 0, NULL, '')",
        "INSERT INTO name_blessings VALUES ('s', 'Pick-Axe', 'Zeus')",
    };

    private static string Item(string name, string sprite, string spriteSeen = "NULL") =>
        $"INSERT INTO items VALUES ('s', '{Key}', '{name}', true, '', '[]', '[]', '[]', now(), now(), "
        + $"{sprite}, '', '{name}', '', 0, 0, {spriteSeen})";
}
