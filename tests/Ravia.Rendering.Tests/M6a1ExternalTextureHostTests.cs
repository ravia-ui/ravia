using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ravia.Bridge;
using Ravia.Testing;
using Xunit;
using static Ravia.Tests.M6a1ExternalTextureHostTestsSupport;

namespace Ravia.Rendering.Tests;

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
