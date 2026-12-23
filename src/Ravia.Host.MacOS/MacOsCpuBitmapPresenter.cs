using Ravia.Gpu;

namespace Ravia.Host.MacOS;

/// <summary>
/// Native macOS CPU bitmap presenter (<see cref="ICpuBitmapPresenter"/>) that synchronously presents
/// CPU pixel buffers onto a plain CoreAnimation <c>CALayer</c> via immutable CoreFoundation <c>CFData</c>
/// + <c>CGImageCreate</c> + <c>CATransaction</c> (<c>disableActions = YES</c>) with zero <c>CAMetalLayer</c>,
/// zero <c>wgpu</c>, and <c>0 B</c> steady-state managed GC (<c>M14</c> <c>D7a</c>).
/// </summary>
/// <remarks>
/// <para>
/// <b>Thread-safety &amp; ownership:</b> <see cref="Present"/>, <see cref="Resize"/>, <see cref="Invalidate"/>,
/// <see cref="Clear"/>, and <see cref="Dispose"/> are serialized under an internal lock. Layers attached to an
/// AppKit <c>NSView</c>/<c>NSWindow</c> should be presented on the macOS main thread; detached layers created via
/// <see cref="CreateDetached"/> are safe under the internal lock from any thread.
/// </para>
/// <para>
/// <b>Lifetime:</b> <see cref="CreateForLayer"/> always retains the target <c>CALayer</c> and <see cref="Dispose"/>
/// releases it (removing it from its superlayer only when <c>ownsLayer == true</c>), guaranteeing safety even if
/// the host window tears down before the presenter.
/// </para>
/// </remarks>
public sealed unsafe class MacOsCpuBitmapPresenter : ICpuBitmapPresenter
{
    private readonly Lock _lock = new();
    private readonly bool _ownsLayer;

    private readonly nint _clsCATransaction;
    private readonly nint _selBegin;
    private readonly nint _selCommit;
    private readonly nint _selFlush;
    private readonly nint _selSetDisableActions;
    private readonly nint _selSetContents;
    private readonly nint _selSetContentsScale;
    private readonly nint _selSetFrame;
    private readonly nint _selSetNeedsDisplay;
    private readonly nint _selRemoveFromSuperlayer;
    private readonly nint _selRelease;

    private nint _layer;
    private nint _srgbColorSpace;
    private nint _currentImage;
    private uint _presentedWidth;
    private uint _presentedHeight;
    private float _dpiScale;
    private int _presentCount;
    private uint _lastGeneration;
    private int _invalidateCount;
    private int _disposedFlag;

