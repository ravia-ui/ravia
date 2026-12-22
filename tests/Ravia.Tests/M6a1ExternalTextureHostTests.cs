using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ravia.Bridge;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

public sealed class M6a1ExternalTextureHostTests
{
    private static int s_releaseCount;
    private static nint s_lastReleasedContext;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void TestReleaseCallback(nint context)
    {
        Interlocked.Increment(ref s_releaseCount);
        Volatile.Write(ref s_lastReleasedContext, context);
    }

    private static unsafe nint GetReleaseCallbackPtr()
    {
        delegate* unmanaged[Cdecl]<nint, void> fn = &TestReleaseCallback;
        return (nint)fn;
    }

    private interface IHotLookupPlugin
    {
        int Counter { get; }
    }

    private sealed class HotLookupPlugin : IHotLookupPlugin
    {
        public int Counter => 7;
    }

    private sealed class FakeRejectingViewportBackend : IGpuViewportBackend
    {
        private uint _nextHandle = 1;

        public void SetViewportBudget(ulong maxBytes) { }
        public GpuViewportHandle CreateViewport(in GpuViewportOptions options) => new(_nextHandle++, 1u);
        public void ResizeViewport(GpuViewportHandle handle, uint physicalWidth, uint physicalHeight) { }
        public void DestroyViewport(GpuViewportHandle handle) { }
        public void PurgeViewports(bool aggressive) { }
        public GpuViewportStats GetViewportStats() => default;
        public GpuPipelineHandle CreatePipeline(in GpuPipelineDescriptor descriptor) => default;
        public void DestroyPipeline(GpuPipelineHandle handle) { }
        public GpuBufferHandle CreateBuffer(GpuBufferUsage usage, uint sizeBytes, ReadOnlySpan<byte> initialData = default) => default;
        public void UpdateBuffer(GpuBufferHandle handle, uint offsetBytes, ReadOnlySpan<byte> data) { }
        public void DestroyBuffer(GpuBufferHandle handle) { }
        public void ExecuteViewportPass(
            GpuViewportHandle handle,
            ReadOnlySpan<GpuDrawCommand> commands,
            ReadOnlySpan<byte> inlineUniformBytes,
            float clearR,
            float clearG,
            float clearB,
            float clearA,
            float clearDepth,
            GpuLoadOp loadOp,
            GpuDepthLoadOp depthLoadOp)
        { }

        public bool TryImportAppleIoSurface(
            GpuViewportHandle handle,
            nint ioSurfaceRef,
            uint expectedWidth,
            uint expectedHeight,
            GpuViewportFlags flags,
            nint releaseCallback = 0,
            nint releaseContext = 0) => false;
    }

    private sealed class CountingSiblingViewport : IGpuViewport
    {
        public int RenderCount { get; private set; }

        public void Render(ref GpuViewportRenderContext context)
        {
            RenderCount++;
            context.Clear(0.1f, 0.2f, 0.3f, 1f);
        }
    }

    private sealed class DualViewportRoot(IGpuViewport primaryViewport, IGpuViewport? siblingViewport = null) : RaviaComponent
    {
        public bool MountPrimary { get; set; } = true;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style rowStyle = new() { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
            Style vpStyle = new() { Width = Dimension.Px(64f), Height = Dimension.Px(64f) };
            _ = b.OpenRow(in rowStyle, selfId.Value);
            if (MountPrimary)
            {
                _ = b.OpenGpuViewport(in vpStyle, primaryViewport, selfId.Value, stableKey: 101u);
                b.CloseGpuViewport();
            }

            if (siblingViewport is not null)
            {
                _ = b.OpenGpuViewport(in vpStyle, siblingViewport, selfId.Value, stableKey: 202u);
                b.CloseGpuViewport();
            }

            b.CloseRow();
        }
    }

