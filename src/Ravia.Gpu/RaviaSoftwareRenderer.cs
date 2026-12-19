namespace Ravia.Gpu;

/// <summary>
/// Native built-in CPU software renderer wrapper implementing <see cref="ICpuPixelProducer"/> and
/// supporting automatic context-detach cleanup when <see cref="RaviaGpuContext"/> disposes, with
/// lock-guarded scoped pixel leases and deferred native destruction safety (never throws from
/// <see cref="Dispose"/>, never causes use-after-free while leased).
/// </summary>
public sealed unsafe class RaviaSoftwareRenderer : ICpuPixelProducer, IRaviaContextDetachTarget
{
    private readonly Lock _nativeLock = new();
    private nint _handle;
    private uint _physicalWidth;
    private uint _physicalHeight;
    private readonly RaviaCpuPixelFormat _nativePixelFormat;
    private readonly RaviaRendererInfo _rendererInfo;
    private ulong _activeLeaseToken;
    private ulong _nextLeaseToken = 1;
    private bool _disposePending;

    /// <summary>
    /// Creates a native CPU software renderer configured with <paramref name="options"/>.
    /// Throws <see cref="RaviaNativeException"/> on failure (e.g., <see cref="RaviaStatus.Unsupported"/>
    /// when built with <c>--no-default-features</c> or on default mobile targets).
    /// </summary>
    public RaviaSoftwareRenderer(in RaviaSoftwareRendererOptions options)
    {
        RaviaSoftwareRendererOptions local = options;
        nint handle = 0;
        RaviaStatus status = NativeMethods.SoftwareCreate(&local, &handle);
        RaviaNativeException.ThrowIfFailed("ravia_software_create", status);
        _handle = handle;
        _physicalWidth = options.Width;
        _physicalHeight = options.Height;
        _nativePixelFormat = options.PreferredFormat;
        _rendererInfo = CreateRendererInfo();
    }

    internal RaviaSoftwareRenderer(nint handle, in RaviaSoftwareRendererOptions options)
    {
        _handle = handle;
        _physicalWidth = options.Width;
        _physicalHeight = options.Height;
        _nativePixelFormat = options.PreferredFormat;
        _rendererInfo = CreateRendererInfo();
    }

    /// <summary>
    /// Queries compile-time and runtime native renderer capabilities (safe across all feature flags and platforms).
    /// </summary>
    public static RaviaNativeRendererCapabilities QueryNativeCapabilities()
    {
        RaviaNativeRendererCapabilities caps = default;
        RaviaStatus status = NativeMethods.RendererQueryCapabilities(&caps);
        RaviaNativeException.ThrowIfFailed("ravia_renderer_query_capabilities", status);
        return caps;
    }

    /// <summary>
    /// Attempts to create a <see cref="RaviaSoftwareRenderer"/> without throwing on expected native errors.
    /// </summary>
    public static RaviaStatus TryCreate(
        in RaviaSoftwareRendererOptions options,
        out RaviaSoftwareRenderer? renderer)
    {
        RaviaSoftwareRendererOptions local = options;
        nint handle = 0;
        RaviaStatus status = NativeMethods.SoftwareCreate(&local, &handle);
        if (status != RaviaStatus.Ok)
        {
            renderer = null;
            return status;
        }

        renderer = new RaviaSoftwareRenderer(handle, in options);
        return RaviaStatus.Ok;
    }

    /// <inheritdoc />
    public uint PhysicalWidth => _physicalWidth;

    /// <inheritdoc />
    public uint PhysicalHeight => _physicalHeight;

    /// <inheritdoc />
    public RaviaCpuPixelFormat NativePixelFormat => _nativePixelFormat;

    /// <inheritdoc />
    public RaviaRendererInfo RendererInfo => _rendererInfo;

    /// <summary>
    /// Required tight straight <c>RGBA8</c> output span length in bytes (<c>PhysicalWidth × PhysicalHeight × 4</c>),
    /// read atomically under the renderer lock (0 B GC).
    /// </summary>
    public int RequiredRgba8ByteLength
    {
        get
        {
            lock (_nativeLock)
            {
                return checked((int)((ulong)_physicalWidth * _physicalHeight * 4UL));
            }
        }
    }

    /// <inheritdoc />
    public RaviaStatus Resize(uint physicalWidth, uint physicalHeight)
    {
        lock (_nativeLock)
        {
            if (_handle == 0 || _disposePending)
            {
                return RaviaStatus.InvalidHandle;
            }

            if (_activeLeaseToken != 0)
            {
                return RaviaStatus.RenderFailed;
            }

            RaviaStatus status = NativeMethods.SoftwareResize(_handle, physicalWidth, physicalHeight);
            if (status == RaviaStatus.Ok)
            {
                _physicalWidth = physicalWidth;
                _physicalHeight = physicalHeight;
            }

            return status;
        }
    }

