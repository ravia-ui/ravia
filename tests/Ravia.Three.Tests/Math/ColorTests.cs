// Ported from three.js r186 (test/unit/src/math/Color.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Skipped (JS-only): isColor, toJSON (ported as GetHex checks in ToJsonEquivalentGetHex). "iterable" is ported as
// Deconstruct. Like three.js, most tests run with ColorManagement.Enabled = false; the original value is restored
// after every test (Dispose) and the class runs in the serialized ColorManagement collection.
// numEqual (|diff| < 0.1) is ported as NumEqual.

using Xunit;
using static Ravia.Three.Tests.Math.MathConstants;

namespace Ravia.Three.Tests.Math;

[Collection(ColorManagementCollection.Name)]
public sealed class ColorTests : IDisposable
{
    private readonly bool _colorManagementEnabled = ColorManagement.Enabled;

    public void Dispose() => ColorManagement.Enabled = _colorManagementEnabled;

    private static void NumEqual(float actual, float expected) =>
        Assert.True(MathF.Abs(actual - expected) < 0.1f, $"{actual} should be equal to {expected}");

    [Fact]
    public void Instancing()
    {
        ColorManagement.Enabled = false;

        // default ctor
        Color c = new();
        Assert.True(c.R != 0, "Red: " + c.R);
        Assert.True(c.G != 0, "Green: " + c.G);
        Assert.True(c.B != 0, "Blue: " + c.B);

        // rgb ctor
        c = new Color(1, 1, 1);
        Assert.Equal(1, c.R);
        Assert.Equal(1, c.G);
        Assert.Equal(1, c.B);
    }

    [Fact]
    public void ColorNames()
    {
        ColorManagement.Enabled = false;
        Assert.True(Color.Names.TryGetNamedColor("aliceblue", out int hex));
        Assert.Equal(0xF0F8FF, hex);
        Assert.True(Color.Names.TryGetNamedColor("AliceBlue", out hex));
        Assert.Equal(0xF0F8FF, hex);
        Assert.False(Color.Names.TryGetNamedColor("transparent", out _));
        Assert.False(Color.Names.TryGetNamedColor(string.Empty, out _));
        Assert.Equal("aliceblue", Color.Names.NameAt(0));
        Assert.Equal(0x9ACD32, Color.Names.HexAt(Color.Names.Count - 1));
    }

    [Fact]
    public void Set()
    {
        ColorManagement.Enabled = false;
        Color a = new();
        Color b = new(0.5f, 0, 0);
        Color c = new(0xFF0000);
        Color d = new(0, 1.0f, 0);
        Color e = new(0.5f, 0.5f, 0.5f);

        a.Set(b);
        Assert.True(a.Equals(b), "Set with Color instance");

        a.Set(0xFF0000);
        Assert.True(a.Equals(c), "Set with number");

        a.Set("rgb(0,255,0)");
        Assert.True(a.Equals(d), "Set with style");

        a.Set(0.5f, 0.5f, 0.5f);
        Assert.True(a.Equals(e), "Set with r,g,b components");
    }

    [Fact]
    public void SetScalar()
    {
        ColorManagement.Enabled = false;
        Color c = new();
        c.SetScalar(0.5f);
        Assert.Equal(0.5f, c.R);
        Assert.Equal(0.5f, c.G);
        Assert.Equal(0.5f, c.B);
    }

    [Fact]
    public void SetHex()
    {
        ColorManagement.Enabled = false;
        Color c = new();
        c.SetHex(0xFA8072);
        Assert.Equal(0xFA8072, c.GetHex());
        Assert.Equal(0xFA / 255f, c.R);
        Assert.Equal(0x80 / 255f, c.G);
        Assert.Equal(0x72 / 255f, c.B);

        // uint overload (three.js accepts any number)
        c.SetHex(0xFFFA8072u);
        Assert.Equal(0xFA8072, c.GetHex());
    }

