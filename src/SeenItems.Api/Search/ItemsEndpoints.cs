using System.Text.RegularExpressions;
using SeenItems.Api.Catalogue;
using SeenItems.Api.Json;
using SeenItems.Api.Servers;
using TheLastGate.Items.Seen;

namespace SeenItems.Api.Search;

public static partial class ItemsEndpoints
{
    public static void MapItems(this IEndpointRouteBuilder app)
    {
        app.MapGet("/v1/servers/{serverId}/items", SearchAsync);
        app.MapGet("/v1/servers/{serverId}/items/{key}", ByKeyAsync);
        app.MapGet("/v1/servers/{serverId}/items/by-name/{name}", ByNameAsync);
    }

    private static async Task<IResult> SearchAsync(
        string serverId,
        HttpRequest request,
        ServerList servers,
        CatalogueReader reader)
    {
        if (!servers.Contains(serverId))
        {
            return Results.NotFound();
        }

        if (!SearchRequest.TryParse(request.Query, out var search, out var error))
        {
            return Results.Json(new { error }, SeenJson.Options, statusCode: StatusCodes.Status400BadRequest);
        }

        var (names, total) = await reader.SearchAsync(serverId, search);
        var rows = await reader.RowsAsync(serverId, names);
        return Results.Json(new SearchResult(rows, search.Page, search.PageSize, total), SeenJson.Options);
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
        // No stored name is empty, longer than the server's 39 characters or holds a NUL, which Postgres rejects.
        if (!servers.Contains(serverId)
            || name.Length is 0 or > SeenItemNames.ServerNameLength
            || name.Contains('\0'))
        {
            return Results.NotFound();
        }

        var row = await reader.ByNameAsync(serverId, name);
        return row is null ? Results.NotFound() : Results.Json(row, SeenJson.Options);
    }

    [GeneratedRegex("^[0-9a-f]{64}$")]
    private static partial Regex KeyPattern();

    private sealed record SearchResult(IReadOnlyList<ItemRowDto> Rows, int Page, int PageSize, long Total);
}
