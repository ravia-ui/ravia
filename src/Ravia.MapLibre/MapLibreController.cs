using Ravia.Maps;

namespace Ravia.MapLibre;

/// <summary>
/// Observable camera, style, source, layer, feature-state, and feature-query controller for
/// <see cref="MapLibreView"/>. Buffers pre-style mutations until <see cref="IsStyleLoaded"/>
/// becomes <c>true</c> and faults/clears pending mutations cleanly if style loading fails or is
/// superseded.
/// </summary>
public sealed partial class MapLibreController : RaviaObservable, IDisposable
{
    private enum PendingStyleOpKind : byte
    {
        SetGeoJsonSource = 0,
        AddVectorSource = 1,
        AddLayer = 2,
        RemoveLayer = 3,
        RemoveSource = 4,
        SetLayerProperty = 5,
        MoveLayer = 6,
        SetFeatureState = 7,
        RemoveFeatureState = 8,
        AddGeoJsonSource = 9,
        SetGeoJsonSourceWithOptions = 10,
        SetGeoJsonSourceUrl = 11,
        SetGeoJsonSourceSynchronousTiling = 12,
        AddImage = 13,
        RemoveImage = 14,
        AddImageSource = 15,
        AddImageSourceFromUrl = 16,
        UpdateImageSourceImage = 17,
        SetImageSourceUrl = 18,
        SetImageSourceCoordinates = 19,
        AddRasterDemSource = 20,
        SetTerrain = 21,
        SetSky = 22,
        SetLight = 23,
    }

    private readonly struct PendingStyleCommand
    {
        public readonly PendingStyleOpKind Kind;
        public readonly string Id;
        public readonly string? TextArg1;
        public readonly string? TextArg2;
        public readonly MapVectorSourceSpec VectorSpec;
        public readonly MapLayerSpec LayerSpec;
        public readonly MapFeatureTarget FeatureTarget;
        public readonly object? Payload;
        public readonly TaskCompletionSource Completion;
        public readonly CancellationTokenRegistration CancellationRegistration;
        public readonly CancellationToken Token;

        public PendingStyleCommand(
            PendingStyleOpKind kind,
            string id,
            TaskCompletionSource completion,
            CancellationTokenRegistration cancellationRegistration,
            CancellationToken token,
            string? textArg1 = null,
            string? textArg2 = null,
            MapVectorSourceSpec vectorSpec = default,
            MapLayerSpec layerSpec = default,
            MapFeatureTarget featureTarget = default,
            object? payload = null)
        {
            Kind = kind;
            Id = id;
            Completion = completion;
            CancellationRegistration = cancellationRegistration;
            Token = token;
            TextArg1 = textArg1;
            TextArg2 = textArg2;
            VectorSpec = vectorSpec;
            LayerSpec = layerSpec;
            FeatureTarget = featureTarget;
            Payload = payload;
        }
    }

    private readonly IMapLibreEngine _engine;
    private readonly MapLibreViewportBridge _bridge;
    private List<PendingStyleCommand>? _pendingStyleCommands;

    private MapCameraState _targetCamera;
    private MapCameraState _renderedCamera;
    private MapEdgeInsets _targetPadding;
    private MapEdgeInsets _renderedPadding;
    private MapProjectionKind _desiredProjection;
    private MapCameraBoundsOptions _activeBounds;
    private bool _hasActiveTransition;
    private uint _projectionVersion = 1;
    private float _viewportWidth;
    private float _viewportHeight;
    private float _viewportDpiScale = 1f;
    private bool _hasInitialViewportMetrics;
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
        MapLibreTier2Validation.ValidateOptions(Options);
        _desiredProjection = projection;
        _targetCamera = new MapCameraState(
            center ?? GeoPoint.Zero,
            zoom,
            pitch,
            bearing,
            projection).Normalized();
        _renderedCamera = _targetCamera;
        _cameraLifecycle.InitializeBaseline(in _renderedCamera);
        _flushPendingResizeCallback = new RaviaCallback(this, static owner => ((MapLibreController)owner).FlushPendingResize());

        _engine = engineFactory is not null
            ? engineFactory(Options) ?? throw new InvalidOperationException("MapLibre engine factory returned null.")
            : CreateDefaultEngine(Options);
        _bridge = new MapLibreViewportBridge(this, _engine);
        _engine.AttachHost(null, HandleEngineEvent);
        _engine.AttachOfflineEventHandlers(HandleOfflineRegionStatusChanged, HandleOfflineRegionError);

