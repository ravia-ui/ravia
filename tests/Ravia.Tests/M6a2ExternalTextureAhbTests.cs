using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

public sealed class M6a2ExternalTextureAhbTests
{
    private static int s_releaseCount;
    private static nint s_lastReleasedContext;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void TestAhbReleaseCallback(nint context)
    {
        Interlocked.Increment(ref s_releaseCount);
        Volatile.Write(ref s_lastReleasedContext, context);
    }

    private static unsafe nint GetReleaseCallbackPtr()
    {
        delegate* unmanaged[Cdecl]<nint, void> fn = &TestAhbReleaseCallback;
        return (nint)fn;
    }

    private sealed class FakeAhbViewportBackend : IGpuViewportBackend
    {
        private uint _nextHandle = 1;

        public bool ImportShouldSucceed { get; set; }
        public bool ImportBudgetExceeded { get; set; }
        public bool ImportShouldThrow { get; set; }
        public int ImportCallCount { get; private set; }
        public int UploadRgba8CallCount { get; private set; }
        public int LastImportedFenceFd { get; private set; } = -999;
        public nint LastImportedAhbPtr { get; private set; }
        public nint LastImportedReleaseCb { get; private set; }
        public nint LastImportedReleaseCtx { get; private set; }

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

        public bool TryUploadViewportRgba8(
            GpuViewportHandle handle,
            ReadOnlySpan<byte> rgba8,
            uint width,
            uint height,
            uint strideBytes,
            GpuViewportFlags flags = GpuViewportFlags.None)
        {
            UploadRgba8CallCount++;
            return true;
        }

        public unsafe bool TryImportAndroidHardwareBuffer(
            GpuViewportHandle handle,
            nint hardwareBufferPtr,
            int fenceFd,
            uint expectedWidth,
            uint expectedHeight,
            GpuViewportFlags flags,
            nint releaseCallback,
            nint releaseContext,
            out bool budgetExceeded)
        {
            ImportCallCount++;
            LastImportedAhbPtr = hardwareBufferPtr;
            LastImportedFenceFd = fenceFd;
            LastImportedReleaseCb = releaseCallback;
            LastImportedReleaseCtx = releaseContext;
            budgetExceeded = ImportBudgetExceeded;

            if (ImportShouldThrow)
            {
                throw new InvalidOperationException("Simulated backend AHB import exception.");
            }

            if (ImportShouldSucceed)
            {
                if (releaseCallback != 0)
                {
                    ((delegate* unmanaged[Cdecl]<nint, void>)releaseCallback)(releaseContext);
                }

                return true;
            }

            return false;
        }
    }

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
    public void PublishAndroidHardwareBuffer_InvalidInputsOverwriteAndUnregister_RetireFenceAndCallbackExactlyOnce()
    {
        Volatile.Write(ref s_releaseCount, 0);
        Volatile.Write(ref s_lastReleasedContext, 0);
        var closedFds = new List<int>();
        using var host = new ExternalTextureHost(closeFenceFd: fd => closedFds.Add(fd));

        // Invalid handle -> returns false, closes fd and invokes callback once.
        Assert.False(host.PublishAndroidHardwareBuffer(
            ExternalTextureId.None,
            new nint(10),
            64,
            64,
            fenceFd: 11,
            releaseCallback: GetReleaseCallbackPtr(),
            releaseContext: new nint(1001)));
        Assert.Equal([11], closedFds);
        Assert.Equal(1, Volatile.Read(ref s_releaseCount));
        Assert.Equal(new nint(1001), Volatile.Read(ref s_lastReleasedContext));

        ExternalTextureId id = host.RegisterTexture();

        // Zero pointer / zero dimensions -> rejected and retired immediately.
        Assert.False(host.PublishAndroidHardwareBuffer(
            id,
            0,
            64,
            64,
            fenceFd: 12,
            releaseCallback: GetReleaseCallbackPtr(),
            releaseContext: new nint(1002)));
        Assert.False(host.PublishAndroidHardwareBuffer(
            id,
            new nint(20),
            0,
            64,
            fenceFd: 13,
            releaseCallback: GetReleaseCallbackPtr(),
            releaseContext: new nint(1003)));
        Assert.Equal([11, 12, 13], closedFds);
        Assert.Equal(3, Volatile.Read(ref s_releaseCount));

        // Publish frame A then overwrite with frame B before render -> frame A retired once.
        Assert.True(host.PublishAndroidHardwareBuffer(
            id,
            new nint(0xA0),
            64,
            64,
            fenceFd: 21,
            releaseCallback: GetReleaseCallbackPtr(),
            releaseContext: new nint(2001)));
        Assert.Equal(3, Volatile.Read(ref s_releaseCount));

        Assert.True(host.PublishAndroidHardwareBuffer(
            id,
            new nint(0xB0),
            64,
            64,
            fenceFd: 22,
            releaseCallback: GetReleaseCallbackPtr(),
            releaseContext: new nint(2002)));
        Assert.Equal(4, Volatile.Read(ref s_releaseCount));
        Assert.Equal(new nint(2001), Volatile.Read(ref s_lastReleasedContext));
        Assert.Contains(21, closedFds);

        // Unregister retires pending frame B exactly once.
        Assert.True(host.UnregisterTexture(id));
        Assert.Equal(5, Volatile.Read(ref s_releaseCount));
        Assert.Equal(new nint(2002), Volatile.Read(ref s_lastReleasedContext));
        Assert.Contains(22, closedFds);
    }