    [Fact]
    public void SetRGB()
    {
        ColorManagement.Enabled = true;
        Color c = new();
        c.SetRGB(0.3f, 0.5f, 0.7f);
        Assert.Equal(0.3f, c.R);
        Assert.Equal(0.5f, c.G);
        Assert.Equal(0.7f, c.B);

        c.SetRGB(0.3f, 0.5f, 0.7f, ColorSpace.SRGB);
        Assert.Equal(0.073, c.R, 3);
        Assert.Equal(0.214, c.G, 3);
        Assert.Equal(0.448, c.B, 3);
    }

    [Fact]
    public void SetHSL()
    {
        ColorManagement.Enabled = false;
        Color c = new();
        HSL hsl = default;
        c.SetHSL(0.75f, 1.0f, 0.25f);
        c.GetHSL(ref hsl);
        Assert.Equal(0.75f, hsl.H);
        Assert.Equal(1.00f, hsl.S);
        Assert.Equal(0.25f, hsl.L);
    }

    [Fact]
    public void SetStyle()
    {
        ColorManagement.Enabled = false;
        Color a = new();
        Color b = new(8 / 255f, 25 / 255f, 178 / 255f);
        a.SetStyle("rgb(8,25,178)");
        Assert.True(a.Equals(b), "Passed");

        b = new Color(8 / 255f, 25 / 255f, 178 / 255f);
        a.SetStyle("rgba(8,25,178,200)");
        Assert.True(a.Equals(b), "Passed");

        HSL hsl = default;
        a.SetStyle("hsl(270,50%,75%)");
        a.GetHSL(ref hsl);
        Assert.Equal(0.75f, hsl.H);
        Assert.Equal(0.5f, hsl.S);
        Assert.Equal(0.75f, hsl.L);

        hsl = default;
        a.SetStyle("hsl(270,50%,75%)");
        a.GetHSL(ref hsl);
        Assert.Equal(0.75f, hsl.H);
        Assert.Equal(0.5f, hsl.S);
        Assert.Equal(0.75f, hsl.L);

        a.SetStyle("#F8A");
        Assert.Equal(0xFF / 255f, a.R);
        Assert.Equal(0x88 / 255f, a.G);
        Assert.Equal(0xAA / 255f, a.B);

        a.SetStyle("#F8ABC1");
        Assert.Equal(0xF8 / 255f, a.R);
        Assert.Equal(0xAB / 255f, a.G);
        Assert.Equal(0xC1 / 255f, a.B);

        a.SetStyle("aliceblue");
        Assert.Equal(0xF0 / 255f, a.R);
        Assert.Equal(0xF8 / 255f, a.G);
        Assert.Equal(0xFF / 255f, a.B);
    }

    [Fact]
    public void SetStyleRejectsWhatThreeJsRejects()
    {
        // Not in three.js's suite: unknown or malformed styles leave the color unchanged, like three.js.
        ColorManagement.Enabled = false;
        string[] invalid =
        [
            "transparent", "#12", "#1234", "#ggg", "RGB(1,2,3)", "rgb(1,2)", "rgb(1.5,2,3)", "rgb(1%,2,3%)",
            "hsl(1,2,3)", "hsl(1.,2%,3%)", "cmyk(1,2,3,4)", "rgb(1,2,3,)", string.Empty, "rgb(1,2,3", "  red",
        ];
        foreach (string style in invalid)
        {
            Color c = new(0x123456);
            c.SetStyle(style);
            Assert.True(c.GetHex() == 0x123456, $"'{style}' should leave the color unchanged");
        }

        Color d = new(0x123456);
        d.SetStyle((string?)null);
        d.Set((string?)null);
        d.SetColorName((string?)null);
        Assert.Equal(0x123456, d.GetHex());

        // three.js's regex only anchors the start, so trailing text after ')' is ignored.
        d.SetStyle("rgb(255,0,0) trailing");
        Assert.Equal(0xFF0000, d.GetHex());

        // Out-of-range integers clamp like Math.min( 255, ... ), alpha accepts '.5'.
        d.SetStyle("rgba(999, 0, 0, .5)");
        Assert.Equal(0xFF0000, d.GetHex());
        d.SetStyle("hsl(.5, 0%, 100%)");
        Assert.Equal(0xFFFFFF, d.GetHex());
    }