    private MacOsCpuBitmapPresenter(
        nint caLayerHandle,
        uint physicalWidth,
        uint physicalHeight,
        float dpiScale,
        bool ownsLayer)
    {
        ObjCRuntime.EnsureFrameworksLoaded();
        _ownsLayer = ownsLayer;
        _presentedWidth = physicalWidth;
        _presentedHeight = physicalHeight;
        _dpiScale = dpiScale;

        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            _clsCATransaction = ObjCRuntime.GetClass("CATransaction");
            _selBegin = ObjCRuntime.RegisterSelector("begin");
            _selCommit = ObjCRuntime.RegisterSelector("commit");
            _selFlush = ObjCRuntime.RegisterSelector("flush");
            _selSetDisableActions = ObjCRuntime.RegisterSelector("setDisableActions:");
            _selSetContents = ObjCRuntime.RegisterSelector("setContents:");
            _selSetContentsScale = ObjCRuntime.RegisterSelector("setContentsScale:");
            _selSetFrame = ObjCRuntime.RegisterSelector("setFrame:");
            _selSetNeedsDisplay = ObjCRuntime.RegisterSelector("setNeedsDisplay");
            _selRemoveFromSuperlayer = ObjCRuntime.RegisterSelector("removeFromSuperlayer");
            _selRelease = ObjCRuntime.RegisterSelector("release");

            nint selRetain = ObjCRuntime.RegisterSelector("retain");
            nint selSetOpaque = ObjCRuntime.RegisterSelector("setOpaque:");
            nint selSetContentsGravity = ObjCRuntime.RegisterSelector("setContentsGravity:");

            _layer = ObjCRuntime.MsgSend_IntPtr(caLayerHandle, selRetain);
            if (_layer == 0)
            {
                throw new InvalidOperationException("Failed to retain target CoreAnimation CALayer.");
            }

            _srgbColorSpace = MacOsCoreGraphics.CreateSrgbColorSpace();
            if (_srgbColorSpace == 0)
            {
                ObjCRuntime.MsgSend_Void(_layer, _selRelease);
                _layer = 0;
                throw new InvalidOperationException("Failed to create sRGB CGColorSpaceRef for CPU bitmap presentation.");
            }

            nint gravityResize = MacOsCoreGraphics.GetGravityResizeNSString();
            ObjCRuntime.MsgSend_Void(_clsCATransaction, _selBegin);
            try
            {
                ObjCRuntime.MsgSend_Void_Bool(_clsCATransaction, _selSetDisableActions, true);
                ObjCRuntime.MsgSend_Void_Bool(_layer, selSetOpaque, true);
                if (gravityResize != 0)
                {
                    ObjCRuntime.MsgSend_Void_IntPtr(_layer, selSetContentsGravity, gravityResize);
                }

                ObjCRuntime.MsgSend_Void_Double(_layer, _selSetContentsScale, dpiScale);
                if (_ownsLayer)
                {
                    var frame = new ObjCRuntime.CGRect(0, 0, physicalWidth / (double)dpiScale, physicalHeight / (double)dpiScale);
                    ObjCRuntime.MsgSend_Void_CGRect(_layer, _selSetFrame, frame);
                }
            }
            finally
            {
                ObjCRuntime.MsgSend_Void(_clsCATransaction, _selCommit);
            }
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    /// <summary>
    /// Creates a <see cref="MacOsCpuBitmapPresenter"/> bound to an existing macOS <c>CALayer</c> handle.
    /// </summary>
    /// <param name="caLayerHandle">Non-zero Objective-C <c>CALayer*</c> pointer (retained for the presenter's lifetime).</param>
    /// <param name="physicalWidth">Initial physical backing width in pixels (<c>1..=16384</c>).</param>
    /// <param name="physicalHeight">Initial physical backing height in pixels (<c>1..=16384</c>).</param>
    /// <param name="dpiScale">Initial logical-to-physical DPI scale factor (finite, <c>&gt; 0</c>).</param>
    /// <param name="ownsLayer">
    /// True when the presenter owns the layer's geometry and should detach it via <c>removeFromSuperlayer</c> on disposal.
    /// </param>
    public static MacOsCpuBitmapPresenter CreateForLayer(
        nint caLayerHandle,
        uint physicalWidth,
        uint physicalHeight,
        float dpiScale = 1f,
        bool ownsLayer = false)
    {
        if (!OperatingSystem.IsMacOS())
        {
            throw new PlatformNotSupportedException("MacOsCpuBitmapPresenter is only supported on macOS.");
        }

        if (caLayerHandle == 0)
        {
            throw new ArgumentException("CALayer handle must be non-zero.", nameof(caLayerHandle));
        }

        ValidateInitialGeometry(physicalWidth, physicalHeight, dpiScale);
        return new MacOsCpuBitmapPresenter(caLayerHandle, physicalWidth, physicalHeight, dpiScale, ownsLayer);
    }

    /// <summary>
    /// Creates a self-contained <see cref="MacOsCpuBitmapPresenter"/> backed by a newly allocated detached plain
    /// <c>CALayer</c> (zero <c>NSWindow</c>, zero <c>CAMetalLayer</c>, zero <c>wgpu</c>).
    /// </summary>
    public static MacOsCpuBitmapPresenter CreateDetached(
        uint physicalWidth,
        uint physicalHeight,
        float dpiScale = 1f)
    {
        if (!OperatingSystem.IsMacOS())
        {
            throw new PlatformNotSupportedException("MacOsCpuBitmapPresenter is only supported on macOS.");
        }

        ValidateInitialGeometry(physicalWidth, physicalHeight, dpiScale);
        ObjCRuntime.EnsureFrameworksLoaded();
        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            nint caLayerCls = ObjCRuntime.GetClass("CALayer");
            nint layer = caLayerCls != 0
                ? ObjCRuntime.MsgSend_IntPtr(caLayerCls, ObjCRuntime.RegisterSelector("layer"))
                : 0;
            if (layer == 0)
            {
                throw new InvalidOperationException("Failed to allocate detached CoreAnimation CALayer.");
            }

            // Pass the autoreleased CALayer directly to CreateForLayer (ownsLayer: true),
            // which retains it exactly once before this autorelease pool drains.
            return CreateForLayer(layer, physicalWidth, physicalHeight, dpiScale, ownsLayer: true);
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    /// <inheritdoc />
    public uint PresentedWidth => Volatile.Read(ref _presentedWidth);

    /// <inheritdoc />
    public uint PresentedHeight => Volatile.Read(ref _presentedHeight);

    /// <inheritdoc />
    public float DpiScale => Volatile.Read(ref _dpiScale);

    /// <inheritdoc />
    public RaviaCpuPixelFormat PreferredPixelFormat => RaviaCpuPixelFormat.Bgra8Premul;

    /// <inheritdoc />
    public int ActiveBufferCount => 2;

    /// <summary>Number of frames successfully presented through this presenter.</summary>
    public int PresentCount => Volatile.Read(ref _presentCount);

    /// <summary>Monotonic frame generation from the most recently presented pixel view (or <c>0</c> if cleared/unpresented).</summary>
    public uint LastGeneration => Volatile.Read(ref _lastGeneration);

    /// <summary>True once <see cref="Dispose"/> has run.</summary>
    public bool IsDisposed => Volatile.Read(ref _disposedFlag) != 0;

    internal nint LayerHandle => Volatile.Read(ref _layer);

    internal nint CurrentImageHandle => Volatile.Read(ref _currentImage);

    internal int InvalidateCount => Volatile.Read(ref _invalidateCount);

    /// <inheritdoc />
    public RaviaStatus Present(in RaviaCpuPixelBufferView pixels, float dpiScale)
    {
        lock (_lock)
        {
            if (_disposedFlag != 0 || _layer == 0)
            {
                return RaviaStatus.InvalidHandle;
            }

            RaviaStatus validation = MacOsBitmapFormatPolicy.ValidatePresentInputs(
                in pixels,
                dpiScale,
                out uint bitmapInfo,
                out uint tightRowBytes,
                out ulong tightTotalBytes);
            if (validation != RaviaStatus.Ok)
            {
                return validation;
            }

            nint pool = ObjCRuntime.AutoreleasePoolPush();
            try
            {
                nint cfData = CreatePixelData(in pixels, tightRowBytes, tightTotalBytes);
                if (cfData == 0)
                {
                    return RaviaStatus.OutOfMemory;
                }

                nint provider = MacOsCoreGraphics.CGDataProviderCreateWithCFData(cfData);
                ObjCRuntime.CFRelease(cfData);
                if (provider == 0)
                {
                    return RaviaStatus.RenderFailed;
                }

                nint cgImage = MacOsCoreGraphics.CGImageCreate(
                    width: pixels.Width,
                    height: pixels.Height,
                    bitsPerComponent: 8u,
                    bitsPerPixel: 32u,
                    bytesPerRow: tightRowBytes,
                    space: _srgbColorSpace,
                    bitmapInfo: bitmapInfo,
                    provider: provider,
                    decode: 0,
                    shouldInterpolate: false,
                    intent: MacOsBitmapFormatPolicy.CGRenderingIntentDefault);
                MacOsCoreGraphics.CGDataProviderRelease(provider);
                if (cgImage == 0)
                {
                    return RaviaStatus.RenderFailed;
                }

                bool dpiChanged = MathF.Abs(dpiScale - _dpiScale) > 0.0001f;
                bool geometryChanged = pixels.Width != _presentedWidth || pixels.Height != _presentedHeight || dpiChanged;

                ObjCRuntime.MsgSend_Void(_clsCATransaction, _selBegin);
                try
                {
                    ObjCRuntime.MsgSend_Void_Bool(_clsCATransaction, _selSetDisableActions, true);
                    if (dpiChanged || _presentCount == 0)
                    {
                        ObjCRuntime.MsgSend_Void_Double(_layer, _selSetContentsScale, dpiScale);
                    }

                    if (_ownsLayer && (geometryChanged || _presentCount == 0))
                    {
                        var frame = new ObjCRuntime.CGRect(0, 0, pixels.Width / (double)dpiScale, pixels.Height / (double)dpiScale);
                        ObjCRuntime.MsgSend_Void_CGRect(_layer, _selSetFrame, frame);
                    }

                    ObjCRuntime.MsgSend_Void_IntPtr(_layer, _selSetContents, cgImage);
                }
                finally
                {
                    ObjCRuntime.MsgSend_Void(_clsCATransaction, _selCommit);
                }

                // Release previous CGImage strictly AFTER CALayer.setContents: installs the replacement.
                nint previousImage = _currentImage;
                Volatile.Write(ref _currentImage, cgImage);
                if (previousImage != 0)
                {
                    MacOsCoreGraphics.CGImageRelease(previousImage);
                }

                Volatile.Write(ref _presentedWidth, pixels.Width);
                Volatile.Write(ref _presentedHeight, pixels.Height);
                Volatile.Write(ref _dpiScale, dpiScale);
                Volatile.Write(ref _lastGeneration, pixels.Generation);
                Volatile.Write(ref _presentCount, _presentCount + 1);
                return RaviaStatus.Ok;
            }
            finally
            {
                ObjCRuntime.AutoreleasePoolPop(pool);
            }
        }
    }

    /// <inheritdoc />
    public void Resize(uint physicalWidth, uint physicalHeight, float dpiScale)
    {
        lock (_lock)
        {
            if (_disposedFlag != 0 || _layer == 0)
            {
                return;
            }

            uint clampedWidth = Math.Clamp(physicalWidth, 1u, CpuPixelBufferBounds.MaxDimension);
            uint clampedHeight = Math.Clamp(physicalHeight, 1u, CpuPixelBufferBounds.MaxDimension);
            float effectiveDpi = float.IsFinite(dpiScale) && dpiScale > 0f ? dpiScale : _dpiScale;

            nint pool = ObjCRuntime.AutoreleasePoolPush();
            try
            {
                ObjCRuntime.MsgSend_Void(_clsCATransaction, _selBegin);
                try
                {
                    ObjCRuntime.MsgSend_Void_Bool(_clsCATransaction, _selSetDisableActions, true);
                    ObjCRuntime.MsgSend_Void_Double(_layer, _selSetContentsScale, effectiveDpi);
                    if (_ownsLayer)
                    {
                        var frame = new ObjCRuntime.CGRect(
                            0,
                            0,
                            clampedWidth / (double)effectiveDpi,
                            clampedHeight / (double)effectiveDpi);
                        ObjCRuntime.MsgSend_Void_CGRect(_layer, _selSetFrame, frame);
                    }
                }
                finally
                {
                    ObjCRuntime.MsgSend_Void(_clsCATransaction, _selCommit);
                }

                Volatile.Write(ref _presentedWidth, clampedWidth);
                Volatile.Write(ref _presentedHeight, clampedHeight);
                Volatile.Write(ref _dpiScale, effectiveDpi);
            }
            finally
            {
                ObjCRuntime.AutoreleasePoolPop(pool);
            }
        }
    }

    /// <inheritdoc />
    public void Invalidate()
    {
        lock (_lock)
        {
            if (_disposedFlag != 0 || _layer == 0)
            {
                return;
            }

            nint pool = ObjCRuntime.AutoreleasePoolPush();
            try
            {
                ObjCRuntime.MsgSend_Void(_layer, _selSetNeedsDisplay);
                Volatile.Write(ref _invalidateCount, _invalidateCount + 1);
            }
            finally
            {
                ObjCRuntime.AutoreleasePoolPop(pool);
            }
        }
    }

    /// <inheritdoc />
    public void Clear()
    {
        lock (_lock)
        {
            if (_disposedFlag != 0 || _layer == 0)
            {
                return;
            }

            nint pool = ObjCRuntime.AutoreleasePoolPush();
            try
            {
                ObjCRuntime.MsgSend_Void(_clsCATransaction, _selBegin);
                try
                {
                    ObjCRuntime.MsgSend_Void_Bool(_clsCATransaction, _selSetDisableActions, true);
                    ObjCRuntime.MsgSend_Void_IntPtr(_layer, _selSetContents, 0);
                }
                finally
                {
                    ObjCRuntime.MsgSend_Void(_clsCATransaction, _selCommit);
                }

                ObjCRuntime.MsgSend_Void(_clsCATransaction, _selFlush);

                nint previousImage = _currentImage;
                Volatile.Write(ref _currentImage, 0);
                if (previousImage != 0)
                {
                    MacOsCoreGraphics.CGImageRelease(previousImage);
                }

                Volatile.Write(ref _lastGeneration, 0u);
            }
            finally
            {
                ObjCRuntime.AutoreleasePoolPop(pool);
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_lock)
        {
            if (Interlocked.Exchange(ref _disposedFlag, 1) != 0)
            {
                return;
            }

            nint pool = ObjCRuntime.AutoreleasePoolPush();
            try
            {
                nint layer = _layer;
                Volatile.Write(ref _layer, 0);
                if (layer != 0)
                {
                    ObjCRuntime.MsgSend_Void(_clsCATransaction, _selBegin);
                    try
                    {
                        ObjCRuntime.MsgSend_Void_Bool(_clsCATransaction, _selSetDisableActions, true);
                        ObjCRuntime.MsgSend_Void_IntPtr(layer, _selSetContents, 0);
                        if (_ownsLayer)
                        {
                            ObjCRuntime.MsgSend_Void(layer, _selRemoveFromSuperlayer);
                        }
                    }
                    finally
                    {
                        ObjCRuntime.MsgSend_Void(_clsCATransaction, _selCommit);
                    }

                    ObjCRuntime.MsgSend_Void(_clsCATransaction, _selFlush);
                    ObjCRuntime.MsgSend_Void(layer, _selRelease);
                }

                nint image = _currentImage;
                Volatile.Write(ref _currentImage, 0);
                if (image != 0)
                {
                    MacOsCoreGraphics.CGImageRelease(image);
                }

                nint colorSpace = _srgbColorSpace;
                _srgbColorSpace = 0;
                if (colorSpace != 0)
                {
                    ObjCRuntime.CGColorSpaceRelease(colorSpace);
                }

                Volatile.Write(ref _lastGeneration, 0u);
            }
            catch
            {
                // Dispose must never throw.
            }
            finally
            {
                ObjCRuntime.AutoreleasePoolPop(pool);
            }
        }
    }

    private static nint CreatePixelData(in RaviaCpuPixelBufferView pixels, uint tightRowBytes, ulong tightTotalBytes)
    {
        if (pixels.StrideBytes == tightRowBytes)
        {
            return ObjCRuntime.CFDataCreate(0, (byte*)pixels.DataPtr, (nint)tightTotalBytes);
        }

        nint mutableData = MacOsCoreGraphics.CFDataCreateMutable(0, (nint)tightTotalBytes);
        if (mutableData == 0)
        {
            return 0;
        }

        MacOsCoreGraphics.CFDataSetLength(mutableData, (nint)tightTotalBytes);
        byte* dst = MacOsCoreGraphics.CFDataGetMutableBytePtr(mutableData);
        if (dst == null || ObjCRuntime.CFDataGetLength(mutableData) < (nint)tightTotalBytes)
        {
            ObjCRuntime.CFRelease(mutableData);
            return 0;
        }

        byte* srcBase = (byte*)pixels.DataPtr;
        nuint srcStride = pixels.StrideBytes;
        nuint dstStride = tightRowBytes;
        uint height = pixels.Height;
        for (uint y = 0u; y < height; y++)
        {
            Buffer.MemoryCopy(
                srcBase + ((nuint)y * srcStride),
                dst + ((nuint)y * dstStride),
                dstStride,
                dstStride);
        }

        return mutableData;
    }

    private static void ValidateInitialGeometry(uint physicalWidth, uint physicalHeight, float dpiScale)
    {
        if (physicalWidth == 0u || physicalWidth > CpuPixelBufferBounds.MaxDimension)
        {
            throw new ArgumentOutOfRangeException(
                nameof(physicalWidth),
                physicalWidth,
                $"Physical width must be in 1..={CpuPixelBufferBounds.MaxDimension}.");
        }

        if (physicalHeight == 0u || physicalHeight > CpuPixelBufferBounds.MaxDimension)
        {
            throw new ArgumentOutOfRangeException(
                nameof(physicalHeight),
                physicalHeight,
                $"Physical height must be in 1..={CpuPixelBufferBounds.MaxDimension}.");
        }

        if (!float.IsFinite(dpiScale) || dpiScale <= 0f)
        {
            throw new ArgumentOutOfRangeException(
                nameof(dpiScale),
                dpiScale,
                "DPI scale must be finite and > 0.");
        }
    }
}
