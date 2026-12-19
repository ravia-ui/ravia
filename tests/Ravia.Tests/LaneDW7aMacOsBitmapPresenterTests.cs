using System.Runtime.InteropServices;
using Ravia.Gpu;
using Ravia.Host.MacOS;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

public sealed unsafe class LaneDW7aMacOsBitmapPresenterTests
{
    // Must-Fail #1: Cross-platform MacOsBitmapFormatPolicy precedence + macOS real CoreGraphics pixel accuracy across all 3 formats & alpha.
    [Fact]
    public void Present_AllFormatsAndSemiTransparentAlpha_ExactCoreGraphicsPixels()
    {
        // Unconditional cross-platform format policy & exact validation precedence checks (D7a-4).
        Assert.True(MacOsBitmapFormatPolicy.TryResolveBitmapInfo(RaviaCpuPixelFormat.Bgra8Premul, out uint bgraInfo));
        Assert.Equal(0x2002u, bgraInfo);
        Assert.True(MacOsBitmapFormatPolicy.TryResolveBitmapInfo(RaviaCpuPixelFormat.Rgba8Premul, out uint rgbaPremulInfo));
        Assert.Equal(0x4001u, rgbaPremulInfo);
        Assert.True(MacOsBitmapFormatPolicy.TryResolveBitmapInfo(RaviaCpuPixelFormat.Rgba8Straight, out uint rgbaStraightInfo));
        Assert.Equal(0x4003u, rgbaStraightInfo);
        Assert.False(MacOsBitmapFormatPolicy.TryResolveBitmapInfo((RaviaCpuPixelFormat)99u, out uint unknownInfo));
        Assert.Equal(0u, unknownInfo);
        Assert.Equal(17, MacOsBitmapFormatPolicy.CGBlendModeCopy);

        // Precedence 1: Scalar / dimension / format / colorSpace / stride alignment & lower-bound -> InvalidArgument (even if DataPtr == 0).
        var zeroWidthAndNullPtr = new RaviaCpuPixelBufferView(0, 0, 0, 4, 0, RaviaCpuPixelFormat.Bgra8Premul, RaviaCpuColorSpace.Srgb, 1);
        Assert.Equal(RaviaStatus.InvalidArgument, MacOsBitmapFormatPolicy.ValidatePresentInputs(in zeroWidthAndNullPtr, 1f, out _, out _, out _));

        var validLayoutNullPtr = new RaviaCpuPixelBufferView(0, 64, 4, 4, 16, RaviaCpuPixelFormat.Bgra8Premul, RaviaCpuColorSpace.Srgb, 1);
        Assert.Equal(RaviaStatus.InvalidArgument, MacOsBitmapFormatPolicy.ValidatePresentInputs(in validLayoutNullPtr, 0f, out _, out _, out _));
        Assert.Equal(RaviaStatus.InvalidArgument, MacOsBitmapFormatPolicy.ValidatePresentInputs(in validLayoutNullPtr, -1f, out _, out _, out _));
        Assert.Equal(RaviaStatus.InvalidArgument, MacOsBitmapFormatPolicy.ValidatePresentInputs(in validLayoutNullPtr, float.NaN, out _, out _, out _));
        Assert.Equal(RaviaStatus.InvalidArgument, MacOsBitmapFormatPolicy.ValidatePresentInputs(in validLayoutNullPtr, float.PositiveInfinity, out _, out _, out _));

        var badColorSpace = new RaviaCpuPixelBufferView(0x1000, 64, 4, 4, 16, RaviaCpuPixelFormat.Bgra8Premul, (RaviaCpuColorSpace)7u, 1);
        Assert.Equal(RaviaStatus.InvalidArgument, MacOsBitmapFormatPolicy.ValidatePresentInputs(in badColorSpace, 1f, out _, out _, out _));

        var badFormat = new RaviaCpuPixelBufferView(0x1000, 64, 4, 4, 16, (RaviaCpuPixelFormat)7u, RaviaCpuColorSpace.Srgb, 1);
        Assert.Equal(RaviaStatus.InvalidArgument, MacOsBitmapFormatPolicy.ValidatePresentInputs(in badFormat, 1f, out _, out _, out _));

        var dimTooBig = new RaviaCpuPixelBufferView(0x1000, 1024, CpuPixelBufferBounds.MaxDimension + 1u, 1, (CpuPixelBufferBounds.MaxDimension + 1u) * 4u, RaviaCpuPixelFormat.Bgra8Premul, RaviaCpuColorSpace.Srgb, 1);
        Assert.Equal(RaviaStatus.InvalidArgument, MacOsBitmapFormatPolicy.ValidatePresentInputs(in dimTooBig, 1f, out _, out _, out _));

        var unalignedStride = new RaviaCpuPixelBufferView(0x1000, 128, 4, 4, 18, RaviaCpuPixelFormat.Bgra8Premul, RaviaCpuColorSpace.Srgb, 1);
        Assert.Equal(RaviaStatus.InvalidArgument, MacOsBitmapFormatPolicy.ValidatePresentInputs(in unalignedStride, 1f, out _, out _, out _));

        var strideTooSmall = new RaviaCpuPixelBufferView(0x1000, 128, 4, 4, 12, RaviaCpuPixelFormat.Bgra8Premul, RaviaCpuColorSpace.Srgb, 1);
        Assert.Equal(RaviaStatus.InvalidArgument, MacOsBitmapFormatPolicy.ValidatePresentInputs(in strideTooSmall, 1f, out _, out _, out _));

        // Precedence 2: Valid scalars/dims/stride with DataPtr == 0 -> NullPointer.
        Assert.Equal(RaviaStatus.NullPointer, MacOsBitmapFormatPolicy.ValidatePresentInputs(in validLayoutNullPtr, 1f, out _, out _, out _));

        // Precedence 3: Over 128 MiB budget (tight AND padded stride) -> BudgetExceeded (must not be masked by ByteLength).
        var overBudgetTight = new RaviaCpuPixelBufferView(0x1000, 16, 8192, 4097, 8192u * 4u, RaviaCpuPixelFormat.Bgra8Premul, RaviaCpuColorSpace.Srgb, 1);
        Assert.Equal(RaviaStatus.BudgetExceeded, MacOsBitmapFormatPolicy.ValidatePresentInputs(in overBudgetTight, 1f, out _, out _, out _));

        var overBudgetPadded = new RaviaCpuPixelBufferView(0x1000, 16, 4096, 8192, (4096u * 4u) + 64u, RaviaCpuPixelFormat.Bgra8Premul, RaviaCpuColorSpace.Srgb, 1);
        Assert.Equal(RaviaStatus.BudgetExceeded, MacOsBitmapFormatPolicy.ValidatePresentInputs(in overBudgetPadded, 1f, out _, out _, out _));

        // Precedence 4: Short ByteLength -> InvalidArgument.
        var shortByteLen = new RaviaCpuPixelBufferView(0x1000, 60, 4, 4, 16, RaviaCpuPixelFormat.Bgra8Premul, RaviaCpuColorSpace.Srgb, 1);
        Assert.Equal(RaviaStatus.InvalidArgument, MacOsBitmapFormatPolicy.ValidatePresentInputs(in shortByteLen, 1f, out _, out _, out _));

        // Valid padded view -> Ok.
        var validPadded = new RaviaCpuPixelBufferView(0x1000, (nuint)(4u * (16u + 64u)), 4, 4, 16u + 64u, RaviaCpuPixelFormat.Bgra8Premul, RaviaCpuColorSpace.Srgb, 1);
        Assert.Equal(RaviaStatus.Ok, MacOsBitmapFormatPolicy.ValidatePresentInputs(in validPadded, 2f, out uint validInfo, out uint tightRow, out ulong tightTotal));
        Assert.Equal(0x2002u, validInfo);
        Assert.Equal(16u, tightRow);
        Assert.Equal(64UL, tightTotal);

        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        // Factory argument validation on macOS.
        Assert.Throws<ArgumentException>(() => MacOsCpuBitmapPresenter.CreateForLayer(0, 64, 64));
        Assert.Throws<ArgumentOutOfRangeException>(() => MacOsCpuBitmapPresenter.CreateDetached(0, 64));
        Assert.Throws<ArgumentOutOfRangeException>(() => MacOsCpuBitmapPresenter.CreateDetached(64, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => MacOsCpuBitmapPresenter.CreateDetached(CpuPixelBufferBounds.MaxDimension + 1u, 64));
        Assert.Throws<ArgumentOutOfRangeException>(() => MacOsCpuBitmapPresenter.CreateDetached(64, 64, 0f));
        Assert.Throws<ArgumentOutOfRangeException>(() => MacOsCpuBitmapPresenter.CreateDetached(64, 64, float.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => MacOsCpuBitmapPresenter.CreateDetached(64, 64, float.PositiveInfinity));

        const uint width = 4u;
        const uint height = 2u;
        const uint stride = width * 4u;
        using MacOsCpuBitmapPresenter presenter = MacOsCpuBitmapPresenter.CreateDetached(width, height, dpiScale: 2f);
        Assert.Equal(RaviaCpuPixelFormat.Bgra8Premul, presenter.PreferredPixelFormat);
        Assert.NotEqual(0, presenter.LayerHandle);
        Assert.Equal(0, presenter.CurrentImageHandle);
        Assert.Equal(0, presenter.PresentCount);
        Assert.Equal(0u, presenter.LastGeneration);

        nint selContents = ObjCRuntime.RegisterSelector("contents");
        byte* src = (byte*)NativeMemory.AllocZeroed(height * stride);
        try
        {
            // 1. Bgra8Premul: row 0 = opaque red (B=20,G=40,R=220,A=255), row 1 = semi-transparent premul (B=32,G=96,R=64,A=128).
            FillTwoRowBuffer(src, width, stride, RaviaCpuPixelFormat.Bgra8Premul, (220, 40, 20, 255), (64, 96, 32, 128));
            var bgraView = new RaviaCpuPixelBufferView((nint)src, height * stride, width, height, stride, RaviaCpuPixelFormat.Bgra8Premul, RaviaCpuColorSpace.Srgb, generation: 1u);
            Assert.Equal(RaviaStatus.Ok, presenter.Present(in bgraView, dpiScale: 2f));
            Assert.Equal(1, presenter.PresentCount);
            Assert.Equal(1u, presenter.LastGeneration);
            Assert.NotEqual(0, presenter.CurrentImageHandle);
            Assert.Equal(presenter.CurrentImageHandle, ObjCRuntime.MsgSend_IntPtr(presenter.LayerHandle, selContents));
            Assert.Equal((nuint)width, MacOsCoreGraphics.CGImageGetWidth(presenter.CurrentImageHandle));
            Assert.Equal((nuint)height, MacOsCoreGraphics.CGImageGetHeight(presenter.CurrentImageHandle));
            Assert.Equal((nuint)stride, MacOsCoreGraphics.CGImageGetBytesPerRow(presenter.CurrentImageHandle));
            Assert.Equal(MacOsBitmapFormatPolicy.CGBitmapInfoBgra8Premul, MacOsCoreGraphics.CGImageGetBitmapInfo(presenter.CurrentImageHandle));

            byte[] readback = ReadBackRgba8Premul(presenter.CurrentImageHandle, width, height);
            AssertPixelRgba(readback, width, x: 0, y: 0, r: 220, g: 40, b: 20, a: 255, tolerance: 0);
            AssertPixelRgba(readback, width, x: 3, y: 1, r: 64, g: 96, b: 32, a: 128, tolerance: 0);

            // 2. Rgba8Premul: row 0 = opaque green-teal, row 1 = semi-transparent premul.
            FillTwoRowBuffer(src, width, stride, RaviaCpuPixelFormat.Rgba8Premul, (30, 180, 150, 255), (50, 80, 100, 128));
            var rgbaPremulView = new RaviaCpuPixelBufferView((nint)src, height * stride, width, height, stride, RaviaCpuPixelFormat.Rgba8Premul, RaviaCpuColorSpace.Srgb, generation: 2u);
            Assert.Equal(RaviaStatus.Ok, presenter.Present(in rgbaPremulView, dpiScale: 2f));
            Assert.Equal(2, presenter.PresentCount);
            Assert.Equal(2u, presenter.LastGeneration);
            Assert.Equal(MacOsBitmapFormatPolicy.CGBitmapInfoRgba8Premul, MacOsCoreGraphics.CGImageGetBitmapInfo(presenter.CurrentImageHandle));

            readback = ReadBackRgba8Premul(presenter.CurrentImageHandle, width, height);
            AssertPixelRgba(readback, width, x: 0, y: 0, r: 30, g: 180, b: 150, a: 255, tolerance: 0);
            AssertPixelRgba(readback, width, x: 2, y: 1, r: 50, g: 80, b: 100, a: 128, tolerance: 0);

            // 3. Rgba8Straight: row 0 = opaque blue, row 1 = semi-transparent straight (R=200,G=100,B=50,A=128 -> premul ~100,50,25,128).
            FillTwoRowBuffer(src, width, stride, RaviaCpuPixelFormat.Rgba8Straight, (15, 75, 240, 255), (200, 100, 50, 128));
            var rgbaStraightView = new RaviaCpuPixelBufferView((nint)src, height * stride, width, height, stride, RaviaCpuPixelFormat.Rgba8Straight, RaviaCpuColorSpace.Srgb, generation: 3u);
            Assert.Equal(RaviaStatus.Ok, presenter.Present(in rgbaStraightView, dpiScale: 2f));
            Assert.Equal(3, presenter.PresentCount);
            Assert.Equal(3u, presenter.LastGeneration);
            Assert.Equal(MacOsBitmapFormatPolicy.CGBitmapInfoRgba8Straight, MacOsCoreGraphics.CGImageGetBitmapInfo(presenter.CurrentImageHandle));

            readback = ReadBackRgba8Premul(presenter.CurrentImageHandle, width, height);
            AssertPixelRgba(readback, width, x: 0, y: 0, r: 15, g: 75, b: 240, a: 255, tolerance: 0);
            AssertPixelRgba(readback, width, x: 1, y: 1, r: 100, g: 50, b: 25, a: 128, tolerance: 2);
        }
        finally
        {
            NativeMemory.Free(src);
        }
    }

    // Must-Fail #2: Non-tight stride, immediate lease dispose + source overwrite/free (UAF proof), HiDPI, Resize, Invalidate, Clear, reversed teardown.
    [Fact]
    public void Present_NonTightStride_HiDpi_Resize_Invalidate_Clear_And_LeaseUafSafety()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        const uint width = 16u;
        const uint height = 8u;
        const uint tightStride = width * 4u;
        const uint paddedStride = tightStride + 64u;
        const nuint totalPaddedBytes = (nuint)(height * paddedStride);

        using MacOsCpuBitmapPresenter presenter = MacOsCpuBitmapPresenter.CreateDetached(width, height, dpiScale: 1f);

        // Allocate non-tight padded buffer with poisoned padding bytes, present, then IMMEDIATELY overwrite with 0xCC and free.
        byte* src = (byte*)NativeMemory.Alloc(totalPaddedBytes);
        new Span<byte>(src, (int)totalPaddedBytes).Fill(0xAA);
        for (uint y = 0; y < height; y++)
        {
            byte* row = src + ((nuint)y * paddedStride);
            for (uint x = 0; x < width; x++)
            {
                byte* px = row + (x * 4u);
                px[0] = (byte)(20 + y * 10); // B
                px[1] = (byte)(40 + x * 8);  // G
                px[2] = (byte)(180 - y * 5); // R
                px[3] = 255;                 // A
            }
        }

        var paddedView = new RaviaCpuPixelBufferView(
            dataPtr: (nint)src,
            byteLength: totalPaddedBytes,
            width: width,
            height: height,
            strideBytes: paddedStride,
            pixelFormat: RaviaCpuPixelFormat.Bgra8Premul,
            colorSpace: RaviaCpuColorSpace.Srgb,
            generation: 7u);
        Assert.Equal(RaviaStatus.Ok, presenter.Present(in paddedView, dpiScale: 2f));

        // Poison and free source buffer immediately to prove zero dangling pointers / zero UAF.
        new Span<byte>(src, (int)totalPaddedBytes).Fill(0xCC);
        NativeMemory.Free(src);

        Assert.Equal(width, presenter.PresentedWidth);
        Assert.Equal(height, presenter.PresentedHeight);
        Assert.Equal(2f, presenter.DpiScale);
        Assert.Equal(7u, presenter.LastGeneration);
        Assert.Equal((nuint)tightStride, MacOsCoreGraphics.CGImageGetBytesPerRow(presenter.CurrentImageHandle));

        byte[] readback = ReadBackRgba8Premul(presenter.CurrentImageHandle, width, height);
        for (uint y = 0; y < height; y++)
        {
            for (uint x = 0; x < width; x++)
            {
                AssertPixelRgba(
                    readback,
                    width,
                    x,
                    y,
                    r: (byte)(180 - y * 5),
                    g: (byte)(40 + x * 8),
                    b: (byte)(20 + y * 10),
                    a: 255,
                    tolerance: 0);
            }
        }

        // Resize clamps dims >= 1 and <= MaxDimension, ignores invalid dpiScale, and preserves current image.
        nint imageBeforeResize = presenter.CurrentImageHandle;
        presenter.Resize(0u, 0u, float.NaN);
        Assert.Equal(1u, presenter.PresentedWidth);
        Assert.Equal(1u, presenter.PresentedHeight);
        Assert.Equal(2f, presenter.DpiScale);
        Assert.Equal(imageBeforeResize, presenter.CurrentImageHandle);

        presenter.Resize(CpuPixelBufferBounds.MaxDimension + 50u, CpuPixelBufferBounds.MaxDimension + 50u, 0f);
        Assert.Equal(CpuPixelBufferBounds.MaxDimension, presenter.PresentedWidth);
        Assert.Equal(CpuPixelBufferBounds.MaxDimension, presenter.PresentedHeight);
        Assert.Equal(2f, presenter.DpiScale);

        presenter.Resize(16u, 16u, float.PositiveInfinity);
        Assert.Equal(16u, presenter.PresentedWidth);
        Assert.Equal(16u, presenter.PresentedHeight);
        Assert.Equal(2f, presenter.DpiScale);

        presenter.Resize(320u, 240u, 1.5f);
        Assert.Equal(320u, presenter.PresentedWidth);
        Assert.Equal(240u, presenter.PresentedHeight);
        Assert.Equal(1.5f, presenter.DpiScale);
        double caScale = ObjCRuntime.MsgSend_Double(presenter.LayerHandle, ObjCRuntime.RegisterSelector("contentsScale"));
        Assert.Equal(1.5, caScale, precision: 3);
        Assert.Equal(imageBeforeResize, presenter.CurrentImageHandle);

        // Invalidate increments expose counter.
        presenter.Invalidate();
        Assert.Equal(1, presenter.InvalidateCount);

        // Clear zeroes CALayer.contents, CurrentImageHandle, and LastGeneration.
        presenter.Clear();
        Assert.Equal(0, presenter.CurrentImageHandle);
        Assert.Equal(0u, presenter.LastGeneration);
        Assert.Equal(0, ObjCRuntime.MsgSend_IntPtr(presenter.LayerHandle, ObjCRuntime.RegisterSelector("contents")));

        // Reversed teardown order safety: external owner releases its CALayer reference BEFORE presenter disposes.
        ObjCRuntime.EnsureFrameworksLoaded();
        nint pool = ObjCRuntime.AutoreleasePoolPush();
        nint externalLayer;
        MacOsCpuBitmapPresenter borrowedPresenter;
        try
        {
            nint caLayerCls = ObjCRuntime.GetClass("CALayer");
            externalLayer = ObjCRuntime.MsgSend_IntPtr(
                ObjCRuntime.MsgSend_IntPtr(caLayerCls, ObjCRuntime.RegisterSelector("layer")),
                ObjCRuntime.RegisterSelector("retain"));
            borrowedPresenter = MacOsCpuBitmapPresenter.CreateForLayer(externalLayer, 8u, 8u, dpiScale: 2f, ownsLayer: false);
            // Simulate host window tearing down and releasing its ref first.
            ObjCRuntime.MsgSend_Void(externalLayer, ObjCRuntime.RegisterSelector("release"));
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }

        // Presenter still holds its own retain on the CALayer and must operate & dispose cleanly.
        byte* smallBuf = (byte*)NativeMemory.AllocZeroed(8u * 8u * 4u);
        try
        {
            var smallView = new RaviaCpuPixelBufferView((nint)smallBuf, 8u * 8u * 4u, 8u, 8u, 32u, RaviaCpuPixelFormat.Bgra8Premul, RaviaCpuColorSpace.Srgb, 1u);
            Assert.Equal(RaviaStatus.Ok, borrowedPresenter.Present(in smallView, 2f));
            borrowedPresenter.Invalidate();
            borrowedPresenter.Clear();
            borrowedPresenter.Dispose();
            borrowedPresenter.Dispose(); // idempotent

            Assert.True(borrowedPresenter.IsDisposed);
            Assert.Equal(RaviaStatus.InvalidHandle, borrowedPresenter.Present(in smallView, 2f));
            borrowedPresenter.Resize(16u, 16u, 1f);
            borrowedPresenter.Invalidate();
            borrowedPresenter.Clear();
        }
        finally
        {
            NativeMemory.Free(smallBuf);
        }
    }

    // Must-Fail #3: Two isolated presenters (multi-window parity) + 0 B steady-state managed GC across 120 Present calls.
    [Fact]
    public void MultiWindow_TwoPresentersIsolated_And_SteadyStateZeroGc()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        using var presenterA = MacOsCpuBitmapPresenter.CreateDetached(64u, 48u, dpiScale: 1f);
        using var presenterB = MacOsCpuBitmapPresenter.CreateDetached(96u, 64u, dpiScale: 2f);
        Assert.NotEqual(presenterA.LayerHandle, presenterB.LayerHandle);

        byte* bufA = (byte*)NativeMemory.AllocZeroed(64u * 48u * 4u);
        byte* bufB = (byte*)NativeMemory.AllocZeroed(96u * 64u * 4u);
        try
        {
            FillSolidBgra(bufA, 64u, 48u, r: 210, g: 30, b: 40, a: 255);
            FillSolidBgra(bufB, 96u, 64u, r: 20, g: 90, b: 230, a: 255);

            var viewA = new RaviaCpuPixelBufferView((nint)bufA, 64u * 48u * 4u, 64u, 48u, 64u * 4u, RaviaCpuPixelFormat.Bgra8Premul, RaviaCpuColorSpace.Srgb, 1u);
            var viewB = new RaviaCpuPixelBufferView((nint)bufB, 96u * 64u * 4u, 96u, 64u, 96u * 4u, RaviaCpuPixelFormat.Bgra8Premul, RaviaCpuColorSpace.Srgb, 10u);

            Assert.Equal(RaviaStatus.Ok, presenterA.Present(in viewA, 1f));
            Assert.Equal(RaviaStatus.Ok, presenterB.Present(in viewB, 2f));
            Assert.NotEqual(presenterA.CurrentImageHandle, presenterB.CurrentImageHandle);

            byte[] rbA = ReadBackRgba8Premul(presenterA.CurrentImageHandle, 64u, 48u);
            byte[] rbB = ReadBackRgba8Premul(presenterB.CurrentImageHandle, 96u, 64u);
            AssertPixelRgba(rbA, 64u, 10, 10, r: 210, g: 30, b: 40, a: 255, tolerance: 0);
            AssertPixelRgba(rbB, 96u, 20, 20, r: 20, g: 90, b: 230, a: 255, tolerance: 0);

            // Disposing presenter A must not affect presenter B.
            presenterA.Dispose();
            Assert.True(presenterA.IsDisposed);
            Assert.False(presenterB.IsDisposed);

            byte[] rbBAfter = ReadBackRgba8Premul(presenterB.CurrentImageHandle, 96u, 64u);
            AssertPixelRgba(rbBAfter, 96u, 20, 20, r: 20, g: 90, b: 230, a: 255, tolerance: 0);

            // 120 steady-state Present calls must allocate 0 B on the managed GC heap.
            uint gen = 11u;
            ZeroGcAssert.AssertZeroAllocations(() =>
            {
                var frameView = new RaviaCpuPixelBufferView(
                    (nint)bufB,
                    96u * 64u * 4u,
                    96u,
                    64u,
                    96u * 4u,
                    RaviaCpuPixelFormat.Bgra8Premul,
                    RaviaCpuColorSpace.Srgb,
                    gen++);
                if (presenterB.Present(in frameView, 2f) != RaviaStatus.Ok)
                {
                    throw new InvalidOperationException("Steady-state Present failed.");
                }
            }, warmupIterations: 5, measuredIterations: 120, label: "MacOsCpuBitmapPresenter steady-state 120-frame Present");
        }
        finally
        {
            NativeMemory.Free(bufA);
            NativeMemory.Free(bufB);
        }
    }