    // Must-Fail #1: 0 B steady-state GC on RaviaBridgeServices.TryGetService<T> & ExternalTextureHost frame loop
    [Fact]
    public void MustFail1_ZeroGcSteadyState_BridgeTryGetServiceAndExternalTexturePublishLoop()
    {
        ExternalTextureId texId = ExternalTextureId.None;
        IGpuViewport? texViewport = null;

        RaviaAppBuilder builder = RaviaAppBuilder.Create()
            .UseWindowTitle("M6a1 ZeroGC")
            .UseInitialSize(128f, 128f)
            .RegisterBridgeService<IHotLookupPlugin>(new HotLookupPlugin())
            .UseRoot(sp =>
            {
                IExternalTextureHost ext = RaviaServiceLookup.GetRequired<IExternalTextureHost>(sp, typeof(DualViewportRoot));
                texId = ext.RegisterTexture();
                Assert.True(ext.TryGetViewport(texId, out texViewport));
                return new DualViewportRoot(texViewport);
            });

        using RaviaTestHost host = RaviaTestHost.Create(
            builder,
            new RaviaTestHostOptions
            {
                LogicalWidth = 128f,
                LogicalHeight = 128f,
                EnableGpuRendering = true,
            });

        byte[] rgba = CreateSolidRgba(16, 16, r: 40, g: 220, b: 90, a: 255);
        IRaviaBridge bridge = host.Bridge;
        IExternalTextureHost textures = host.ExternalTextures;

        // Verify 0 B steady-state GC across 120 frames using Ravia's canonical ZeroGcAssert (handles Tier-0 -> Tier-1 JIT promotion).
        ZeroGcAssert.AssertZeroAllocations(
            () =>
            {
                if (!bridge.TryGetService<IAppDirectories>(out IAppDirectories? dir) ||
                    !bridge.TryGetService<IHotLookupPlugin>(out IHotLookupPlugin? plugin) ||
                    dir.AppDataDirectory.Length == 0 ||
                    plugin.Counter != 7)
                {
                    throw new InvalidOperationException("Unexpected bridge lookup result.");
                }

                if (!textures.PublishRgba8(texId, rgba, 16, 16, 64))
                {
                    throw new InvalidOperationException("PublishRgba8 returned false.");
                }

                _ = host.Pump();
            },
            warmupIterations: 6,
            measuredIterations: 120,
            label: "M6a1BridgeTryGetServiceAndExternalTextureLoop");

        // Idle check: when no new frame is published, Pump() renders 0 idle frames.
        int framesBeforeIdle = host.Controller.TotalPresentedFrames;
        _ = host.Pump();
        _ = host.Pump();
        Assert.Equal(framesBeforeIdle, host.Controller.TotalPresentedFrames);
    }

