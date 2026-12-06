using System.Text.RegularExpressions;
using SeenItems.Api.Catalogue;
using SeenItems.Api.Json;
using SeenItems.Api.Servers;

namespace SeenItems.Api.Search;

public static partial class ItemsEndpoints
{
    public static void MapItems(this IEndpointRouteBuilder app)
    {
        app.MapGet("/v1/servers/{serverId}/items/{key}", ByKeyAsync);
        app.MapGet("/v1/servers/{serverId}/items/by-name/{name}", ByNameAsync);
    }

    private static async Task<IResult> ByKeyAsync(
        string serverId,
        string key,
        ServerList servers,
        CatalogueReader reader)
    {
        if (!servers.Contains(serverId) || !KeyPattern().IsMatch(key))
        {
            return Results.NotFound();
        }

        var item = await reader.ByKeyAsync(serverId, key);
        return item is null ? Results.NotFound() : Results.Json(item, SeenJson.Options);
    }

    private static async Task<IResult> ByNameAsync(
        string serverId,
        string name,
        ServerList servers,
        CatalogueReader reader)
    {
        if (!servers.Contains(serverId))
        {
            return Results.NotFound();
        }

        var row = await reader.ByNameAsync(serverId, name);
        return row is null ? Results.NotFound() : Results.Json(row, SeenJson.Options);
    }

    [GeneratedRegex("^[0-9a-f]{64}$")]
    private static partial Regex KeyPattern();
}
