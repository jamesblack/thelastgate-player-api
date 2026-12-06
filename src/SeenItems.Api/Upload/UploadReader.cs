using System.Text.Json;
using SeenItems.Api.Json;
using TheLastGate.Items.Seen;

namespace SeenItems.Api.Upload;

/// <summary>An upload that is refused as a whole, with the HTTP status to answer.</summary>
public sealed class UploadException(int statusCode, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}

/// <summary>One element of <c>data.items</c>: a record to validate, or a rejection already decided.</summary>
public readonly record struct UploadedRecord(SeenItem? Item, string? Key, string? Malformed);

public static class UploadReader
{
    public const int MaxBodyBytes = 5 * 1024 * 1024;
    public const int MaxRecords = 20_000;
    public const string MalformedReason = "malformed";

    public static async Task<IReadOnlyList<UploadedRecord>> ReadAsync(Stream body, CancellationToken ct)
    {
        using var document = await ParseAsync(body, ct);
        var root = document.RootElement;

        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("version", out var version)
            || version.ValueKind != JsonValueKind.Number
            || !version.TryGetInt32(out var number)
            || number != 1)
        {
            throw new UploadException(StatusCodes.Status400BadRequest, "version must be 1");
        }

        if (!root.TryGetProperty("data", out var data)
            || data.ValueKind != JsonValueKind.Object
            || !data.TryGetProperty("items", out var items)
            || items.ValueKind != JsonValueKind.Array)
        {
            throw new UploadException(StatusCodes.Status400BadRequest, "data.items must be an array");
        }

        if (items.GetArrayLength() > MaxRecords)
        {
            throw new UploadException(StatusCodes.Status413PayloadTooLarge, "too many records");
        }

        return items.EnumerateArray().Select(Read).ToList();
    }

    private static async Task<JsonDocument> ParseAsync(Stream body, CancellationToken ct)
    {
        using var counted = new CountingStream(body, MaxBodyBytes);
        try
        {
            return await JsonDocument.ParseAsync(counted, cancellationToken: ct);
        }
        catch (JsonException)
        {
            throw new UploadException(StatusCodes.Status400BadRequest, "body is not valid JSON");
        }
        catch (InvalidDataException)
        {
            throw new UploadException(StatusCodes.Status400BadRequest, "body is not valid gzip");
        }
    }

    private static UploadedRecord Read(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return new UploadedRecord(null, null, MalformedReason);
        }

        string? key = null;
        try
        {
            key = element.TryGetProperty("key", out var keyElement) && keyElement.ValueKind == JsonValueKind.String
                ? keyElement.GetString()
                : null;
            var item = element.Deserialize<SeenItem>(SeenJson.Options);
            return item is null
                ? new UploadedRecord(null, key, MalformedReason)
                : new UploadedRecord(item, key, null);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            // A string that isn't valid UTF-16, such as a lone surrogate, throws InvalidOperationException.
            return new UploadedRecord(null, key, MalformedReason);
        }
    }

    /// <summary>Passes reads through and fails with 413 once more than the limit has been read.</summary>
    private sealed class CountingStream(Stream inner, long limit) : Stream
    {
        private long total;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) =>
            Count(await inner.ReadAsync(buffer, ct));

        public override int Read(byte[] buffer, int offset, int count) => Count(inner.Read(buffer, offset, count));

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        private int Count(int read)
        {
            total += read;
            return total > limit
                ? throw new UploadException(StatusCodes.Status413PayloadTooLarge, "body too large")
                : read;
        }
    }
}
