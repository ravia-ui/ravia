using Xunit;

namespace Ravia.Runtime.Tests.Mobile;

public sealed class SafeAreaAndLifecycleTests
{
    [Fact]
    public void SafeAreaInsets_SanitizesAndComputesEffectiveBottom()
    {
        SafeAreaInsets sanitized = SafeAreaInsets.Sanitize(-5f, float.NaN, 34f, float.PositiveInfinity, 300f);
        Assert.Equal(0f, sanitized.Top);
        Assert.Equal(0f, sanitized.Right);
        Assert.Equal(34f, sanitized.Bottom);
        Assert.Equal(0f, sanitized.Left);
        Assert.Equal(300f, sanitized.KeyboardBottom);
        Assert.Equal(300f, sanitized.EffectiveBottom);
        Assert.False(sanitized.IsZero);

        SafeAreaInsets chromeOnly = SafeAreaInsets.Sanitize(59f, 0f, 34f, 0f, 0f);
        Assert.Equal(34f, chromeOnly.EffectiveBottom);
        Assert.True(SafeAreaInsets.Zero.IsZero);
        Assert.True(chromeOnly.ApproximatelyEquals(new SafeAreaInsets(59.005f, 0f, 34f, 0f, 0f)));
        Assert.False(chromeOnly.ApproximatelyEquals(new SafeAreaInsets(59f, 0f, 34f, 0f, 12f)));
    }
}
