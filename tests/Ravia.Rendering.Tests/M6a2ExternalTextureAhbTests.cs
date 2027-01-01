using Ravia.Testing;
using Xunit;
using static Ravia.Tests.M6a2ExternalTextureAhbTestsSupport;

namespace Ravia.Rendering.Tests;

public sealed class M6a2ExternalTextureAhbTests
{
    private sealed class CountingSiblingViewport : IGpuViewport
    {
        public int RenderCount { get; private set; }

        public void Render(ref GpuViewportRenderContext context)
        {
            RenderCount++;
            context.Clear(0.2f, 0.4f, 0.6f, 1f);
        }
    }

    private sealed class DualViewportRoot(IGpuViewport primary, IGpuViewport? sibling = null) : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style row = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
            Style vp = Style.Default with { Width = Dimension.Px(64f), Height = Dimension.Px(64f) };
            _ = b.OpenRow(in row, selfId.Value);
            _ = b.OpenGpuViewport(in vp, primary, selfId.Value, 101u);
            b.CloseGpuViewport();
            if (sibling is not null)
            {
                _ = b.OpenGpuViewport(in vp, sibling, selfId.Value, 102u);
                b.CloseGpuViewport();
            }

            b.CloseRow();
        }
    }

    [Fact]
    public void PublishAndroidHardwareBuffer_SteadyStateSuccess_ZeroBytesGcAndZeroIdleFrames()
    {
        Volatile.Write(ref s_releaseCount, 0);
        var backend = new FakeAhbViewportBackend { ImportShouldSucceed = true };
        var sibling = new CountingSiblingViewport();
        using var texHost = new ExternalTextureHost(closeFenceFd: _ => { });
        ExternalTextureId id = texHost.RegisterTexture();
        Assert.True(texHost.TryGetViewport(id, out IGpuViewport? vp));

        using RaviaTestHost testHost = RaviaTestHost.Create(
            new DualViewportRoot(vp, sibling),
            new RaviaTestHostOptions { LogicalWidth = 200f, LogicalHeight = 100f, EnableGpuRendering = false });
        testHost.ViewportManager.RebindBackend(backend);
        testHost.ComponentHost.MarkComponentDirty(testHost.ComponentHost.RootId);
        _ = testHost.Pump();
        int siblingAfterMount = sibling.RenderCount;

        nint cbPtr = GetReleaseCallbackPtr();
        int frameCounter = 0;

        ZeroGcAssert.AssertZeroAllocations(
            () =>
            {
                int n = ++frameCounter;
                if (!texHost.PublishAndroidHardwareBuffer(id, new nint(0x600 + n), 32, 32, -1, GpuViewportFlags.None, cbPtr, new nint(n)))
                {
                    throw new InvalidOperationException("PublishAndroidHardwareBuffer failed.");
                }

                if (!testHost.ViewportManager.RenderDirtyViewportsOnly(testHost.ComponentHost.ViewportSlots))
                {
                    throw new InvalidOperationException("Expected dirty viewport render.");
                }
            },
            warmupIterations: 6,
            measuredIterations: 64,
            label: "M6a2ExternalTextureAhbSteadyState");

        Assert.Equal(siblingAfterMount, sibling.RenderCount);

        // Idle frame: no new publish => zero pending redraws and zero extra backend imports.
        Assert.False(testHost.ViewportManager.HasPendingRedraws);
        int importsBeforeIdle = backend.ImportCallCount;
        _ = testHost.ViewportManager.RenderDirtyViewportsOnly(testHost.ComponentHost.ViewportSlots);
        Assert.Equal(importsBeforeIdle, backend.ImportCallCount);
    }
}
