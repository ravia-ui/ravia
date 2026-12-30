using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Android.Graphics;
using Android.Hardware;
using Android.Media;
using Android.OS;
using Android.Runtime;
using Android.Views;
using Java.Nio;

namespace Ravia.Host.Android;

/// <summary>
/// Reusable Android <see cref="ImageReader"/> + <see cref="Surface"/> producer backed by
/// <see cref="IExternalTextureHost"/> for zero-CPU-readback Vulkan <c>AHardwareBuffer</c> streaming
/// (e.g., <c>pt/video_render</c> EGL/GLES preview or <c>Ravia.Camera.Android</c> <c>Camera2</c> preview).
/// </summary>
/// <remarks>
/// On Android API 29+, acquires <c>AHardwareBuffer*</c> via <c>AHardwareBuffer_fromHardwareBuffer</c>
/// + <c>AHardwareBuffer_acquire</c> and publishes via
/// <see cref="IExternalTextureHost.PublishAndroidHardwareBuffer"/> with an
/// <see cref="UnmanagedCallersOnlyAttribute"/> release callback calling <c>AHardwareBuffer_release</c>.
/// Automatically switches to <see cref="IExternalTextureHost.PublishRgba8"/> on API 28 or whenever
/// <see cref="IExternalTextureHost.IsAndroidHardwareBufferFallbackActive"/> latches <c>true</c>.
/// </remarks>
[ExcludeFromCodeCoverage]
public sealed unsafe partial class AndroidExternalTextureSurface : IDisposable
{
    private const long HardwareBufferUsageCpuReadRarely = 0x2L;
    private const long HardwareBufferUsageGpuSampledImage = 0x100L;
    private const long HardwareBufferUsageGpuColorOutput = 0x200L;
    private const int MinRingImages = 4;

    private readonly IExternalTextureHost _textureHost;
    private readonly GpuViewportFlags _flags;
    private readonly HandlerThread _handlerThread;
    private readonly Handler _handler;
    private readonly ImageAvailableListener _listener;
    private ImageReader? _imageReader;
    private Surface? _inputSurface;
    private int _latchedLocalAhbFallback;
    private int _disposed;

    private AndroidExternalTextureSurface(
        IExternalTextureHost textureHost,
        ExternalTextureId textureId,
        uint width,
        uint height,
        int maxImages,
        GpuViewportFlags flags)
    {
        _textureHost = textureHost;
        TextureId = textureId;
        Width = width;
        Height = height;
        _flags = flags;

        _handlerThread = new HandlerThread("ravia-ext-tex-reader");
        _handlerThread.Start();
        Looper looper = _handlerThread.Looper ?? Looper.MainLooper!;
        _handler = new Handler(looper);
        _listener = new ImageAvailableListener(this);

        int clampedMaxImages = Math.Max(MinRingImages, maxImages);
        _imageReader = CreateImageReader(width, height, clampedMaxImages);

        _imageReader.SetOnImageAvailableListener(_listener, _handler);
        _inputSurface = _imageReader.Surface;
    }

    private static ImageReader CreateImageReader(uint width, uint height, int clampedMaxImages)
    {
        const ImageFormatType rgba8888Format = (ImageFormatType)Format.Rgba8888;
        if (OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            try
            {
                // Include USAGE_CPU_READ_RARELY so API 29+ latched RGBA8 fallback can map
                // Image.GetPlanes() when Vulkan AHB import is unavailable, while keeping
                // GPU-sampled zero-copy fast paths free of CPU readback on supported devices.
                return ImageReader.NewInstance(
                    (int)width,
                    (int)height,
                    rgba8888Format,
                    clampedMaxImages,
                    HardwareBufferUsageGpuSampledImage |
                    HardwareBufferUsageGpuColorOutput |
                    HardwareBufferUsageCpuReadRarely);
            }
            catch (Java.Lang.IllegalArgumentException)
            {
                // Fall back to default CPU-readable ImageReader if gralloc rejects the combined mask.
            }
        }

        return ImageReader.NewInstance(
            (int)width,
            (int)height,
            rgba8888Format,
            clampedMaxImages);
    }

    /// <summary>Registered external texture identifier owned by this surface.</summary>
    public ExternalTextureId TextureId { get; }

    /// <summary>Physical width of the backing <see cref="ImageReader"/> in pixels.</summary>
    public uint Width { get; }

    /// <summary>Physical height of the backing <see cref="ImageReader"/> in pixels.</summary>
    public uint Height { get; }

    /// <summary>Android <see cref="Surface"/> target to pass to EGL, <c>MediaCodec</c>, or <c>Camera2</c>.</summary>
    public Surface? InputSurface => Volatile.Read(ref _disposed) == 0 ? _inputSurface : null;

