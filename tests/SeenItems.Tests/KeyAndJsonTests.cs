using System.Text.Json;
using SeenItems.Api.Json;
using TheLastGate.Items.Seen;

namespace SeenItems.Tests;

public class KeyAndJsonTests
{
    private const string PickAxeJson = """
        {
          "key": "bc7e31978e28bbdbe47594173f9a2fd2852b351e21d93703f40d2fdfca5e5566",
          "name": "Pick-Axe",
          "statsKnown": true,
          "description": "A huge pick axe.",
          "stats": [
            { "name": "Agility", "kind": "Plain", "passive": 0, "active": 0, "required": 8, "rankName": "" },
            { "name": "Strength", "kind": "Plain", "passive": 0, "active": 0, "required": 8, "rankName": "" },
            { "name": "Weapon Value", "kind": "Plain", "passive": 8, "active": 0, "required": null, "rankName": "" },
            { "name": "Complexity", "kind": "Single", "passive": 10, "active": 0, "required": null, "rankName": "" }
          ],
          "effects": [],
          "otherLines": [],
          "canBe": ["CanWhetstone", "CannotSoulstone", "CannotEnchant"],
          "blessings": ["Osiris"],
          "firstSeen": "2026-12-06T00:45:54.1396664+00:00",
          "lastSeen": "2026-12-06T03:58:24.248412+00:00",
          "sprite": 2710,
          "prefix": "",
          "baseName": "Pick-Axe",
          "suffix": ""
        }
        """;

    [Fact]
    public void Key_vectors_match_guide()
    {
        Assert.Equal(
            "7fae371073cbd539a5c9b0ce0b6acb385410f97be51e4369c14e651b17da02cc",
            SeenItemKey.For(Samples.Ramsay()));
        Assert.Equal(
            "bc7e31978e28bbdbe47594173f9a2fd2852b351e21d93703f40d2fdfca5e5566",
            SeenItemKey.For(Samples.PickAxe()));
        Assert.Equal(
            "a37b9f31ac917daeba7b31a029b9c8aee5466d7cb6b88fbb43c25c9d8c8b3bb0",
            SeenItemKey.For(Samples.TestSword()));
    }

    [Fact]
    public void Deserializes_guide_example()
    {
        var actual = JsonSerializer.Deserialize<SeenItem>(PickAxeJson, SeenJson.Options)!;
        var expected = Samples.PickAxe();

        Assert.Equal(expected.Key, actual.Key);
        Assert.Equal(expected.Name, actual.Name);
        Assert.Equal(expected.StatsKnown, actual.StatsKnown);
        Assert.Equal(expected.Description, actual.Description);
        Assert.Equal(expected.Stats, actual.Stats);
        Assert.Equal(expected.Effects, actual.Effects);
        Assert.Equal(expected.OtherLines, actual.OtherLines);
        Assert.Equal(expected.CanBe, actual.CanBe);
        Assert.Equal(expected.Blessings, actual.Blessings);
        Assert.Equal(expected.FirstSeen, actual.FirstSeen);
        Assert.Equal(expected.LastSeen, actual.LastSeen);
        Assert.Equal(expected.Sprite, actual.Sprite);
        Assert.Equal(expected.Prefix, actual.Prefix);
        Assert.Equal(expected.BaseName, actual.BaseName);
        Assert.Equal(expected.Suffix, actual.Suffix);
        Assert.Null(actual.Stats[2].Required);
        Assert.Equal(2710, actual.Sprite);
    }

    [Fact]
    public void Serializes_in_upload_shape()
    {
        var json = JsonSerializer.Serialize(Samples.PickAxe(), SeenJson.Options);

        Assert.Contains("\"statsKnown\":true", json);
        Assert.Contains("\"kind\":\"Plain\"", json);
        Assert.Contains("\"required\":null", json);
        Assert.Contains("\"firstSeen\":\"2026-12-06T00:45:54.1396664+00:00\"", json);
        Assert.Contains("\"lastSeen\":\"2026-12-06T03:58:24.248412+00:00\"", json);
    }
}
