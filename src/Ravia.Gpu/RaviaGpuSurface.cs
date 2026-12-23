namespace Ravia.Gpu;

/// <summary>
/// Internal render seam implemented by <see cref="RaviaGpuSurface"/> so host surface adapters can be
/// unit-tested for atomic palette + generation ownership without requiring a live OS swapchain.
/// </summary>
internal interface IRaviaSurfaceRenderTarget
{
    SurfaceSubmissionResult Present(RaviaGpuContext context, FrameArena arena, in ThemePalette palette,
        in SurfaceDeadline deadline, out long generation, out RaviaRenderStats stats)
    {
        if (deadline.Expired)
        {
            generation = 0;
            stats = default;
            return new(RaviaStatus.Ok, true);
        }

        stats = RenderFrame(context, arena, in palette, out generation);
        return default;
    }

    SurfaceSubmissionResult PresentCached(long generation, in ThemePalette palette, out RaviaRenderStats stats) =>
        new(TrySetThemeAndRedraw(in palette, generation, out stats) ? RaviaStatus.Ok : RaviaStatus.CacheInvalidated);

    void Resize(uint physicalWidth, uint physicalHeight);
    void SetTheme(in ThemePalette palette);
    bool SetTransparentSwapchain(bool enabled)
    {
        _ = enabled;
        return true;
    }
    RaviaRenderStats RenderFrame(RaviaGpuContext context, FrameArena arena);
    RaviaRenderStats RenderFrame(RaviaGpuContext context, FrameArena arena, out long renderedFrameGeneration);
    RaviaRenderStats RenderFrame(RaviaGpuContext context, FrameArena arena, in ThemePalette palette, out long renderedFrameGeneration);
    RaviaRenderStats RedrawCached();
    bool TryRedrawCached(out RaviaRenderStats stats);
    bool TryRedrawCached(long expectedFrameGeneration, out RaviaRenderStats stats);
    bool TrySetThemeAndRedraw(in ThemePalette palette, long expectedFrameGeneration, out RaviaRenderStats stats);
    void GetConfiguredDimensions(out uint physicalWidth, out uint physicalHeight)
    {
        physicalWidth = 0;
        physicalHeight = 0;
    }
    RaviaStatus TryCaptureRgba8(Span<byte> rgbaOutput, out uint physicalWidth, out uint physicalHeight, out RaviaRenderStats stats)
    {
        _ = rgbaOutput;
        physicalWidth = 0;
        physicalHeight = 0;
        stats = default;
        return RaviaStatus.UnsupportedFormat;
    }
}

/// <summary>
/// Live native GPU swapchain surface (<c>Bgra8Unorm</c>, <c>desired_maximum_frame_latency = 1</c>).
/// All native FFI operations (frame rendering, cached redraws, surface resize, image cache, viewport
/// and video mutations, and disposal) are serialized by an internal zero-GC <see cref="Lock"/> so shared-backend
/// peers never access the underlying native renderer concurrently.
/// </summary>
public sealed unsafe partial class RaviaGpuSurface : IGpuViewportBackend, IVideoSurfaceBackend, IRaviaSurfaceRenderTarget, IRaviaContextDetachTarget, IDisposable
{
    private readonly Lock _nativeLock = new();
    private nint _handle;
    private long _cachedFrameGeneration;

    /// <summary>Creates a GPU swapchain surface attached to a native OS handle via bounded multi-adapter selection.</summary>
    public RaviaGpuSurface(in RaviaSurfaceDesc desc)
    {
        RaviaSurfaceDesc local = desc;
        Span<RaviaAdapterAttemptInfo> attempts = stackalloc RaviaAdapterAttemptInfo[8];
        RaviaGpuSelectionReport report = default;
        nint handle = 0;
        RaviaStatus status;
        fixed (RaviaAdapterAttemptInfo* attemptsPtr = attempts)
        {
            status = NativeMethods.SurfaceCreateWithReport(
                &local,
                attemptsPtr,
                (uint)attempts.Length,
                &report,
                &handle);
        }

        RaviaNativeException.ThrowIfFailed("ravia_surface_create", status);
        _handle = handle;
        SelectionReport = report;
        if ((desc.Flags & AndroidTranslucentWindow) != 0)
        {
            // A missing success record must never admit an unverified backing layer.
            RequiresLowerSurface = RequiresLowerSurfaceForAttempt(attempts, report.AttemptCount);
        }
    }

    internal RaviaGpuSurface(nint handle)
        : this(handle, default)
    {
    }

