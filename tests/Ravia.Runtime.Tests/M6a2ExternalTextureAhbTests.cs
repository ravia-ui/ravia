using System.Reflection;
using Xunit;
using static Ravia.Tests.M6a2ExternalTextureAhbTestsSupport;

namespace Ravia.Runtime.Tests;

public sealed class M6a2ExternalTextureAhbTests
{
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
        Assert.Equal([11, 12, 13, 21], closedFds);

        // Unregister retires pending frame B exactly once.
        Assert.True(host.UnregisterTexture(id));
        Assert.Equal(5, Volatile.Read(ref s_releaseCount));
        Assert.Equal(new nint(2002), Volatile.Read(ref s_lastReleasedContext));
        Assert.Equal([11, 12, 13, 21, 22], closedFds);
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
        Assert.Equal([31, 32, 44], closedFds);
        Assert.Equal(3, Volatile.Read(ref s_releaseCount));
        Assert.True(texHost.IsAndroidHardwareBufferFallbackActive(id2));
    }

    [Fact]
    public void PublishAndroidHardwareBuffer_SuccessfulImport_HandsTheFenceToTheBackendAndNeverClosesIt()
    {
        Volatile.Write(ref s_releaseCount, 0);
        var closedFds = new List<int>();
        var backend = new FakeAhbViewportBackend { ImportShouldSucceed = true };
        using var viewportManager = new GpuViewportManager(backend);
        var texHost = new ExternalTextureHost(closeFenceFd: closedFds.Add);
        ExternalTextureId id = texHost.RegisterTexture();
        Assert.True(texHost.TryGetViewport(id, out IGpuViewport? vp));
        vp.AttachInvalidationHost(viewportManager);

        Assert.True(texHost.PublishAndroidHardwareBuffer(
            id,
            new nint(0x501),
            32,
            32,
            fenceFd: 51,
            releaseCallback: GetReleaseCallbackPtr(),
            releaseContext: new nint(501)));
        for (int frame = 0; frame < 2; frame++)
        {
            var ctx = new GpuViewportRenderContext(viewportManager, backend, new GpuViewportHandle(1u, 1u), 32, 32, 32f, 32f, 1f, 1, false);
            vp.Render(ref ctx);
        }

        // The native importer closes a consumed fence. A second close here could hit a reused descriptor.
        Assert.Equal(1, backend.ImportCallCount);
        Assert.Equal(51, backend.LastImportedFenceFd);
        Assert.True(texHost.UnregisterTexture(id));
        texHost.Dispose();
        Assert.Empty(closedFds);
        Assert.Equal(1, Volatile.Read(ref s_releaseCount));
    }

    /// <summary>Every way in which the host drops a frame that the backend did not take.</summary>
    public enum DropPath
    {
        NullBuffer,
        ZeroWidth,
        ZeroHeight,
        TooWide,
        TooHigh,
        UnknownId,
        StaleId,
        DisposedSlot,
        DisposedHost,
        ReplacedByHardwareBuffer,
        ReplacedByIoSurface,
        ReplacedByRgba8,
        ClearFrame,
        Unregister,
        DisposeHost,
        ImportRejected,
        ImportBudgetExceeded,
        ImportThrew,
    }

    [Theory]
    [InlineData(DropPath.NullBuffer)]
    [InlineData(DropPath.ZeroWidth)]
    [InlineData(DropPath.ZeroHeight)]
    [InlineData(DropPath.TooWide)]
    [InlineData(DropPath.TooHigh)]
    [InlineData(DropPath.UnknownId)]
    [InlineData(DropPath.StaleId)]
    [InlineData(DropPath.DisposedSlot)]
    [InlineData(DropPath.DisposedHost)]
    [InlineData(DropPath.ReplacedByHardwareBuffer)]
    [InlineData(DropPath.ReplacedByIoSurface)]
    [InlineData(DropPath.ReplacedByRgba8)]
    [InlineData(DropPath.ClearFrame)]
    [InlineData(DropPath.Unregister)]
    [InlineData(DropPath.DisposeHost)]
    [InlineData(DropPath.ImportRejected)]
    [InlineData(DropPath.ImportBudgetExceeded)]
    [InlineData(DropPath.ImportThrew)]
    public void DroppedFrame_ClosesItsFenceOnceAndReleasesItsBufferOnce(DropPath path)
    {
        AssertDropped(path, fenceFd: 61, expectedCloses: [61]);

        // A frame without a fence still releases its buffer and never reaches the closer.
        AssertDropped(path, fenceFd: -1, expectedCloses: []);
    }

    private static void AssertDropped(DropPath path, int fenceFd, int[] expectedCloses)
    {
        Volatile.Write(ref s_releaseCount, 0);
        var closedFds = new List<int>();
        var backend = new FakeAhbViewportBackend
        {
            ImportBudgetExceeded = path == DropPath.ImportBudgetExceeded,
            ImportShouldThrow = path == DropPath.ImportThrew,
        };
        using var viewportManager = new GpuViewportManager(backend);
        using var host = new ExternalTextureHost(closeFenceFd: closedFds.Add);
        ExternalTextureId id = host.RegisterTexture();
        Assert.True(host.TryGetViewport(id, out IGpuViewport? viewport));
        viewport.AttachInvalidationHost(viewportManager);

        switch (path)
        {
            case DropPath.NullBuffer:
                Assert.False(Publish(host, id, fenceFd, buffer: 0));
                break;
            case DropPath.ZeroWidth:
                Assert.False(Publish(host, id, fenceFd, width: 0));
                break;
            case DropPath.ZeroHeight:
                Assert.False(Publish(host, id, fenceFd, height: 0));
                break;
            case DropPath.TooWide:
                Assert.False(Publish(host, id, fenceFd, width: ExternalTextureHost.MaxAllowedTextureDimension + 1));
                break;
            case DropPath.TooHigh:
                Assert.False(Publish(host, id, fenceFd, height: ExternalTextureHost.MaxAllowedTextureDimension + 1));
                break;
            case DropPath.UnknownId:
                Assert.False(Publish(host, ExternalTextureId.None, fenceFd));
                break;
            case DropPath.StaleId:
                Assert.True(host.UnregisterTexture(id));
                Assert.Equal(id.SlotIndex, host.RegisterTexture().SlotIndex);
                Assert.False(Publish(host, id, fenceFd));
                break;
            case DropPath.DisposedSlot:
                DisposeSlotBehindTheTable(viewport);
                Assert.False(Publish(host, id, fenceFd));
                break;
            case DropPath.DisposedHost:
                host.Dispose();
                Assert.False(Publish(host, id, fenceFd));
                break;
            default:
                Assert.True(Publish(host, id, fenceFd));
                Assert.Empty(closedFds);
                Assert.Equal(0, Volatile.Read(ref s_releaseCount));
                DropPending(path, host, id, viewport, viewportManager, backend);
                break;
        }

        Assert.Equal(expectedCloses, closedFds);
        Assert.Equal(1, Volatile.Read(ref s_releaseCount));

        // Later cleanup must not touch the frame again.
        _ = host.UnregisterTexture(id);
        host.Dispose();
        host.Dispose();
        Assert.Equal(expectedCloses, closedFds);
        Assert.Equal(1, Volatile.Read(ref s_releaseCount));
    }

    private static void DropPending(
        DropPath path,
        ExternalTextureHost host,
        ExternalTextureId id,
        IGpuViewport viewport,
        GpuViewportManager viewportManager,
        FakeAhbViewportBackend backend)
    {
        switch (path)
        {
            case DropPath.ReplacedByHardwareBuffer:
                Assert.True(host.PublishAndroidHardwareBuffer(id, new nint(0x601), 8, 8));
                break;
            case DropPath.ReplacedByIoSurface:
                Assert.True(host.PublishAppleIoSurface(id, new nint(0x602), 8, 8));
                break;
            case DropPath.ReplacedByRgba8:
                Assert.True(host.PublishRgba8(id, new byte[4], 1, 1, 4));
                break;
            case DropPath.ClearFrame:
                Assert.True(host.ClearFrame(id));
                break;
            case DropPath.Unregister:
                Assert.True(host.UnregisterTexture(id));
                break;
            case DropPath.DisposeHost:
                host.Dispose();
                break;
            case DropPath.ImportRejected:
            case DropPath.ImportBudgetExceeded:
                Render();
                Assert.Equal(1, backend.ImportCallCount);
                break;
            case DropPath.ImportThrew:
                _ = Assert.Throws<InvalidOperationException>(Render);
                Assert.Equal(1, backend.ImportCallCount);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(path), path, null);
        }

        void Render()
        {
            var ctx = new GpuViewportRenderContext(viewportManager, backend, new GpuViewportHandle(1u, 1u), 8, 8, 8f, 8f, 1f, 1, false);
            viewport.Render(ref ctx);
        }
    }

    /// <summary>
    /// Produces the state that a publish meets when another thread unregisters the texture after the lookup.
    /// The public API reaches it only through that race.
    /// </summary>
    private static void DisposeSlotBehindTheTable(IGpuViewport viewport)
    {
        FieldInfo field = Assert.Single(
            viewport.GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic),
            f => f.FieldType.Name == "TextureSlot");
        object slot = field.GetValue(viewport)!;
        _ = slot.GetType().GetMethod("DisposeSlot")!.Invoke(slot, null);
    }

    [Fact]
    public void DefaultConstructor_OutsideAndroid_LeavesTheDescriptorOpen()
    {
        string path = Path.GetTempFileName();
        try
        {
            using Microsoft.Win32.SafeHandles.SafeFileHandle file = File.OpenHandle(path, FileMode.Open, FileAccess.ReadWrite);
            RandomAccess.Write(file, "live"u8, fileOffset: 0);
            int fd = (int)file.DangerousGetHandle();
            using var host = new ExternalTextureHost();

            Assert.False(Publish(host, ExternalTextureId.None, fd));
            ExternalTextureId id = host.RegisterTexture();
            Assert.True(Publish(host, id, fd));
            Assert.True(host.UnregisterTexture(id));

            Assert.Equal(4L, RandomAccess.GetLength(file));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void OverwriteRejectAndImport_SteadyState_AllocatesZeroBytesAndClosesEachFenceOnce()
    {
        const int Frames = 200;
        var backend = new FakeAhbViewportBackend { ImportShouldSucceed = true };
        using var viewportManager = new GpuViewportManager(backend);
        int closed = 0;
        using var texHost = new ExternalTextureHost(closeFenceFd: _ => closed++);
        ExternalTextureId id = texHost.RegisterTexture();
        Assert.True(texHost.TryGetViewport(id, out IGpuViewport? vp));
        vp.AttachInvalidationHost(viewportManager);

        Run(Frames);
        closed = 0;
        int importsBefore = backend.ImportCallCount;
        long before = GC.GetAllocatedBytesForCurrentThread();
        Run(Frames);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0L, allocated);
        Assert.Equal(Frames * 2, closed);
        Assert.Equal(Frames, backend.ImportCallCount - importsBefore);

        void Run(int frames)
        {
            for (int i = 0; i < frames; i++)
            {
                _ = texHost.PublishAndroidHardwareBuffer(ExternalTextureId.None, new nint(1), 8, 8, fenceFd: 71);
                _ = texHost.PublishAndroidHardwareBuffer(id, new nint(1), 8, 8, fenceFd: 72);
                _ = texHost.PublishAndroidHardwareBuffer(id, new nint(1), 8, 8, fenceFd: 73);
                var ctx = new GpuViewportRenderContext(viewportManager, backend, new GpuViewportHandle(1u, 1u), 8, 8, 8f, 8f, 1f, 1, false);
                vp.Render(ref ctx);
            }
        }
    }

    private static bool Publish(
        ExternalTextureHost host,
        ExternalTextureId id,
        int fenceFd,
        int buffer = 0x600,
        uint width = 8,
        uint height = 8) =>
        host.PublishAndroidHardwareBuffer(
            id,
            new nint(buffer),
            width,
            height,
            fenceFd,
            releaseCallback: GetReleaseCallbackPtr(),
            releaseContext: new nint(600));
}
