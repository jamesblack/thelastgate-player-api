using System.Globalization;
using Microsoft.Extensions.Primitives;
using TheLastGate.Items.Seen;

namespace SeenItems.Api.Search;

/// <summary>The Items page's search, read from a query string.</summary>
public sealed record SearchRequest(ItemFilter Filter, string SortBy, bool Descending, int Page, int PageSize)
{
    public const int DefaultPageSize = 100;
    public const int MaxPageSize = 200;
    public const int MaxStatFilters = 16;
    public const int MaxTextLength = 100;

    public static bool TryParse(IQueryCollection query, out SearchRequest request, out string error)
    {
        var problem = Parse(query, out var parsed);
        request = parsed!;
        error = problem ?? "";
        return problem is null;
    }

    // Returns the first problem, or null with the request set.
    private static string? Parse(IQueryCollection query, out SearchRequest? request)
    {
        request = null;
        foreach (var single in (string[])["q", "enchantable", "soulstoneable", "sort", "order", "page", "pageSize"])
        {
            if (query[single].Count > 1)
            {
                return $"{single} given more than once";
            }
        }

        var text = query["q"].ToString();
        if (text.Length > MaxTextLength) return $"q is longer than {MaxTextLength} characters";
        if (text.Contains('\0')) return "q contains a NUL character";

        if (!TryFlag(query["enchantable"], out var enchantable)) return "enchantable must be true or false";
        if (!TryFlag(query["soulstoneable"], out var soulstoneable)) return "soulstoneable must be true or false";

        var sort = query["sort"].Count == 0 ? ItemQuery.ByName : query["sort"].ToString();
        if (!ItemQuery.SortChoices.Contains(sort, StringComparer.Ordinal)) return "unknown sort";

        var order = query["order"].Count == 0 ? "asc" : query["order"].ToString();
        if (order is not ("asc" or "desc")) return "order must be asc or desc";

        if (!TryNumber(query["page"], 1, out var page) || page < 1) return "page must be a whole number from 1";

        if (!TryNumber(query["pageSize"], DefaultPageSize, out var pageSize) || pageSize is < 1 or > MaxPageSize)
        {
            return $"pageSize must be a whole number from 1 to {MaxPageSize}";
        }

        var stats = query["stat"];
        if (stats.Count > MaxStatFilters) return $"at most {MaxStatFilters} stat filters";

        var filters = new List<StatFilter>();
        foreach (var stat in stats)
        {
            var problem = ParseStat(stat ?? "", out var filter);
            if (problem is not null) return problem;
            filters.Add(filter!);
        }

        request = new SearchRequest(
            new ItemFilter(text, filters, enchantable, soulstoneable),
            sort,
            order == "desc",
            page,
            pageSize);
        return null;
    }

    // Name, Name:min, Name::max or Name:min:max. No stat name holds a ':'.
    private static string? ParseStat(string stat, out StatFilter? filter)
    {
        filter = null;
        var parts = stat.Split(':');
        if (parts.Length > 3) return "stat must be Name, Name:min, Name::max or Name:min:max";
        if (!ItemStatNames.All.Contains(parts[0], StringComparer.Ordinal)) return "unknown stat";
        if (!TryBound(parts.ElementAtOrDefault(1), out var least)) return "stat bounds must be whole numbers";
        if (!TryBound(parts.ElementAtOrDefault(2), out var most)) return "stat bounds must be whole numbers";

        filter = new StatFilter(parts[0], least, most);
        return null;
    }

    private static bool TryBound(string? text, out int? bound)
    {
        bound = null;
        if (string.IsNullOrEmpty(text))
        {
            return true;
        }

        if (!int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value))
        {
            return false;
        }

        bound = value;
        return true;
    }

    private static bool TryFlag(StringValues values, out bool flag)
    {
        flag = values.ToString() == "true";
        return values.Count == 0 || values.ToString() is "true" or "false";
    }

    private static bool TryNumber(StringValues values, int fallback, out int number)
    {
        number = fallback;
        return values.Count == 0
            || int.TryParse(values.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out number);
    }
}
