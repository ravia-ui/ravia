using Xunit;
using static Ravia.Tests.M6a1ExternalTextureHostTestsSupport;

namespace Ravia.Runtime.Tests;

public sealed class M6a1ExternalTextureHostTests
{
    [Fact]
    public void Regression_ClearFrameFollowedByPublishRgba8_StaleQueuedClearDoesNotWipeNewFrame()
    {
        var queuedUiActions = new Queue<Action>();
        var mockHost = new TrackingInvalidationHost();

        using var extHost = new ExternalTextureHost(action =>
        {
            queuedUiActions.Enqueue(action);
            return true;
        });

        ExternalTextureId id = extHost.RegisterTexture();
        Assert.True(extHost.TryGetViewport(id, out IGpuViewport? vp));
        vp.AttachInvalidationHost(mockHost);

        // Simulate initial Render capturing live handle (1, 1).
        var backend = new FakeRejectingViewportBackend();
        using var mgr = new GpuViewportManager(backend);
        var ctx = new GpuViewportRenderContext(mgr, backend, new GpuViewportHandle(1u, 1u), 16, 16, 16f, 16f, 1f, 1, false);
        vp.Render(ref ctx);

        // Producer calls ClearFrame (queues UI clear at gen N), then immediately publishes a fresh RGBA8 frame (gen N+1).
        Assert.True(extHost.ClearFrame(id));
        Assert.Single(queuedUiActions);
        byte[] fresh = CreateSolidRgba(4, 4, r: 10, g: 240, b: 30, a: 255);
        Assert.True(extHost.PublishRgba8(id, fresh, 4, 4, 16));

        // Now the stale queued ClearExternalBacking runs on the UI thread; it MUST be ignored because gen advanced.
        while (queuedUiActions.Count > 0)
        {
            queuedUiActions.Dequeue()();
        }

        Assert.Equal(0, mockHost.ClearBackingCalls);

        // Conversely, a ClearFrame with no subsequent publish DOES execute ClearExternalBacking.
        Assert.True(extHost.ClearFrame(id));
        while (queuedUiActions.Count > 0)
        {
            queuedUiActions.Dequeue()();
        }

        Assert.Equal(1, mockHost.ClearBackingCalls);
    }

    private sealed class TrackingInvalidationHost : IGpuViewportInvalidationHost
    {
        public int ClearBackingCalls { get; private set; }
        public void RequestRedraw() { }
        public void RequestRedraw(IGpuViewport viewport) => _ = viewport;
        public void ClearExternalBacking(GpuViewportHandle handle)
        {
            _ = handle;
            ClearBackingCalls++;
        }
    }
}