    private static void FillTwoRowBuffer(
        byte* dst,
        uint width,
        uint stride,
        RaviaCpuPixelFormat format,
        (byte R, byte G, byte B, byte A) row0,
        (byte R, byte G, byte B, byte A) row1)
    {
        for (uint y = 0; y < 2u; y++)
        {
            (byte r, byte g, byte b, byte a) = y == 0 ? row0 : row1;
            byte* row = dst + ((nuint)y * stride);
            for (uint x = 0; x < width; x++)
            {
                byte* px = row + (x * 4u);
                if (format == RaviaCpuPixelFormat.Bgra8Premul)
                {
                    px[0] = b;
                    px[1] = g;
                    px[2] = r;
                    px[3] = a;
                }
                else
                {
                    px[0] = r;
                    px[1] = g;
                    px[2] = b;
                    px[3] = a;
                }
            }
        }
    }

    private static void FillSolidBgra(byte* dst, uint width, uint height, byte r, byte g, byte b, byte a)
    {
        uint count = width * height;
        for (uint i = 0; i < count; i++)
        {
            byte* px = dst + ((nuint)i * 4u);
            px[0] = b;
            px[1] = g;
            px[2] = r;
            px[3] = a;
        }
    }

    private static byte[] ReadBackRgba8Premul(nint cgImage, uint width, uint height)
    {
        Assert.NotEqual(0, cgImage);
        uint rowBytes = width * 4u;
        byte[] output = new byte[height * rowBytes];
        nint cs = MacOsCoreGraphics.CreateSrgbColorSpace();
        Assert.NotEqual(0, cs);
        try
        {
            fixed (byte* dstPtr = output)
            {
                nint ctx = MacOsCoreGraphics.CGBitmapContextCreate(
                    dstPtr,
                    width,
                    height,
                    bitsPerComponent: 8u,
                    bytesPerRow: rowBytes,
                    space: cs,
                    bitmapInfo: MacOsBitmapFormatPolicy.CGBitmapInfoRgba8Premul);
                Assert.NotEqual(0, ctx);
                try
                {
                    MacOsCoreGraphics.CGContextSetBlendMode(ctx, MacOsBitmapFormatPolicy.CGBlendModeCopy);
                    MacOsCoreGraphics.CGContextDrawImage(ctx, new ObjCRuntime.CGRect(0, 0, width, height), cgImage);
                }
                finally
                {
                    MacOsCoreGraphics.CGContextRelease(ctx);
                }
            }
        }
        finally
        {
            ObjCRuntime.CGColorSpaceRelease(cs);
        }

        return output;
    }

    private static void AssertPixelRgba(
        byte[] rgba,
        uint width,
        uint x,
        uint y,
        byte r,
        byte g,
        byte b,
        byte a,
        int tolerance)
    {
        int idx = (int)(((y * width) + x) * 4u);
        Assert.InRange(Math.Abs(rgba[idx] - r), 0, tolerance);
        Assert.InRange(Math.Abs(rgba[idx + 1] - g), 0, tolerance);
        Assert.InRange(Math.Abs(rgba[idx + 2] - b), 0, tolerance);
        Assert.InRange(Math.Abs(rgba[idx + 3] - a), 0, tolerance);
    }
}
