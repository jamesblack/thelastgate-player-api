using Npgsql;
using SeenItems.Api.Catalogue;

namespace SeenItems.Tests;

public sealed class ConnectionStringTests
{
    [Theory]
    [InlineData("postgresql://seen:pw@db-host:5433/catalogue")]
    [InlineData("postgres://seen:pw@db-host:5433/catalogue")]
    public void Url_form_becomes_keyword_form(string url)
    {
        var parsed = new NpgsqlConnectionStringBuilder(CatalogueConnectionString.Normalize(url));

        Assert.Equal("db-host", parsed.Host);
        Assert.Equal(5433, parsed.Port);
        Assert.Equal("catalogue", parsed.Database);
        Assert.Equal("seen", parsed.Username);
        Assert.Equal("pw", parsed.Password);
    }

    [Fact]
    public void Url_parts_are_decoded_and_the_port_defaults()
    {
        var parsed = new NpgsqlConnectionStringBuilder(
            CatalogueConnectionString.Normalize("postgresql://seen:p%40ss%3Bw@db-host/catalogue"));

        Assert.Equal("p@ss;w", parsed.Password);
        Assert.Equal(5432, parsed.Port);
    }

    [Fact]
    public void Url_sslmode_is_kept()
    {
        var parsed = new NpgsqlConnectionStringBuilder(
            CatalogueConnectionString.Normalize("postgresql://seen:pw@db-host/catalogue?sslmode=require"));

        Assert.Equal(SslMode.Require, parsed.SslMode);
    }

    [Fact]
    public void Keyword_form_is_unchanged()
    {
        const string keywords = "Host=db;Database=catalogue;Username=seen;Password=pw";

        Assert.Equal(keywords, CatalogueConnectionString.Normalize(keywords));
    }
}
