using Xunit;

namespace Ravia.Runtime.Tests;

public sealed class Alpha2GapsTests
{
    // ── Must-Fail #3 & #4 (G4): <Image>/<SvgImage> decode ceilings & cache keys ────────────────

    [Fact]
    public void ImageDecodeConstraint_CanonicalBounds_ResizeStability()
    {
        var thumbCap = new ImageDecodeConstraint(decodeWidth: 164, decodeHeight: 232);
        thumbCap.ResolveEffectiveBounds(512, out ushort w1, out ushort h1, out ushort e1);
        thumbCap.ResolveEffectiveBounds(1024, out ushort w2, out ushort h2, out ushort e2);
        // Resize past (164, 232) must canonicalize to the exact same effective bounds (zero cache thrash).
        Assert.Equal((ushort)164, w1);
        Assert.Equal((ushort)232, h1);
        Assert.Equal((ushort)232, e1);
        Assert.Equal((w1, h1, e1), (w2, h2, e2));

        // Smaller 1x layout box clamps tighter than explicit ceiling.
        thumbCap.ResolveEffectiveBounds(128, out ushort wSmall, out ushort hSmall, out ushort eSmall);
        Assert.Equal(((ushort)128, (ushort)128, (ushort)128), (wSmall, hSmall, eSmall));

        // MaxDecodeEdge ceiling only.
        var heroCap = new ImageDecodeConstraint(maxDecodeEdge: 1024);
        heroCap.ResolveEffectiveBounds(2048, out ushort hw, out ushort hh, out ushort he);
        Assert.Equal(((ushort)0, (ushort)0, (ushort)1024), (hw, hh, he));
    }
}
