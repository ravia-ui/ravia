namespace Ravia.Gpu;

public sealed unsafe partial class RaviaHeadlessRenderer
{
    /// <inheritdoc />
    public void SetVideoBudget(ulong maxBytes)
    {
        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.HeadlessVideoSetBudget(GetHandle(), maxBytes);
            RaviaNativeException.ThrowIfFailed("ravia_headless_video_set_budget", status);
        }
    }

    /// <inheritdoc />
    public VideoHandle CreateVideo()
    {
        VideoHandle handle = VideoHandle.None;
        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.HeadlessVideoCreate(GetHandle(), &handle);
            RaviaNativeException.ThrowIfFailed("ravia_headless_video_create", status);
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

            RaviaStatus status = NativeMethods.HeadlessVideoDestroy(_handle, handle);
            if (status != RaviaStatus.InvalidHandle)
            {
                RaviaNativeException.ThrowIfFailed("ravia_headless_video_destroy", status);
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
                RaviaStatus status = NativeMethods.HeadlessVideoSubmitYuvPlanes(GetHandle(), handle, &desc);
                if (status is RaviaStatus.BudgetExceeded or RaviaStatus.UnsupportedFormat)
                {
                    return false;
                }

                RaviaNativeException.ThrowIfFailed("ravia_headless_video_submit_yuv_planes", status);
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
            RaviaStatus status = NativeMethods.HeadlessVideoImportApplePixelBuffer(
                GetHandle(),
                handle,
                cvPixelBufferRef,
                &metaCopy);
            if (status is RaviaStatus.UnsupportedFormat or RaviaStatus.BudgetExceeded)
            {
                return false;
            }

            RaviaNativeException.ThrowIfFailed("ravia_headless_video_import_apple_pixel_buffer", status);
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
            RaviaStatus status = NativeMethods.HeadlessVideoImportAndroidHardwareBuffer(
                GetHandle(),
                handle,
                aHardwareBufferPtr);
            if (status is RaviaStatus.UnsupportedFormat or RaviaStatus.BudgetExceeded)
            {
                return false;
            }

            RaviaNativeException.ThrowIfFailed("ravia_headless_video_import_android_hardware_buffer", status);
            return true;
        }
    }

    /// <inheritdoc />
    public void PurgeVideos(bool aggressive)
    {
        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.HeadlessVideoPurge(GetHandle(), aggressive ? 1u : 0u);
            RaviaNativeException.ThrowIfFailed("ravia_headless_video_purge", status);
        }
    }

    /// <inheritdoc />
    public VideoGpuStats GetVideoStats()
    {
        VideoGpuStats stats = default;
        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.HeadlessVideoGetStats(GetHandle(), &stats);
            RaviaNativeException.ThrowIfFailed("ravia_headless_video_get_stats", status);
        }

        return stats;
    }
}