    [Fact]
    public void SetColorName()
    {
        ColorManagement.Enabled = false;
        Color c = new();
        ref Color res = ref c.SetColorName("aliceblue");
        Assert.Equal(0xF0F8FF, c.GetHex());
        res.R = 0;
        Assert.True(c.R == 0, "Returns Self");
    }

    [Fact]
    public void Clone()
    {
        ColorManagement.Enabled = false;
        Color c = new("teal");
        Color c2 = c.Clone();
        Assert.Equal(0x008080, c2.GetHex());
    }

    [Fact]
    public void Copy()
    {
        ColorManagement.Enabled = false;
        Color a = new("teal");
        Color b = new();
        b.Copy(a);
        Assert.Equal(0x00 / 255f, b.R);
        Assert.Equal(0x80 / 255f, b.G);
        Assert.Equal(0x80 / 255f, b.B);
    }

    [Fact]
    public void CopySRGBToLinear()
    {
        ColorManagement.Enabled = false;
        Color c = new();
        Color c2 = new();
        c2.SetRGB(0.3f, 0.5f, 0.9f);
        c.CopySRGBToLinear(c2);
        NumEqual(c.R, 0.09f);
        NumEqual(c.G, 0.25f);
        NumEqual(c.B, 0.81f);
    }

    [Fact]
    public void CopyLinearToSRGB()
    {
        ColorManagement.Enabled = false;
        Color c = new();
        Color c2 = new();
        c2.SetRGB(0.09f, 0.25f, 0.81f);
        c.CopyLinearToSRGB(c2);
        NumEqual(c.R, 0.3f);
        NumEqual(c.G, 0.5f);
        NumEqual(c.B, 0.9f);
    }

    [Fact]
    public void ConvertSRGBToLinear()
    {
        ColorManagement.Enabled = false;
        Color c = new();
        c.SetRGB(0.3f, 0.5f, 0.9f);
        c.ConvertSRGBToLinear();
        NumEqual(c.R, 0.09f);
        NumEqual(c.G, 0.25f);
        NumEqual(c.B, 0.81f);
    }

    [Fact]
    public void ConvertLinearToSRGB()
    {
        ColorManagement.Enabled = false;
        Color c = new();
        c.SetRGB(4, 9, 16);
        c.ConvertLinearToSRGB();
        NumEqual(c.R, 1.82f);
        NumEqual(c.G, 2.58f);
        NumEqual(c.B, 3.29f);
    }

    [Fact]
    public void GetHex()
    {
        ColorManagement.Enabled = false;
        Color c = new("red");
        Assert.Equal(0xFF0000, c.GetHex());
    }

    [Fact]
    public void GetHexString()
    {
        ColorManagement.Enabled = false;
        Color c = new("tomato");
        Assert.Equal("ff6347", c.GetHexString());

        Span<char> buffer = stackalloc char[8];
        Assert.Equal("ff6347", new string(c.GetHexString(buffer)));
        Assert.Throws<ArgumentException>(() => { new Color().GetHexString(new char[5]); });
    }

    [Fact]
    public void GetHSL()
    {
        ColorManagement.Enabled = false;
        Color c = new(0x80ffff);
        HSL hsl = default;
        c.GetHSL(ref hsl);
        Assert.Equal(0.5f, hsl.H);
        Assert.Equal(1.0f, hsl.S);
        Assert.Equal(0.75, MathF.Round(hsl.L * 100) / 100, 6);
    }

    [Fact]
    public void GetRGB()
    {
        ColorManagement.Enabled = true;
        Color c = new("plum");
        Color t = new(0, 0, 0);

        c.GetRGB(ref t);
        Assert.Equal(0.723, t.R, 3);
        Assert.Equal(0.352, t.G, 3);
        Assert.Equal(0.723, t.B, 3);

        c.GetRGB(ref t, ColorSpace.SRGB);
        Assert.Equal(221 / 255.0, t.R, 3);
        Assert.Equal(160 / 255.0, t.G, 3);
        Assert.Equal(221 / 255.0, t.B, 3);
    }