        _engine.JumpTo(in _targetCamera);
    }

    /// <summary>
    /// Creates a <see cref="MapLibreController"/> backed by <see cref="UnavailableMapLibreEngine"/>
    /// without loading <c>maplibre-native-c</c> or initializing Metal/OpenGL (<c>M14</c> <c>D7b</c>).
    /// </summary>
    public static MapLibreController CreateUnavailable(
        string reason,
        GeoPoint? center = null,
        double zoom = 2.0,
        double pitch = 0.0,
        double bearing = 0.0,
        MapProjectionKind projection = MapProjectionKind.Mercator,
        MapLibreOptions? options = null)
    {
        string effectiveReason = string.IsNullOrWhiteSpace(reason)
            ? "GPU 3D/vector map rendering requires hardware GPU acceleration."
            : reason;
        return new MapLibreController(
            center: center,
            zoom: zoom,
            pitch: pitch,
            bearing: bearing,
            projection: projection,
            options: options,
            engineFactory: _ => new UnavailableMapLibreEngine(effectiveReason));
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

    /// <summary>Most recently merged camera bounds constraints set via <see cref="SetBounds"/>.</summary>
    public MapCameraBoundsOptions ActiveBounds => _activeBounds;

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

    /// <summary>Immediately moves the camera with zero animation and optional camera edge padding.</summary>
    public void JumpTo(
        GeoPoint center,
        double? zoom = null,
        double? pitch = null,
        double? bearing = null,
        MapProjectionKind? projection = null,
        MapEdgeInsets? padding = null)
    {
        ThrowIfDisposed();
        if (padding is MapEdgeInsets p)
        {
            p.ValidateOrThrow(nameof(padding));
            _targetPadding = p;
        }

        if (projection.HasValue)
        {
            _desiredProjection = projection.Value;
        }

        _hasActiveTransition = false;
        _targetCamera = MockMapLibreEngine.ClampCameraToBounds(
            new MapCameraState(
                center,
                zoom ?? _targetCamera.Zoom,
                pitch ?? _targetCamera.Pitch,
                bearing ?? _targetCamera.Bearing,
                _desiredProjection).Normalized(),
            in _activeBounds);
        _cameraLifecycle.NoteProgrammaticUpdate(this, in _renderedCamera, animated: false);
        _engine.JumpTo(in _targetCamera, padding);
    }

    /// <summary>Smoothly eases the camera to the target state over <paramref name="durationMs"/> milliseconds with optional camera edge padding.</summary>
    public void EaseTo(
        GeoPoint center,
        double? zoom = null,
        double? pitch = null,
        double? bearing = null,
        int durationMs = 450,
        MapEdgeInsets? padding = null)
    {
        ThrowIfDisposed();
        if (padding is MapEdgeInsets p)
        {
            p.ValidateOrThrow(nameof(padding));
            _targetPadding = p;
        }

        int clampedMs = Math.Max(0, durationMs);
        _hasActiveTransition = clampedMs > 0;
        _targetCamera = MockMapLibreEngine.ClampCameraToBounds(
            new MapCameraState(
                center,
                zoom ?? _targetCamera.Zoom,
                pitch ?? _targetCamera.Pitch,
                bearing ?? _targetCamera.Bearing,
                _desiredProjection).Normalized(),
            in _activeBounds);
        _cameraLifecycle.NoteProgrammaticUpdate(this, in _renderedCamera, animated: clampedMs > 0);
        _engine.EaseTo(in _targetCamera, clampedMs, padding);
    }

    /// <summary>Flies the camera along a smooth parabolic zoom/pan curve over <paramref name="durationMs"/> milliseconds with optional camera edge padding.</summary>
    public void FlyTo(
        GeoPoint center,
        double? zoom = null,
        double? pitch = null,
        double? bearing = null,
        int durationMs = 900,
        MapEdgeInsets? padding = null)
    {
        ThrowIfDisposed();
        if (padding is MapEdgeInsets p)
        {
            p.ValidateOrThrow(nameof(padding));
            _targetPadding = p;
        }

        int clampedMs = Math.Max(0, durationMs);
        _hasActiveTransition = clampedMs > 0;
        _targetCamera = MockMapLibreEngine.ClampCameraToBounds(
            new MapCameraState(
                center,
                zoom ?? _targetCamera.Zoom,
                pitch ?? _targetCamera.Pitch,
                bearing ?? _targetCamera.Bearing,
                _desiredProjection).Normalized(),
            in _activeBounds);
        _cameraLifecycle.NoteProgrammaticUpdate(this, in _renderedCamera, animated: clampedMs > 0);
        _engine.FlyTo(in _targetCamera, clampedMs, padding);
    }

    /// <summary>
    /// Fits geographic <paramref name="bounds"/> inside the currently padded map viewport using uniform
    /// <paramref name="paddingPt"/> margin (preserving active <see cref="Padding"/>), with optional bearing, pitch, and animation duration.
    /// </summary>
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

        int clampedMs = Math.Max(0, durationMs);
        _hasActiveTransition = clampedMs > 0;
        _cameraLifecycle.NoteProgrammaticUpdate(this, in _renderedCamera, animated: clampedMs > 0);
        _engine.FitBounds(bounds, paddingPt, maxZoom, bearing, pitch, clampedMs);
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
        _targetPadding = _renderedPadding;
        _engine.CancelAnimations();
        _cameraLifecycle.CancelProgrammaticTransition(this);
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

        if (_hasExplicitStyle)
        {
            FaultPendingStyleCommands("Pending MapLibre style operations were superseded by a new style load.");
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

        if (_hasExplicitStyle)
        {
            FaultPendingStyleCommands("Pending MapLibre style operations were superseded by a new style load.");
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
            ValidateAndTrackPendingGeoJsonOptions(sourceId, options: null, hasExplicitOptions: false);
            return EnqueuePendingStyleOp(PendingStyleOpKind.SetGeoJsonSource, sourceId, ct, textArg1: geoJson);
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
            return EnqueuePendingStyleOp(PendingStyleOpKind.AddVectorSource, spec.Id, ct, vectorSpec: spec);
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
            return EnqueuePendingStyleOp(PendingStyleOpKind.AddLayer, spec.Id, ct, layerSpec: spec);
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
            return EnqueuePendingStyleOp(PendingStyleOpKind.RemoveLayer, layerId, ct);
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
            RemovePendingGeoJsonTracking(sourceId);
            return EnqueuePendingStyleOp(PendingStyleOpKind.RemoveSource, sourceId, ct);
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

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _viewSink = null;
        FaultPendingStyleCommands("MapLibreController was disposed before style finished loading.");
        _bridge.ClearExternalBackingBeforeDispose();
        _engine.Dispose();
    }

    private Task EnqueuePendingStyleOp(
        PendingStyleOpKind kind,
        string id,
        CancellationToken ct,
        string? textArg1 = null,
        string? textArg2 = null,
        MapVectorSourceSpec vectorSpec = default,
        MapLayerSpec layerSpec = default,
        MapFeatureTarget featureTarget = default,
        object? payload = null)
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenRegistration ctr = default;
        if (ct.CanBeCanceled)
        {
            if (payload is IDisposable disp)
            {
                ctr = ct.Register(
                    static (state, token) =>
                    {
                        var cancelState = (PendingCancelState)state!;
                        cancelState.DisposablePayload?.Dispose();
                        _ = cancelState.Completion.TrySetCanceled(token);
                    },
                    new PendingCancelState(tcs, disp));
            }
            else
            {
                ctr = ct.Register(static (state, token) => ((TaskCompletionSource)state!).TrySetCanceled(token), tcs);
            }
        }

        _pendingStyleCommands ??= new List<PendingStyleCommand>(8);
        _pendingStyleCommands.Add(new PendingStyleCommand(
            kind,
            id,
            tcs,
            ctr,
            ct,
            textArg1,
            textArg2,
            vectorSpec,
            layerSpec,
            featureTarget,
            payload));
        return tcs.Task;
    }

    private void FlushPendingStyleCommands()
    {
        ClearPendingGeoJsonTracking();
        if (_pendingStyleCommands is null || _pendingStyleCommands.Count == 0)
        {
            return;
        }

        PendingStyleCommand[] batch = _pendingStyleCommands.ToArray();
        _pendingStyleCommands.Clear();

        for (int i = 0; i < batch.Length; i++)
        {
            PendingStyleCommand cmd = batch[i];
            cmd.CancellationRegistration.Dispose();
            if (cmd.Completion.Task.IsCanceled || cmd.Token.IsCancellationRequested)
            {
                DisposePendingPayload(cmd.Payload);
                _ = cmd.Completion.TrySetCanceled(cmd.Token);
                continue;
            }

            Task opTask;
            try
            {
                opTask = cmd.Kind switch
                {
                    PendingStyleOpKind.SetGeoJsonSource => _engine.SetGeoJsonSourceAsync(cmd.Id, cmd.TextArg1 ?? "{}", cmd.Token),
                    PendingStyleOpKind.AddVectorSource => _engine.AddVectorSourceAsync(cmd.VectorSpec, cmd.Token),
                    PendingStyleOpKind.AddLayer => _engine.AddLayerAsync(cmd.LayerSpec, cmd.Token),
                    PendingStyleOpKind.RemoveLayer => _engine.RemoveLayerAsync(cmd.Id, cmd.Token),
                    PendingStyleOpKind.RemoveSource => _engine.RemoveSourceAsync(cmd.Id, cmd.Token),
                    PendingStyleOpKind.SetLayerProperty => _engine.SetLayerPropertyAsync(cmd.Id, cmd.TextArg1 ?? string.Empty, cmd.TextArg2, cmd.Token),
                    PendingStyleOpKind.MoveLayer => _engine.MoveLayerAsync(cmd.Id, cmd.TextArg1, cmd.Token),
                    PendingStyleOpKind.SetFeatureState => _engine.SetFeatureStateAsync(cmd.FeatureTarget, cmd.TextArg1 ?? "{}", cmd.Token),
                    PendingStyleOpKind.RemoveFeatureState => _engine.RemoveFeatureStateAsync(cmd.FeatureTarget, cmd.TextArg1, cmd.Token),
                    >= PendingStyleOpKind.AddRasterDemSource => DispatchTier3PendingStyleOp(in cmd),
                    _ => DispatchTier2PendingStyleOp(in cmd),
                };
            }
            catch (OperationCanceledException)
            {
                _ = cmd.Completion.TrySetCanceled(cmd.Token);
                continue;
            }
            catch (Exception ex)
            {
                _ = cmd.Completion.TrySetException(ex);
                continue;
            }
            finally
            {
                DisposePendingPayload(cmd.Payload);
            }

            if (opTask.IsCompletedSuccessfully)
            {
                _ = cmd.Completion.TrySetResult();
            }
            else
            {
                _ = ForwardCompletionAsync(opTask, cmd.Completion, cmd.Token);
            }
        }
    }

    private static async Task ForwardCompletionAsync(Task source, TaskCompletionSource target, CancellationToken fallbackToken)
    {
        try
        {
            await source.ConfigureAwait(false);
            _ = target.TrySetResult();
        }
        catch (OperationCanceledException oce)
        {
            CancellationToken token = oce.CancellationToken.CanBeCanceled
                ? oce.CancellationToken
                : (fallbackToken.IsCancellationRequested ? fallbackToken : CancellationToken.None);
            _ = target.TrySetCanceled(token);
        }
        catch (Exception ex)
        {
            _ = target.TrySetException(ex);
        }
    }

    private void FaultPendingStyleCommands(string message)
    {
        ClearPendingGeoJsonTracking();
        if (_pendingStyleCommands is null || _pendingStyleCommands.Count == 0)
        {
            return;
        }

        var ex = new InvalidOperationException(message);
        for (int i = 0; i < _pendingStyleCommands.Count; i++)
        {
            _pendingStyleCommands[i].CancellationRegistration.Dispose();
            DisposePendingPayload(_pendingStyleCommands[i].Payload);
            _ = _pendingStyleCommands[i].Completion.TrySetException(ex);
        }

        _pendingStyleCommands.Clear();
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    internal static Func<MapLibreOptions, IMapLibreEngine>? PlatformDefaultEngineFactory;

    private static IMapLibreEngine CreateDefaultEngine(MapLibreOptions options)
    {
        if (PlatformDefaultEngineFactory is { } platformFactory)
        {
            return platformFactory(options) ?? throw new InvalidOperationException("MapLibre platform default engine factory returned null.");
        }

        if (Native.MapLibreNativeLoader.IsAvailable)
        {
            return new Native.NativeMapLibreEngine(options);
        }

        return new UnavailableMapLibreEngine(Native.MapLibreNativeLoader.UnavailableReason);
    }
}
