using Xunit;

namespace Ravia.Runtime.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class Wave3ALottieAndCanvasCoverageTests
{
    [Fact]
    public void CanvasPath_AllSvgCommands_Shapes_And_MalformedRejection()
    {
        var path = new CanvasPath();
        // Exercise absolute + relative M/m, L/l, H/h, V/v, Q/q, T/t, C/c, S/s, A/a (all flag combinations), Z/z, and implicit repeats.
        const string svg =
            "M 10 10 L 40 10 50 20 l 10 5 H 70 h 10 V 30 v 10 " +
            "Q 90 50 80 70 q -10 10 -20 0 T 40 80 t -15 -5 " +
            "C 20 90 10 90 5 75 c -2 -5 2 -10 5 -15 S 25 45 30 40 s 10 -10 5 -15 " +
            "A 15 10 30 1 1 60 20 a 12 8 -15 0 0 -10 -10 Z " +
            "m 5 5 l 5 0 z";
        Assert.True(CanvasPath.TryParseSvg(svg, path));
        Assert.False(path.IsEmpty);
        Assert.True(path.SegmentCount > 10);
        Assert.True(path.PacketCount > 20);

        CanvasPath parsed = CanvasPath.ParseSvg("M0,0 L10,0 10,10 Z");
        Assert.Equal(4, parsed.SegmentCount);

        // Empty & malformed SVG paths
        var bad = new CanvasPath();
        Assert.True(CanvasPath.TryParseSvg("", bad));
        Assert.True(bad.IsEmpty);
        Assert.True(CanvasPath.TryParseSvg("   ", bad));
        Assert.True(bad.IsEmpty);
        Assert.False(CanvasPath.TryParseSvg("X 10 20", bad));
        Assert.False(CanvasPath.TryParseSvg("M 10", bad));
        Assert.False(CanvasPath.TryParseSvg("A 10 10 0 1", bad));

        // Direct shape builders + ArcTo edge cases (zero radii, identical endpoint, large/small arc)
        path.Clear();
        Assert.True(path.IsEmpty);
        path.AddRect(0f, 0f, 50f, 30f);
        path.AddRoundedRect(5f, 5f, 40f, 20f, 6f);
        path.AddRoundedRect(5f, 5f, 40f, 20f, 0f);
        path.AddOval(10f, 10f, 30f, 20f);
        path.AddCircle(25f, 25f, 12f);
        path.MoveTo(0f, 0f);
        path.ArcTo(0f, 10f, 0f, false, true, 10f, 10f); // zero rx -> line fallback
        path.ArcTo(10f, 10f, 45f, true, false, 10f, 10f); // coincident endpoint -> no-op
        path.ArcTo(2f, 2f, 0f, false, true, 30f, 30f); // tiny radii scaled up
        path.Close();
        Assert.True(path.SegmentCount > 15);
    }

    [Fact]
    public void AnimatedImageTypes_Equality_HashCode_And_Operators()
    {
        var am1 = new AnimatedImageMetadata(100, 80, 50, 40, 4, 0);
        var am2 = new AnimatedImageMetadata(100, 80, 50, 40, 4, 0);
        var am3 = new AnimatedImageMetadata(100, 80, 50, 40, 5, 1);
        Assert.True(am1 == am2);
        Assert.True(am1 != am3);
        Assert.True(am1.Equals((object)am2));
        Assert.False(am1.Equals("x"));
        Assert.Equal(am1.GetHashCode(), am2.GetHashCode());

        var fi1 = new AnimatedImageFrameInfo(33, 64, 64);
        var fi2 = new AnimatedImageFrameInfo(33, 64, 64);
        var fi3 = new AnimatedImageFrameInfo(50, 64, 64);
        Assert.True(fi1 == fi2);
        Assert.True(fi1 != fi3);
        Assert.True(fi1.Equals((object)fi2));
        Assert.False(fi1.Equals(null));
        Assert.Equal(fi1.GetHashCode(), fi2.GetHashCode());

        var cm1 = new CompressedImageMetadata(128, 64, 128, 64, CompressedTextureFormat.Bc7);
        var cm2 = new CompressedImageMetadata(128, 64, 128, 64, CompressedTextureFormat.Bc7);
        var cm3 = new CompressedImageMetadata(128, 64, 128, 64, CompressedTextureFormat.Astc4x4);
        Assert.True(cm1 == cm2);
        Assert.True(cm1 != cm3);
        Assert.True(cm1.Equals((object)cm2));
        Assert.False(cm1.Equals(123));
        Assert.Equal(cm1.GetHashCode(), cm2.GetHashCode());

        // Exercise CanvasPath additional invalid / edge SVG tokens & degenerate calls
        var p = new CanvasPath();
        p.MoveTo(float.NaN, 0f);
        p.LineTo(float.PositiveInfinity, 1f);
        p.QuadTo(0f, 0f, float.NaN, 0f);
        p.CubicTo(0f, 0f, 0f, 0f, float.NaN, 0f);
        p.AddRect(0f, 0f, -5f, 10f);
        p.AddRoundedRect(0f, 0f, -5f, 10f, 4f);
        p.AddOval(0f, 0f, -1f, 10f);
        p.AddCircle(0f, 0f, -2f);
        p.Close();
        Assert.True(p.IsEmpty);
        p.ArcTo(0f, 0f, 0f, false, false, 10f, 10f);
        Assert.False(p.IsEmpty);

        // Scientific notation & negative numbers without separator
        Assert.True(CanvasPath.TryParseSvg("M1e1-2.5e0L.5-.5C1,2 3,4 5,6Q7,8 9,10Z", p));
        Assert.False(p.IsEmpty);
        Assert.False(CanvasPath.TryParseSvg("L 10", p));
        Assert.False(CanvasPath.TryParseSvg("H", p));
        Assert.False(CanvasPath.TryParseSvg("V", p));
        Assert.False(CanvasPath.TryParseSvg("C 1 2 3", p));
        Assert.False(CanvasPath.TryParseSvg("S 1 2", p));
        Assert.False(CanvasPath.TryParseSvg("Q 1 2", p));
        Assert.False(CanvasPath.TryParseSvg("T 1", p));
        Assert.False(CanvasPath.TryParseSvg("A 10 10 0 2 0 20 20", p));
    }
}