    [Fact]
    public void GetStyle()
    {
        ColorManagement.Enabled = true;
        Color c = new("plum");
        Assert.Equal("rgb(221,160,221)", c.GetStyle());
        Assert.StartsWith("color(srgb-linear 0.723 0.352 0.723", c.GetStyle(ColorSpace.LinearSRGB), StringComparison.Ordinal);
    }

    [Fact]
    public void OffsetHSL()
    {
        ColorManagement.Enabled = false;
        Color a = new("hsl(120,50%,50%)");
        Color b = new(0.36f, 0.84f, 0.648f);

        a.OffsetHSL(0.1f, 0.1f, 0.1f);

        Assert.True(MathF.Abs(a.R - b.R) <= Eps, "Check r");
        Assert.True(MathF.Abs(a.G - b.G) <= Eps, "Check g");
        Assert.True(MathF.Abs(a.B - b.B) <= Eps, "Check b");
    }

    [Fact]
    public void Add()
    {
        ColorManagement.Enabled = false;
        Color a = new(0x0000FF);
        Color b = new(0xFF0000);
        Color c = new(0xFF00FF);
        a.Add(b);
        Assert.True(a.Equals(c), "Check new value");
    }

    [Fact]
    public void AddColors()
    {
        ColorManagement.Enabled = false;
        Color a = new(0x0000FF);
        Color b = new(0xFF0000);
        Color c = new(0xFF00FF);
        Color d = new();
        d.AddColors(a, b);
        Assert.True(d.Equals(c), "Passed");
    }

    [Fact]
    public void AddScalar()
    {
        ColorManagement.Enabled = false;
        Color a = new(0.1f, 0.0f, 0.0f);
        Color b = new(0.6f, 0.5f, 0.5f);
        a.AddScalar(0.5f);
        Assert.True(a.Equals(b), "Check new value");
    }

    [Fact]
    public void Sub()
    {
        ColorManagement.Enabled = false;
        Color a = new(0x0000CC);
        Color b = new(0xFF0000);
        Color c = new(0x0000AA);
        a.Sub(b);
        Assert.Equal(0xCC, a.GetHex());
        a.Sub(c);
        Assert.Equal(0x22, a.GetHex());
    }

    [Fact]
    public void Multiply()
    {
        ColorManagement.Enabled = false;
        Color a = new(1, 0, 0.5f);
        Color b = new(0.5f, 1, 0.5f);
        Color c = new(0.5f, 0, 0.25f);
        a.Multiply(b);
        Assert.True(a.Equals(c), "Check new value");
    }

    [Fact]
    public void MultiplyScalar()
    {
        ColorManagement.Enabled = false;
        Color a = new(0.25f, 0, 0.5f);
        Color b = new(0.5f, 0, 1);
        a.MultiplyScalar(2);
        Assert.True(a.Equals(b), "Check new value");
    }

    [Fact]
    public void Lerp()
    {
        ColorManagement.Enabled = false;
        Color c = new();
        Color c2 = new();
        c.SetRGB(0, 0, 0);
        c.Lerp(c2, 0.2f);
        Assert.Equal(0.2f, c.R);
        Assert.Equal(0.2f, c.G);
        Assert.Equal(0.2f, c.B);
    }

    [Fact]
    public void LerpColorsAndLerpHSL()
    {
        // Not in three.js's suite (no test for lerpColors/lerpHSL): behaviour from the three.js source.
        ColorManagement.Enabled = false;
        Color c = new();
        c.LerpColors(new Color(0, 0, 0), new Color(1, 0.5f, 0), 0.5f);
        Assert.Equal(new Color(0.5f, 0.25f, 0), c);

        Color red = new();
        red.SetHSL(0, 1, 0.5f);
        Color blue = new();
        blue.SetHSL(2 / 3f, 1, 0.5f);
        red.LerpHSL(blue, 0.5f);
        HSL hsl = default;
        red.GetHSL(ref hsl);
        Assert.Equal(1 / 3f, hsl.H, 5);
        Assert.Equal(1, hsl.S, 5);
        Assert.Equal(0.5f, hsl.L, 5);
    }

