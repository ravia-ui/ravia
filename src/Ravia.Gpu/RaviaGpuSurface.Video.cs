namespace Ravia.Gpu;

public sealed unsafe partial class RaviaGpuSurface
{
    /// <summary>
    /// Dynamically toggles transparent swapchain compositing for <c>&lt;NativeHost&gt;</c> / DRM underlays
    /// (<c>PostMultiplied</c> on Apple Metal, <c>PreMultiplied</c> or qualified <c>Inherit</c> on Android Vulkan).
    /// Returns <c>true</c> if the swapchain alpha mode was applied, or <c>false</c> when the surface does
    /// not support the required transparent composite alpha mode (<see cref="RaviaStatus.UnsupportedFormat"/>).
    /// </summary>
    public bool SetTransparentSwapchain(bool enabled)
    {
        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.SurfaceSetTransparentSwapchain(GetHandle(), enabled ? 1u : 0u);
            if (status == RaviaStatus.UnsupportedFormat)
            {
                return false;
            }

            RaviaNativeException.ThrowIfFailed("ravia_surface_set_transparent_swapchain", status);
            return true;
        }
    }

    /// <inheritdoc />
    public void SetVideoBudget(ulong maxBytes)
    {
        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.SurfaceVideoSetBudget(GetHandle(), maxBytes);
            RaviaNativeException.ThrowIfFailed("ravia_surface_video_set_budget", status);
        }
    }

    /// <inheritdoc />
    public VideoHandle CreateVideo()
    {
        VideoHandle handle = VideoHandle.None;
        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.SurfaceVideoCreate(GetHandle(), &handle);
            RaviaNativeException.ThrowIfFailed("ravia_surface_video_create", status);
        }

        return handle;
    }

    /// <inheritdoc />
    public void DestroyVideo(VideoHandle handle)
    {
        if (!handle.IsValid)
        {
            return;
        }

        lock (_nativeLock)
        {
            if (_handle == 0)
            {
                return;
            }

            RaviaStatus status = NativeMethods.SurfaceVideoDestroy(_handle, handle);
            if (status != RaviaStatus.InvalidHandle)
            {
                RaviaNativeException.ThrowIfFailed("ravia_surface_video_destroy", status);
            }
        }
    }

    /// <inheritdoc />
    public bool TrySubmitVideoYuvPlanes(
        VideoHandle handle,
        in VideoFrameMeta meta,
        ReadOnlySpan<byte> yPlane,
        ReadOnlySpan<byte> uvPlane,
        uint yStrideBytes,
        uint uvStrideBytes)
    {
        if (!handle.IsValid || yPlane.IsEmpty || uvPlane.IsEmpty)
        {
            return false;
        }

        fixed (byte* yPtr = yPlane)
        fixed (byte* uvPtr = uvPlane)
        {
            var desc = new RaviaVideoYuvPlanesDescNative
            {
                Meta = meta,
                YPtr = yPtr,
                UvPtr = uvPtr,
                YStrideBytes = yStrideBytes,
                UvStrideBytes = uvStrideBytes,
                YByteLen = (uint)yPlane.Length,
                UvByteLen = (uint)uvPlane.Length,
            };

            lock (_nativeLock)
            {
                RaviaStatus status = NativeMethods.SurfaceVideoSubmitYuvPlanes(GetHandle(), handle, &desc);
                if (status is RaviaStatus.BudgetExceeded or RaviaStatus.UnsupportedFormat)
                {
                    return false;
                }

                RaviaNativeException.ThrowIfFailed("ravia_surface_video_submit_yuv_planes", status);
                return true;
            }
        }
    }

    /// <inheritdoc />
    public bool TryImportApplePixelBuffer(
        VideoHandle handle,
        nint cvPixelBufferRef,
        in VideoFrameMeta overrideMeta)
    {
        if (!handle.IsValid || cvPixelBufferRef == 0)
        {
            return false;
        }

        VideoFrameMeta metaCopy = overrideMeta;
        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.SurfaceVideoImportApplePixelBuffer(
                GetHandle(),
                handle,
                cvPixelBufferRef,
                &metaCopy);
            if (status is RaviaStatus.UnsupportedFormat or RaviaStatus.BudgetExceeded)
            {
                return false;
            }

            RaviaNativeException.ThrowIfFailed("ravia_surface_video_import_apple_pixel_buffer", status);
            return true;
        }
    }

    /// <inheritdoc />
    public bool TryImportAndroidHardwareBuffer(VideoHandle handle, nint aHardwareBufferPtr)
    {
        if (!handle.IsValid || aHardwareBufferPtr == 0)
        {
            return false;
        }

        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.SurfaceVideoImportAndroidHardwareBuffer(
                GetHandle(),
                handle,
                aHardwareBufferPtr);
            if (status is RaviaStatus.UnsupportedFormat or RaviaStatus.BudgetExceeded)
            {
                return false;
            }

            RaviaNativeException.ThrowIfFailed("ravia_surface_video_import_android_hardware_buffer", status);
            return true;
        }
    }

    /// <inheritdoc />
    public void PurgeVideos(bool aggressive)
    {
        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.SurfaceVideoPurge(GetHandle(), aggressive ? 1u : 0u);
            RaviaNativeException.ThrowIfFailed("ravia_surface_video_purge", status);
        }
    }

    /// <inheritdoc />
    public VideoGpuStats GetVideoStats()
    {
        VideoGpuStats stats = default;
        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.SurfaceVideoGetStats(GetHandle(), &stats);
            RaviaNativeException.ThrowIfFailed("ravia_surface_video_get_stats", status);
        }

        return stats;
    }
}
