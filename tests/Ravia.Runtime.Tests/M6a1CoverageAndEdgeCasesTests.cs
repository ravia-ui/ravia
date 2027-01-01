using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ravia.Bridge;
using Xunit;
using static Ravia.Tests.M6a1CoverageAndEdgeCasesTestsSupport;

namespace Ravia.Runtime.Tests;

public sealed class M6a1CoverageAndEdgeCasesTests
{
    private static int s_releaseCalls;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnExternalRelease(nint context)
    {
        _ = context;
        Interlocked.Increment(ref s_releaseCalls);
    }

    private static unsafe nint ReleaseCallbackPtr()
    {
        delegate* unmanaged[Cdecl]<nint, void> fn = &OnExternalRelease;
        return (nint)fn;
    }

    private sealed class DummyViewport : IGpuViewport
    {
        public void Render(ref GpuViewportRenderContext context)
        {
            _ = context;
        }
    }

    [Fact]
    public void RaviaBridgeServices_FactoryRegistrationOverridesIServiceProviderAndDisposal()
    {
        int factoryCalls = 0;
        int disposedCount = 0;

        using (var bridge = new RaviaBridgeServices())
        {
            bridge.RegisterService<ILazyService>(() =>
            {
                factoryCalls++;
                return new LazyService(10, () => disposedCount++);
            });

            // Duplicate RegisterService throws.
            Assert.Throws<InvalidOperationException>(() =>
                bridge.RegisterService<ILazyService>(new LazyService(99)));
            Assert.Throws<InvalidOperationException>(() =>
                bridge.RegisterService<ILazyService>(() => new LazyService(99)));

            // Strictly lazy until first lookup.
            Assert.Equal(0, factoryCalls);
            Assert.True(bridge.TryGetService<ILazyService>(out ILazyService? resolved));
            Assert.Equal(10, resolved.Id);
            Assert.Equal(1, factoryCalls);
            Assert.Same(resolved, bridge.GetService(typeof(ILazyService)));

            // ReplaceService with non-owned instance does not dispose replacement, disposes old owned one.
            var unowned = new LazyService(20, () => disposedCount++);
            bridge.ReplaceService<ILazyService>(unowned, ownsLifetime: false);
            Assert.Equal(1, disposedCount);
            Assert.True(bridge.TryGetOverride(typeof(ILazyService), out object? over));
            Assert.Same(unowned, over);
            Assert.True(((IRaviaBridgeOverrideProvider)bridge).TryGetOverride(typeof(ILazyService), out object? over2));
            Assert.Same(unowned, over2);

            // Subsequent RegisterOrUpdateDefault cannot overwrite explicit ReplaceService override.
            bridge.RegisterOrUpdateDefault<ILazyService>(new LazyService(30));
            Assert.True(bridge.TryGetService<ILazyService>(out ILazyService? stillOver));
            Assert.Same(unowned, stillOver);

            // IServiceProvider resolves all built-in interfaces and returns null for unknown types.
            Assert.NotNull(bridge.GetService(typeof(IClipboard)));
            Assert.NotNull(bridge.GetService(typeof(IFileDialog)));
            Assert.NotNull(bridge.GetService(typeof(ISecureStore)));
            Assert.NotNull(bridge.GetService(typeof(IShare)));
            Assert.NotNull(bridge.GetService(typeof(INotifications)));
            Assert.NotNull(bridge.GetService(typeof(IMenuBar)));
            Assert.NotNull(bridge.GetService(typeof(ITrayIcon)));
            Assert.NotNull(bridge.GetService(typeof(IHaptics)));
            Assert.NotNull(bridge.GetService(typeof(IAppDirectories)));
            Assert.NotNull(bridge.GetService(typeof(IWebAuthenticator)));
            Assert.NotNull(bridge.GetService(typeof(IDeepLinkService)));
            Assert.NotNull(bridge.GetService(typeof(IMediaPicker)));
            Assert.NotNull(bridge.GetService(typeof(IPrintService)));
            Assert.Null(bridge.GetService(typeof(string)));

            // ReplaceService with lazy factory.
            bridge.ReplaceService<ILazyService>(() => new LazyService(40, () => disposedCount++), ownsLifetime: true);
            Assert.True(bridge.TryGetService<ILazyService>(out ILazyService? lazyRepl));
            Assert.Equal(40, lazyRepl.Id);
        }

        // Owned factory replacement disposed on bridge.Dispose(); unowned was not disposed.
        Assert.Equal(2, disposedCount);

        using var withClip = RaviaBridgeServices.WithClipboard(new InMemoryClipboard());
        Assert.IsType<InMemoryClipboard>(withClip.Clipboard);
    }