    [Fact]
    public void PublishAndroidHardwareBuffer_BackendRejectionBudgetExceptionAndRgba8Fallback_FollowStrictContract()
    {
        Volatile.Write(ref s_releaseCount, 0);
        var closedFds = new List<int>();
        var backend = new FakeAhbViewportBackend();
        using var viewportManager = new GpuViewportManager(backend);
        using var texHost = new ExternalTextureHost(closeFenceFd: fd => closedFds.Add(fd));

        ExternalTextureId id = texHost.RegisterTexture();
        Assert.True(texHost.TryGetViewport(id, out IGpuViewport? vp));
        vp.AttachInvalidationHost(viewportManager);

        var handle = new GpuViewportHandle(1u, 1u);

        // 1. Transient budget rejection: MUST retire fd + callback once, MUST NOT latch permanent fallback.
        backend.ImportShouldSucceed = false;
        backend.ImportBudgetExceeded = true;
        Assert.True(texHost.PublishAndroidHardwareBuffer(
            id,
            new nint(0x101),
            32,
            32,
            fenceFd: 31,
            releaseCallback: GetReleaseCallbackPtr(),
            releaseContext: new nint(301)));
        var ctx1 = new GpuViewportRenderContext(viewportManager, backend, handle, 32, 32, 32f, 32f, 1f, 1, false);
        vp.Render(ref ctx1);

        Assert.Equal(1, backend.ImportCallCount);
        Assert.False(texHost.IsAndroidHardwareBufferFallbackActive(id));
        Assert.Equal([31], closedFds);
        Assert.Equal(1, Volatile.Read(ref s_releaseCount));

        // 2. Non-budget failure: MUST retire fd + callback once AND latch IsAndroidHardwareBufferFallbackActive.
        backend.ImportBudgetExceeded = false;
        Assert.True(texHost.PublishAndroidHardwareBuffer(
            id,
            new nint(0x102),
            32,
            32,
            fenceFd: 32,
            releaseCallback: GetReleaseCallbackPtr(),
            releaseContext: new nint(302)));
        var ctx2 = new GpuViewportRenderContext(viewportManager, backend, handle, 32, 32, 32f, 32f, 1f, 2, false);
        vp.Render(ref ctx2);

        Assert.True(texHost.IsAndroidHardwareBufferFallbackActive(id));
        Assert.Equal([31, 32], closedFds);
        Assert.Equal(2, Volatile.Read(ref s_releaseCount));

        // 3. Seamless switch to PublishRgba8 uploads cleanly.
        byte[] rgba = new byte[4 * 4 * 4];
        Array.Fill(rgba, (byte)200);
        Assert.True(texHost.PublishRgba8(id, rgba, 4, 4, 16));
        var ctx3 = new GpuViewportRenderContext(viewportManager, backend, handle, 32, 32, 32f, 32f, 1f, 3, false);
        vp.Render(ref ctx3);
        Assert.Equal(1, backend.UploadRgba8CallCount);

        // 4. Exception during backend import still closes fenceFd & invokes releaseCallback via try/finally.
        ExternalTextureId id2 = texHost.RegisterTexture();
        Assert.True(texHost.TryGetViewport(id2, out IGpuViewport? vp2));
        vp2.AttachInvalidationHost(viewportManager);
        backend.ImportShouldThrow = true;
        Assert.True(texHost.PublishAndroidHardwareBuffer(
            id2,
            new nint(0x200),
            16,
            16,
            fenceFd: 44,
            releaseCallback: GetReleaseCallbackPtr(),
            releaseContext: new nint(404)));

        _ = Assert.Throws<InvalidOperationException>(() =>
        {
            var ctx4 = new GpuViewportRenderContext(viewportManager, backend, new GpuViewportHandle(2u, 1u), 16, 16, 16f, 16f, 1f, 4, false);
            vp2.Render(ref ctx4);
        });
        Assert.Contains(44, closedFds);
        Assert.Equal(3, Volatile.Read(ref s_releaseCount));
        Assert.True(texHost.IsAndroidHardwareBufferFallbackActive(id2));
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
