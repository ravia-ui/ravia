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
}
