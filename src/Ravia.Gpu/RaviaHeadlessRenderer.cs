namespace Ravia.Gpu;

/// <summary>
/// Deterministic offscreen <c>Rgba8Unorm</c> GPU renderer sharing the exact single-pass pipeline
/// as <see cref="RaviaGpuSurface"/> for headless CI tests and fallback smoke checks.
/// All native FFI operations (frame rendering, cached redraws, image cache, viewport mutations,
/// and disposal) are serialized by an internal zero-GC <see cref="Lock"/> so shared-backend peers
/// never access the underlying native renderer concurrently.
/// </summary>
public sealed unsafe partial class RaviaHeadlessRenderer : IGpuViewportBackend, IVideoSurfaceBackend, IRaviaContextDetachTarget, IDisposable
{
    private readonly Lock _nativeLock = new();
    private nint _handle;
    private long _cachedFrameGeneration;

    /// <summary>Creates an offscreen GPU renderer of <paramref name="width"/> × <paramref name="height"/> physical pixels via bounded multi-adapter selection.</summary>
    public RaviaHeadlessRenderer(uint width, uint height)
    {
        Span<RaviaAdapterAttemptInfo> attempts = stackalloc RaviaAdapterAttemptInfo[8];
        RaviaGpuSelectionReport report = default;
        nint handle = 0;
        RaviaStatus status;
        fixed (RaviaAdapterAttemptInfo* attemptsPtr = attempts)
        {
            status = NativeMethods.HeadlessCreateWithReport(
                width,
                height,
                RaviaSurfaceFlags.None,
                attemptsPtr,
                (uint)attempts.Length,
                &report,
                &handle);
        }

        RaviaNativeException.ThrowIfFailed("ravia_headless_create", status);
        Width = width;
        Height = height;
        _handle = handle;
        SelectionReport = report;
    }

    /// <summary>Creates an offscreen GPU renderer sharing a live surface's GPU device and queue.</summary>
    internal RaviaHeadlessRenderer(
        nint sharedSurfaceHandle,
        uint width,
        uint height,
        in RaviaGpuSelectionReport parentSelectionReport)
    {
        nint handle = 0;
        RaviaStatus status = NativeMethods.HeadlessCreateFromSurface(sharedSurfaceHandle, width, height, &handle);
        RaviaNativeException.ThrowIfFailed("ravia_headless_create_from_surface", status);
        Width = width;
        Height = height;
        _handle = handle;
        SelectionReport = parentSelectionReport;
    }

    /// <summary>Bounded GPU adapter selection report captured during headless initialization (or inherited from the parent surface).</summary>
    public RaviaGpuSelectionReport SelectionReport { get; }

    /// <summary>Active GPU backend selected for this offscreen renderer.</summary>
    public RaviaRendererBackendKind ActiveBackend => SelectionReport.SelectedBackend;

    /// <summary>Monotonic generation incremented on every completed <see cref="RenderFrame(RaviaGpuContext, FrameArena, Span{byte})"/>.</summary>
    public long CachedFrameGeneration => Volatile.Read(ref _cachedFrameGeneration);

    /// <summary>Offscreen render target width in physical pixels.</summary>
    public uint Width { get; private set; }

    /// <summary>Offscreen render target height in physical pixels.</summary>
    public uint Height { get; private set; }

    /// <summary>Required RGBA8 readback buffer size in bytes (<c>Width × Height × 4</c>).</summary>
    public int RequiredBufferLength => checked((int)(Width * Height * 4));

