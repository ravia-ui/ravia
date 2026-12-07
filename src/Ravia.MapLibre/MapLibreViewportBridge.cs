namespace Ravia.MapLibre;

/// <summary>
/// Zero-GC <see cref="IGpuViewport"/> adapter uniting MapLibre's demand-driven <c>redraw_wake</c> /
/// <c>frame_wake</c> with Ravia's vsync <see cref="IGpuViewport.Tick"/> loop. Acquires and stashes
/// frames before <c>_scene.Render()</c> so <c>&lt;MapMarker&gt;</c> overlays sync with 0-frame lag
/// when the camera moves while stationary tile completions composite via zero-relayout
/// <c>CachedViewportRedraw</c>.
/// </summary>
internal sealed class MapLibreViewportBridge : IGpuViewport
{
    private static readonly GpuViewportOptions s_viewportOptions = new(
        GpuViewportDepthFormat.None,
        sampleCount: 1,
        flags: GpuViewportFlags.ExternalBacking | GpuViewportFlags.PremultipliedAlpha | GpuViewportFlags.PixelCentered);

    private readonly MapLibreController _controller;
    private readonly IMapLibreEngine _engine;
    private readonly Action<MapLibreEngineEvent> _onEngineEvent;

    private IGpuViewportInvalidationHost? _invalidationHost;
    private GpuViewportHandle _lastHandle;

    internal MapLibreViewportBridge(MapLibreController controller, IMapLibreEngine engine)
    {
        _controller = controller;
        _engine = engine;
        _onEngineEvent = controller.HandleEngineEvent;
    }

    /// <inheritdoc />
    public GpuViewportOptions Options => s_viewportOptions;

    /// <inheritdoc />
    public bool WantsAnimationTick => _engine.HasPendingWork || _controller.HasPendingLifecycleWork;

    /// <inheritdoc />
    public void AttachInvalidationHost(IGpuViewportInvalidationHost? host)
    {
        _invalidationHost = host;
        _engine.AttachHost(host, _onEngineEvent);
    }

    /// <inheritdoc />
    public void Tick(float deltaTimeSeconds)
    {
        _ = deltaTimeSeconds;

        // 1. Poll GPU retirements when producer ring frames are in flight.
        _engine.PollRetirements(_invalidationHost);

        // 2. Drain queued runtime/style/idle/error events on the UI thread.
        _engine.DrainEventsOnUiThread();

        // 3. Acquire & stash any completed frame BEFORE _scene.Render() runs in StepIfDirty().
        MapLibreFrameAcquireOutcome outcome = _engine.AcquireAndStashFrameOnUiThread();
        if (outcome == MapLibreFrameAcquireOutcome.ViewChanged)
        {
            // Trigger same-frame FullRender (updating <MapMarker> projection) AND RequestRedraw()
            // so PrepareGpuViewports runs IGpuViewport.Render(ref ctx) in the exact same frame
            // (0-frame marker lag and zero extra present).
            MapCameraState rendered = _engine.RenderedCamera;
            MapEdgeInsets renderedPadding = _engine.RenderedPadding;
            _controller.SyncRenderedView(in rendered, in renderedPadding);
            _invalidationHost?.RequestRedraw();
        }
        else if (outcome == MapLibreFrameAcquireOutcome.ViewUnchanged)
        {
            // Stationary tile/glyph/sprite load: composite via CachedViewportRedraw (0 .ravia Render, 0 relayout).
            _invalidationHost?.RequestRedraw();
        }

        // 4. Flush post-acquire camera lifecycle transitions & any fallback pending resize.
        _controller.FlushCameraLifecycleOnUiThread(frameAcquired: outcome != MapLibreFrameAcquireOutcome.None);

        // 5. Demand at most one new frame per vsync tick when redraw work is pending.
        _engine.DemandFrameOnUiThread();
    }

    /// <inheritdoc />
    public void OnGpuDeviceLost()
    {
        _lastHandle = GpuViewportHandle.None;
        _engine.NotifySurfacePurged();
    }

    /// <inheritdoc />
    public void Render(ref GpuViewportRenderContext context)
    {
        _lastHandle = context.ViewportHandle;
        _controller.SyncViewportMetrics(context.LogicalWidth, context.LogicalHeight, context.DpiScale);
        if (_controller.HasPendingLifecycleWork)
        {
            _invalidationHost?.RequestWake();
        }

        _ = _engine.TryPresentStashedFrame(ref context);
    }

    internal void ClearExternalBackingBeforeDispose()
    {
        GpuViewportHandle handle = _lastHandle;
        _lastHandle = GpuViewportHandle.None;
        _engine.ClearExternalBacking(_invalidationHost, handle);
    }
}
