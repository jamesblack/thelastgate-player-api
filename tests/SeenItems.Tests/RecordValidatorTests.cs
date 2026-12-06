using SeenItems.Api.Upload;
using TheLastGate.Items.Seen;

namespace SeenItems.Tests;

public class RecordValidatorTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-06T18:00:00+00:00");

    private readonly RecordValidator validator = new(new ValidationLimits(), new FixedTime(Now));

    public static TheoryData<string, SeenItem> Broken => new()
    {
        { "null field: key", Samples.PickAxe() with { Key = null! } },
        { "null field: name", Samples.PickAxe() with { Name = null! } },
        { "null field: description", Samples.PickAxe() with { Description = null! } },
        { "null field: stats", Samples.PickAxe() with { Stats = null! } },
        { "null field: effects", Samples.PickAxe() with { Effects = null! } },
        { "null field: otherLines", Samples.PickAxe() with { OtherLines = null! } },
        { "null field: canBe", Samples.PickAxe() with { CanBe = null! } },
        { "null field: blessings", Samples.PickAxe() with { Blessings = null! } },
        { "null field: effects", Samples.TestSword() with { Effects = ["Effect one.", null!] } },
        { "null field: stats", Samples.PickAxe() with { Stats = [null!] } },
        { "null field: stats.name", Samples.PickAxe() with { Stats = [new SeenStat(null!, "Plain", 0, 0, null, "")] } },
        { "null field: stats.kind", Samples.PickAxe() with { Stats = [new SeenStat("A", null!, 0, 0, null, "")] } },
        {
            "null field: stats.rankName",
            Samples.TestSword() with { Stats = [new SeenStat("A", "Rank", 0, 0, null, null!)] }
        },
        { "bad key", Samples.PickAxe() with { Key = "ABC" } },
        { "bad key", Samples.PickAxe() with { Key = Samples.PickAxe().Key.ToUpperInvariant() } },
        { "key mismatch", Samples.PickAxe() with { Key = new string('a', 64) } },
        { "name length", Rekey(Samples.PickAxe() with { Name = "" }) },
        { "name length", Rekey(Samples.PickAxe() with { Name = new string('x', 40) }) },
        { "too long: effects", Rekey(Samples.TestSword() with { Effects = [new string('x', 501)] }) },
        {
            "too many: stats",
            Rekey(Samples.PickAxe() with { Stats = Enumerable.Repeat(Samples.PickAxe().Stats[0], 65).ToList() })
        },
        { "unknown kind", Rekey(Samples.PickAxe() with { Stats = [new SeenStat("A", "Big", 0, 0, null, "")] }) },
        { "unknown canBe", Rekey(Samples.PickAxe() with { CanBe = ["CanFly"] }) },
        { "canBe order", Rekey(Samples.PickAxe() with { CanBe = ["CanEnchant", "CanWhetstone"] }) },
        { "canBe order", Rekey(Samples.PickAxe() with { CanBe = ["CanWhetstone", "CanWhetstone"] }) },
        { "too many: canBe", Rekey(Samples.PickAxe() with { CanBe = [.. Enumerable.Repeat("CanWhetstone", 7)] }) },
        { "blessings order", Samples.PickAxe() with { Blessings = ["Osiris", "Osiris"] } },
        { "blessings order", Samples.PickAxe() with { Blessings = ["Skua", "Gorn"] } },
        { "unknown blessing", Samples.PickAxe() with { Blessings = ["Zeus"] } },
        { "placeholder has content", Rekey(Samples.Ramsay() with { Description = "x" }) },
        { "placeholder without blessing", Samples.Ramsay() with { Blessings = [] } },
        { "no stats", Rekey(Samples.PickAxe() with { Stats = [] }) },
        { "time order", Samples.PickAxe() with { FirstSeen = Samples.PickAxe().LastSeen.AddSeconds(1) } },
        { "time in future", Samples.PickAxe() with { LastSeen = Now.AddMinutes(6) } },
        { "time in future", Samples.PickAxe() with { FirstSeen = Now.AddMinutes(6), LastSeen = Now.AddMinutes(7) } },
        { "time out of range", Samples.PickAxe() with { FirstSeen = default } },
        {
            "time out of range",
            Samples.PickAxe() with
            {
                FirstSeen = DateTimeOffset.Parse("1999-12-31T23:59:59+00:00"),
                LastSeen = DateTimeOffset.Parse("1999-12-31T23:59:59+00:00"),
            }
        },
        { "sprite out of range", Samples.PickAxe() with { Sprite = -1 } },
        { "sprite out of range", Samples.PickAxe() with { Sprite = 133072 } },
        { "forbidden character: description", Rekey(Samples.PickAxe() with { Description = "a\u001db" }) },
        { "forbidden character: name", Rekey(Samples.PickAxe() with { Name = "a\u202Eb" }) },
        { "forbidden character: effects", Rekey(Samples.TestSword() with { Effects = ["a\u200Bb"] }) },
        {
            "forbidden character: stats.name",
            Rekey(Samples.PickAxe() with { Stats = [new SeenStat("a\uE000b", "Plain", 0, 0, null, "")] })
        },
        { "forbidden character: otherLines", Rekey(Samples.PickAxe() with { OtherLines = ["a\uD800b"] }) },
        {
            "forbidden character: stats.rankName",
            Rekey(Samples.PickAxe() with { Stats = [new SeenStat("a", "Rank", 0, 0, null, "\u0007")] })
        },
    };

    [Theory]
    [MemberData(nameof(Broken))]
    public void Rejects_with_exact_reason(string reason, SeenItem item) =>
        Assert.Equal(reason, validator.Validate(item));

    [Fact]
    public void Accepts_the_samples()
    {
        Assert.Null(validator.Validate(Samples.PickAxe()));
        Assert.Null(validator.Validate(Samples.Ramsay()));
        Assert.Null(validator.Validate(Samples.TestSword()));
    }

    [Fact]
    public void Accepts_boundaries_and_a_valid_surrogate_pair()
    {
        Assert.Null(validator.Validate(Samples.TestSword() with { LastSeen = Now.AddMinutes(5) }));
        Assert.Null(validator.Validate(Samples.PickAxe() with { Sprite = 0 }));
        Assert.Null(validator.Validate(Samples.PickAxe() with { Sprite = 133071 }));
        Assert.Null(validator.Validate(Rekey(Samples.TestSword() with { Effects = ["a\U0001F600b"] })));
        Assert.Null(validator.Validate(Rekey(Samples.TestSword() with { Effects = [new string('x', 500)] })));
        Assert.Null(validator.Validate(Rekey(Samples.PickAxe() with { Name = new string('x', 39) })));
    }

    [Fact]
    public void Ignores_uploaded_name_parts()
    {
        Assert.Null(validator.Validate(Samples.PickAxe() with { Prefix = "\u001d", BaseName = null, Suffix = "x" }));
    }

    private static SeenItem Rekey(SeenItem item) => item with { Key = SeenItemKey.For(item) };

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