    /// <inheritdoc />
    public void SetTheme(in ThemePalette palette)
    {
        ThemePalette copy = palette;
        lock (_nativeLock)
        {
            if (_handle == 0 || _disposePending)
            {
                return;
            }

            RaviaStatus status = NativeMethods.SoftwareSetTheme(_handle, &copy);
            RaviaNativeException.ThrowIfFailed("ravia_software_set_theme", status);
        }
    }

    /// <inheritdoc />
    public RaviaStatus RenderFrame(RaviaGpuContext context, FrameArena arena, out RaviaRenderStats stats)
    {
        ThemePalette unused = default;
        return RenderFrameCore(context, arena, applyTheme: false, in unused, out stats);
    }

    /// <inheritdoc />
    public RaviaStatus RenderFrame(RaviaGpuContext context, FrameArena arena, in ThemePalette palette, out RaviaRenderStats stats) =>
        RenderFrameCore(context, arena, applyTheme: true, in palette, out stats);

    private RaviaStatus RenderFrameCore(
        RaviaGpuContext context,
        FrameArena arena,
        bool applyTheme,
        in ThemePalette palette,
        out RaviaRenderStats stats)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(arena);
        if (Volatile.Read(ref _handle) == 0 || Volatile.Read(ref _disposePending))
        {
            stats = default;
            return RaviaStatus.InvalidHandle;
        }

        if (arena.NodeExtCount > 0)
        {
            context.SyncRegisteredFontsIfNeeded();
        }

        context.RegisterAttachedRenderer(this);
        FramePacket packet = arena.BuildPacket();
        ThemePalette localPalette = palette;
        RaviaRenderStats localStats = default;

        lock (_nativeLock)
        {
            if (_handle == 0 || _disposePending)
            {
                stats = default;
                return RaviaStatus.InvalidHandle;
            }

            if (_activeLeaseToken != 0)
            {
                stats = default;
                return RaviaStatus.RenderFailed;
            }

            RaviaStatus status = NativeMethods.SoftwareRenderFrame(
                _handle,
                context.Handle,
                &packet,
                applyTheme ? &localPalette : null,
                &localStats);
            stats = localStats;
            return status;
        }
    }

    /// <inheritdoc />
    public RaviaStatus AcquireFrameLease(out RaviaCpuPixelLease lease)
    {
        lock (_nativeLock)
        {
            if (_handle == 0 || _disposePending)
            {
                lease = default;
                return RaviaStatus.InvalidHandle;
            }

            if (_activeLeaseToken != 0)
            {
                lease = default;
                return RaviaStatus.RenderFailed;
            }

            RaviaCpuPixelBufferView view = default;
            RaviaStatus status = NativeMethods.SoftwareAcquirePixels(_handle, &view);
            if (status != RaviaStatus.Ok)
            {
                lease = default;
                return status;
            }

            ulong token = _nextLeaseToken++;
            if (token == 0)
            {
                token = _nextLeaseToken++;
            }

            _activeLeaseToken = token;
            lease = new RaviaCpuPixelLease(this, token, in view);
            return RaviaStatus.Ok;
        }
    }

    /// <inheritdoc />
    public void ReleaseFrameLease(ulong leaseToken)
    {
        if (leaseToken == 0)
        {
            return;
        }

        lock (_nativeLock)
        {
            if (_activeLeaseToken != leaseToken)
            {
                return;
            }

            _activeLeaseToken = 0;
            if (_handle != 0)
            {
                _ = NativeMethods.SoftwareReleasePixels(_handle);
                if (_disposePending)
                {
                    nint toDestroy = _handle;
                    _handle = 0;
                    _disposePending = false;
                    _ = NativeMethods.SoftwareDestroy(toDestroy);
                }
            }
        }
    }

    /// <inheritdoc />
    public RaviaStatus CopyRgba8Straight(Span<byte> rgbaOutput, out uint physicalWidth, out uint physicalHeight)
    {
        uint width = 0;
        uint height = 0;
        lock (_nativeLock)
        {
            if (_handle == 0 || _disposePending)
            {
                physicalWidth = 0;
                physicalHeight = 0;
                return RaviaStatus.InvalidHandle;
            }

            fixed (byte* dstPtr = rgbaOutput)
            {
                RaviaStatus status = NativeMethods.SoftwareCopyRgba8(
                    _handle,
                    rgbaOutput.IsEmpty ? null : dstPtr,
                    (uint)rgbaOutput.Length,
                    &width,
                    &height);
                physicalWidth = width;
                physicalHeight = height;
                return status;
            }
        }
    }

    /// <summary>Updates the bounded CPU image cache byte budget.</summary>
    public RaviaStatus SetImageCacheBudget(ulong maxBytes)
    {
        lock (_nativeLock)
        {
            if (_handle == 0 || _disposePending)
            {
                return RaviaStatus.InvalidHandle;
            }

            return NativeMethods.SoftwareSetImageCacheBudget(_handle, maxBytes);
        }
    }

    /// <inheritdoc />
    public void TrimImageCache(RaviaGpuContext context, bool aggressive)
    {
        ArgumentNullException.ThrowIfNull(context);
        lock (_nativeLock)
        {
            if (_handle == 0 || _disposePending)
            {
                return;
            }

            _ = NativeMethods.SoftwareTrimImageCache(_handle, context.Handle, aggressive ? (byte)1 : (byte)0);
        }
    }

    /// <inheritdoc />
    public bool TryGetImageCacheStats(out RaviaImageCacheStats stats)
    {
        RaviaImageCacheStats local = default;
        lock (_nativeLock)
        {
            if (_handle == 0 || _disposePending)
            {
                stats = default;
                return false;
            }

            RaviaStatus status = NativeMethods.SoftwareGetImageCacheStats(_handle, &local);
            if (status != RaviaStatus.Ok)
            {
                stats = default;
                return false;
            }

            stats = local;
            return true;
        }
    }

    void IRaviaContextDetachTarget.DetachContextByHandle(nint contextHandle)
    {
        if (contextHandle == 0)
        {
            return;
        }

        lock (_nativeLock)
        {
            if (_handle != 0)
            {
                _ = NativeMethods.SoftwareDetachContext(_handle, contextHandle);
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_nativeLock)
        {
            if (_handle == 0)
            {
                return;
            }

            if (_activeLeaseToken != 0)
            {
                // Defer native destruction until ReleaseFrameLease runs to guarantee zero UAF and zero throw from Dispose.
                _disposePending = true;
                return;
            }

            nint toDestroy = _handle;
            _handle = 0;
            _disposePending = false;
            _ = NativeMethods.SoftwareDestroy(toDestroy);
        }
    }

    private static RaviaRendererInfo CreateRendererInfo()
    {
        RaviaNativeRendererCapabilities caps = QueryNativeCapabilities();
        return new RaviaRendererInfo(
            RequestedMode: RaviaRendererMode.SoftwareOnly,
            ActiveBackend: RaviaRendererBackendKind.BuiltInCpu,
            ActiveCapabilities: RenderCapabilities.None,
            SoftwareCompiled: caps.IsSoftwareCompiled,
            WgpuInitialized: false);
    }
}

