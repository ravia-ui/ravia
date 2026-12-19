using Ravia.Gpu;

namespace Ravia.Host;

/// <summary>
/// Zero-GC <see cref="IFrameRenderer"/> bridging any <see cref="ICpuPixelProducer"/> and
/// <see cref="ICpuBitmapPresenter"/> into <see cref="FrameLoopController"/> (<c>M14</c> <c>D7a</c>).
/// </summary>
/// <remarks>
/// <para>
/// Follows the <c>M14</c> <c>SW2</c> contract: <see cref="TryRedrawCached(out RaviaRenderStats)"/> and its
/// overloads return <c>false</c> so theme swaps trigger a clean full CPU redraw;
/// <see cref="SetTransparentSwapchain"/> rejects <c>true</c> so CPU hosts never punch unbacked transparent holes;
/// and <see cref="RenderFrame(FrameArena, out long)"/> releases <see cref="RaviaCpuPixelLease"/> before throwing
/// if <see cref="ICpuBitmapPresenter.Present"/> fails.
/// </para>
/// </remarks>
public sealed class CpuFrameRenderer : IFrameRenderer, IDisposable
{
    private readonly RaviaGpuContext _context;
    private readonly ICpuPixelProducer _producer;
    private readonly ICpuBitmapPresenter _presenter;
    private readonly RaviaRendererInfo _rendererInfo;
    private readonly bool _ownsProducer;
    private readonly bool _ownsPresenter;

    private ThemePalette _activePalette;
    private bool _hasPalette;
    private float _dpiScale;
    private long _frameGeneration;
    private RaviaRenderStats _lastRenderStats;
    private bool _disposed;

