using Ravia.Maps;

namespace Ravia.MapLibre;

/// <summary>
/// Observable camera, style, source, layer, and feature-query controller for <see cref="MapLibreView"/>.
/// Buffers pre-style source/layer mutations until <see cref="IsStyleLoaded"/> becomes <c>true</c> and
/// faults/clears pending mutations cleanly if style loading fails.
/// </summary>
public sealed class MapLibreController : RaviaObservable, IDisposable
{
    private enum PendingStyleOpKind : byte
    {
        SetGeoJsonSource = 0,
        AddVectorSource = 1,
        AddLayer = 2,
        RemoveLayer = 3,
        RemoveSource = 4,
    }

    private readonly struct PendingStyleCommand
    {
        public readonly PendingStyleOpKind Kind;
        public readonly string Id;
        public readonly string? GeoJson;
        public readonly MapVectorSourceSpec VectorSpec;
        public readonly MapLayerSpec LayerSpec;
        public readonly TaskCompletionSource Completion;

        public PendingStyleCommand(
            PendingStyleOpKind kind,
            string id,
            TaskCompletionSource completion,
            string? geoJson = null,
            MapVectorSourceSpec vectorSpec = default,
            MapLayerSpec layerSpec = default)
        {
            Kind = kind;
            Id = id;
            Completion = completion;
            GeoJson = geoJson;
            VectorSpec = vectorSpec;
            LayerSpec = layerSpec;
        }
    }

    private readonly IMapLibreEngine _engine;
    private readonly MapLibreViewportBridge _bridge;
    private readonly List<PendingStyleCommand> _pendingStyleCommands = new(8);

    private MapCameraState _targetCamera;
    private MapCameraState _renderedCamera;
    private MapProjectionKind _desiredProjection;
    private bool _hasActiveTransition;
    private uint _projectionVersion = 1;
    private float _viewportWidth;
    private float _viewportHeight;
    private string? _appliedStyleUrl;
    private string? _appliedStyleJson;
    private string? _lastError;
    private bool _hasExplicitStyle;
    private bool _disposed;

    /// <summary>Creates a <see cref="MapLibreController"/> with optional initial camera, runtime options, and engine factory.</summary>
    public MapLibreController(
        GeoPoint? center = null,
        double zoom = 2.0,
        double pitch = 0.0,
        double bearing = 0.0,
        MapProjectionKind projection = MapProjectionKind.Mercator,
        MapLibreOptions? options = null,
        Func<MapLibreOptions, IMapLibreEngine>? engineFactory = null)
    {
        Options = options ?? MapLibreOptions.Default;
        _desiredProjection = projection;
        _targetCamera = new MapCameraState(
            center ?? GeoPoint.Zero,
            zoom,
            pitch,
            bearing,
            projection).Normalized();
        _renderedCamera = _targetCamera;

        _engine = engineFactory is not null
            ? engineFactory(Options) ?? throw new InvalidOperationException("MapLibre engine factory returned null.")
            : CreateDefaultEngine(Options);
        _bridge = new MapLibreViewportBridge(this, _engine);
        _engine.AttachHost(null, HandleEngineEvent);

        _engine.JumpTo(in _targetCamera);
    }

    /// <summary>Runtime options supplied when creating this controller.</summary>
    public MapLibreOptions Options { get; }

    /// <summary>Underlying <see cref="IMapLibreEngine"/> instance.</summary>
    public IMapLibreEngine Engine => _engine;

    /// <summary>Target camera state (may lead <see cref="RenderedCamera"/> during active transitions).</summary>
    public MapCameraState Camera => _targetCamera;

    /// <summary>Rendered camera state synchronized with the most recently acquired GPU frame.</summary>
    public MapCameraState RenderedCamera => _renderedCamera;

    /// <summary>Current rendered center coordinate.</summary>
    public GeoPoint Center => _renderedCamera.Center;

    /// <summary>Current rendered zoom level.</summary>
    public double Zoom => _renderedCamera.Zoom;

    /// <summary>Current rendered 3D pitch angle in degrees (<c>0..60</c>).</summary>
    public double Pitch => _renderedCamera.Pitch;

    /// <summary>Current rendered bearing in degrees (<c>-180..180</c>).</summary>
    public double Bearing => _renderedCamera.Bearing;