    /// <summary>
    /// Creates an <see cref="AndroidExternalTextureSurface"/> registered with <paramref name="textureHost"/>.
    /// </summary>
    public static AndroidExternalTextureSurface Create(
        IExternalTextureHost textureHost,
        uint width,
        uint height,
        int maxImages = MinRingImages,
        GpuViewportFlags flags = GpuViewportFlags.PremultipliedAlpha,
        GpuViewportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(textureHost);
        if (width == 0 || height == 0 || width > textureHost.MaxTextureDimension || height > textureHost.MaxTextureDimension)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "External texture surface dimensions must be within host limits.");
        }

        ExternalTextureId id = textureHost.RegisterTexture(options);
        try
        {
            return new AndroidExternalTextureSurface(textureHost, id, width, height, maxImages, flags);
        }
        catch
        {
            _ = textureHost.UnregisterTexture(id);
            throw;
        }
    }

    /// <summary>Attempts to retrieve the ready-to-bind <see cref="IGpuViewport"/> for <c>&lt;GpuViewport&gt;</c>.</summary>
    public bool TryGetViewport([MaybeNullWhen(false)] out IGpuViewport viewport) =>
        _textureHost.TryGetViewport(TextureId, out viewport);

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _ = _textureHost.UnregisterTexture(TextureId);

        try
        {
            _imageReader?.SetOnImageAvailableListener(null, null);
        }
        catch
        {
            // Ignore shutdown races on tearing-down readers.
        }

        _inputSurface?.Release();
        _inputSurface?.Dispose();
        _inputSurface = null;

        _imageReader?.Close();
        _imageReader?.Dispose();
        _imageReader = null;

        // The listener is not disposed: a frame notification may still be queued, and calling a listener without its .NET peer
        // recurses until the stack overflows. It ignores calls once this surface is disposed.
        _handler.Dispose();
        _handlerThread.QuitSafely();
        _handlerThread.Dispose();
    }

    private void OnImageAvailable(ImageReader? reader)
    {
        if (Volatile.Read(ref _disposed) != 0 || reader is null)
        {
            return;
        }

        Image? image;
        try
        {
            image = reader.AcquireLatestImage();
        }
        catch (Java.Lang.IllegalStateException)
        {
            // All ImageReader ring slots are currently leased to in-flight GPU copies; drop frame.
            return;
        }

        if (image is null)
        {
            return;
        }

        bool ownershipTransferred = false;
        try
        {
            uint frameW = (uint)Math.Max(0, image.Width);
            uint frameH = (uint)Math.Max(0, image.Height);
            if (frameW == 0 || frameH == 0)
            {
                return;
            }

            if (OperatingSystem.IsAndroidVersionAtLeast(29) &&
                Volatile.Read(ref _latchedLocalAhbFallback) == 0 &&
                !_textureHost.IsAndroidHardwareBufferFallbackActive(TextureId) &&
                TryPublishHardwareBuffer(image, frameW, frameH, out ownershipTransferred))
            {
                return;
            }

            if (!ownershipTransferred)
            {
                PublishRgba8Fallback(image, frameW, frameH);
            }
        }
        finally
        {
            if (!ownershipTransferred)
            {
                try
                {
                    image.Close();
                }
                catch
                {
                    // Ignore close races on tearing-down readers.
                }

                image.Dispose();
            }
        }
    }

    private bool TryPublishHardwareBuffer(Image image, uint width, uint height, out bool ownershipTransferred)
    {
        ownershipTransferred = false;
        if (!OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            return false;
        }

        if (OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            using SyncFence fence = image.Fence;
            if (fence.IsValid)
            {
                _ = fence.AwaitForever();
            }
        }

        HardwareBuffer? hb = image.HardwareBuffer;
        if (hb is null || hb.Handle == 0)
        {
            hb?.Dispose();
            return false;
        }

        nint ahbPtr = AHardwareBufferFromHardwareBuffer(JNIEnv.Handle, hb.Handle);
        if (ahbPtr == 0)
        {
            hb.Dispose();
            return false;
        }

        // Retain BOTH the native AHardwareBuffer (+1) AND the Android ImageReader Image lease
        // until the Vulkan copy completion callback fires (or ExternalTextureHost supersedes/unregisters),
        // preventing Camera2/EGL from reusing the ImageReader buffer slot mid-copy.
        // Keep the Image close unarmed until PublishAndroidHardwareBuffer confirms acceptance so a
        // synchronous host rejection (including IExternalTextureHost's default implementation) releases
        // only the AHB/HardwareBuffer while leaving `image` open for PublishRgba8Fallback.
        AHardwareBufferAcquire(ahbPtr);
        var lease = new AcquiredImageLease(image, hb, ahbPtr);
        nint leaseCtx = lease.AllocateHandle();
        nint releaseCb = (nint)(delegate* unmanaged[Cdecl]<nint, void>)&ReleaseAcquiredImageLease;
        bool accepted;
        try
        {
            accepted = _textureHost.PublishAndroidHardwareBuffer(
                TextureId,
                ahbPtr,
                width,
                height,
                fenceFd: -1,
                flags: _flags,
                releaseCallback: releaseCb,
                releaseContext: leaseCtx);
        }
        catch
        {
            lease.ReleaseAndFreeHandle();
            throw;
        }

        if (accepted)
        {
            lease.ArmImageClose();
            ownershipTransferred = true;
            return true;
        }

        if (Volatile.Read(ref _disposed) == 0)
        {
            Volatile.Write(ref _latchedLocalAhbFallback, 1);
        }

        return false;
    }

    private void PublishRgba8Fallback(Image image, uint width, uint height)
    {
        Image.Plane[]? planes;
        try
        {
            planes = image.GetPlanes();
        }
        catch (Java.Lang.UnsupportedOperationException)
        {
            // Gralloc4 GPU-only ImageReader buffers cannot be CPU-mapped on API 29+.
            return;
        }
        catch (Java.Lang.IllegalStateException)
        {
            return;
        }

        if (planes is null || planes.Length == 0)
        {
            return;
        }

        using ByteBuffer? buf = planes[0].Buffer;
        if (buf is null || !buf.IsDirect)
        {
            return;
        }

        byte* ptr = (byte*)JNIEnv.GetDirectBufferAddress(buf.Handle);
        int cap = buf.Capacity();
        int rowStride = planes[0].RowStride;
        if (ptr == null || cap <= 0 || rowStride <= 0)
        {
            return;
        }

        _ = _textureHost.PublishRgba8(
            TextureId,
            new ReadOnlySpan<byte>(ptr, cap),
            width,
            height,
            (uint)rowStride,
            _flags);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void ReleaseAcquiredImageLease(nint leaseHandlePtr)
    {
        if (leaseHandlePtr == 0)
        {
            return;
        }

        try
        {
            GCHandle handle = GCHandle.FromIntPtr(leaseHandlePtr);
            if (handle.IsAllocated && handle.Target is AcquiredImageLease lease)
            {
                lease.ReleaseAndFreeHandle();
            }
        }
        catch
        {
            // Never unwind managed exceptions across the native FFI boundary.
        }
    }

    private sealed class AcquiredImageLease(Image image, HardwareBuffer hardwareBuffer, nint ahbPtr)
    {
        private const int StateUnarmed = 0;
        private const int StateArmed = 1;
        private const int StateReleasedWhileUnarmed = 2;
        private const int StateImageClosed = 3;

        private nint _ahbPtr = ahbPtr;
        private nint _selfHandlePtr;
        private int _imageState = StateUnarmed;

        public nint AllocateHandle()
        {
            nint ptr = GCHandle.ToIntPtr(GCHandle.Alloc(this));
            Volatile.Write(ref _selfHandlePtr, ptr);
            return ptr;
        }

        public void ArmImageClose()
        {
            if (Interlocked.CompareExchange(ref _imageState, StateArmed, StateUnarmed) == StateUnarmed)
            {
                return;
            }

            // ReleaseAndFreeHandle() already fired before PublishAndroidHardwareBuffer returned; close Image now.
            if (Interlocked.CompareExchange(ref _imageState, StateImageClosed, StateReleasedWhileUnarmed) == StateReleasedWhileUnarmed)
            {
                CloseImageQuietly();
            }
        }

        public void ReleaseAndFreeHandle()
        {
            nint handlePtr = Interlocked.Exchange(ref _selfHandlePtr, 0);
            if (handlePtr != 0)
            {
                GCHandle handle = GCHandle.FromIntPtr(handlePtr);
                if (handle.IsAllocated)
                {
                    handle.Free();
                }
            }

            nint ptr = Interlocked.Exchange(ref _ahbPtr, 0);
            if (ptr == 0)
            {
                return;
            }

            AHardwareBufferRelease(ptr);
            try
            {
                hardwareBuffer.Dispose();
            }
            catch
            {
                // Ignore teardown races on disposed HardwareBuffer.
            }

            if (Interlocked.CompareExchange(ref _imageState, StateReleasedWhileUnarmed, StateUnarmed) == StateUnarmed)
            {
                // PublishAndroidHardwareBuffer has not armed Image close yet (either rejected
                // synchronously so caller can run RGBA8 fallback, or still returning).
                return;
            }

            if (Interlocked.CompareExchange(ref _imageState, StateImageClosed, StateArmed) == StateArmed)
            {
                CloseImageQuietly();
            }
        }

        private void CloseImageQuietly()
        {
            try
            {
                image.Close();
            }
            catch
            {
                // Ignore teardown races on closed ImageReader.
            }

            image.Dispose();
        }
    }

    [LibraryImport("android", EntryPoint = "AHardwareBuffer_fromHardwareBuffer")]
    internal static partial nint AHardwareBufferFromHardwareBuffer(nint env, nint hardwareBufferObj);

    [LibraryImport("android", EntryPoint = "AHardwareBuffer_acquire")]
    private static partial void AHardwareBufferAcquire(nint ahbPtr);

    [LibraryImport("android", EntryPoint = "AHardwareBuffer_release")]
    private static partial void AHardwareBufferRelease(nint ahbPtr);

    private sealed class ImageAvailableListener(AndroidExternalTextureSurface owner)
        : Java.Lang.Object, ImageReader.IOnImageAvailableListener
    {
        public void OnImageAvailable(ImageReader? reader) => owner.OnImageAvailable(reader);
    }
}
