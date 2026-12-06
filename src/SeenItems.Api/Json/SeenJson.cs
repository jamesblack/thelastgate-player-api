using System.Text.Json;

namespace SeenItems.Api.Json;

/// <summary>The JSON shape shared by uploads and search results: camelCase, compact.</summary>
public static class SeenJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = false };
}