    [Fact]
    public void SetFromVector3AndApplyMatrix3()
    {
        // Not in three.js's suite: behaviour from the three.js source.
        ColorManagement.Enabled = false;
        Color c = new();
        c.SetFromVector3(new Vector3(0.1f, 0.2f, 0.3f));
        Assert.Equal(new Color(0.1f, 0.2f, 0.3f), c);

        Matrix3 m = new();
        m.Set(0, 0, 1, 0, 1, 0, 1, 0, 0);
        c.ApplyMatrix3(m);
        Assert.Equal(new Color(0.3f, 0.2f, 0.1f), c);

        Vector3 v = default;
        v.SetFromColor(c);
        Assert.Equal(new Vector3(0.3f, 0.2f, 0.1f), v);
    }

    [Fact]
    public void EqualsTest()
    {
        ColorManagement.Enabled = false;
        Color a = new(0.5f, 0.0f, 1.0f);
        Color b = new(0.5f, 1.0f, 0.0f);

        Assert.Equal(a.R, b.R);
        Assert.NotEqual(a.G, b.G);
        Assert.NotEqual(a.B, b.B);

        Assert.False(a.Equals(b), "equals(): a not equal b");
        Assert.False(b.Equals(a), "equals(): b not equal a");

        a.Copy(b);
        Assert.Equal(a.R, b.R);
        Assert.Equal(a.G, b.G);
        Assert.Equal(a.B, b.B);

        Assert.True(a.Equals(b), "equals() after copy(): a equals b");
        Assert.True(b.Equals(a), "equals() after copy(): b equals a");
        Assert.True(a.Equals((object)b));
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
    }

    [Fact]
    public void FromArray()
    {
        ColorManagement.Enabled = false;
        Color a = new();
        float[] array = [0.5f, 0.6f, 0.7f, 0, 1, 0];

        a.FromArray(array);
        Assert.Equal(0.5f, a.R);
        Assert.Equal(0.6f, a.G);
        Assert.Equal(0.7f, a.B);

        a.FromArray(array, 3);
        Assert.Equal(0, a.R);
        Assert.Equal(1, a.G);
        Assert.Equal(0, a.B);
    }

    [Fact]
    public void ToArray()
    {
        ColorManagement.Enabled = false;
        const float r = 0.5f, g = 1.0f, b = 0.0f;
        Color a = new(r, g, b);

        float[] array = a.ToArray();
        Assert.Equal(r, array[0]);
        Assert.Equal(g, array[1]);
        Assert.Equal(b, array[2]);

        array = new float[3];
        a.ToArray(array);
        Assert.Equal(r, array[0]);
        Assert.Equal(g, array[1]);
        Assert.Equal(b, array[2]);

        array = new float[4];
        a.ToArray(array, 1);
        Assert.Equal(0, array[0]);
        Assert.Equal(r, array[1]);
        Assert.Equal(g, array[2]);
        Assert.Equal(b, array[3]);
    }

    [Fact]
    public void ToJsonEquivalentGetHex()
    {
        ColorManagement.Enabled = false;
        Assert.Equal(0x000000, new Color(0.0f, 0.0f, 0.0f).GetHex());
        Assert.Equal(0x008000, new Color(0.0f, 0.5f, 0.0f).GetHex());
        Assert.Equal(0xFF0000, new Color(1.0f, 0.0f, 0.0f).GetHex());
        Assert.Equal(0xFFFFFF, new Color(1.0f, 1.0f, 1.0f).GetHex());
    }

    [Fact]
    public void CopyHex()
    {
        ColorManagement.Enabled = false;
        Color c = new();
        Color c2 = new(0xF5FFFA);
        c.Copy(c2);
        Assert.Equal(c2.GetHex(), c.GetHex());
    }

    [Fact]
    public void CopyColorString()
    {
        ColorManagement.Enabled = false;
        Color c = new();
        Color c2 = new("ivory");
        c.Copy(c2);
        Assert.Equal(c2.GetHex(), c.GetHex());
    }

