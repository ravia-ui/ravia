using Xunit;

namespace Ravia.Runtime.Tests.Viewports;

public sealed class GpuViewportCoverageTests
{
    [Fact]
    public void ValueTypeHandles_Options_And_DefaultInterfaceMembers_BehaveCorrectly()
    {
        var vh1 = new GpuViewportHandle(1, 2);
        var vh2 = new GpuViewportHandle(1, 2);
        var vh3 = new GpuViewportHandle(2, 2);
        Assert.True(vh1.IsValid);
        Assert.False(GpuViewportHandle.None.IsValid);
        Assert.True(vh1 == vh2);
        Assert.True(vh1 != vh3);
        Assert.True(vh1.Equals((object)vh2));
        Assert.False(vh1.Equals("nope"));
        Assert.Equal(vh1.GetHashCode(), vh2.GetHashCode());

        var ph1 = new GpuPipelineHandle(3, 4);
        var ph2 = new GpuPipelineHandle(3, 4);
        var ph3 = new GpuPipelineHandle(3, 5);
        Assert.True(ph1.IsValid);
        Assert.False(GpuPipelineHandle.None.IsValid);
        Assert.True(ph1 == ph2);
        Assert.True(ph1 != ph3);
        Assert.True(ph1.Equals((object)ph2));
        Assert.False(ph1.Equals(null));
        Assert.Equal(ph1.GetHashCode(), ph2.GetHashCode());

        var bh1 = new GpuBufferHandle(5, 6);
        var bh2 = new GpuBufferHandle(5, 6);
        var bh3 = new GpuBufferHandle(5, 7);
        Assert.True(bh1.IsValid);
        Assert.False(GpuBufferHandle.None.IsValid);
        Assert.True(bh1 == bh2);
        Assert.True(bh1 != bh3);
        Assert.True(bh1.Equals((object)bh2));
        Assert.False(bh1.Equals(42));
        Assert.Equal(bh1.GetHashCode(), bh2.GetHashCode());

        var opt1 = new GpuViewportOptions(GpuViewportDepthFormat.Depth24Plus, 1, GpuViewportFlags.FlipY);
        var opt2 = new GpuViewportOptions(GpuViewportDepthFormat.Depth24Plus, 1, GpuViewportFlags.FlipY);
        var opt3 = GpuViewportOptions.Default;
        Assert.True(opt1 == opt2);
        Assert.True(opt1 != opt3);
        Assert.True(opt1.Equals((object)opt2));
        Assert.False(opt1.Equals("x"));
        Assert.Equal(opt1.GetHashCode(), opt2.GetHashCode());

        // Exercise IGpuViewport default interface method implementations cleanly.
        IGpuViewport minimal = new MinimalViewport();
        Assert.Equal(GpuViewportOptions.Default, minimal.Options);
        Assert.False(minimal.WantsAnimationTick);
        minimal.AttachInvalidationHost(null);
        minimal.Tick(0.016f);
        minimal.OnGpuDeviceLost();
    }

    private sealed class MinimalViewport : IGpuViewport
    {
        public void Render(ref GpuViewportRenderContext ctx) => ctx.Clear(0f, 0f, 0f, 1f);
    }
}
