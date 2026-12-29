using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ravia.Gpu;
using Xunit;

namespace Ravia.Host.MacOS.Tests;

[CollectionDefinition("MacOsHostRegistry", DisableParallelization = true)]
public sealed class MacOsHostRegistryCollection;

[Collection("MacOsHostRegistry")]
public sealed class M9MacOsBaselineTests
{
    [Fact]
    public void MF2_D2_SurfaceDescLayoutOffsetsAndNativeInvalidHandleRejection()
    {
        Assert.Equal(0u, (uint)RaviaSurfaceKind.None);
        Assert.Equal(1u, (uint)RaviaSurfaceKind.CoreAnimationLayer);
        Assert.Equal(2u, (uint)RaviaSurfaceKind.AndroidNativeWindow);
        Assert.Equal(3u, (uint)RaviaSurfaceKind.Win32);
        Assert.Equal(4u, (uint)RaviaSurfaceKind.Wayland);
        Assert.Equal(5u, (uint)RaviaSurfaceKind.X11);

        if (nint.Size == 8)
        {
            Assert.Equal(40, Unsafe.SizeOf<RaviaSurfaceDesc>());
            Assert.Equal(0, Marshal.OffsetOf<RaviaSurfaceDesc>(nameof(RaviaSurfaceDesc.NativeHandlePrimary)));
            Assert.Equal(8, Marshal.OffsetOf<RaviaSurfaceDesc>(nameof(RaviaSurfaceDesc.NativeHandleSecondary)));
            Assert.Equal(16, Marshal.OffsetOf<RaviaSurfaceDesc>(nameof(RaviaSurfaceDesc.Kind)));
            Assert.Equal(20, Marshal.OffsetOf<RaviaSurfaceDesc>(nameof(RaviaSurfaceDesc.PresentMode)));
            Assert.Equal(24, Marshal.OffsetOf<RaviaSurfaceDesc>(nameof(RaviaSurfaceDesc.PhysicalWidth)));
            Assert.Equal(28, Marshal.OffsetOf<RaviaSurfaceDesc>(nameof(RaviaSurfaceDesc.PhysicalHeight)));
            Assert.Equal(32, Marshal.OffsetOf<RaviaSurfaceDesc>(nameof(RaviaSurfaceDesc.DpiScale)));
            Assert.Equal(36, Marshal.OffsetOf<RaviaSurfaceDesc>(nameof(RaviaSurfaceDesc.Flags)));
        }

        var handle = new RaviaNativeSurfaceHandle(RaviaSurfaceKind.X11, (nint)0x0040_0001, (nint)0x9000);
        RaviaSurfaceDesc x11Desc = handle.ToSurfaceDesc(RaviaPresentMode.FifoVsync, 800, 600, 2f, RaviaSurfaceFlags.EnableEdr);
        Assert.Equal((nint)0x0040_0001, x11Desc.NativeHandlePrimary);
        Assert.Equal((nint)0x9000, x11Desc.NativeHandleSecondary);
        Assert.Equal(RaviaSurfaceKind.X11, x11Desc.Kind);
        Assert.Equal(800u, x11Desc.PhysicalWidth);
        Assert.Equal(600u, x11Desc.PhysicalHeight);
        Assert.Equal(2f, x11Desc.DpiScale);
        Assert.Equal(RaviaSurfaceFlags.EnableEdr, x11Desc.Flags);

        RaviaSurfaceDesc[] invalidDescriptors =
        [
            new RaviaNativeSurfaceHandle(RaviaSurfaceKind.None, (nint)0x1000, 0).ToSurfaceDesc(RaviaPresentMode.FifoVsync, 64, 64, 1f),
            new RaviaNativeSurfaceHandle((RaviaSurfaceKind)99, (nint)0x1000, 0).ToSurfaceDesc(RaviaPresentMode.FifoVsync, 64, 64, 1f),
            new RaviaNativeSurfaceHandle(RaviaSurfaceKind.Win32, (nint)0x1000, (nint)0x2000).ToSurfaceDesc(RaviaPresentMode.FifoVsync, 64, 64, 1f),
            new RaviaNativeSurfaceHandle(RaviaSurfaceKind.Wayland, (nint)0x1000, (nint)0x2000).ToSurfaceDesc(RaviaPresentMode.FifoVsync, 64, 64, 1f),
            new RaviaNativeSurfaceHandle(RaviaSurfaceKind.X11, (nint)0x0040_0001, (nint)0x2000).ToSurfaceDesc(RaviaPresentMode.FifoVsync, 64, 64, 1f),
            new RaviaNativeSurfaceHandle(RaviaSurfaceKind.CoreAnimationLayer, (nint)0x1000, (nint)0x2000).ToSurfaceDesc(RaviaPresentMode.FifoVsync, 64, 64, 1f),
            new RaviaNativeSurfaceHandle(RaviaSurfaceKind.CoreAnimationLayer, (nint)0x1000, 0).ToSurfaceDesc(RaviaPresentMode.FifoVsync, 0, 64, 1f),
            new RaviaNativeSurfaceHandle(RaviaSurfaceKind.CoreAnimationLayer, (nint)0x1000, 0).ToSurfaceDesc(RaviaPresentMode.FifoVsync, 64, 64, float.NaN),
        ];

        for (int i = 0; i < invalidDescriptors.Length; i++)
        {
            RaviaSurfaceDesc bad = invalidDescriptors[i];
            RaviaNativeException ex = Assert.Throws<RaviaNativeException>(() =>
            {
                using var _ = new RaviaGpuSurface(in bad);
            });
            Assert.Equal(RaviaStatus.InvalidArgument, ex.Status);
        }
    }
}