    /// <summary>
    /// Resizes the offscreen render target and readback buffer in-place, preserving compiled GPU
    /// pipelines and caches.
    /// </summary>
    public void Resize(uint width, uint height)
    {
        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.HeadlessResize(GetHandle(), width, height);
            RaviaNativeException.ThrowIfFailed("ravia_headless_resize", status);
            Width = width;
            Height = height;
        }
    }

    /// <summary>
    /// Computes layout, renders the active <paramref name="arena"/> frame using the previously set
    /// <see cref="ThemePalette"/> UBO (0 redundant UBO uploads), and optionally reads back <c>Rgba8Unorm</c>.
    /// </summary>
    public RaviaRenderStats RenderFrame(
        RaviaGpuContext context,
        FrameArena arena,
        Span<byte> rgbaOutput = default) =>
        RenderFrame(context, arena, out _, rgbaOutput);

    /// <summary>
    /// Computes layout, renders the active <paramref name="arena"/> frame using the previously set
    /// <see cref="ThemePalette"/> UBO, and outputs the monotonic <paramref name="renderedFrameGeneration"/>
    /// identifying the newly cached scene.
    /// </summary>
    public RaviaRenderStats RenderFrame(
        RaviaGpuContext context,
        FrameArena arena,
        out long renderedFrameGeneration,
        Span<byte> rgbaOutput = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(arena);
        if (arena.NodeExtCount > 0)
        {
            context.SyncRegisteredFontsIfNeeded();
        }

        context.RegisterAttachedRenderer(this);
        FramePacket packet = arena.BuildPacket();
        RaviaRenderStats stats = default;

        lock (_nativeLock)
        {
            nint handle = GetHandle();
            long nextGeneration = Interlocked.Increment(ref _cachedFrameGeneration);
            fixed (byte* dstPtr = rgbaOutput)
            {
                RaviaStatus status = NativeMethods.HeadlessRenderRgba8(
                    handle,
                    context.Handle,
                    &packet,
                    null,
                    rgbaOutput.IsEmpty ? null : dstPtr,
                    (uint)rgbaOutput.Length,
                    &stats);
                RaviaNativeException.ThrowIfFailed("ravia_headless_render_rgba8", status);
            }

            renderedFrameGeneration = nextGeneration;
        }

        return stats;
    }

    /// <summary>
    /// Computes layout, uploads <paramref name="palette"/>, renders the active <paramref name="arena"/>
    /// frame in 1 pass, and copies <c>Rgba8Unorm</c> pixels into <paramref name="rgbaOutput"/>.
    /// </summary>
    public RaviaRenderStats RenderFrame(
        RaviaGpuContext context,
        FrameArena arena,
        in ThemePalette palette,
        Span<byte> rgbaOutput = default) =>
        RenderFrame(context, arena, in palette, out _, rgbaOutput);

    /// <summary>
    /// Computes layout, uploads <paramref name="palette"/>, renders the active <paramref name="arena"/>
    /// frame in 1 pass, copies <c>Rgba8Unorm</c> pixels into <paramref name="rgbaOutput"/>, and outputs
    /// the monotonic <paramref name="renderedFrameGeneration"/> identifying the newly cached scene.
    /// </summary>
    public RaviaRenderStats RenderFrame(
        RaviaGpuContext context,
        FrameArena arena,
        in ThemePalette palette,
        out long renderedFrameGeneration,
        Span<byte> rgbaOutput = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(arena);
        if (arena.NodeExtCount > 0)
        {
            context.SyncRegisteredFontsIfNeeded();
        }

        context.RegisterAttachedRenderer(this);
        FramePacket packet = arena.BuildPacket();
        ThemePalette localPalette = palette;
        RaviaRenderStats stats = default;

        lock (_nativeLock)
        {
            nint handle = GetHandle();
            long nextGeneration = Interlocked.Increment(ref _cachedFrameGeneration);
            fixed (byte* dstPtr = rgbaOutput)
            {
                RaviaStatus status = NativeMethods.HeadlessRenderRgba8(
                    handle,
                    context.Handle,
                    &packet,
                    &localPalette,
                    rgbaOutput.IsEmpty ? null : dstPtr,
                    (uint)rgbaOutput.Length,
                    &stats);
                RaviaNativeException.ThrowIfFailed("ravia_headless_render_rgba8", status);
            }

            renderedFrameGeneration = nextGeneration;
        }

        return stats;
    }

    /// <summary>
    /// Updates the <see cref="ThemePalette"/> UBO in O(1), re-renders cached GPU instances with zero
    /// relayout, and optionally reads back <c>Rgba8Unorm</c> pixels.
    /// </summary>
    public RaviaRenderStats SetThemeAndRedraw(in ThemePalette palette, Span<byte> rgbaOutput = default)
    {
        ThemePalette localPalette = palette;
        RaviaRenderStats stats = default;

        lock (_nativeLock)
        {
            fixed (byte* dstPtr = rgbaOutput)
            {
                RaviaStatus status = NativeMethods.HeadlessSetThemeAndRedrawRgba8(
                    GetHandle(),
                    &localPalette,
                    rgbaOutput.IsEmpty ? null : dstPtr,
                    (uint)rgbaOutput.Length,
                    &stats);
                RaviaNativeException.ThrowIfFailed("ravia_headless_set_theme_and_redraw_rgba8", status);
            }
        }

        return stats;
    }

    /// <summary>
    /// Attempts O(1) cached theme redraw; returns <c>false</c> when cached GPU batches were
    /// invalidated by an aggressive image cache trim and require a full render.
    /// </summary>
    public bool TrySetThemeAndRedraw(
        in ThemePalette palette,
        out RaviaRenderStats stats,
        Span<byte> rgbaOutput = default) =>
        TrySetThemeAndRedrawCore(in palette, checkGeneration: false, expectedFrameGeneration: 0, out stats, rgbaOutput);

    /// <summary>
    /// Attempts O(1) cached theme redraw only when the cached scene still matches
    /// <paramref name="expectedFrameGeneration"/> (checked atomically under the native backend lock).
    /// Returns <c>false</c> if another host replaced the cached frame or cached batches were invalidated.
    /// </summary>
    public bool TrySetThemeAndRedraw(
        in ThemePalette palette,
        long expectedFrameGeneration,
        out RaviaRenderStats stats,
        Span<byte> rgbaOutput = default) =>
        TrySetThemeAndRedrawCore(in palette, checkGeneration: true, expectedFrameGeneration, out stats, rgbaOutput);

    private bool TrySetThemeAndRedrawCore(
        in ThemePalette palette,
        bool checkGeneration,
        long expectedFrameGeneration,
        out RaviaRenderStats stats,
        Span<byte> rgbaOutput)
    {
        ThemePalette localPalette = palette;
        RaviaRenderStats localStats = default;

        lock (_nativeLock)
        {
            if (checkGeneration &&
                (_cachedFrameGeneration == 0 || _cachedFrameGeneration != expectedFrameGeneration))
            {
                stats = default;
                return false;
            }

            fixed (byte* dstPtr = rgbaOutput)
            {
                RaviaStatus status = NativeMethods.HeadlessSetThemeAndRedrawRgba8(
                    GetHandle(),
                    &localPalette,
                    rgbaOutput.IsEmpty ? null : dstPtr,
                    (uint)rgbaOutput.Length,
                    &localStats);
                if (status == RaviaStatus.CacheInvalidated)
                {
                    stats = default;
                    return false;
                }

                RaviaNativeException.ThrowIfFailed("ravia_headless_set_theme_and_redraw_rgba8", status);
            }
        }

        stats = localStats;
        return true;
    }

    /// <summary>Configures the GPU image cache byte budget (<c>MaxImageCacheBytes</c>).</summary>
    public void SetImageCacheBudget(ulong maxBytes)
    {
        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.HeadlessSetImageCacheBudget(GetHandle(), maxBytes);
            RaviaNativeException.ThrowIfFailed("ravia_headless_set_image_cache_budget", status);
        }
    }

    /// <summary>Trims GPU image cache memory (<paramref name="aggressive"/> drops all resident textures and resets the shelf atlas).</summary>
    public void TrimImageCache(RaviaGpuContext context, bool aggressive)
    {
        ArgumentNullException.ThrowIfNull(context);
        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.HeadlessTrimImageCache(GetHandle(), context.Handle, aggressive ? (byte)1 : (byte)0);
            RaviaNativeException.ThrowIfFailed("ravia_headless_trim_image_cache", status);
        }
    }

    void IRaviaContextDetachTarget.DetachContextByHandle(nint contextHandle)
    {
        lock (_nativeLock)
        {
            if (_handle != 0 && contextHandle != 0)
            {
                _ = NativeMethods.HeadlessDetachContext(_handle, contextHandle);
            }
        }
    }

    /// <summary>Returns current GPU image cache telemetry.</summary>
    public RaviaImageCacheStats GetImageCacheStats()
    {
        RaviaImageCacheStats stats = default;
        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.HeadlessGetImageCacheStats(GetHandle(), &stats);
            RaviaNativeException.ThrowIfFailed("ravia_headless_get_image_cache_stats", status);
        }

        return stats;
    }

    /// <inheritdoc />
    public void SetViewportBudget(ulong maxBytes)
    {
        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.HeadlessViewportSetBudget(GetHandle(), maxBytes);
            RaviaNativeException.ThrowIfFailed("ravia_headless_viewport_set_budget", status);
        }
    }

    /// <inheritdoc />
    public GpuViewportHandle CreateViewport(in GpuViewportOptions options)
    {
        GpuViewportOptions local = options;
        GpuViewportHandle handle = default;
        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.HeadlessViewportCreate(GetHandle(), &local, &handle);
            RaviaNativeException.ThrowIfFailed("ravia_headless_viewport_create", status);
        }

        return handle;
    }

    /// <inheritdoc />
    public void ResizeViewport(GpuViewportHandle handle, uint physicalWidth, uint physicalHeight)
    {
        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.HeadlessViewportResize(GetHandle(), handle, physicalWidth, physicalHeight);
            RaviaNativeException.ThrowIfFailed("ravia_headless_viewport_resize", status);
        }
    }

    /// <inheritdoc />
    public bool TryResizeViewport(GpuViewportHandle handle, uint physicalWidth, uint physicalHeight)
    {
        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.HeadlessViewportResize(GetHandle(), handle, physicalWidth, physicalHeight);
            if (status == RaviaStatus.BudgetExceeded)
            {
                return false;
            }

            RaviaNativeException.ThrowIfFailed("ravia_headless_viewport_resize", status);
            return true;
        }
    }

    /// <inheritdoc />
    public void DestroyViewport(GpuViewportHandle handle)
    {
        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.HeadlessViewportDestroy(GetHandle(), handle);
            RaviaNativeException.ThrowIfFailed("ravia_headless_viewport_destroy", status);
        }
    }

    /// <inheritdoc />
    public bool TryDestroyViewport(GpuViewportHandle handle)
    {
        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.HeadlessViewportDestroy(GetHandle(), handle);
            if (status == RaviaStatus.Ok || status == RaviaStatus.InvalidHandle)
            {
                return true;
            }

            RaviaNativeException.ThrowIfFailed("ravia_headless_viewport_destroy", status);
            return true;
        }
    }

    /// <inheritdoc />
    public void PurgeViewports(bool aggressive)
    {
        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.HeadlessViewportPurge(GetHandle(), aggressive ? (byte)1 : (byte)0);
            RaviaNativeException.ThrowIfFailed("ravia_headless_viewport_purge", status);
        }
    }

    /// <inheritdoc />
    public GpuViewportStats GetViewportStats()
    {
        GpuViewportStats stats = default;
        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.HeadlessViewportGetStats(GetHandle(), &stats);
            RaviaNativeException.ThrowIfFailed("ravia_headless_viewport_get_stats", status);
        }

        return stats;
    }

    /// <inheritdoc />
    public GpuPipelineHandle CreatePipeline(in GpuPipelineDescriptor descriptor)
    {
        lock (_nativeLock)
        {
            return GpuViewportBackendHelpers.CreatePipeline(GetHandle(), isSurface: false, in descriptor);
        }
    }

    /// <inheritdoc />
    public void DestroyPipeline(GpuPipelineHandle handle)
    {
        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.HeadlessViewportDestroyPipeline(GetHandle(), handle);
            RaviaNativeException.ThrowIfFailed("ravia_headless_viewport_destroy_pipeline", status);
        }
    }

    /// <inheritdoc />
    public GpuBufferHandle CreateBuffer(GpuBufferUsage usage, uint sizeBytes, ReadOnlySpan<byte> initialData = default)
    {
        lock (_nativeLock)
        {
            return GpuViewportBackendHelpers.CreateBuffer(GetHandle(), isSurface: false, usage, sizeBytes, initialData);
        }
    }

    /// <inheritdoc />
    public void UpdateBuffer(GpuBufferHandle handle, uint offsetBytes, ReadOnlySpan<byte> data)
    {
        lock (_nativeLock)
        {
            GpuViewportBackendHelpers.UpdateBuffer(GetHandle(), isSurface: false, handle, offsetBytes, data);
        }
    }

    /// <inheritdoc />
    public void DestroyBuffer(GpuBufferHandle handle)
    {
        lock (_nativeLock)
        {
            RaviaStatus status = NativeMethods.HeadlessViewportDestroyBuffer(GetHandle(), handle);
            RaviaNativeException.ThrowIfFailed("ravia_headless_viewport_destroy_buffer", status);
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
                isSurface: false,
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

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_nativeLock)
        {
            nint handle = _handle;
            if (handle != 0)
            {
                _handle = 0;
                _ = NativeMethods.HeadlessDestroy(handle);
            }
        }
    }

    private nint GetHandle()
    {
        ObjectDisposedException.ThrowIf(_handle == 0, this);
        return _handle;
    }
}