public sealed unsafe partial class RaviaGpuSurface
{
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
    /// prevent multiplicative retry amplification.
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
}

public sealed unsafe partial class RaviaHeadlessRenderer
{
    private RaviaHeadlessRenderer(
        nint handle,
        uint width,
        uint height,
        in RaviaGpuSelectionReport selectionReport,
        bool fromNativeHandle)
    {
        _ = fromNativeHandle;
        Width = width;
        Height = height;
        _handle = handle;
        SelectionReport = selectionReport;
    }

    /// <summary>
    /// Attempts to create a headless GPU renderer while populating bounded multi-adapter selection
    /// attempts (up to <c>8</c> deterministic candidates, zero same-adapter retries) and summary report
    /// (<c>M14</c> Wave 7B, 0 B managed allocation on failure).
    /// </summary>
    /// <remarks>
    /// Because native enumeration already bounds multi-adapter probing to at most <c>8</c> candidates,
    /// desktop hosts (<c>D7b</c>) MUST configure <c>MaxHardwareAttempts = 1</c> over this entrypoint to
    /// prevent multiplicative retry amplification.
    /// </remarks>
    public static RaviaStatus TryCreateWithReport(
        uint width,
        uint height,
        RaviaSurfaceFlags flags,
        Span<RaviaAdapterAttemptInfo> attemptsOut,
        out RaviaGpuSelectionReport report,
        out RaviaHeadlessRenderer? renderer)
    {
        RaviaGpuSelectionReport localReport = default;
        nint handle = 0;
        RaviaStatus status;
        fixed (RaviaAdapterAttemptInfo* attemptsPtr = attemptsOut)
        {
            status = NativeMethods.HeadlessCreateWithReport(
                width,
                height,
                flags,
                attemptsOut.IsEmpty ? null : attemptsPtr,
                (uint)attemptsOut.Length,
                &localReport,
                &handle);
        }

        report = localReport;
        if (status != RaviaStatus.Ok)
        {
            renderer = null;
            return status;
        }

        renderer = new RaviaHeadlessRenderer(handle, width, height, in localReport, fromNativeHandle: true);
        return RaviaStatus.Ok;
    }
}
