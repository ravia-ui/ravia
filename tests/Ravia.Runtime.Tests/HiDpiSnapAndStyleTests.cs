using Xunit;

namespace Ravia.Runtime.Tests;

public sealed class HiDpiSnapAndStyleTests
{
    [Fact]
    public void FractionalScales_ProduceZeroOnePixelSeams_AndClampHairlines()
    {
        float[] scales = [1.0f, 1.25f, 1.5f, 1.75f, 2.0f, 2.625f];

        foreach (float scale in scales)
        {
            var left = new LayoutBox(10.3f, 5.7f, 33.333332f, 40.25f, 0f, 0f);
            var middle = new LayoutBox(left.X + left.Width, 5.7f, 33.333336f, 40.25f, 0f, 0f);
            var right = new LayoutBox(middle.X + middle.Width, 5.7f, 33.333332f, 40.25f, 0f, 0f);

            PhysicalRect pLeft = HiDpiSnap.SnapRect(left, scale);
            PhysicalRect pMiddle = HiDpiSnap.SnapRect(middle, scale);
            PhysicalRect pRight = HiDpiSnap.SnapRect(right, scale);

            Assert.Equal(pLeft.Right, pMiddle.X);
            Assert.Equal(pMiddle.Right, pRight.X);
            Assert.Equal(pLeft.Bottom, pMiddle.Bottom);

            // Hairline borders never collapse below 1 physical pixel unless motion snapping is relaxed.
            Assert.True(HiDpiSnap.SnapHairline(0.5f, scale) >= 1f);
            Assert.True(HiDpiSnap.SnapHairline(1.0f, scale) >= 1f);
            Assert.Equal(0f, HiDpiSnap.SnapHairline(0f, scale));
            Assert.Equal(0.5f * scale, HiDpiSnap.SnapHairline(0.5f, scale, activeMotionNoSnap: true));

            PhysicalRect motionRect = HiDpiSnap.SnapRect(left, scale, activeMotionNoSnap: true);
            Assert.Equal(left.X * scale, motionRect.X);
        }

        // Style.Default.Inset must use Edges.Auto (NaN) so Taffy maps inset to Auto rather than 0.
        Style def = Style.Default;
        Assert.Equal(Edges.Auto, def.Inset);
        Assert.True(float.IsNaN(def.Inset.Top));
        Assert.True(float.IsNaN(def.Inset.Right));
        Assert.True(float.IsNaN(def.Inset.Bottom));
        Assert.True(float.IsNaN(def.Inset.Left));
    }

    [Fact]
    public void PrimitiveValueTypes_AndThemePalettes_SupportEqualityAndBoundsChecks()
    {
        Dimension px = Dimension.Px(12f);
        Dimension pct = Dimension.Percent(50f);
        Assert.Equal(px, Dimension.Px(12f));
        Assert.NotEqual(px, pct);
        Assert.True(px == Dimension.Px(12f));
        Assert.True(px != pct);
        Assert.Equal(px.GetHashCode(), Dimension.Px(12f).GetHashCode());
        Assert.True(px.Equals((object)Dimension.Px(12f)));

        Edges e1 = Edges.Symmetric(8f, 16f);
        Edges e2 = new(8f, 16f, 8f, 16f);
        Assert.True(e1 == e2);
        Assert.False(e1 != e2);
        Assert.Equal(e1.GetHashCode(), e2.GetHashCode());
        Assert.True(e1.Equals((object)e2));

        Corners c1 = Corners.All(6f);
        Corners c2 = new(6f, 6f, 6f, 6f);
        Assert.True(c1 == c2);
        Assert.False(c1 != c2);
        Assert.Equal(c1.GetHashCode(), c2.GetHashCode());
        Assert.True(c1.Equals((object)c2));

        ColorToken lit = ColorToken.FromRgba(0x11, 0x22, 0x33, 0xFF);
        Assert.True(lit.IsLiteral);
        Assert.Equal(ColorToken.FromHexRgba(0x112233FF), lit);
        Assert.True(lit == ColorToken.FromHexRgba(0x112233FF));
        Assert.True(lit != ColorToken.Transparent);
        Assert.Equal(lit.GetHashCode(), ColorToken.FromHexRgba(0x112233FF).GetHashCode());
        Assert.True(lit.Equals((object)ColorToken.FromHexRgba(0x112233FF)));

        var lb = new LayoutBox(1f, 2f, 3f, 4f, 5f, 6f);
        Assert.True(lb == new LayoutBox(1f, 2f, 3f, 4f, 5f, 6f));
        Assert.False(lb != new LayoutBox(1f, 2f, 3f, 4f, 5f, 6f));
        Assert.True(lb.Equals((object)new LayoutBox(1f, 2f, 3f, 4f, 5f, 6f)));
        Assert.Equal(lb.GetHashCode(), new LayoutBox(1f, 2f, 3f, 4f, 5f, 6f).GetHashCode());

        ThemePalette dark = ThemePalettes.Dark;
        ThemePalette light = ThemePalettes.Light;
        Assert.NotEqual(dark.GetColor(ThemeColorId.AppBackground), light.GetColor(ThemeColorId.AppBackground));
        Assert.NotEqual(dark.GetColor(ThemeColorId.Shadow), light.GetColor(ThemeColorId.Shadow));
        Assert.Equal(new ThemeColorRgba(0f, 0f, 0f, 0f), dark.GetColor(ThemeColorId.Transparent));

        ThemeColorRgba cA = ThemeColorRgba.FromRgba8(10, 20, 30, 255);
        ThemeColorRgba cB = ThemeColorRgba.FromHexRgba(0x0A141EFF);
        Assert.True(cA == cB);
        Assert.False(cA != cB);
        Assert.True(cA.Equals((object)cB));
        Assert.Equal(cA.GetHashCode(), cB.GetHashCode());

        Assert.Throws<ArgumentOutOfRangeException>(() => dark.GetColor(64));
        Assert.Throws<ArgumentOutOfRangeException>(() => dark.SetColor(-1, cA));
    }
}