    [Fact]
    public void SetWithNum()
    {
        ColorManagement.Enabled = false;
        Color c = new();
        c.Set(0xFF0000);
        Assert.Equal(1, c.R);
        Assert.Equal(0, c.G);
        Assert.Equal(0, c.B);
    }

    [Fact]
    public void SetWithString()
    {
        ColorManagement.Enabled = false;
        Color c = new();
        c.Set("silver");
        Assert.Equal(0xC0C0C0, c.GetHex());
    }

    [Theory]
    [InlineData("rgb(255,0,0)")] // setStyleRGBRed
    [InlineData("rgba(255,0,0,0.5)")] // setStyleRGBARed
    [InlineData("rgb( 255 , 0,   0 )")] // setStyleRGBRedWithSpaces
    [InlineData("rgba( 255,  0,  0  , 1 )")] // setStyleRGBARedWithSpaces
    [InlineData("hsl(360,100%,50%)")] // setStyleHSLRed
    [InlineData("hsla(360,100%,50%,0.5)")] // setStyleHSLARed
    [InlineData("hsl(360,  100% , 50% )")] // setStyleHSLRedWithSpaces
    [InlineData("hsla( 360,  100% , 50%,  0.5 )")] // setStyleHSLARedWithSpaces
    [InlineData("hsl(360,100.0%,50.0%)")] // setStyleHSLRedWithDecimals
    [InlineData("hsla(360,100.0%,50.0%,0.5)")] // setStyleHSLARedWithDecimals
    public void SetStyleRed(string style)
    {
        ColorManagement.Enabled = false;
        Color c = new();
        c.SetStyle(style);
        Assert.Equal(1, c.R);
        Assert.Equal(0, c.G);
        Assert.Equal(0, c.B);
    }

    [Theory]
    [InlineData("rgb(100%,50%,10%)")] // setStyleRGBPercent
    [InlineData("rgba(100%,50%,10%, 0.5)")] // setStyleRGBAPercent
    [InlineData("rgb( 100% ,50%  , 10% )")] // setStyleRGBPercentWithSpaces
    [InlineData("rgba( 100% ,50%  ,  10%, 0.5 )")] // setStyleRGBAPercentWithSpaces
    public void SetStyleRGBPercent(string style)
    {
        ColorManagement.Enabled = false;
        Color c = new();
        c.SetStyle(style);
        Assert.Equal(1, c.R);
        Assert.Equal(0.5f, c.G);
        Assert.Equal(0.1f, c.B);
    }

    [Theory]
    [InlineData("#87CEEB", 0x87CEEB)] // setStyleHexSkyBlue
    [InlineData("#87cEeB", 0x87CEEB)] // setStyleHexSkyBlueMixed
    [InlineData("#F00", 0xFF0000)] // setStyleHex2Olive
    [InlineData("#f00", 0xFF0000)] // setStyleHex2OliveMixed
    [InlineData("powderblue", 0xB0E0E6)] // setStyleColorName
    public void SetStyleHexAndName(string style, int expected)
    {
        ColorManagement.Enabled = false;
        Color c = new();
        c.SetStyle(style);
        Assert.Equal(expected, c.GetHex());
    }

    [Fact]
    public void ImplicitConversions()
    {
        // Ravia addition (plan A3): implicit conversions from hex integers and CSS strings.
        ColorManagement.Enabled = false;
        Color fromHex = 0xFF69B4;
        Color fromName = "hotpink";
        Color fromNull = (string?)null;
        Assert.Equal(0xFF69B4, fromHex.GetHex());
        Assert.Equal(0xFF69B4, fromName.GetHex());
        Assert.Equal(new Color(), fromNull);
        Assert.Equal(new Color(1, 1, 1), new Color((string?)null));
        Assert.Equal(new Color(0xFF69B4u), fromHex);
    }

    [Fact]
    public void Iterable()
    {
        ColorManagement.Enabled = false;
        Color c = new(0.5f, 0.75f, 1);
        (float r, float g, float b) = c;
        Assert.Equal(0.5f, r);
        Assert.Equal(0.75f, g);
        Assert.Equal(1, b);
    }
}