    internal RaviaGpuSurface(nint handle, in RaviaGpuSelectionReport selectionReport)
    {
        _handle = handle;
        SelectionReport = selectionReport;
    }

    /// <summary>
    /// Attempts to create a live GPU swapchain surface while populating bounded multi-adapter selection
    /// attempts (up to <c>8</c> deterministic candidates, zero same-adapter retries) and summary report
    /// (<c>M14</c> Wave 7B, 0 B managed allocation on failure).
    /// </summary>
    /// <remarks>
    /// Because native enumeration already bounds multi-adapter probing to at most <c>8</c> candidates,
    /// desktop hosts (<c>D7b</c>) MUST configure <c>MaxHardwareAttempts = 1</c> over this entrypoint to
    /// prevent multiplicative retry amplification. Android translucent window creation continues to use
    /// <see cref="RaviaGpuSurface(in RaviaSurfaceDesc)"/> for its internal window-flag handshake.
    /// </remarks>
    public static RaviaStatus TryCreateWithReport(
        in RaviaSurfaceDesc desc,
        Span<RaviaAdapterAttemptInfo> attemptsOut,
        out RaviaGpuSelectionReport report,
        out RaviaGpuSurface? surface)
    {
        RaviaSurfaceDesc local = desc;
        RaviaGpuSelectionReport localReport = default;
        nint handle = 0;
        RaviaStatus status;
        fixed (RaviaAdapterAttemptInfo* attemptsPtr = attemptsOut)
        {
            status = NativeMethods.SurfaceCreateWithReport(
                &local,
                attemptsOut.IsEmpty ? null : attemptsPtr,
                (uint)attemptsOut.Length,
                &localReport,
                &handle);
        }

        report = localReport;
        if (status != RaviaStatus.Ok)
        {
            surface = null;
            return status;
        }

        surface = new RaviaGpuSurface(handle, in localReport);
        return RaviaStatus.Ok;
    }

    /// <summary>
    /// Attempts to create a live GPU swapchain surface from a borrowed <see cref="RaviaNativeSurfaceHandle"/>
    /// snapshot while populating bounded multi-adapter selection attempts and summary report
    /// (<c>M9.1A</c>, 0 B managed allocation on failure).
    /// </summary>
    public static RaviaStatus TryCreateFromHandleWithReport(
        in RaviaNativeSurfaceHandle handles,
        RaviaPresentMode presentMode,
        uint physicalWidth,
        uint physicalHeight,
        float dpiScale,
        RaviaSurfaceFlags flags,
        Span<RaviaAdapterAttemptInfo> attemptsOut,
        out RaviaGpuSelectionReport report,
        out RaviaGpuSurface? surface)
    {
        RaviaSurfaceDesc desc = handles.ToSurfaceDesc(presentMode, physicalWidth, physicalHeight, dpiScale, flags);
        return TryCreateWithReport(in desc, attemptsOut, out report, out surface);
    }

    // Private Android handshake with gpu/surface.rs. The public adapter mask is unchanged.
    internal const RaviaSurfaceFlags AndroidTranslucentWindow = (RaviaSurfaceFlags)(1u << 3);
    internal bool RequiresLowerSurface { get; }

    internal static bool RequiresLowerSurfaceForAttempt(ReadOnlySpan<RaviaAdapterAttemptInfo> attempts, uint count)
    {
        const RaviaAdapterAttemptFlags inherit = (RaviaAdapterAttemptFlags)(1u << 2);
        return count == 0 || count > attempts.Length ||
            (attempts[(int)count - 1].Flags & (RaviaAdapterAttemptFlags.Succeeded | inherit)) != RaviaAdapterAttemptFlags.Succeeded;
    }

    /// <summary>Bounded GPU adapter selection report captured during surface initialization.</summary>
    public RaviaGpuSelectionReport SelectionReport { get; }

    /// <summary>Active GPU backend selected for this swapchain surface.</summary>
    public RaviaRendererBackendKind ActiveBackend => SelectionReport.SelectedBackend;

    /// <summary>Monotonic generation invalidating previous ownership on every attempted <see cref="RenderFrame(RaviaGpuContext, FrameArena)"/>.</summary>
    public long CachedFrameGeneration => Volatile.Read(ref _cachedFrameGeneration);

    /// <summary>
    /// Creates an isolated <see cref="RaviaOffscreenRenderer"/> sharing this live surface's GPU
    /// device and queue (zero second GPU device allocation) for print/export or thumbnail rendering.
    /// </summary>
    public RaviaOffscreenRenderer CreateOffscreenRenderer(OffscreenRenderOptions options) =>
        RaviaOffscreenRenderer.CreateShared(this, options);