    /// <summary>
    /// Creates a <see cref="CpuFrameRenderer"/> pairing <paramref name="producer"/> and
    /// <paramref name="presenter"/> with explicit startup <paramref name="rendererInfo"/> metadata.
    /// </summary>
    /// <remarks>
    /// Normalizes <see cref="RaviaRendererInfo.ActiveBackend"/> to <see cref="RaviaRendererBackendKind.BuiltInCpu"/>,
    /// <see cref="RaviaRendererInfo.ActiveCapabilities"/> to <see cref="RenderCapabilities.None"/>, and
    /// <see cref="RaviaRendererInfo.WgpuInitialized"/> to <c>false</c>.
    /// </remarks>
    public CpuFrameRenderer(
        RaviaGpuContext context,
        ICpuPixelProducer producer,
        ICpuBitmapPresenter presenter,
        RaviaRendererInfo rendererInfo,
        float initialDpiScale = 1f,
        bool ownsProducer = false,
        bool ownsPresenter = false)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(producer);
        ArgumentNullException.ThrowIfNull(presenter);
        if (!float.IsFinite(initialDpiScale) || initialDpiScale <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(initialDpiScale), initialDpiScale, "DPI scale must be finite and > 0.");
        }

        _context = context;
        _producer = producer;
        _presenter = presenter;
        _rendererInfo = rendererInfo with
        {
            ActiveBackend = RaviaRendererBackendKind.BuiltInCpu,
            ActiveCapabilities = RenderCapabilities.None,
            WgpuInitialized = false,
        };
        _dpiScale = initialDpiScale;
        _ownsProducer = ownsProducer;
        _ownsPresenter = ownsPresenter;
    }

    /// <summary>
    /// Creates a <see cref="CpuFrameRenderer"/> deriving <see cref="RaviaRendererInfo.SoftwareCompiled"/>
    /// from <paramref name="producer"/>.
    /// </summary>
    public CpuFrameRenderer(
        RaviaGpuContext context,
        ICpuPixelProducer producer,
        ICpuBitmapPresenter presenter,
        RaviaRendererMode requestedMode = RaviaRendererMode.Auto,
        float initialDpiScale = 1f,
        bool ownsProducer = false,
        bool ownsPresenter = false)
        : this(
            context,
            producer,
            presenter,
            new RaviaRendererInfo(
                RequestedMode: requestedMode,
                ActiveBackend: RaviaRendererBackendKind.BuiltInCpu,
                ActiveCapabilities: RenderCapabilities.None,
                SoftwareCompiled: (producer ?? throw new ArgumentNullException(nameof(producer))).RendererInfo.SoftwareCompiled,
                WgpuInitialized: false),
            initialDpiScale,
            ownsProducer,
            ownsPresenter)
    {
    }

    /// <summary>Underlying CPU pixel producer owned or borrowed by this renderer.</summary>
    public ICpuPixelProducer Producer => _producer;

    /// <summary>Underlying native OS CPU bitmap presenter owned or borrowed by this renderer.</summary>
    public ICpuBitmapPresenter Presenter => _presenter;

    /// <summary>Most recently observed logical-to-physical DPI scale factor.</summary>
    public float DpiScale => _dpiScale;

    /// <summary>Monotonic count of frames successfully rendered and presented through this renderer.</summary>
    public long FrameGeneration => _frameGeneration;

    /// <summary>True once <see cref="Dispose"/> has run.</summary>
    public bool IsDisposed => _disposed;

    /// <inheritdoc />
    public RaviaRendererInfo RendererInfo => _rendererInfo;

    /// <inheritdoc />
    public int ActiveCpuPixelBufferCount =>
        _disposed ? 0 : (_presenter is MacOS.MacOsCpuBitmapPresenter ? 2 : 1);

    /// <summary>
    /// Estimated total bytes occupied by active CPU pixel buffers (<c>ActiveCpuPixelBufferCount * W * H * 4</c>, 0 B GC).
    /// </summary>
    public ulong EstimatedPixelBufferBytes
    {
        get
        {
            int count = ActiveCpuPixelBufferCount;
            return count <= 0
                ? 0UL
                : (ulong)count * _producer.PhysicalWidth * _producer.PhysicalHeight * 4UL;
        }
    }

    /// <inheritdoc />
    public void Resize(uint physicalWidth, uint physicalHeight) =>
        Resize(physicalWidth, physicalHeight, _dpiScale);

    /// <inheritdoc />
    public void Resize(uint physicalWidth, uint physicalHeight, float dpiScale)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        uint clampedWidth = Math.Max(1u, physicalWidth);
        uint clampedHeight = Math.Max(1u, physicalHeight);
        if (float.IsFinite(dpiScale) && dpiScale > 0f)
        {
            _dpiScale = dpiScale;
        }

        if (_producer.PhysicalWidth != clampedWidth || _producer.PhysicalHeight != clampedHeight)
        {
            RaviaStatus status = _producer.Resize(clampedWidth, clampedHeight);
            RaviaNativeException.ThrowIfFailed("CpuFrameRenderer.Resize", status);
        }

        _presenter.Resize(_producer.PhysicalWidth, _producer.PhysicalHeight, _dpiScale);
    }

    /// <inheritdoc />
    public void SetTheme(in ThemePalette palette)
    {
        if (_disposed)
        {
            return;
        }

        _activePalette = palette;
        _hasPalette = true;
        _producer.SetTheme(in palette);
    }

    /// <inheritdoc />
    public RaviaRenderStats RenderFrame(FrameArena arena) => RenderFrame(arena, out _);

    /// <inheritdoc />
    public RaviaRenderStats RenderFrame(FrameArena arena, out long cachedFrameGeneration)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(arena);
        return RenderFrameCore(arena, applyPalette: false, in _activePalette, out cachedFrameGeneration);
    }

    /// <inheritdoc />
    public RaviaRenderStats RenderFrame(FrameArena arena, in ThemePalette palette, out long cachedFrameGeneration)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(arena);
        _activePalette = palette;
        _hasPalette = true;
        return RenderFrameCore(arena, applyPalette: true, in palette, out cachedFrameGeneration);
    }

    /// <inheritdoc />
    public bool ComputeLayoutOnly(FrameArena arena)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(arena);
        _context.ComputeLayout(arena);
        return true;
    }

    /// <inheritdoc />
    public RaviaRenderStats RedrawCached() => default;

    /// <inheritdoc />
    public bool TryRedrawCached(out RaviaRenderStats stats)
    {
        stats = default;
        return false;
    }

    /// <inheritdoc />
    public bool TryRedrawCached(long expectedFrameGeneration, out RaviaRenderStats stats)
    {
        _ = expectedFrameGeneration;
        stats = default;
        return false;
    }

    /// <inheritdoc />
    public bool TryRedrawCached(long expectedFrameGeneration, in ThemePalette palette, out RaviaRenderStats stats)
    {
        _ = expectedFrameGeneration;
        SetTheme(in palette);
        stats = default;
        return false;
    }

    /// <inheritdoc />
    public bool SetTransparentSwapchain(bool enabled) => !enabled;

    /// <inheritdoc />
    public void GetConfiguredDimensions(out uint physicalWidth, out uint physicalHeight)
    {
        if (_disposed)
        {
            physicalWidth = 0u;
            physicalHeight = 0u;
            return;
        }

        physicalWidth = _producer.PhysicalWidth;
        physicalHeight = _producer.PhysicalHeight;
    }

    /// <inheritdoc />
    public bool TryGetImageCacheStats(out RaviaImageCacheStats stats)
    {
        if (_disposed)
        {
            stats = default;
            return false;
        }

        return _producer.TryGetImageCacheStats(out stats);
    }

    /// <inheritdoc />
    public RaviaStatus TryCaptureRgba8(
        Span<byte> rgbaOutput,
        out uint physicalWidth,
        out uint physicalHeight,
        out RaviaRenderStats stats)
    {
        if (_disposed)
        {
            physicalWidth = 0u;
            physicalHeight = 0u;
            stats = default;
            return RaviaStatus.InvalidHandle;
        }

        RaviaStatus status = _producer.CopyRgba8Straight(rgbaOutput, out physicalWidth, out physicalHeight);
        stats = status == RaviaStatus.Ok ? _lastRenderStats : default;
        return status;
    }

    /// <summary>Trims the bounded CPU image cache (no-op if disposed).</summary>
    public void TrimImageCache(bool aggressive)
    {
        if (_disposed)
        {
            return;
        }

        _producer.TrimImageCache(_context, aggressive);
    }

    /// <summary>Invalidates the underlying native bitmap presenter for OS expose/repaint (no-op if disposed).</summary>
    public void InvalidatePresenter()
    {
        if (_disposed)
        {
            return;
        }

        _presenter.Invalidate();
    }

    /// <summary>Clears any bitmap currently displayed by the presenter (no-op if disposed).</summary>
    public void ClearPresenter()
    {
        if (_disposed)
        {
            return;
        }

        _presenter.Clear();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _presenter.Clear();
        }
        catch
        {
            // Dispose must never throw.
        }

        if (_ownsPresenter)
        {
            try
            {
                _presenter.Dispose();
            }
            catch
            {
                // Dispose must never throw.
            }
        }

        if (_ownsProducer)
        {
            try
            {
                _producer.Dispose();
            }
            catch
            {
                // Dispose must never throw.
            }
        }
    }

    private RaviaRenderStats RenderFrameCore(
        FrameArena arena,
        bool applyPalette,
        in ThemePalette palette,
        out long cachedFrameGeneration)
    {
        float dpiScale = float.IsFinite(arena.DpiScale) && arena.DpiScale > 0f ? arena.DpiScale : _dpiScale;
        _dpiScale = dpiScale;

        RaviaStatus renderStatus;
        RaviaRenderStats stats;
        if (applyPalette)
        {
            renderStatus = _producer.RenderFrame(_context, arena, in palette, out stats);
        }
        else if (_hasPalette)
        {
            renderStatus = _producer.RenderFrame(_context, arena, in _activePalette, out stats);
        }
        else
        {
            renderStatus = _producer.RenderFrame(_context, arena, out stats);
        }

        RaviaNativeException.ThrowIfFailed("CpuFrameRenderer.RenderFrame", renderStatus);

        RaviaStatus leaseStatus = _producer.AcquireFrameLease(out RaviaCpuPixelLease lease);
        RaviaStatus presentStatus;
        using (lease)
        {
            RaviaNativeException.ThrowIfFailed("CpuFrameRenderer.AcquireFrameLease", leaseStatus);
            RaviaCpuPixelBufferView view = lease.View;
            presentStatus = _presenter.Present(in view, dpiScale);
        }

        // Lease is guaranteed released before throwing so a presenter error never sticks the producer.
        RaviaNativeException.ThrowIfFailed("CpuFrameRenderer.Present", presentStatus);

        _lastRenderStats = stats;
        cachedFrameGeneration = ++_frameGeneration;
        return stats;
    }
}
