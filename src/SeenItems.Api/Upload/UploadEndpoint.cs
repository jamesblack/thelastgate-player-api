using System.Text.RegularExpressions;
using SeenItems.Api.Catalogue;
using SeenItems.Api.Json;
using SeenItems.Api.Servers;
using TheLastGate.Items.Seen;

namespace SeenItems.Api.Upload;

public static partial class UploadEndpoint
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
                rejected.Add(new Rejection(record.Key is { } key && KeyShape().IsMatch(key) ? key : null, reason));
            }
        }

        if (accepted.Count > 0)
        {
            await writer.MergeAsync(serverId, accepted, context.RequestAborted);
        }

        return Results.Json(new UploadResult(accepted.Count, rejected, time.GetUtcNow()), SeenJson.Options);
    }

    // A rejected record's key is only echoed when it is shaped like one, so a response never repeats arbitrary text.
    [GeneratedRegex(@"^[0-9a-f]{64}\z")]
    private static partial Regex KeyShape();

    private sealed record Rejection(string? Key, string Reason);

    private sealed record UploadResult(int Accepted, IReadOnlyList<Rejection> Rejected, DateTimeOffset ReceivedAt);
}