    /// <summary>
    /// Creates an isolated <see cref="RaviaOffscreenRenderer"/> of <paramref name="widthPx"/> ×
    /// <paramref name="heightPx"/> physical pixels sharing this live surface's GPU device and queue.
    /// </summary>
    public RaviaOffscreenRenderer CreateOffscreenRenderer(
        uint widthPx,
        uint heightPx,
        OffscreenRenderOptions? options = null) =>
        RaviaOffscreenRenderer.CreateShared(this, widthPx, heightPx, options);

    internal RaviaHeadlessRenderer CreateSharedHeadless(uint width, uint height)
    {
        lock (_nativeLock)
        {
            return new RaviaHeadlessRenderer(GetHandle(), width, height, SelectionReport);
        }
    }

    /// <summary>Reconfigures swapchain dimensions after a window resize or DPI change.</summary>
    public void Resize(uint physicalWidth, uint physicalHeight)
    {
        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.SurfaceResize(GetHandle(), physicalWidth, physicalHeight);
            RaviaNativeException.ThrowIfFailed("ravia_surface_resize", status);
        }
    }

    /// <summary>Switches between VSync (<see cref="RaviaPresentMode.FifoVsync"/>) and unthrottled presentation.</summary>
    public void SetPresentMode(RaviaPresentMode presentMode)
    {
        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.SurfaceSetPresentMode(GetHandle(), presentMode);
            RaviaNativeException.ThrowIfFailed("ravia_surface_set_present_mode", status);
        }
    }

    /// <summary>Updates the GPU <see cref="ThemePalette"/> uniform buffer in O(1) without relayout.</summary>
    public void SetTheme(in ThemePalette palette)
    {
        ThemePalette copy = palette;
        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.SurfaceSetTheme(GetHandle(), &copy);
            RaviaNativeException.ThrowIfFailed("ravia_surface_set_theme", status);
        }
    }

    /// <summary>
    /// Computes Flexbox layout, writes back <see cref="LayoutBox"/> bounds to <paramref name="arena"/>,
    /// and presents a single-pass GPU frame with 0 managed GC allocations.
    /// </summary>
    public RaviaRenderStats RenderFrame(RaviaGpuContext context, FrameArena arena) =>
        RenderFrame(context, arena, out _);

    /// <summary>
    /// Computes Flexbox layout, writes back <see cref="LayoutBox"/> bounds to <paramref name="arena"/>,
    /// presents a single-pass GPU frame with 0 managed GC allocations, and outputs the monotonic
    /// <paramref name="renderedFrameGeneration"/> identifying the newly cached scene.
    /// </summary>
    public RaviaRenderStats RenderFrame(RaviaGpuContext context, FrameArena arena, out long renderedFrameGeneration)
    {
        ThemePalette unused = default;
        return RenderFrameCore(context, arena, applyTheme: false, in unused, out renderedFrameGeneration);
    }

    /// <summary>
    /// Atomically applies <paramref name="palette"/>, computes Flexbox layout, writes back
    /// <see cref="LayoutBox"/> bounds to <paramref name="arena"/>, presents a single-pass GPU frame,
    /// and outputs the monotonic <paramref name="renderedFrameGeneration"/> under the native backend lock.
    /// </summary>
    public RaviaRenderStats RenderFrame(
        RaviaGpuContext context,
        FrameArena arena,
        in ThemePalette palette,
        out long renderedFrameGeneration) =>
        RenderFrameCore(context, arena, applyTheme: true, in palette, out renderedFrameGeneration);

    private RaviaRenderStats RenderFrameCore(
        RaviaGpuContext context,
        FrameArena arena,
        bool applyTheme,
        in ThemePalette palette,
        out long renderedFrameGeneration)
    {
        Submit(context, arena, applyTheme, in palette, default, out renderedFrameGeneration, out var stats).CheckFull();
        return stats;
    }

    SurfaceSubmissionResult IRaviaSurfaceRenderTarget.Present(RaviaGpuContext context, FrameArena arena,
        in ThemePalette palette, in SurfaceDeadline deadline, out long generation, out RaviaRenderStats stats) =>
        Submit(context, arena, true, in palette, in deadline, out generation, out stats);

    private SurfaceSubmissionResult Submit(RaviaGpuContext context, FrameArena arena, bool applyTheme,
        in ThemePalette palette, in SurfaceDeadline deadline, out long generation, out RaviaRenderStats stats)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(arena);
        if (arena.NodeExtCount > 0)
        {
            context.SyncRegisteredFontsIfNeeded();
        }

        context.RegisterAttachedRenderer(this);
        FramePacket packet = arena.BuildPacket();
        NativeOps ops = new(this);
        return SurfaceSubmission.Full(_nativeLock, ref _cachedFrameGeneration, ref ops, context,
            in packet, applyTheme, in palette, in deadline, out generation, out stats);
    }

    /// <summary>Re-presents cached GPU instances with the current <see cref="ThemePalette"/> UBO (zero relayout).</summary>
    public RaviaRenderStats RedrawCached()
    {
        RaviaRenderStats stats = default;
        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.SurfaceRedrawCached(GetHandle(), &stats);
            RaviaNativeException.ThrowIfFailed("ravia_surface_redraw_cached", status);
        }

        return stats;
    }

    /// <summary>
    /// Attempts to re-present cached GPU instances; returns <c>false</c> when cached batches were
    /// invalidated (e.g., aggressive image cache trim) and the caller must perform a full render.
    /// </summary>
    public bool TryRedrawCached(out RaviaRenderStats stats)
    {
        ThemePalette unused = default;
        return TryRedrawCachedCore(checkGeneration: false, expectedFrameGeneration: 0, applyTheme: false, in unused, out stats);
    }

    /// <summary>
    /// Attempts to re-present cached GPU instances only when the cached scene still matches
    /// <paramref name="expectedFrameGeneration"/> (checked atomically under the native backend lock).
    /// Returns <c>false</c> if another host replaced the cached frame or cached batches were invalidated.
    /// </summary>
    public bool TryRedrawCached(long expectedFrameGeneration, out RaviaRenderStats stats)
    {
        ThemePalette unused = default;
        return TryRedrawCachedCore(checkGeneration: true, expectedFrameGeneration, applyTheme: false, in unused, out stats);
    }

    /// <summary>
    /// Atomically verifies <paramref name="expectedFrameGeneration"/>, uploads <paramref name="palette"/>,
    /// and re-presents cached GPU instances under the native backend lock. Returns <c>false</c> without
    /// modifying the surface theme if another host replaced the cached frame.
    /// </summary>
    public bool TrySetThemeAndRedraw(in ThemePalette palette, long expectedFrameGeneration, out RaviaRenderStats stats) =>
        TryRedrawCachedCore(checkGeneration: true, expectedFrameGeneration, applyTheme: true, in palette, out stats);

    private bool TryRedrawCachedCore(
        bool checkGeneration,
        long expectedFrameGeneration,
        bool applyTheme,
        in ThemePalette palette,
        out RaviaRenderStats stats)
    {
        return SubmitCached(checkGeneration ? expectedFrameGeneration : null, applyTheme, in palette, out stats).CheckCached();
    }

    SurfaceSubmissionResult IRaviaSurfaceRenderTarget.PresentCached(long generation,
        in ThemePalette palette, out RaviaRenderStats stats) =>
        SubmitCached(generation, true, in palette, out stats);

    private SurfaceSubmissionResult SubmitCached(long? expected, bool applyTheme,
        in ThemePalette palette, out RaviaRenderStats stats)
    {
        NativeOps ops = new(this);
        return SurfaceSubmission.Cached(_nativeLock, ref _cachedFrameGeneration, ref ops,
            expected, applyTheme, in palette, out stats);
    }

    /// <summary>Queries the surface's currently configured swapchain dimensions in physical pixels (0 B GC).</summary>
    public void GetConfiguredDimensions(out uint physicalWidth, out uint physicalHeight)
    {
        uint w = 0;
        uint h = 0;
        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.SurfaceCaptureRgba8(GetHandle(), null, 0, &w, &h, null);
            RaviaNativeException.ThrowIfFailed("ravia_surface_capture_rgba8", status);
        }

        physicalWidth = w;
        physicalHeight = h;
    }

    /// <summary>
    /// Captures the active cached scene on this surface into <paramref name="rgbaOutput"/> as tightly
    /// packed <c>Rgba8Unorm</c> pixels on the surface's own <c>wgpu::Device</c> (preserving live
    /// <c>&lt;GpuViewport&gt;</c> and <c>&lt;Video&gt;</c> textures; 0 B idle VRAM until first called).
    /// Returns <see cref="RaviaStatus.CacheInvalidated"/> when no cached scene is ready.
    /// </summary>
    public RaviaStatus TryCaptureRgba8(
        Span<byte> rgbaOutput,
        out uint physicalWidth,
        out uint physicalHeight,
        out RaviaRenderStats stats)
    {
        if (rgbaOutput.IsEmpty)
        {
            physicalWidth = 0;
            physicalHeight = 0;
            stats = default;
            return RaviaStatus.OutOfMemory;
        }

        uint w = 0;
        uint h = 0;
        RaviaRenderStats localStats = default;
        lock (_nativeLock)
        {
            fixed (byte* dstPtr = rgbaOutput)
            {
                RaviaStatus status = NativeMethods.SurfaceCaptureRgba8(
                    GetHandle(),
                    dstPtr,
                    (uint)rgbaOutput.Length,
                    &w,
                    &h,
                    &localStats);
                if (status != RaviaStatus.Ok)
                {
                    physicalWidth = w;
                    physicalHeight = h;
                    stats = default;
                    return status;
                }
            }
        }

        physicalWidth = w;
        physicalHeight = h;
        stats = localStats;
        return RaviaStatus.Ok;
    }

    /// <summary>Configures the GPU image cache byte budget (<c>MaxImageCacheBytes</c>).</summary>
    public void SetImageCacheBudget(ulong maxBytes)
    {
        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.SurfaceSetImageCacheBudget(GetHandle(), maxBytes);
            RaviaNativeException.ThrowIfFailed("ravia_surface_set_image_cache_budget", status);
        }
    }

    /// <summary>Trims GPU image cache memory (<paramref name="aggressive"/> drops all resident textures and resets the shelf atlas).</summary>
    public void TrimImageCache(RaviaGpuContext context, bool aggressive)
    {
        ArgumentNullException.ThrowIfNull(context);
        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.SurfaceTrimImageCache(GetHandle(), context.Handle, aggressive ? (byte)1 : (byte)0);
            RaviaNativeException.ThrowIfFailed("ravia_surface_trim_image_cache", status);
        }
    }

    void IRaviaContextDetachTarget.DetachContextByHandle(nint contextHandle)
    {
        lock (_nativeLock)
        {
            if (_handle != 0 && contextHandle != 0)
            {
                _ = NativeMethods.SurfaceDetachContext(_handle, contextHandle);
            }
        }
    }

    /// <summary>Returns current GPU image cache telemetry.</summary>
    public RaviaImageCacheStats GetImageCacheStats()
    {
        RaviaImageCacheStats stats = default;
        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.SurfaceGetImageCacheStats(GetHandle(), &stats);
            RaviaNativeException.ThrowIfFailed("ravia_surface_get_image_cache_stats", status);
        }

        return stats;
    }

    /// <inheritdoc />
    public void SetViewportBudget(ulong maxBytes)
    {
        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.SurfaceViewportSetBudget(GetHandle(), maxBytes);
            RaviaNativeException.ThrowIfFailed("ravia_surface_viewport_set_budget", status);
        }
    }

    /// <inheritdoc />
    public GpuViewportHandle CreateViewport(in GpuViewportOptions options)
    {
        GpuViewportOptions local = options;
        GpuViewportHandle handle = default;
        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.SurfaceViewportCreate(GetHandle(), &local, &handle);
            RaviaNativeException.ThrowIfFailed("ravia_surface_viewport_create", status);
        }

        return handle;
    }

    /// <inheritdoc />
    public void ResizeViewport(GpuViewportHandle handle, uint physicalWidth, uint physicalHeight)
    {
        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.SurfaceViewportResize(GetHandle(), handle, physicalWidth, physicalHeight);
            RaviaNativeException.ThrowIfFailed("ravia_surface_viewport_resize", status);
        }
    }

    /// <inheritdoc />
    public bool TryResizeViewport(GpuViewportHandle handle, uint physicalWidth, uint physicalHeight)
    {
        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.SurfaceViewportResize(GetHandle(), handle, physicalWidth, physicalHeight);
            if (status == RaviaStatus.BudgetExceeded)
            {
                return false;
            }

            RaviaNativeException.ThrowIfFailed("ravia_surface_viewport_resize", status);
            return true;
        }
    }

    /// <inheritdoc />
    public void DestroyViewport(GpuViewportHandle handle)
    {
        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.SurfaceViewportDestroy(GetHandle(), handle);
            RaviaNativeException.ThrowIfFailed("ravia_surface_viewport_destroy", status);
        }
    }

    /// <inheritdoc />
    public bool TryDestroyViewport(GpuViewportHandle handle)
    {
        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.SurfaceViewportDestroy(GetHandle(), handle);
            if (status == RaviaStatus.Ok || status == RaviaStatus.InvalidHandle)
            {
                return true;
            }

            RaviaNativeException.ThrowIfFailed("ravia_surface_viewport_destroy", status);
            return true;
        }
    }

    /// <inheritdoc />
    public void PurgeViewports(bool aggressive)
    {
        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.SurfaceViewportPurge(GetHandle(), aggressive ? (byte)1 : (byte)0);
            RaviaNativeException.ThrowIfFailed("ravia_surface_viewport_purge", status);
        }
    }

    /// <inheritdoc />
    public GpuViewportStats GetViewportStats()
    {
        GpuViewportStats stats = default;
        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.SurfaceViewportGetStats(GetHandle(), &stats);
            RaviaNativeException.ThrowIfFailed("ravia_surface_viewport_get_stats", status);
        }

        return stats;
    }

    /// <inheritdoc />
    public GpuPipelineHandle CreatePipeline(in GpuPipelineDescriptor descriptor)
    {
        lock (_nativeLock)
        {
            return GpuViewportBackendHelpers.CreatePipeline(GetHandle(), isSurface: true, in descriptor);
        }
    }

    /// <inheritdoc />
    public void DestroyPipeline(GpuPipelineHandle handle)
    {
        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.SurfaceViewportDestroyPipeline(GetHandle(), handle);
            RaviaNativeException.ThrowIfFailed("ravia_surface_viewport_destroy_pipeline", status);
        }
    }

    /// <inheritdoc />
    public GpuBufferHandle CreateBuffer(GpuBufferUsage usage, uint sizeBytes, ReadOnlySpan<byte> initialData = default)
    {
        lock (_nativeLock)
        {
            return GpuViewportBackendHelpers.CreateBuffer(GetHandle(), isSurface: true, usage, sizeBytes, initialData);
        }
    }

    /// <inheritdoc />
    public void UpdateBuffer(GpuBufferHandle handle, uint offsetBytes, ReadOnlySpan<byte> data)
    {
        lock (_nativeLock)
        {
            GpuViewportBackendHelpers.UpdateBuffer(GetHandle(), isSurface: true, handle, offsetBytes, data);
        }
    }

    /// <inheritdoc />
    public void DestroyBuffer(GpuBufferHandle handle)
    {
        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.SurfaceViewportDestroyBuffer(GetHandle(), handle);
            RaviaNativeException.ThrowIfFailed("ravia_surface_viewport_destroy_buffer", status);
        }
    }

    /// <inheritdoc />
    public void ExecuteViewportPass(
        GpuViewportHandle handle,
        ReadOnlySpan<GpuDrawCommand> commands,
        ReadOnlySpan<byte> inlineUniformBytes,
        float clearR,
        float clearG,
        float clearB,
        float clearA,
        float clearDepth,
        GpuLoadOp loadOp,
        GpuDepthLoadOp depthLoadOp)
    {
        lock (_nativeLock)
        {
            GpuViewportBackendHelpers.ExecutePass(
                GetHandle(),
                isSurface: true,
                handle,
                commands,
                inlineUniformBytes,
                clearR,
                clearG,
                clearB,
                clearA,
                clearDepth,
                loadOp,
                depthLoadOp);
        }
    }

    /// <summary>
    /// Synchronously drains submitted GPU work and releases the native swapchain surface under the
    /// internal native lock (idempotent).
    /// </summary>
    /// <remarks>
    /// The host must keep all borrowed OS native handles (<c>CAMetalLayer*</c>, <c>ANativeWindow*</c>,
    /// <c>HWND</c>/<c>HINSTANCE</c>, <c>wl_surface*</c>/<c>wl_display*</c>, or X11 <c>Window</c>/<c>Display*</c>)
    /// alive until <see cref="Dispose"/> returns; native code never frees host window handles. Callers
    /// sharing the surface's device with <see cref="RaviaOffscreenRenderer"/> must not hold an active
    /// offscreen map concurrently on the disposing thread.
    /// </remarks>
    public void Dispose()
    {
        lock (_nativeLock)
        {
            nint handle = _handle;
            if (handle != 0)
            {
                _handle = 0;
                _ = NativeMethods.SurfaceDestroy(handle);
            }
        }
    }

    private nint GetHandle()
    {
        ObjectDisposedException.ThrowIf(_handle == 0, this);
        return _handle;
    }
}
