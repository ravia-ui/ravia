using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ravia.Gpu;
using Xunit;

namespace Ravia.Rendering.Tests;

/// <summary>
/// Blocking managed tests for Lane A <c>M9.1A</c>: cross-platform surface ABI layout parity,
/// typed borrowed-handle factories, OS-aware pre-unsafe rejection telemetry, 0 B steady-state GC
/// FFI boundary, and zero-regression Apple font-fallback / image-decode parity.
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneAM9SurfaceAbiAndPlatformTests
{
    private static bool IsSurfaceKindSupportedOnCurrentOs(RaviaSurfaceKind kind) => kind switch
    {
        RaviaSurfaceKind.CoreAnimationLayer => OperatingSystem.IsMacOS() || OperatingSystem.IsIOS(),
        RaviaSurfaceKind.AndroidNativeWindow => OperatingSystem.IsAndroid(),
        RaviaSurfaceKind.Win32 => OperatingSystem.IsWindows(),
        RaviaSurfaceKind.Wayland or RaviaSurfaceKind.X11 => OperatingSystem.IsLinux(),
        _ => false,
    };

    private static RaviaNativeSurfaceHandle GetUnsupportedHandleForCurrentOs() =>
        OperatingSystem.IsLinux()
            ? RaviaNativeSurfaceHandle.FromWin32((nint)0x3000, (nint)0x3008)
            : RaviaNativeSurfaceHandle.FromWayland((nint)0x4000, (nint)0x4008);

    [Fact]
    public void MF1_SurfaceDescLayoutOffsetsAndKindValuesMatchRustAbi()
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
        else if (nint.Size == 4)
        {
            Assert.Equal(32, Unsafe.SizeOf<RaviaSurfaceDesc>());
            Assert.Equal(0, Marshal.OffsetOf<RaviaSurfaceDesc>(nameof(RaviaSurfaceDesc.NativeHandlePrimary)));
            Assert.Equal(4, Marshal.OffsetOf<RaviaSurfaceDesc>(nameof(RaviaSurfaceDesc.NativeHandleSecondary)));
            Assert.Equal(8, Marshal.OffsetOf<RaviaSurfaceDesc>(nameof(RaviaSurfaceDesc.Kind)));
            Assert.Equal(12, Marshal.OffsetOf<RaviaSurfaceDesc>(nameof(RaviaSurfaceDesc.PresentMode)));
            Assert.Equal(16, Marshal.OffsetOf<RaviaSurfaceDesc>(nameof(RaviaSurfaceDesc.PhysicalWidth)));
            Assert.Equal(20, Marshal.OffsetOf<RaviaSurfaceDesc>(nameof(RaviaSurfaceDesc.PhysicalHeight)));
            Assert.Equal(24, Marshal.OffsetOf<RaviaSurfaceDesc>(nameof(RaviaSurfaceDesc.DpiScale)));
            Assert.Equal(28, Marshal.OffsetOf<RaviaSurfaceDesc>(nameof(RaviaSurfaceDesc.Flags)));
        }
    }

    [Fact]
    public void MF6_TypedHandleFactoriesAreNonThrowingAndMatchRustShapeRules()
    {
        // Valid per-OS factory shapes.
        RaviaNativeSurfaceHandle apple = RaviaNativeSurfaceHandle.FromCoreAnimationLayer((nint)0x1000);
        Assert.Equal(RaviaSurfaceKind.CoreAnimationLayer, apple.Kind);
        Assert.Equal((nint)0x1000, apple.Primary);
        Assert.Equal(0, apple.Secondary);
        Assert.True(apple.HasValidHandleShape);

        RaviaNativeSurfaceHandle android = RaviaNativeSurfaceHandle.FromAndroidNativeWindow((nint)0x2000);
        Assert.Equal(RaviaSurfaceKind.AndroidNativeWindow, android.Kind);
        Assert.Equal((nint)0x2000, android.Primary);
        Assert.Equal(0, android.Secondary);
        Assert.True(android.HasValidHandleShape);

        RaviaNativeSurfaceHandle winNoInst = RaviaNativeSurfaceHandle.FromWin32((nint)0x3000);
        Assert.Equal(RaviaSurfaceKind.Win32, winNoInst.Kind);
        Assert.Equal(0, winNoInst.Secondary);
        Assert.True(winNoInst.HasValidHandleShape);

        RaviaNativeSurfaceHandle winWithInst = RaviaNativeSurfaceHandle.FromWin32((nint)0x3000, (nint)0x3008);
        Assert.Equal((nint)0x3008, winWithInst.Secondary);
        Assert.True(winWithInst.HasValidHandleShape);

        RaviaNativeSurfaceHandle wayland = RaviaNativeSurfaceHandle.FromWayland((nint)0x4000, (nint)0x4008);
        Assert.Equal(RaviaSurfaceKind.Wayland, wayland.Kind);
        Assert.True(wayland.HasValidHandleShape);

        // X11 accepts unsigned 32-bit XIDs including high-bit 0x8000_0000..=0xFFFF_FFFF without overflow.
        RaviaNativeSurfaceHandle x11Low = RaviaNativeSurfaceHandle.FromX11(0x0040_0001u, (nint)0x5000);
        RaviaNativeSurfaceHandle x11High = RaviaNativeSurfaceHandle.FromX11(uint.MaxValue, (nint)0x5000);
        Assert.True(x11Low.HasValidHandleShape);
        Assert.True(x11High.HasValidHandleShape);
        Assert.Equal(unchecked((nint)uint.MaxValue), x11High.Primary);

        // Invalid shapes are constructed without throwing and report HasValidHandleShape == false.
        Assert.False(new RaviaNativeSurfaceHandle(RaviaSurfaceKind.None, (nint)0x1000, 0).HasValidHandleShape);
        Assert.False(new RaviaNativeSurfaceHandle((RaviaSurfaceKind)99, (nint)0x1000, 0).HasValidHandleShape);
        Assert.False(RaviaNativeSurfaceHandle.FromCoreAnimationLayer(0).HasValidHandleShape);
        Assert.False(new RaviaNativeSurfaceHandle(RaviaSurfaceKind.CoreAnimationLayer, (nint)0x1000, (nint)0x1008).HasValidHandleShape);
        Assert.False(RaviaNativeSurfaceHandle.FromAndroidNativeWindow(0).HasValidHandleShape);
        Assert.False(new RaviaNativeSurfaceHandle(RaviaSurfaceKind.AndroidNativeWindow, (nint)0x2000, (nint)0x2008).HasValidHandleShape);
        Assert.False(RaviaNativeSurfaceHandle.FromWin32(0, (nint)0x3008).HasValidHandleShape);
        Assert.False(RaviaNativeSurfaceHandle.FromWayland(0, (nint)0x4008).HasValidHandleShape);
        Assert.False(RaviaNativeSurfaceHandle.FromWayland((nint)0x4000, 0).HasValidHandleShape);
        Assert.False(RaviaNativeSurfaceHandle.FromX11(0u, (nint)0x5000).HasValidHandleShape);
        Assert.False(RaviaNativeSurfaceHandle.FromX11(0x0040_0001u, 0).HasValidHandleShape);

        if (nint.Size == 8)
        {
            nuint overflowXid = unchecked((nuint)0x1_0000_0000ul);
            RaviaNativeSurfaceHandle x11Overflow = RaviaNativeSurfaceHandle.FromX11(overflowXid, (nint)0x5000);
            Assert.False(x11Overflow.HasValidHandleShape);
            Assert.Equal(unchecked((nint)overflowXid), x11Overflow.Primary);
        }
    }

    [Fact]
    public void MF3_TryCreateWithReportRejectsUnsupportedKindsAndBadShapesBeforeUnsafe()
    {
        Span<RaviaAdapterAttemptInfo> attempts = stackalloc RaviaAdapterAttemptInfo[8];
        RaviaSurfaceKind[] candidateKinds =
        [
            RaviaSurfaceKind.None,
            RaviaSurfaceKind.CoreAnimationLayer,
            RaviaSurfaceKind.AndroidNativeWindow,
            RaviaSurfaceKind.Win32,
            RaviaSurfaceKind.Wayland,
            RaviaSurfaceKind.X11,
            (RaviaSurfaceKind)99,
        ];

        int verifiedUnsupported = 0;
        for (int i = 0; i < candidateKinds.Length; i++)
        {
            RaviaSurfaceKind kind = candidateKinds[i];
            if (IsSurfaceKindSupportedOnCurrentOs(kind))
            {
                continue;
            }

            verifiedUnsupported++;
            var handle = new RaviaNativeSurfaceHandle(kind, (nint)0x1000, (nint)0x2000);
            RaviaStatus status = RaviaGpuSurface.TryCreateFromHandleWithReport(
                in handle,
                RaviaPresentMode.FifoVsync,
                physicalWidth: 640u,
                physicalHeight: 480u,
                dpiScale: 2.0f,
                flags: RaviaSurfaceFlags.None,
                attempts,
                out RaviaGpuSelectionReport report,
                out RaviaGpuSurface? surface);

            Assert.Equal(RaviaStatus.InvalidArgument, status);
            Assert.Null(surface);
            Assert.Equal(1u, report.AttemptCount);
            Assert.Equal(RaviaRendererFailureStage.SurfaceCreation, report.TerminalFailureStage);
            Assert.Equal(RaviaRendererFailureStage.SurfaceCreation, attempts[0].ToPortableRecord().FailureStage);
            Assert.Equal(RaviaStatus.InvalidArgument, attempts[0].Status);
        }

        Assert.True(verifiedUnsupported >= 4);

        // Active-OS structural rejections (never dereferencing Primary on invalid secondary/dims/DPI).
        if (OperatingSystem.IsMacOS())
        {
            var badSecondary = new RaviaNativeSurfaceHandle(RaviaSurfaceKind.CoreAnimationLayer, (nint)0x1000, (nint)0x2000);
            RaviaStatus secStatus = RaviaGpuSurface.TryCreateFromHandleWithReport(
                in badSecondary,
                RaviaPresentMode.FifoVsync,
                640u,
                480u,
                2.0f,
                RaviaSurfaceFlags.None,
                attempts,
                out RaviaGpuSelectionReport secReport,
                out RaviaGpuSurface? secSurface);
            Assert.Equal(RaviaStatus.InvalidArgument, secStatus);
            Assert.Null(secSurface);
            Assert.Equal(1u, secReport.AttemptCount);
            Assert.Equal(RaviaRendererFailureStage.SurfaceCreation, secReport.TerminalFailureStage);

            RaviaNativeSurfaceHandle zeroDim = RaviaNativeSurfaceHandle.FromCoreAnimationLayer((nint)0x1000);
            RaviaStatus dimStatus = RaviaGpuSurface.TryCreateFromHandleWithReport(
                in zeroDim,
                RaviaPresentMode.FifoVsync,
                0u,
                480u,
                2.0f,
                RaviaSurfaceFlags.None,
                attempts,
                out RaviaGpuSelectionReport dimReport,
                out RaviaGpuSurface? dimSurface);
            Assert.Equal(RaviaStatus.InvalidArgument, dimStatus);
            Assert.Null(dimSurface);
            Assert.Equal(RaviaRendererFailureStage.SurfaceCreation, dimReport.TerminalFailureStage);

            RaviaStatus nanDpiStatus = RaviaGpuSurface.TryCreateFromHandleWithReport(
                in zeroDim,
                RaviaPresentMode.FifoVsync,
                640u,
                480u,
                float.NaN,
                RaviaSurfaceFlags.None,
                attempts,
                out RaviaGpuSelectionReport dpiReport,
                out RaviaGpuSurface? dpiSurface);
            Assert.Equal(RaviaStatus.InvalidArgument, nanDpiStatus);
            Assert.Null(dpiSurface);
            Assert.Equal(RaviaRendererFailureStage.SurfaceCreation, dpiReport.TerminalFailureStage);
        }
    }

    [Fact]
    public void MF7_HandleConstructionAndTryCreateWithReportFailureAllocateZeroManagedBytes()
    {
        Span<RaviaAdapterAttemptInfo> attempts = stackalloc RaviaAdapterAttemptInfo[8];
        RaviaNativeSurfaceHandle unsupported = GetUnsupportedHandleForCurrentOs();

        // Warm JIT & native P/Invoke marshaling stubs before measuring.
        for (int i = 0; i < 8; i++)
        {
            RaviaNativeSurfaceHandle h = OperatingSystem.IsLinux()
                ? RaviaNativeSurfaceHandle.FromWin32((nint)0x3000, (nint)0x3008)
                : RaviaNativeSurfaceHandle.FromWayland((nint)0x4000, (nint)0x4008);
            _ = h.HasValidHandleShape;
            _ = h.ToSurfaceDesc(RaviaPresentMode.FifoVsync, 640u, 480u, 2.0f);
            RaviaStatus warmStatus = RaviaGpuSurface.TryCreateFromHandleWithReport(
                in unsupported,
                RaviaPresentMode.FifoVsync,
                640u,
                480u,
                2.0f,
                RaviaSurfaceFlags.None,
                attempts,
                out RaviaGpuSelectionReport warmReport,
                out RaviaGpuSurface? warmSurface);
            Assert.Equal(RaviaStatus.InvalidArgument, warmStatus);
            Assert.Null(warmSurface);
            Assert.Equal(1u, warmReport.AttemptCount);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 64; i++)
        {
            RaviaNativeSurfaceHandle h = OperatingSystem.IsLinux()
                ? RaviaNativeSurfaceHandle.FromWin32((nint)0x3000, (nint)0x3008)
                : RaviaNativeSurfaceHandle.FromWayland((nint)0x4000, (nint)0x4008);
            bool okShape = h.HasValidHandleShape;
            RaviaSurfaceDesc desc = h.ToSurfaceDesc(RaviaPresentMode.FifoVsync, 640u, 480u, 2.0f);
            RaviaStatus status = RaviaGpuSurface.TryCreateWithReport(
                in desc,
                attempts,
                out RaviaGpuSelectionReport report,
                out RaviaGpuSurface? surface);
            RaviaStatus handleStatus = RaviaGpuSurface.TryCreateFromHandleWithReport(
                in h,
                RaviaPresentMode.FifoVsync,
                640u,
                480u,
                2.0f,
                RaviaSurfaceFlags.None,
                attempts,
                out RaviaGpuSelectionReport handleReport,
                out RaviaGpuSurface? handleSurface);

            if (!okShape ||
                status != RaviaStatus.InvalidArgument ||
                handleStatus != RaviaStatus.InvalidArgument ||
                surface is not null ||
                handleSurface is not null ||
                report.TerminalFailureStage != RaviaRendererFailureStage.SurfaceCreation ||
                handleReport.TerminalFailureStage != RaviaRendererFailureStage.SurfaceCreation)
            {
                Assert.Fail("Unexpected surface probe result during zero-GC loop.");
            }
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0L, allocated);
    }

    [Fact]
    public void MF5_AppleFontFallbackAndImageDecodeRetainParityAfterPlatformMigration()
    {
        using var ctx = new RaviaGpuContext();
        RaviaFontFallbackStats initial = ctx.GetFontFallbackStats();
        Assert.Equal(0u, initial.OsQueryCount);
        Assert.Equal(0u, initial.LoadedFaceCount);
        Assert.True(initial.IsEnabled);

        // Minimal 1x1 opaque red PNG (valid in both Auto/Apple CGImageSource and PureRust modes).
        byte[] png1x1 =
        [
            0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
            0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
            0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01,
            0x08, 0x02, 0x00, 0x00, 0x00, 0x90, 0x77, 0x53,
            0xDE, 0x00, 0x00, 0x00, 0x0C, 0x49, 0x44, 0x41,
            0x54, 0x08, 0xD7, 0x63, 0xF8, 0xCF, 0xC0, 0x00,
            0x00, 0x03, 0x01, 0x01, 0x00, 0x18, 0xDD, 0x8D,
            0xB0, 0x00, 0x00, 0x00, 0x00, 0x49, 0x45, 0x4E,
            0x44, 0xAE, 0x42, 0x60, 0x82,
        ];

        bool pureDecoded = RaviaGpuContext.TryDecodeImageOffThread(
            png1x1,
            maxTargetPx: 16u,
            RaviaImageDecoderMode.PureRust,
            out nint purePtr,
            out DecodedImageMetadata pureMeta);
        try
        {
            Assert.True(pureDecoded);
            Assert.NotEqual(0, purePtr);
            Assert.Equal(1u, pureMeta.NaturalWidth);
            Assert.Equal(1u, pureMeta.NaturalHeight);
        }
        finally
        {
            ctx.FreeDecoded(purePtr);
        }

        if (OperatingSystem.IsMacOS())
        {
            bool appleDecoded = RaviaGpuContext.TryDecodeImageOffThread(
                png1x1,
                maxTargetPx: 16u,
                RaviaImageDecoderMode.Auto,
                out nint applePtr,
                out DecodedImageMetadata appleMeta);
            try
            {
                Assert.True(appleDecoded);
                Assert.NotEqual(0, applePtr);
                Assert.Equal(pureMeta, appleMeta);
            }
            finally
            {
                ctx.FreeDecoded(applePtr);
            }

            // CJK text triggers lazy CoreText fallback via platform::apple::font_fallback.
            using var arena = new FrameArena();
            FrameBuilder builder = arena.BeginFrame(200f, 60f, 1f);
            _ = builder.OpenCol(Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(60f) });
            _ = builder.Text(Style.Default with { FontSize = 16f }, "日本語テスト"u8);
            builder.CloseCol();
            ctx.ComputeLayout(arena);

            RaviaFontFallbackStats afterCjk = ctx.GetFontFallbackStats();
            Assert.True(afterCjk.OsQueryCount > 0u);
            Assert.True(afterCjk.LoadedFaceCount > 0u);
        }
    }
}
