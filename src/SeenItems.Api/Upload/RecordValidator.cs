using System.Buffers;
using System.Globalization;
using System.Text;
using TheLastGate.Items.Seen;

namespace SeenItems.Api.Upload;

public sealed record ValidationLimits(int SpriteMaxExclusive = 133072);

/// <summary>The single gate every uploaded record passes through. Returns the first failing reason, or null.</summary>
public sealed class RecordValidator(ValidationLimits limits, TimeProvider time)
{
    private const int MaxNameLength = SeenItemNames.ServerNameLength;
    private const int MaxStringLength = 500;
    private const int MaxListCount = 64;
    private const int MaxCanBeCount = 6;
    private const int MaxBlessingCount = 5;
    private static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(5);
    private static readonly DateTimeOffset Earliest = new(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly string[] Kinds = ["Plain", "Percent", "Soulstone", "Regen", "Duration", "Single", "Rank"];

    private static readonly string[] CanBeValues =
        ["CanWhetstone", "CanSoulstone", "CannotSoulstone", "CanEnchant", "CannotEnchant", "CanOsiris"];

    private static readonly string[] BlessingValues = ["Gorn", "Kwai", "Osiris", "Purple One", "Skua"];

    public string? Validate(SeenItem item) =>
        Nulls(item)
        ?? KeyFormat(item)
        ?? Characters(item)
        ?? Sizes(item)
        ?? Enums(item)
        ?? Shape(item)
        ?? Times(item)
        ?? Sprite(item)
        ?? KeyMatch(item);

    private static string? Nulls(SeenItem item)
    {
        if (item.Key is null) return NullField("key");
        if (item.Name is null) return NullField("name");
        if (item.Description is null) return NullField("description");
        if (item.Stats is null) return NullField("stats");
        if (item.Effects is null) return NullField("effects");
        if (item.OtherLines is null) return NullField("otherLines");
        if (item.CanBe is null) return NullField("canBe");
        if (item.Blessings is null) return NullField("blessings");

        foreach (var stat in item.Stats)
        {
            if (stat is null) return NullField("stats");
            if (stat.Name is null) return NullField("stats.name");
            if (stat.Kind is null) return NullField("stats.kind");
            if (stat.RankName is null) return NullField("stats.rankName");
        }

        if (item.Effects.Any(e => e is null)) return NullField("effects");
        if (item.OtherLines.Any(e => e is null)) return NullField("otherLines");
        if (item.CanBe.Any(e => e is null)) return NullField("canBe");
        if (item.Blessings.Any(e => e is null)) return NullField("blessings");
        return null;
    }

    private static string NullField(string field) => $"null field: {field}";

    private static string? KeyFormat(SeenItem item) =>
        item.Key.Length == 64 && item.Key.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f') ? null : "bad key";

    private static string? Characters(SeenItem item)
    {
        foreach (var (field, text) in Strings(item))
        {
            if (HasForbidden(text)) return $"forbidden character: {field}";
        }

        return null;
    }

    private static IEnumerable<(string Field, string Text)> Strings(SeenItem item)
    {
        yield return ("name", item.Name);
        yield return ("description", item.Description);
        foreach (var stat in item.Stats)
        {
            yield return ("stats.name", stat.Name);
            yield return ("stats.kind", stat.Kind);
            yield return ("stats.rankName", stat.RankName);
        }

        foreach (var text in item.Effects) yield return ("effects", text);
        foreach (var text in item.OtherLines) yield return ("otherLines", text);
        foreach (var text in item.CanBe) yield return ("canBe", text);
        foreach (var text in item.Blessings) yield return ("blessings", text);
    }

    private static bool HasForbidden(string text)
    {
        var remaining = text.AsSpan();
        while (!remaining.IsEmpty)
        {
            if (Rune.DecodeFromUtf16(remaining, out var rune, out var consumed) != OperationStatus.Done)
            {
                return true; // lone surrogate
            }

            if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control
                or UnicodeCategory.Format
                or UnicodeCategory.PrivateUse
                or UnicodeCategory.Surrogate
                or UnicodeCategory.OtherNotAssigned)
            {
                return true;
            }

            remaining = remaining[consumed..];
        }

        return false;
    }