    /// <summary>Active projection mode (<see cref="MapProjectionKind.Mercator"/> or <see cref="MapProjectionKind.Globe"/>).</summary>
    public MapProjectionKind Projection => _desiredProjection;

    /// <summary>True once the active style has completed loading.</summary>
    public bool IsStyleLoaded => _engine.IsStyleLoaded;

    /// <summary>True when all map animations and tile loads have settled.</summary>
    public bool IsIdle => _engine.IsIdle;

    /// <summary>Most recent engine or style error message, if any.</summary>
    public string? LastError => _lastError;

    /// <summary>Latest settled logical viewport width in points.</summary>
    public float ViewportWidth => _viewportWidth;

    /// <summary>Latest settled logical viewport height in points.</summary>
    public float ViewportHeight => _viewportHeight;

    /// <summary>Monotonic projection/frame version incremented whenever <see cref="RenderedCamera"/> updates.</summary>
    public uint ProjectionVersion => _projectionVersion;

    internal MapLibreViewportBridge Bridge => _bridge;

    /// <summary>Raised on the UI thread when the active style finishes loading.</summary>
    internal Action? ViewStyleLoadedHandler { get; set; }

    /// <summary>Raised on the UI thread when the map settles into idle state.</summary>
    internal Action? ViewMapIdleHandler { get; set; }

    /// <summary>Raised on the UI thread when an engine or style error occurs.</summary>
    internal Action<string>? ViewErrorHandler { get; set; }

    /// <summary>Immediately moves the camera with zero animation.</summary>
    public void JumpTo(
        GeoPoint center,
        double? zoom = null,
        double? pitch = null,
        double? bearing = null,
        MapProjectionKind? projection = null)
    {
        ThrowIfDisposed();
        if (projection.HasValue)
        {
            _desiredProjection = projection.Value;
        }

        _hasActiveTransition = false;
        _targetCamera = new MapCameraState(
            center,
            zoom ?? _targetCamera.Zoom,
            pitch ?? _targetCamera.Pitch,
            bearing ?? _targetCamera.Bearing,
            _desiredProjection).Normalized();
        _engine.JumpTo(in _targetCamera);
    }

    /// <summary>Smoothly eases the camera to the target state over <paramref name="durationMs"/> milliseconds.</summary>
    public void EaseTo(
        GeoPoint center,
        double? zoom = null,
        double? pitch = null,
        double? bearing = null,
        int durationMs = 450)
    {
        ThrowIfDisposed();
        _hasActiveTransition = durationMs > 0;
        _targetCamera = new MapCameraState(
            center,
            zoom ?? _targetCamera.Zoom,
            pitch ?? _targetCamera.Pitch,
            bearing ?? _targetCamera.Bearing,
            _desiredProjection).Normalized();
        _engine.EaseTo(in _targetCamera, Math.Max(0, durationMs));
    }

    /// <summary>Flies the camera along a smooth parabolic zoom/pan curve over <paramref name="durationMs"/> milliseconds.</summary>
    public void FlyTo(
        GeoPoint center,
        double? zoom = null,
        double? pitch = null,
        double? bearing = null,
        int durationMs = 900)
    {
        ThrowIfDisposed();
        _hasActiveTransition = durationMs > 0;
        _targetCamera = new MapCameraState(
            center,
            zoom ?? _targetCamera.Zoom,
            pitch ?? _targetCamera.Pitch,
            bearing ?? _targetCamera.Bearing,
            _desiredProjection).Normalized();
        _engine.FlyTo(in _targetCamera, Math.Max(0, durationMs));
    }

    /// <summary>Fits geographic <paramref name="bounds"/> inside the map viewport with optional padding, bearing, pitch, and animation duration.</summary>
    public void FitBounds(
        GeoBounds bounds,
        float paddingPt = 36f,
        double? maxZoom = null,
        double bearing = 0.0,
        double pitch = 0.0,
        int durationMs = 600)
    {
        ThrowIfDisposed();
        if (!bounds.IsValid)
        {
            return;
        }

        _hasActiveTransition = durationMs > 0;
        _engine.FitBounds(bounds, paddingPt, maxZoom, bearing, pitch, Math.Max(0, durationMs));
    }