    // Must-Fail #4: Triple-buffer concurrency, IOSurface retirement, ABA safety, OnGpuDeviceLost replay & per-viewport isolation
    [Fact]
    public async Task MustFail4_ExternalTextureHost_RetirementAbaBoundsReplayAndPerViewportIsolation()
    {
        Interlocked.Exchange(ref s_releaseCount, 0);
        Volatile.Write(ref s_lastReleasedContext, 0);
        nint releaseFn = GetReleaseCallbackPtr();

        // 1. Bounds, staging cap, ABA handle rejection, and Apple IOSurface overwrite / unregister retirement.
        using (var unitHost = new ExternalTextureHost(tryPostToUiThread: null, maxStagingBytes: 4096))
        {
            ExternalTextureId id = unitHost.RegisterTexture();
            Assert.True(id.IsValid);

            // Out-of-bounds dimensions, bad stride, and over-budget publishes rejected cleanly.
            byte[] small = CreateSolidRgba(4, 4, 255, 0, 0, 255);
            Assert.False(unitHost.PublishRgba8(id, small, 0, 4, 16));
            Assert.False(unitHost.PublishRgba8(id, small, 9000, 4, 36000));
            Assert.False(unitHost.PublishRgba8(id, small, 4, 4, 8)); // stride < width * 4
            Assert.False(unitHost.PublishRgba8(id, small.AsSpan(0, 8), 4, 4, 16)); // undersized span
            byte[] tooBig = new byte[8192];
            Assert.False(unitHost.PublishRgba8(id, tooBig, 64, 32, 256)); // 8192 > 4096 cap

            // Apple IOSurface overwrite fires superseded releaseCallback exactly once.
            Assert.True(unitHost.PublishAppleIoSurface(id, (nint)0x1001, 16, 16, GpuViewportFlags.None, (nint)releaseFn, (nint)111));
            Assert.Equal(0, Volatile.Read(ref s_releaseCount));

            Assert.True(unitHost.PublishAppleIoSurface(id, (nint)0x1002, 16, 16, GpuViewportFlags.None, (nint)releaseFn, (nint)222));
            Assert.Equal(1, Volatile.Read(ref s_releaseCount));
            Assert.Equal((nint)111, Volatile.Read(ref s_lastReleasedContext));

            // UnregisterTexture fires remaining pending releaseCallback exactly once & invalidates stale ABA handle.
            Assert.True(unitHost.UnregisterTexture(id));
            Assert.Equal(2, Volatile.Read(ref s_releaseCount));
            Assert.Equal((nint)222, Volatile.Read(ref s_lastReleasedContext));

            Assert.False(unitHost.UnregisterTexture(id));
            Assert.False(unitHost.TryGetViewport(id, out IGpuViewport? staleVp));
            Assert.Null(staleVp);

            // Reusing slot bumps generation; old handle still rejected & fires releaseCallback immediately.
            ExternalTextureId nextId = unitHost.RegisterTexture();
            Assert.Equal(id.SlotIndex, nextId.SlotIndex);
            Assert.NotEqual(id.Generation, nextId.Generation);
            Assert.False(unitHost.PublishAppleIoSurface(id, (nint)0x1003, 16, 16, GpuViewportFlags.None, (nint)releaseFn, (nint)333));
            Assert.Equal(3, Volatile.Read(ref s_releaseCount));
            Assert.Equal((nint)333, Volatile.Read(ref s_lastReleasedContext));

            // Staging bytes return to 0 after unregister.
            Assert.True(unitHost.PublishRgba8(nextId, small, 4, 4, 16));
            Assert.True(unitHost.AllocatedStagingBytes > 0);
            Assert.True(unitHost.UnregisterTexture(nextId));
            Assert.Equal(0UL, unitHost.AllocatedStagingBytes);
        }

        // 2. Live headless GPU rendering + sibling viewport isolation + OnGpuDeviceLost & remount RGBA8 replay + failed IOSurface release.
        var sibling = new CountingSiblingViewport();
        ExternalTextureId liveId = ExternalTextureId.None;
        DualViewportRoot? rootRef = null;

        RaviaAppBuilder builder = RaviaAppBuilder.Create()
            .UseWindowTitle("M6a1 GPU Texture Test")
            .UseInitialSize(128f, 64f)
            .UseRoot(sp =>
            {
                IExternalTextureHost ext = RaviaServiceLookup.GetRequired<IExternalTextureHost>(sp, typeof(DualViewportRoot));
                liveId = ext.RegisterTexture();
                Assert.True(ext.TryGetViewport(liveId, out IGpuViewport? primaryVp));
                rootRef = new DualViewportRoot(primaryVp, sibling);
                return rootRef;
            });

        using RaviaTestHost host = RaviaTestHost.Create(
            builder,
            new RaviaTestHostOptions
            {
                LogicalWidth = 128f,
                LogicalHeight = 64f,
                EnableGpuRendering = true,
            });

        int siblingRendersAfterMount = sibling.RenderCount;
        Assert.True(siblingRendersAfterMount >= 1);

        // Publish bright magenta RGBA8 into primary texture; sibling <GpuViewport> must NOT re-render!
        byte[] magenta = CreateSolidRgba(16, 16, r: 240, g: 20, b: 220, a: 255);
        Assert.True(host.ExternalTextures.PublishRgba8(liveId, magenta, 16, 16, 64));
        _ = host.Pump();
        Assert.Equal(siblingRendersAfterMount, sibling.RenderCount);

        RgbaImage shot1 = await host.CaptureScreenshotAsync();
        Assert.True(HasMagentaPixel(shot1.Pixels), "Expected published magenta RGBA8 pixels in primary <GpuViewport>.");

        // OnGpuDeviceLost replays retained front RGBA8 slab on next frame without needing a new publish.
        host.ViewportManager.NotifyDeviceLost();
        host.ViewportManager.RequestRedraw();
        _ = host.Pump();
        RgbaImage shotAfterLoss = await host.CaptureScreenshotAsync();
        Assert.True(HasMagentaPixel(shotAfterLoss.Pixels), "Expected retained RGBA8 frame replay after OnGpuDeviceLost.");

        // Unmount & remount replays retained front RGBA8 slab cleanly.
        rootRef!.MountPrimary = false;
        host.ComponentHost.MarkComponentDirty(host.ComponentHost.RootId);
        _ = host.Pump();

        rootRef.MountPrimary = true;
        host.ComponentHost.MarkComponentDirty(host.ComponentHost.RootId);
        _ = host.Pump();
        RgbaImage shotAfterRemount = await host.CaptureScreenshotAsync();
        Assert.True(HasMagentaPixel(shotAfterRemount.Pixels), "Expected retained RGBA8 frame replay after unmount/remount.");

        // Failed TryImportAppleIoSurface (backend returns false) invokes releaseCallback immediately without leaking.
        using (var rejectingHost = new ExternalTextureHost())
        using (var rejectingManager = new GpuViewportManager(new FakeRejectingViewportBackend()))
        {
            ExternalTextureId rejId = rejectingHost.RegisterTexture();
            Assert.True(rejectingHost.TryGetViewport(rejId, out IGpuViewport? rejVp));
            rejVp.AttachInvalidationHost(rejectingManager);

            int countBeforeFail = Volatile.Read(ref s_releaseCount);
            Assert.True(rejectingHost.PublishAppleIoSurface(rejId, (nint)0x9999, 16, 16, GpuViewportFlags.None, (nint)releaseFn, (nint)444));
            var ctx = new GpuViewportRenderContext(rejectingManager, new FakeRejectingViewportBackend(), new GpuViewportHandle(1u, 1u), 16, 16, 16f, 16f, 1f, 1, false);
            rejVp.Render(ref ctx);
            Assert.Equal(countBeforeFail + 1, Volatile.Read(ref s_releaseCount));
            Assert.Equal((nint)444, Volatile.Read(ref s_lastReleasedContext));
        }

        // Concurrent producer thread publishing while UI pumps (triple-buffer race stress).
        using var cts = new CancellationTokenSource();
        Task producer = Task.Run(() =>
        {
            byte[] frame = CreateSolidRgba(16, 16, 240, 20, 220, 255);
            for (int i = 0; i < 60 && !cts.IsCancellationRequested; i++)
            {
                frame[0] = (byte)(200 + (i % 50));
                _ = host.ExternalTextures.PublishRgba8(liveId, frame, 16, 16, 64);
            }
        });

        for (int i = 0; i < 20; i++)
        {
            _ = host.Pump();
        }

        await cts.CancelAsync();
        await producer;
    }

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

    private static byte[] CreateSolidRgba(int width, int height, byte r, byte g, byte b, byte a)
    {
        byte[] data = new byte[width * height * 4];
        for (int i = 0; i < data.Length; i += 4)
        {
            data[i] = r;
            data[i + 1] = g;
            data[i + 2] = b;
            data[i + 3] = a;
        }

        return data;
    }

    private static bool HasMagentaPixel(ReadOnlySpan<byte> rgba)
    {
        for (int i = 0; i + 3 < rgba.Length; i += 4)
        {
            if (rgba[i] > 180 && rgba[i + 1] < 80 && rgba[i + 2] > 160 && rgba[i + 3] > 200)
            {
                return true;
            }
        }

        return false;
    }
}