    private static string? Sizes(SeenItem item)
    {
        if (item.Name.Length is < 1 or > MaxNameLength) return "name length";
        if (item.Description.Length > MaxStringLength) return "too long: description";
        if (item.Stats.Count > MaxListCount) return "too many: stats";
        if (item.Effects.Count > MaxListCount) return "too many: effects";
        if (item.OtherLines.Count > MaxListCount) return "too many: otherLines";
        if (item.CanBe.Count > MaxCanBeCount) return "too many: canBe";
        if (item.Blessings.Count > MaxBlessingCount) return "too many: blessings";

        foreach (var stat in item.Stats)
        {
            if (stat.Name.Length > MaxStringLength) return "too long: stats.name";
            if (stat.Kind.Length > MaxStringLength) return "too long: stats.kind";
            if (stat.RankName.Length > MaxStringLength) return "too long: stats.rankName";
        }

        if (item.Effects.Any(e => e.Length > MaxStringLength)) return "too long: effects";
        if (item.OtherLines.Any(e => e.Length > MaxStringLength)) return "too long: otherLines";
        if (item.CanBe.Any(e => e.Length > MaxStringLength)) return "too long: canBe";
        if (item.Blessings.Any(e => e.Length > MaxStringLength)) return "too long: blessings";
        return null;
    }

    private static string? Enums(SeenItem item)
    {
        if (item.Stats.Any(s => !Kinds.Contains(s.Kind, StringComparer.Ordinal))) return "unknown kind";
        if (item.CanBe.Any(c => !CanBeValues.Contains(c, StringComparer.Ordinal))) return "unknown canBe";

        var canBeIndexes = item.CanBe.Select(c => Array.IndexOf(CanBeValues, c)).ToArray();
        if (!StrictlyIncreasing(canBeIndexes)) return "canBe order";

        if (item.Blessings.Any(b => !BlessingValues.Contains(b, StringComparer.Ordinal))) return "unknown blessing";

        var blessingIndexes = item.Blessings.Select(b => Array.IndexOf(BlessingValues, b)).ToArray();
        return StrictlyIncreasing(blessingIndexes) ? null : "blessings order";
    }

    // BlessingValues is already in ordinal order, so an index check is a sorted-and-unique check.
    private static bool StrictlyIncreasing(int[] indexes) =>
        indexes.Zip(indexes.Skip(1), (a, b) => a < b).All(ok => ok);

    private static string? Shape(SeenItem item)
    {
        if (!item.StatsKnown)
        {
            if (item.Description.Length > 0
                || item.Stats.Count > 0
                || item.Effects.Count > 0
                || item.OtherLines.Count > 0
                || item.CanBe.Count > 0)
            {
                return "placeholder has content";
            }

            return item.Blessings.Count == 0 ? "placeholder without blessing" : null;
        }

        return item.Stats.Count == 0 ? "no stats" : null;
    }

    private string? Times(SeenItem item)
    {
        if (item.FirstSeen > item.LastSeen) return "time order";

        var limit = time.GetUtcNow() + ClockSkew;
        if (item.FirstSeen > limit || item.LastSeen > limit) return "time in future";
        if (item.FirstSeen < Earliest || item.LastSeen < Earliest) return "time out of range";
        return null;
    }

    private string? Sprite(SeenItem item) =>
        item.Sprite is { } sprite && (sprite < 0 || sprite >= limits.SpriteMaxExclusive) ? "sprite out of range" : null;

    private static string? KeyMatch(SeenItem item) => item.Key == SeenItemKey.For(item) ? null : "key mismatch";
}
