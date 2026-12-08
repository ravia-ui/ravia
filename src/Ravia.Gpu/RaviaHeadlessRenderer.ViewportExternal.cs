namespace Ravia.Gpu;

public sealed unsafe partial class RaviaHeadlessRenderer
{
    /// <inheritdoc />
    public bool TryImportAppleIoSurface(
        GpuViewportHandle handle,
        nint ioSurfaceRef,
        uint expectedWidth,
        uint expectedHeight,
        GpuViewportFlags flags,
        nint releaseCallback = 0,
        nint releaseContext = 0) =>
        TryImportAppleIoSurface(
            handle,
            ioSurfaceRef,
            expectedWidth,
            expectedHeight,
            flags,
            releaseCallback,
            releaseContext,
            out _);

    /// <inheritdoc />
    public bool TryImportAppleIoSurface(
        GpuViewportHandle handle,
        nint ioSurfaceRef,
        uint expectedWidth,
        uint expectedHeight,
        GpuViewportFlags flags,
        nint releaseCallback,
        nint releaseContext,
        out bool budgetExceeded)
    {
        budgetExceeded = false;
        if (!handle.IsValid || ioSurfaceRef == 0)
        {
            return false;
        }

        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.HeadlessViewportImportAppleIoSurface(
                GetHandle(),
                handle,
                ioSurfaceRef,
                expectedWidth,
                expectedHeight,
                (uint)flags,
                releaseCallback,
                releaseContext);
            if (status == RaviaStatus.BudgetExceeded)
            {
                budgetExceeded = true;
                return false;
            }

            if (status == RaviaStatus.UnsupportedFormat)
            {
                return false;
            }

            RaviaNativeException.ThrowIfFailed("ravia_headless_viewport_import_apple_iosurface", status);
            return true;
        }
    }

    /// <inheritdoc />
    public bool TryImportAndroidHardwareBuffer(
        GpuViewportHandle handle,
        nint hardwareBufferPtr,
        int fenceFd,
        uint expectedWidth,
        uint expectedHeight,
        GpuViewportFlags flags,
        nint releaseCallback,
        nint releaseContext,
        out bool budgetExceeded)
    {
        budgetExceeded = false;
        if (!handle.IsValid || hardwareBufferPtr == 0)
        {
            return false;
        }

        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.HeadlessViewportImportAndroidHardwareBuffer(
                GetHandle(),
                handle,
                hardwareBufferPtr,
                fenceFd,
                expectedWidth,
                expectedHeight,
                (uint)flags,
                releaseCallback,
                releaseContext);
            if (status == RaviaStatus.BudgetExceeded)
            {
                budgetExceeded = true;
                return false;
            }

            if (status == RaviaStatus.UnsupportedFormat)
            {
                return false;
            }

            RaviaNativeException.ThrowIfFailed("ravia_headless_viewport_import_android_hardware_buffer", status);
            return true;
        }
    }

    /// <inheritdoc />
    public bool TryUploadViewportRgba8(
        GpuViewportHandle handle,
        ReadOnlySpan<byte> rgba8,
        uint width,
        uint height,
        uint strideBytes,
        GpuViewportFlags flags)
    {
        if (!handle.IsValid || rgba8.IsEmpty || width == 0 || height == 0)
        {
            return false;
        }

        fixed (byte* ptr = rgba8)
        {
            lock (_nativeLock)
            {
                RaviaStatus status = NativeMethods.HeadlessViewportUploadRgba8(
                    GetHandle(),
                    handle,
                    ptr,
                    (uint)rgba8.Length,
                    width,
                    height,
                    strideBytes,
                    (uint)flags);
                if (status == RaviaStatus.BudgetExceeded)
                {
                    return false;
                }

                RaviaNativeException.ThrowIfFailed("ravia_headless_viewport_upload_rgba8", status);
                return true;
            }
        }
    }

    /// <inheritdoc />
    public void ClearExternalViewportBacking(GpuViewportHandle handle)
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

            RaviaStatus status = NativeMethods.HeadlessViewportClearExternalBacking(_handle, handle);
            if (status != RaviaStatus.InvalidHandle)
            {
                RaviaNativeException.ThrowIfFailed("ravia_headless_viewport_clear_external_backing", status);
            }
        }
    }

    /// <inheritdoc />
    public void PollExternalViewportRetirements()
    {
        lock (_nativeLock)
        {
            if (_handle == 0)
            {
                return;
            }

            RaviaStatus status = NativeMethods.HeadlessViewportPollExternal(_handle);
            RaviaNativeException.ThrowIfFailed("ravia_headless_viewport_poll_external", status);
        }
    }
}
