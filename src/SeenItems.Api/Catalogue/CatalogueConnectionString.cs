using System.Web;
using Npgsql;

namespace SeenItems.Api.Catalogue;

// Hosts such as Dokploy show the database as a postgresql:// URL, which Npgsql doesn't read, so both forms work.
public static class CatalogueConnectionString
{
    public static string Normalize(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var url) || url.Scheme is not ("postgresql" or "postgres"))
        {
            return value;
        }

        var user = url.UserInfo.Split(':', 2);
        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = url.Host,
            Port = url.IsDefaultPort ? 5432 : url.Port,
            Database = Uri.UnescapeDataString(url.AbsolutePath.TrimStart('/')),
            Username = Uri.UnescapeDataString(user[0]),
            Password = user.Length > 1 ? Uri.UnescapeDataString(user[1]) : null,
        };
        var sslMode = HttpUtility.ParseQueryString(url.Query)["sslmode"];
        if (sslMode is not null)
        {
            builder.SslMode = Enum.Parse<SslMode>(sslMode, true);
        }

        return builder.ConnectionString;
    }
}