    /// <summary>Switches between <see cref="MapProjectionKind.Mercator"/> and <see cref="MapProjectionKind.Globe"/> without reloading the style.</summary>
    public void SetProjection(MapProjectionKind projection)
    {
        ThrowIfDisposed();
        if (_desiredProjection == projection)
        {
            return;
        }

        _desiredProjection = projection;
        _targetCamera = _targetCamera with { Projection = projection };
        _engine.SetProjection(projection);
    }

    /// <summary>Applies an interactive pan/zoom/bearing/pitch gesture delta with 0 B managed allocations.</summary>
    public void ApplyCameraDelta(in MapLibreCameraDelta delta)
    {
        ThrowIfDisposed();
        _hasActiveTransition = false;
        _engine.ApplyCameraDelta(in delta);
    }

    /// <summary>Cancels any active camera transition immediately.</summary>
    public void CancelAnimations()
    {
        ThrowIfDisposed();
        _hasActiveTransition = false;
        _engine.CancelAnimations();
    }

    /// <summary>Smoothly resets map bearing to north (<c>0°</c>) and flattens perspective pitch to <c>0°</c>.</summary>
    public void ResetNorth(int durationMs = 350)
    {
        ThrowIfDisposed();
        MapCameraState cur = _renderedCamera;
        EaseTo(cur.Center, zoom: cur.Zoom, pitch: 0.0, bearing: 0.0, durationMs: durationMs);
    }

    /// <summary>
    /// Smoothly toggles between flat top-down view (<c>0°</c> pitch) and tilted 3D perspective
    /// (<paramref name="perspectivePitch"/>, default <c>45°</c>).
    /// </summary>
    public void TogglePitch(double perspectivePitch = 45.0, int durationMs = 350)
    {
        ThrowIfDisposed();
        MapCameraState cur = _renderedCamera;
        double nextPitch = cur.Pitch >= 1.0 ? 0.0 : MapCameraState.ClampPitch(perspectivePitch);
        EaseTo(cur.Center, zoom: cur.Zoom, pitch: nextPitch, bearing: cur.Bearing, durationMs: durationMs);
    }

    /// <summary>Smoothly adjusts zoom by <paramref name="deltaZoom"/> levels around the current center.</summary>
    public void ZoomBy(double deltaZoom, int durationMs = 250)
    {
        ThrowIfDisposed();
        if (!double.IsFinite(deltaZoom))
        {
            return;
        }

        MapCameraState cur = _renderedCamera;
        EaseTo(cur.Center, zoom: MapCameraState.ClampZoom(cur.Zoom + deltaZoom), pitch: cur.Pitch, bearing: cur.Bearing, durationMs: durationMs);
    }

    /// <summary>Trims rebuildable MapLibre renderer caches and returns freed native memory to the OS.</summary>
    public void ReduceMemoryUse()
    {
        ThrowIfDisposed();
        _engine.ReduceMemoryUse();
    }

    /// <summary>Loads a MapLibre style from <paramref name="styleUrl"/>.</summary>
    public void SetStyleUrl(string styleUrl)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(styleUrl);
        if (_hasExplicitStyle && string.Equals(_appliedStyleUrl, styleUrl, StringComparison.Ordinal) && _appliedStyleJson is null)
        {
            return;
        }

