using TheLastGate.Items.Seen;

namespace SeenItems.Tests;

/// <summary>The records from the guide (sections 3.4 and 4), as Core types.</summary>
public static class Samples
{
    private static readonly DateTimeOffset PickAxeFirstSeen = DateTimeOffset.Parse("2026-12-06T00:45:54.1396664+00:00");
    private static readonly DateTimeOffset PickAxeLastSeen = DateTimeOffset.Parse("2026-12-06T03:58:24.248412+00:00");
    private static readonly DateTimeOffset RamsaySeen = DateTimeOffset.Parse("2026-12-06T17:18:42.2113912+00:00");

    public static SeenItem PickAxe() => new(
        "bc7e31978e28bbdbe47594173f9a2fd2852b351e21d93703f40d2fdfca5e5566",
        "Pick-Axe",
        true,
        "A huge pick axe.",
        [
            new SeenStat("Agility", "Plain", 0, 0, 8, ""),
            new SeenStat("Strength", "Plain", 0, 0, 8, ""),
            new SeenStat("Weapon Value", "Plain", 8, 0, null, ""),
            new SeenStat("Complexity", "Single", 10, 0, null, ""),
        ],
        [],
        [],
        ["CanWhetstone", "CannotSoulstone", "CannotEnchant"],
        ["Osiris"],
        PickAxeFirstSeen,
        PickAxeLastSeen,
        2710,
        "",
        "Pick-Axe",
        "");

    public static SeenItem Ramsay() => new(
        "7fae371073cbd539a5c9b0ce0b6acb385410f97be51e4369c14e651b17da02cc",
        "The Ramsay",
        false,
        "",
        [],
        [],
        [],
        [],
        ["Osiris"],
        RamsaySeen,
        RamsaySeen,
        null,
        "",
        "The Ramsay",
        "");

    public static SeenItem TestSword() => new(
        "a37b9f31ac917daeba7b31a029b9c8aee5466d7cb6b88fbb43c25c9d8c8b3bb0",
        "Test Sword",
        true,
        "A test blade.",
        [
            new SeenStat("Strength", "Plain", 2, 0, 10, ""),
            new SeenStat("Min. Rank", "Rank", 5, 0, null, "Sergeant"),
        ],
        ["Effect one.", "Effect two."],
        [],
        ["CanWhetstone", "CanSoulstone"],
        [],
        PickAxeFirstSeen,
        PickAxeLastSeen,
        null,
        "",
        "Test Sword",
        "");

    /// <summary>Rebuilds a sample with the given fields replaced and its key recomputed.</summary>
    public static SeenItem With(
        SeenItem item,
        string? name = null,
        bool? statsKnown = null,
        string? description = null,
        IReadOnlyList<SeenStat>? stats = null,
        IReadOnlyList<string>? effects = null,
        IReadOnlyList<string>? otherLines = null,
        IReadOnlyList<string>? canBe = null,
        IReadOnlyList<string>? blessings = null,
        DateTimeOffset? firstSeen = null,
        DateTimeOffset? lastSeen = null)
    {
        var changed = item with
        {
            Name = name ?? item.Name,
            StatsKnown = statsKnown ?? item.StatsKnown,
            Description = description ?? item.Description,
            Stats = stats ?? item.Stats,
            Effects = effects ?? item.Effects,
            OtherLines = otherLines ?? item.OtherLines,
            CanBe = canBe ?? item.CanBe,
            Blessings = blessings ?? item.Blessings,
            FirstSeen = firstSeen ?? item.FirstSeen,
            LastSeen = lastSeen ?? item.LastSeen,
        };
        return (name is null ? changed : changed.WithNameParts()) with { Key = SeenItemKey.For(changed) };
    }
}