    [Fact]
    public void ExternalTextureHost_ValidationClearFrameResizeAndDispose()
    {
        Volatile.Write(ref s_releaseCalls, 0);
        nint releasePtr = ReleaseCallbackPtr();
        int uiPosted = 0;

        using (var host = new ExternalTextureHost(
            action =>
            {
                uiPosted++;
                action();
                return true;
            },
            maxStagingBytes: 4096UL))
        {
            ExternalTextureId id = host.RegisterTexture();
            Assert.Equal(ExternalTextureHost.MaxAllowedTextureDimension, host.MaxTextureDimension);
            Assert.Equal(4096UL, host.MaxStagingBytes);

            // Invalid RGBA8 payloads.
            byte[] small = new byte[16];
            Assert.False(host.PublishRgba8(id, ReadOnlySpan<byte>.Empty, 2, 2, 8));
            Assert.False(host.PublishRgba8(id, small, 0, 2, 8));
            Assert.False(host.PublishRgba8(id, small, 9000, 2, 36000));
            Assert.False(host.PublishRgba8(id, small, 4, 1, 8)); // stride < width * 4
            Assert.False(host.PublishRgba8(id, small, 4, 4, 16)); // length < requiredBytes
            Assert.False(host.PublishRgba8(ExternalTextureId.None, small, 2, 2, 8));

            // Invalid IOSurface payloads immediately fire release callback.
            Assert.False(host.PublishAppleIoSurface(id, 0, 4, 4, GpuViewportFlags.None, releasePtr, 1));
            Assert.False(host.PublishAppleIoSurface(id, (nint)0x123, 0, 4, GpuViewportFlags.None, releasePtr, 2));
            Assert.False(host.PublishAppleIoSurface(id, (nint)0x123, 9000, 4, GpuViewportFlags.None, releasePtr, 3));
            Assert.Equal(3, Volatile.Read(ref s_releaseCalls));

            // Publish RGBA8 then larger RGBA8 (slab growth), then ClearFrame.
            byte[] frame2x2 = new byte[16];
            byte[] frame8x8 = new byte[256];
            Assert.True(host.PublishRgba8(id, frame2x2, 2, 2, 8));
            Assert.True(host.PublishRgba8(id, frame8x8, 8, 8, 32));
            Assert.True(host.AllocatedStagingBytes >= 256UL);

            // Exceeding budget returns false cleanly.
            byte[] huge = new byte[4096];
            Assert.True(host.PublishRgba8(id, frame2x2, 2, 2, 8));
            Assert.False(host.PublishRgba8(id, huge, 32, 32, 128));

            // Pending IOSurface is retired cleanly by ClearFrame.
            Assert.True(host.PublishAppleIoSurface(id, (nint)0x2000, 4, 4, GpuViewportFlags.None, releasePtr, 4));
            Assert.True(host.ClearFrame(id));
            Assert.Equal(4, Volatile.Read(ref s_releaseCalls));
            Assert.False(host.ClearFrame(ExternalTextureId.None));

            // Pending IOSurface is retired cleanly by host.Dispose().
            Assert.True(host.PublishAppleIoSurface(id, (nint)0x2001, 4, 4, GpuViewportFlags.None, releasePtr, 5));
        }

        Assert.Equal(5, Volatile.Read(ref s_releaseCalls));

        // GpuViewportManager targeted redraw overflow (> 16 viewports) + null/disposed ClearExternalBacking.
        using var mgr = new GpuViewportManager();
        for (int i = 0; i < 20; i++)
        {
            mgr.RequestRedraw(new DummyViewport());
        }

        Assert.True(mgr.HasPendingRedraws);
        mgr.ClearExternalBacking(GpuViewportHandle.None);
        mgr.PollExternalRetirements();
    }
}