        _appliedStyleUrl = styleUrl;
        _appliedStyleJson = null;
        _hasExplicitStyle = true;
        _engine.SetStyleUrl(styleUrl);
    }

    /// <summary>Loads an inline MapLibre style JSON document.</summary>
    public void SetStyleJson(string styleJson)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(styleJson);
        if (_hasExplicitStyle && string.Equals(_appliedStyleJson, styleJson, StringComparison.Ordinal) && _appliedStyleUrl is null)
        {
            return;
        }

        _appliedStyleJson = styleJson;
        _appliedStyleUrl = null;
        _hasExplicitStyle = true;
        _engine.SetStyleJson(styleJson);
    }

    /// <summary>
    /// Adds or updates a named GeoJSON source. Buffers automatically if called before
    /// <see cref="IsStyleLoaded"/> completes, and faults cleanly if style loading fails.
    /// </summary>
    public Task SetGeoJsonSourceAsync(string sourceId, string geoJson, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        ArgumentNullException.ThrowIfNull(geoJson);

        if (!_engine.IsStyleLoaded)
        {
            return EnqueuePendingStyleOp(PendingStyleOpKind.SetGeoJsonSource, sourceId, geoJson: geoJson);
        }

        return _engine.SetGeoJsonSourceAsync(sourceId, geoJson, ct);
    }

    /// <summary>Adds a named vector tile source (buffers until <see cref="IsStyleLoaded"/> when needed).</summary>
    public Task AddVectorSourceAsync(MapVectorSourceSpec spec, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.Id);

        if (!_engine.IsStyleLoaded)
        {
            return EnqueuePendingStyleOp(PendingStyleOpKind.AddVectorSource, spec.Id, vectorSpec: spec);
        }

        return _engine.AddVectorSourceAsync(spec, ct);
    }

    /// <summary>Adds a style layer (buffers until <see cref="IsStyleLoaded"/> when needed).</summary>
    public Task AddLayerAsync(MapLayerSpec spec, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.Id);

        if (!_engine.IsStyleLoaded)
        {
            return EnqueuePendingStyleOp(PendingStyleOpKind.AddLayer, spec.Id, layerSpec: spec);
        }

        return _engine.AddLayerAsync(spec, ct);
    }

    /// <summary>Removes a style layer by identifier.</summary>
    public Task RemoveLayerAsync(string layerId, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(layerId);

        if (!_engine.IsStyleLoaded)
        {
            return EnqueuePendingStyleOp(PendingStyleOpKind.RemoveLayer, layerId);
        }

        return _engine.RemoveLayerAsync(layerId, ct);
    }

    /// <summary>Removes a style source by identifier.</summary>
    public Task RemoveSourceAsync(string sourceId, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);

        if (!_engine.IsStyleLoaded)
        {
            return EnqueuePendingStyleOp(PendingStyleOpKind.RemoveSource, sourceId);
        }

        return _engine.RemoveSourceAsync(sourceId, ct);
    }

    /// <summary>Queries rendered vector features at viewport-local logical coordinates (<paramref name="screenX"/>, <paramref name="screenY"/>).</summary>
    public Task<IReadOnlyList<MapRenderedFeature>> QueryRenderedFeaturesAsync(
        float screenX,
        float screenY,
        IReadOnlyList<string>? layerIds = null,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();
        return _engine.QueryRenderedFeaturesAsync(screenX, screenY, layerIds, ct);
    }

    /// <summary>Queries rendered vector features intersecting a viewport-local logical box.</summary>
    public Task<IReadOnlyList<MapRenderedFeature>> QueryRenderedFeaturesInBoxAsync(
        float minX,
        float minY,
        float maxX,
        float maxY,
        IReadOnlyList<string>? layerIds = null,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();
        return _engine.QueryRenderedFeaturesInBoxAsync(minX, minY, maxX, maxY, layerIds, ct);
    }

    /// <summary>Creates a frame-matched <see cref="MapViewportSnapshot"/> for cascading to <see cref="MapMarker"/> overlays.</summary>
    public MapViewportSnapshot CreateSnapshot(float width, float height, float dpiScale) =>
        MapViewportSnapshot.ForProjector(
            _engine.CurrentProjector,
            _renderedCamera.Center.Latitude,
            _renderedCamera.Center.Longitude,
            _renderedCamera.Zoom,
            width,
            height,
            dpiScale,
            _projectionVersion);

    internal void SyncViewportMetrics(float logicalWidth, float logicalHeight, float dpiScale)
    {
        if (!float.IsFinite(logicalWidth) || !float.IsFinite(logicalHeight) || logicalWidth <= 0f || logicalHeight <= 0f)
        {
            return;
        }

        _viewportWidth = logicalWidth;
        _viewportHeight = logicalHeight;
        _engine.SetViewportSize(logicalWidth, logicalHeight, dpiScale);
    }

    internal void SyncRenderedView(in MapCameraState renderedCamera)
    {
        _renderedCamera = renderedCamera;
        if (!_hasActiveTransition)
        {
            _targetCamera = renderedCamera with { Projection = _desiredProjection };
        }

        unchecked
        {
            _projectionVersion++;
            if (_projectionVersion == 0)
            {
                _projectionVersion = 1;
            }
        }

        NotifyChanged();
    }

    internal void HandleEngineEvent(MapLibreEngineEvent ev)
    {
        switch (ev.Kind)
        {
            case MapLibreEngineEventKind.StyleLoaded:
                _lastError = null;
                if (_desiredProjection != MapProjectionKind.Mercator)
                {
                    _engine.SetProjection(_desiredProjection);
                }

                FlushPendingStyleCommands();
                NotifyChanged();
                ViewStyleLoadedHandler?.Invoke();
                break;

            case MapLibreEngineEventKind.StyleLoadFailed:
                string failMsg = string.IsNullOrWhiteSpace(ev.Message)
                    ? "MapLibre style failed to load."
                    : ev.Message;
                _lastError = failMsg;
                FaultPendingStyleCommands(failMsg);
                NotifyChanged();
                ViewErrorHandler?.Invoke(failMsg);
                break;

            case MapLibreEngineEventKind.MapIdle:
                _hasActiveTransition = false;
                _targetCamera = _renderedCamera with { Projection = _desiredProjection };
                ViewMapIdleHandler?.Invoke();
                break;

            case MapLibreEngineEventKind.Error:
                string errMsg = string.IsNullOrWhiteSpace(ev.Message)
                    ? "MapLibre engine error."
                    : ev.Message;
                _lastError = errMsg;
                NotifyChanged();
                ViewErrorHandler?.Invoke(errMsg);
                break;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        FaultPendingStyleCommands("MapLibreController was disposed before style finished loading.");
        _bridge.ClearExternalBackingBeforeDispose();
        _engine.Dispose();
    }

    private Task EnqueuePendingStyleOp(
        PendingStyleOpKind kind,
        string id,
        string? geoJson = null,
        MapVectorSourceSpec vectorSpec = default,
        MapLayerSpec layerSpec = default)
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingStyleCommands.Add(new PendingStyleCommand(kind, id, tcs, geoJson, vectorSpec, layerSpec));
        return tcs.Task;
    }

    private void FlushPendingStyleCommands()
    {
        if (_pendingStyleCommands.Count == 0)
        {
            return;
        }

        // Snapshot and clear before dispatching so re-entrant callers enqueue cleanly.
        PendingStyleCommand[] batch = _pendingStyleCommands.ToArray();
        _pendingStyleCommands.Clear();

        for (int i = 0; i < batch.Length; i++)
        {
            PendingStyleCommand cmd = batch[i];
            Task opTask;
            try
            {
                opTask = cmd.Kind switch
                {
                    PendingStyleOpKind.SetGeoJsonSource => _engine.SetGeoJsonSourceAsync(cmd.Id, cmd.GeoJson ?? "{}"),
                    PendingStyleOpKind.AddVectorSource => _engine.AddVectorSourceAsync(cmd.VectorSpec),
                    PendingStyleOpKind.AddLayer => _engine.AddLayerAsync(cmd.LayerSpec),
                    PendingStyleOpKind.RemoveLayer => _engine.RemoveLayerAsync(cmd.Id),
                    PendingStyleOpKind.RemoveSource => _engine.RemoveSourceAsync(cmd.Id),
                    _ => Task.CompletedTask,
                };
            }
            catch (Exception ex)
            {
                _ = cmd.Completion.TrySetException(ex);
                continue;
            }

            if (opTask.IsCompletedSuccessfully)
            {
                _ = cmd.Completion.TrySetResult();
            }
            else
            {
                _ = ForwardCompletionAsync(opTask, cmd.Completion);
            }
        }
    }

    private static async Task ForwardCompletionAsync(Task source, TaskCompletionSource target)
    {
        try
        {
            await source.ConfigureAwait(false);
            _ = target.TrySetResult();
        }
        catch (OperationCanceledException)
        {
            _ = target.TrySetCanceled();
        }
        catch (Exception ex)
        {
            _ = target.TrySetException(ex);
        }
    }

    private void FaultPendingStyleCommands(string message)
    {
        if (_pendingStyleCommands.Count == 0)
        {
            return;
        }

        var ex = new InvalidOperationException(message);
        for (int i = 0; i < _pendingStyleCommands.Count; i++)
        {
            _ = _pendingStyleCommands[i].Completion.TrySetException(ex);
        }

        _pendingStyleCommands.Clear();
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    private static IMapLibreEngine CreateDefaultEngine(MapLibreOptions options)
    {
        if (Native.MapLibreNativeLoader.IsAvailable)
        {
            return new Native.NativeMapLibreEngine(options);
        }

        return new UnavailableMapLibreEngine(Native.MapLibreNativeLoader.UnavailableReason);
    }

    internal sealed class UnavailableMapLibreEngine : IMapLibreEngine, IMapProjector
    {
        private readonly string _reason;
        private Action<MapLibreEngineEvent>? _onEvent;
        private bool _emittedError;
        private MapCameraState _camera = MapCameraState.Default;

        public UnavailableMapLibreEngine(string reason) => _reason = reason;

        public bool IsStyleLoaded => false;
        public bool HasPendingWork => !_emittedError;
        public bool IsIdle => _emittedError;
        public MapCameraState RenderedCamera => _camera;
        public IMapProjector CurrentProjector => this;

        public void AttachHost(IGpuViewportInvalidationHost? host, Action<MapLibreEngineEvent>? onEvent)
        {
            _onEvent = onEvent;
            if (!_emittedError)
            {
                host?.RequestWake();
            }
        }

        public void SetViewportSize(float logicalWidth, float logicalHeight, float dpiScale)
        {
        }

        public void PollRetirements(IGpuViewportInvalidationHost? host)
        {
        }

        public void DrainEventsOnUiThread()
        {
            if (!_emittedError)
            {
                _emittedError = true;
                _onEvent?.Invoke(new MapLibreEngineEvent(MapLibreEngineEventKind.StyleLoadFailed, _reason));
            }
        }

        public MapLibreFrameAcquireOutcome AcquireAndStashFrameOnUiThread() => MapLibreFrameAcquireOutcome.None;
        public void DemandFrameOnUiThread() { }
        public bool TryPresentStashedFrame(ref GpuViewportRenderContext context) => false;
        public void NotifySurfacePurged() { }
        public void ReduceMemoryUse() { }
        public void ClearExternalBacking(IGpuViewportInvalidationHost? host, GpuViewportHandle handle) { }
        public void SetStyleUrl(string styleUrl) { }
        public void SetStyleJson(string styleJson) { }
        public void SetProjection(MapProjectionKind projection) => _camera = _camera with { Projection = projection };
        public void JumpTo(in MapCameraState camera) => _camera = camera.Normalized();
        public void EaseTo(in MapCameraState camera, int durationMs) => _camera = camera.Normalized();
        public void FlyTo(in MapCameraState camera, int durationMs) => _camera = camera.Normalized();
        public void FitBounds(GeoBounds bounds, float paddingPt, double? maxZoom, double bearing, double pitch, int durationMs) { }
        public void ApplyCameraDelta(in MapLibreCameraDelta delta) { }
        public void CancelAnimations() { }
        public Task SetGeoJsonSourceAsync(string sourceId, string geoJson, CancellationToken ct = default) => Task.FromException(new DllNotFoundException(_reason));
        public Task AddVectorSourceAsync(MapVectorSourceSpec spec, CancellationToken ct = default) => Task.FromException(new DllNotFoundException(_reason));
        public Task AddLayerAsync(MapLayerSpec spec, CancellationToken ct = default) => Task.FromException(new DllNotFoundException(_reason));
        public Task RemoveLayerAsync(string layerId, CancellationToken ct = default) => Task.FromException(new DllNotFoundException(_reason));
        public Task RemoveSourceAsync(string sourceId, CancellationToken ct = default) => Task.FromException(new DllNotFoundException(_reason));
        public Task<IReadOnlyList<MapRenderedFeature>> QueryRenderedFeaturesAsync(float screenX, float screenY, IReadOnlyList<string>? layerIds = null, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<MapRenderedFeature>>(Array.Empty<MapRenderedFeature>());
        public Task<IReadOnlyList<MapRenderedFeature>> QueryRenderedFeaturesInBoxAsync(float minX, float minY, float maxX, float maxY, IReadOnlyList<string>? layerIds = null, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<MapRenderedFeature>>(Array.Empty<MapRenderedFeature>());
        public bool TryProject(double latitude, double longitude, out float localX, out float localY) { localX = float.NaN; localY = float.NaN; return false; }
        public GeoPoint Unproject(float localX, float localY) => _camera.Center;
        public double MetersPerPixelAt(double latitude) => WebMercatorProjection.MetersPerLogicalPixel(latitude, _camera.Zoom, tileSize: 512);
        public void Dispose() { }
    }
}
