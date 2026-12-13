// Data-driven checks of every case in Fixtures/three-r186/color.json (plan m10a A17): all 148 CSS names, hex
// values, CSS style strings, HSL round trips and the sRGB transfer functions, as three.js r186 computes them with
// ColorManagement enabled (sRGB inputs, linear-sRGB working space). Same tolerance rule as MathFixtureTests; hex
// values and hex strings must match exactly.

using System.Text.Json;
using Xunit;
using static Ravia.Three.Tests.Fixtures.FixtureLoader;

namespace Ravia.Three.Tests.Math;

[Collection(ColorManagementCollection.Name)]
public sealed class ColorFixtureTests
{
    private static JsonElement Fixture => Load("color");

    [Fact]
    public void EveryCssNameMatches()
    {
        Assert.True(ColorManagement.Enabled);
        int count = 0;
        foreach (JsonElement record in Fixture.GetProperty("names").EnumerateArray())
        {
            string name = record.GetProperty("name").GetString()!;
            Assert.True(Color.Names.TryGetNamedColor(name, out int hex), $"name {name} missing");
            Assert.Equal(record.GetProperty("hex").GetInt32(), hex);
            Assert.True(Color.Names.TryGetNamedColor(name.ToUpperInvariant(), out int upper), $"name {name} (upper case) missing");
            Assert.Equal(hex, upper);
            CheckRecord(record, new Color(name), $"name {name}");
            count++;
        }

        Assert.Equal(148, count);
        Assert.Equal(148, Color.Names.Count);
    }

    [Fact]
    public void EveryHexMatches()
    {
        foreach (JsonElement record in Fixture.GetProperty("hexes").EnumerateArray())
        {
            int hex = record.GetProperty("hex").GetInt32();
            CheckRecord(record, new Color(hex), $"hex 0x{hex:x6}");
        }
    }

    [Fact]
    public void EveryStyleMatches()
    {
        foreach (JsonElement record in Fixture.GetProperty("styles").EnumerateArray())
        {
            string style = record.GetProperty("style").GetString()!;
            Color c = new(0x123456);
            c.SetStyle(style);
            CheckRecord(record, c, $"style '{style}'");
        }
    }

    [Fact]
    public void EveryHslRoundTripMatches()
    {
        foreach (JsonElement record in Fixture.GetProperty("hsl").EnumerateArray())
        {
            float h = F(record.GetProperty("h")), s = F(record.GetProperty("s")), l = F(record.GetProperty("l"));
            string context = $"hsl({h}, {s}, {l})";
            Color c = new();
            c.SetHSL(h, s, l);
            CheckRecord(record, c, context);

            HSL back = default;
            c.GetHSL(ref back);
            JsonElement expected = record.GetProperty("back");
            MathFixtureTests.Near(expected[0].GetDouble(), back.H, context + " back.h");
            MathFixtureTests.Near(expected[1].GetDouble(), back.S, context + " back.s");
            MathFixtureTests.Near(expected[2].GetDouble(), back.L, context + " back.l");
        }
    }

    [Fact]
    public void TransferFunctionsMatch()
    {
        int count = 0;
        foreach (JsonElement record in Fixture.GetProperty("transfer").EnumerateArray())
        {
            float v = F(record.GetProperty("v"));
            MathFixtureTests.Near(record.GetProperty("srgbToLinear").GetDouble(), ColorManagement.SRGBToLinear(v), $"SRGBToLinear({v})");
            MathFixtureTests.Near(record.GetProperty("linearToSrgb").GetDouble(), ColorManagement.LinearToSRGB(v), $"LinearToSRGB({v})");
            count++;
        }

        Assert.Equal(21, count);
    }

    private static void CheckRecord(JsonElement record, in Color actual, string context)
    {
        MathFixtureTests.Near(record.GetProperty("r").GetDouble(), actual.R, context + " r");
        MathFixtureTests.Near(record.GetProperty("g").GetDouble(), actual.G, context + " g");
        MathFixtureTests.Near(record.GetProperty("b").GetDouble(), actual.B, context + " b");
        Assert.True(record.GetProperty("hex").GetInt32() == actual.GetHex(), $"{context} hex: expected {record.GetProperty("hex").GetInt32():x6}, got {actual.GetHex():x6}");
        Span<char> buffer = stackalloc char[6];
        string expectedHex = record.GetProperty("hexString").GetString()!;
        Assert.True(actual.GetHexString(buffer).SequenceEqual(expectedHex), $"{context} hexString: expected {expectedHex}");
        Assert.Equal(expectedHex, actual.GetHexString());
    }
}
