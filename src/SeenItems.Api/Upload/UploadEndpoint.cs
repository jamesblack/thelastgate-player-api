using SeenItems.Api.Catalogue;
using SeenItems.Api.Json;
using SeenItems.Api.Servers;
using TheLastGate.Items.Seen;

namespace SeenItems.Api.Upload;

public static class UploadEndpoint
{
    public const string RateLimitPolicy = "upload";

    public static void MapUpload(this IEndpointRouteBuilder app) =>
        app.MapPost("/v1/servers/{serverId}/seen-items", HandleAsync).RequireRateLimiting(RateLimitPolicy);

    private static async Task<IResult> HandleAsync(
        string serverId,
        HttpContext context,
        ServerList servers,
        RecordValidator validator,
        CatalogueWriter writer,
        TimeProvider time)
    {
        if (!servers.Contains(serverId))
        {
            return Results.NotFound();
        }

        IReadOnlyList<UploadedRecord> records;
        try
        {
            records = await UploadReader.ReadAsync(context.Request.Body, context.RequestAborted);
        }
        catch (UploadException e)
        {
            return Results.Json(new { error = e.Message }, SeenJson.Options, statusCode: e.StatusCode);
        }
        catch (BadHttpRequestException e)
        {
            // Kestrel's own body limit, hit while reading.
            var status = e.StatusCode == StatusCodes.Status413PayloadTooLarge
                ? StatusCodes.Status413PayloadTooLarge
                : StatusCodes.Status400BadRequest;
            return Results.Json(new { error = "request body rejected" }, SeenJson.Options, statusCode: status);
        }

        var accepted = new List<SeenItem>();
        var rejected = new List<Rejection>();
        foreach (var record in records)
        {
            var reason = record.Item is { } item ? validator.Validate(item) : record.Malformed;
            if (reason is null)
            {
                accepted.Add(record.Item!);
            }
            else
            {
                rejected.Add(new Rejection(record.Key, reason));
            }
        }

        if (accepted.Count > 0)
        {
            await writer.MergeAsync(serverId, accepted, context.RequestAborted);
        }

        return Results.Json(new UploadResult(accepted.Count, rejected, time.GetUtcNow()), SeenJson.Options);
    }

    private sealed record Rejection(string? Key, string Reason);

    private sealed record UploadResult(int Accepted, IReadOnlyList<Rejection> Rejected, DateTimeOffset ReceivedAt);
}
