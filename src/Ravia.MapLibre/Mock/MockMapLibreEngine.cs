using System.Runtime.InteropServices;
using Ravia.Maps;

namespace Ravia.MapLibre;

/// <summary>
/// Deterministic, zero-native-dependency <see cref="IMapLibreEngine"/> for <c>Ravia.Testing</c>,
/// <c>RaviaOffscreenRenderer</c> PNG export, and offline previews. Renders procedural premultiplied
/// RGBA8 Mercator/Globe frames into a reusable unmanaged <see cref="NativeMemory"/> slab (0 B LOH,
/// 0 B steady-state GC) with true spherical hemisphere occlusion for <see cref="MapProjectionKind.Globe"/>.
/// </summary>
public sealed unsafe partial class MockMapLibreEngine : IMapLibreEngine, IMapProjector
{
    private const int EventRingCapacity = 16;

    private readonly MapLibreEngineEvent[] _eventRing = new MapLibreEngineEvent[EventRingCapacity];
    private int _eventHead;
    private int _eventCount;

    private readonly Dictionary<string, string> _geoJsonSources = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MapVectorSourceSpec> _vectorSources = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MapLayerSpec> _layers = new(StringComparer.Ordinal);
    private readonly List<MapRenderedFeature> _mockFeatures = new(8);

    private IGpuViewportInvalidationHost? _host;
    private Action<MapLibreEngineEvent>? _onEvent;

    private MapCameraState _targetCamera = MapCameraState.Default;
    private MapCameraState _renderedCamera = MapCameraState.Default;
    private float _logicalWidth;
    private float _logicalHeight;
    private float _dpiScale = 1f;
    private float _renderedLogicalWidth;
    private float _renderedLogicalHeight;
    private float _renderedDpiScale;

    private byte* _pixelSlab;
    private nuint _pixelSlabBytes;
    private uint _stashedWidth;
    private uint _stashedHeight;
    private bool _hasStashedFrame;
    private bool _needsDemand;
    private bool _hasCompletedFrame;
    private bool _completedViewChanged;
    private bool _pendingIdleEvent;
    private bool _pendingLoadedEvent;
    private bool _pendingCameraDidChange;
    private bool _pendingCameraDidChangeAnimated;
    private bool _isStyleLoaded;
    private bool _isIdle = true;
    private bool _disposed;
    private uint _tileRevision;

    /// <summary>Creates a deterministic <see cref="MockMapLibreEngine"/>.</summary>
    public MockMapLibreEngine(bool autoLoadStyle = true)
    {
        AutoLoadStyle = autoLoadStyle;
    }

    /// <summary>When <c>true</c> (default), setting a style URL/JSON completes style load automatically on the next tick.</summary>
    public bool AutoLoadStyle { get; set; }

    /// <summary>Number of frames demanded via <see cref="DemandFrameOnUiThread"/>.</summary>
    public int DemandedFrameCount { get; private set; }

    /// <summary>Number of frames presented into a GPU viewport via <see cref="TryPresentStashedFrame"/>.</summary>
    public int PresentedFrameCount { get; private set; }

    /// <summary>Number of procedural RGBA8 pixel renders executed.</summary>
    public int ProceduralRenderCount { get; private set; }

    /// <summary>Number of <see cref="PollRetirements"/> calls observed.</summary>
    public int PollRetirementCount { get; private set; }

    /// <summary>Most recently requested style URL.</summary>
    public string? ActiveStyleUrl { get; private set; }

    /// <summary>Most recently requested inline style JSON.</summary>
    public string? ActiveStyleJson { get; private set; }

    /// <summary>Currently registered GeoJSON sources keyed by source ID.</summary>
    public IReadOnlyDictionary<string, string> GeoJsonSources => _geoJsonSources;

    /// <summary>Currently registered vector sources keyed by source ID.</summary>
    public IReadOnlyDictionary<string, MapVectorSourceSpec> VectorSources => _vectorSources;

    /// <summary>Currently registered style layers keyed by layer ID.</summary>
    public IReadOnlyDictionary<string, MapLayerSpec> Layers => _layers;

    /// <inheritdoc />
    public bool IsStyleLoaded => _isStyleLoaded;

    /// <summary>Total number of <see cref="ReduceMemoryUse"/> calls recorded.</summary>
    public int ReduceMemoryUseCount { get; private set; }

    /// <inheritdoc />
    public bool HasPendingWork =>
        !_disposed && (_needsDemand || _hasCompletedFrame || _eventCount > 0 || _pendingIdleEvent || _pendingLoadedEvent || _pendingCameraDidChange);

    /// <inheritdoc />
    public bool IsIdle => _isIdle;

    /// <inheritdoc />
    public MapCameraState RenderedCamera => _renderedCamera;

    /// <inheritdoc />
    public IMapProjector CurrentProjector => this;

    /// <summary>Registers a deterministic feature returned by <see cref="QueryRenderedFeaturesAsync"/>.</summary>
    public void AddMockFeature(MapRenderedFeature feature) => _mockFeatures.Add(feature);

    /// <summary>Clears all registered mock query features.</summary>
    public void ClearMockFeatures() => _mockFeatures.Clear();

    /// <summary>
    /// Simulates a stationary background tile/glyph completion with unchanged camera view so tests
    /// can assert zero-relayout <c>CachedViewportRedraw</c> (<c>0</c> <c>.ravia</c> <c>Render()</c> calls).
    /// </summary>
    public void SimulateStationaryTileUpdate()
    {
        if (_disposed)
        {
            return;
        }

        unchecked
        {
            _tileRevision++;
        }

        _isIdle = false;
        _hasCompletedFrame = true;
        _completedViewChanged = false;
        _pendingIdleEvent = true;
        _host?.RequestWake();
    }

    /// <summary>Simulates a style-loading failure event on the next UI tick.</summary>
    public void SimulateStyleLoadFailure(string message)
    {
        if (_disposed)
        {
            return;
        }

        _isStyleLoaded = false;
        _pendingLoadedEvent = false;
        EnqueueEvent(new MapLibreEngineEvent(MapLibreEngineEventKind.StyleLoadFailed, message));
        _host?.RequestWake();
    }

    /// <summary>Completes a pending style load manually when <see cref="AutoLoadStyle"/> is <c>false</c>.</summary>
    public void CompleteStyleLoad()
    {
        if (_disposed)
        {
            return;
        }

        _isStyleLoaded = true;
        _pendingLoadedEvent = true;
        EnqueueEvent(new MapLibreEngineEvent(MapLibreEngineEventKind.StyleLoaded));
        ScheduleDemand();
    }

    /// <inheritdoc />
    public void AttachHost(IGpuViewportInvalidationHost? host, Action<MapLibreEngineEvent>? onEvent)
    {
        _host = host;
        _onEvent = onEvent;
        if (host is not null && HasPendingWork)
        {
            host.RequestWake();
        }
    }

    /// <inheritdoc />
    public void SetViewportSize(float logicalWidth, float logicalHeight, float dpiScale)
    {
        if (!float.IsFinite(logicalWidth) || !float.IsFinite(logicalHeight) || logicalWidth <= 0f || logicalHeight <= 0f)
        {
            return;
        }

        float safeDpi = float.IsFinite(dpiScale) && dpiScale > 0f ? dpiScale : 1f;
        bool changed = MathF.Abs(_logicalWidth - logicalWidth) > 0.01f ||
            MathF.Abs(_logicalHeight - logicalHeight) > 0.01f ||
            MathF.Abs(_dpiScale - safeDpi) > 0.001f;
        _logicalWidth = logicalWidth;
        _logicalHeight = logicalHeight;
        _dpiScale = safeDpi;
        if (changed)
        {
            ScheduleDemand();
        }
    }

    /// <inheritdoc />
    public void PollRetirements(IGpuViewportInvalidationHost? host)
    {
        PollRetirementCount++;
        host?.PollExternalRetirements();
    }

    /// <inheritdoc />
    public void DrainEventsOnUiThread()
    {
        Action<MapLibreEngineEvent>? sink = _onEvent;
        while (_eventCount > 0)
        {
            MapLibreEngineEvent ev = _eventRing[_eventHead];
            _eventRing[_eventHead] = default;
            _eventHead = (_eventHead + 1) % EventRingCapacity;
            _eventCount--;
            sink?.Invoke(ev);
        }

        if (_pendingCameraDidChange && !_needsDemand && !_hasCompletedFrame)
        {
            bool wasAnimated = _pendingCameraDidChangeAnimated;
            _pendingCameraDidChange = false;
            _pendingCameraDidChangeAnimated = false;
            sink?.Invoke(new MapLibreEngineEvent(MapLibreEngineEventKind.CameraDidChange, null, wasAnimated));
        }

        if (_pendingLoadedEvent && _isStyleLoaded && !_needsDemand && !_hasCompletedFrame)
        {
            _pendingLoadedEvent = false;
            sink?.Invoke(new MapLibreEngineEvent(MapLibreEngineEventKind.MapLoaded));
        }

        if (_pendingIdleEvent && !_needsDemand && !_hasCompletedFrame)
        {
            _pendingIdleEvent = false;
            _isIdle = true;
            sink?.Invoke(new MapLibreEngineEvent(MapLibreEngineEventKind.MapIdle));
        }
    }

    /// <inheritdoc />
    public MapLibreFrameAcquireOutcome AcquireAndStashFrameOnUiThread()
    {
        if (_disposed || !_hasCompletedFrame)
        {
            return MapLibreFrameAcquireOutcome.None;
        }

        _hasCompletedFrame = false;
        bool extentChanged =
            MathF.Abs(_renderedLogicalWidth - _logicalWidth) > 0.01f ||
            MathF.Abs(_renderedLogicalHeight - _logicalHeight) > 0.01f ||
            MathF.Abs(_renderedDpiScale - _dpiScale) > 0.001f;
        bool viewChanged = _completedViewChanged || extentChanged || _renderedCamera.DiffersFrom(in _targetCamera);
        _completedViewChanged = false;
        _renderedCamera = _targetCamera;
        _renderedLogicalWidth = _logicalWidth;
        _renderedLogicalHeight = _logicalHeight;
        _renderedDpiScale = _dpiScale;

        uint physW = Math.Max(1u, (uint)MathF.Round(Math.Max(1f, _logicalWidth) * _dpiScale));
        uint physH = Math.Max(1u, (uint)MathF.Round(Math.Max(1f, _logicalHeight) * _dpiScale));
        RenderProceduralRgba8(physW, physH);
        _stashedWidth = physW;
        _stashedHeight = physH;
        _hasStashedFrame = true;

        return viewChanged
            ? MapLibreFrameAcquireOutcome.ViewChanged
            : MapLibreFrameAcquireOutcome.ViewUnchanged;
    }

    /// <inheritdoc />
    public void DemandFrameOnUiThread()
    {
        if (_disposed || !_needsDemand)
        {
            return;
        }

        _needsDemand = false;
        DemandedFrameCount++;
        _completedViewChanged = _renderedCamera.DiffersFrom(in _targetCamera);
        _hasCompletedFrame = true;
        _pendingIdleEvent = true;
        _host?.RequestWake();
    }

    /// <inheritdoc />
    public bool TryPresentStashedFrame(ref GpuViewportRenderContext context)
    {
        if (_disposed)
        {
            return false;
        }

        if (context.PhysicalWidth == 0 || context.PhysicalHeight == 0)
        {
            return false;
        }

        // Synchronous on-demand render fallback for RaviaOffscreenRenderer (single-call PNG export
        // without a prior Tick(dt) cycle).
        if (!_hasStashedFrame || _stashedWidth != context.PhysicalWidth || _stashedHeight != context.PhysicalHeight)
        {
            _renderedCamera = _targetCamera;
            RenderProceduralRgba8(context.PhysicalWidth, context.PhysicalHeight);
            _stashedWidth = context.PhysicalWidth;
            _stashedHeight = context.PhysicalHeight;
            _hasStashedFrame = true;
        }

        nuint byteCount = (nuint)_stashedWidth * _stashedHeight * 4u;
        if (_pixelSlab is null || byteCount == 0 || byteCount > int.MaxValue)
        {
            return false;
        }

        var span = new ReadOnlySpan<byte>(_pixelSlab, (int)byteCount);
        bool uploaded = context.TryUploadRgba8(
            span,
            _stashedWidth,
            _stashedHeight,
            strideBytes: _stashedWidth * 4u,
            flags: GpuViewportFlags.PremultipliedAlpha | GpuViewportFlags.PixelCentered);
        if (uploaded)
        {
            PresentedFrameCount++;
        }

        return uploaded;
    }

    /// <inheritdoc />
    public void NotifySurfacePurged()
    {
        _hasStashedFrame = false;
        ScheduleDemand();
    }

    /// <inheritdoc />
    public void ReduceMemoryUse()
    {
        ReduceMemoryUseCount++;
    }

    /// <inheritdoc />
    public void ClearExternalBacking(IGpuViewportInvalidationHost? host, GpuViewportHandle handle)
    {
        _hasStashedFrame = false;
        if (handle.IsValid)
        {
            host?.ClearExternalBacking(handle);
        }
    }

    /// <inheritdoc />
    public void SetStyleUrl(string styleUrl)
    {
        ActiveStyleUrl = styleUrl;
        ActiveStyleJson = null;
        ResetMockStyleState();
        _isStyleLoaded = false;
        _pendingLoadedEvent = false;

        if (AutoLoadStyle)
        {
            _isStyleLoaded = true;
            _pendingLoadedEvent = true;
            EnqueueEvent(new MapLibreEngineEvent(MapLibreEngineEventKind.StyleLoaded));
        }

        ScheduleDemand();
    }

    /// <inheritdoc />
    public void SetStyleJson(string styleJson)
    {
        ActiveStyleJson = styleJson;
        ActiveStyleUrl = null;
        ResetMockStyleState();
        _isStyleLoaded = false;
        _pendingLoadedEvent = false;

        if (AutoLoadStyle)
        {
            _isStyleLoaded = true;
            _pendingLoadedEvent = true;
            EnqueueEvent(new MapLibreEngineEvent(MapLibreEngineEventKind.StyleLoaded));
        }

        ScheduleDemand();
    }

    /// <inheritdoc />
    public void SetProjection(MapProjectionKind projection)
    {
        if (_targetCamera.Projection == projection)
        {
            return;
        }

        _targetCamera = _targetCamera with { Projection = projection };
        ScheduleDemand();
    }

    /// <inheritdoc />
    public void JumpTo(in MapCameraState camera)
    {
        _targetCamera = ClampToActiveBounds(camera.Normalized());
        ScheduleDemand();
    }

    /// <inheritdoc />
    public void EaseTo(in MapCameraState camera, int durationMs)
    {
        bool animated = durationMs > 0;
        _targetCamera = ClampToActiveBounds(camera.Normalized());
        if (animated)
        {
            EnqueueEvent(new MapLibreEngineEvent(MapLibreEngineEventKind.CameraWillChange, null, IsAnimated: true));
            _pendingCameraDidChange = true;
            _pendingCameraDidChangeAnimated = true;
        }

        ScheduleDemand();
    }

    /// <inheritdoc />
    public void FlyTo(in MapCameraState camera, int durationMs)
    {
        bool animated = durationMs > 0;
        _targetCamera = ClampToActiveBounds(camera.Normalized());
        if (animated)
        {
            EnqueueEvent(new MapLibreEngineEvent(MapLibreEngineEventKind.CameraWillChange, null, IsAnimated: true));
            _pendingCameraDidChange = true;
            _pendingCameraDidChangeAnimated = true;
        }

        ScheduleDemand();
    }

    /// <inheritdoc />
    public void FitBounds(GeoBounds bounds, float paddingPt, double? maxZoom, double bearing, double pitch, int durationMs)
    {
        bool animated = durationMs > 0;
        float w = _logicalWidth > 0f ? _logicalWidth : 800f;
        float h = _logicalHeight > 0f ? _logicalHeight : 600f;
        double effectiveMinZoom = _activeBounds.MinZoom ?? MapCameraState.MinZoom;
        double effectiveMaxZoom = _activeBounds.MaxZoom ?? MapCameraState.MaxZoom;
        double clampedMax = maxZoom.HasValue ? Math.Min(MapCameraState.ClampZoom(maxZoom.Value), effectiveMaxZoom) : effectiveMaxZoom;
        WebMercatorProjection.FitBounds(
            bounds,
            w,
            h,
            paddingPt,
            effectiveMinZoom,
            clampedMax,
            out GeoPoint center,
            out double zoom,
            tileSize: 512);
        _targetCamera = ClampToActiveBounds(new MapCameraState(
            center,
            zoom,
            MapCameraState.ClampPitch(pitch),
            MapCameraState.NormalizeBearing(bearing),
            _targetCamera.Projection).Normalized());
        if (animated)
        {
            EnqueueEvent(new MapLibreEngineEvent(MapLibreEngineEventKind.CameraWillChange, null, IsAnimated: true));
            _pendingCameraDidChange = true;
            _pendingCameraDidChangeAnimated = true;
        }

        ScheduleDemand();
    }

    /// <inheritdoc />
    public void ApplyCameraDelta(in MapLibreCameraDelta delta)
    {
        MapCameraState cur = _targetCamera;
        double nextZoom = MapCameraState.ClampZoom(cur.Zoom + delta.ZoomDelta);
        double nextBearing = MapCameraState.NormalizeBearing(cur.Bearing + delta.BearingDelta);
        double nextPitch = MapCameraState.ClampPitch(cur.Pitch + delta.PitchDelta);
        GeoPoint nextCenter = cur.Center;

        if (Math.Abs(delta.PanX) > 1e-6 || Math.Abs(delta.PanY) > 1e-6)
        {
            // Rotate screen drag into world axes based on current bearing.
            double rad = cur.Bearing * (Math.PI / 180.0);
            double cos = Math.Cos(rad);
            double sin = Math.Sin(rad);
            double pitchScale = Math.Max(0.35, Math.Cos(cur.Pitch * (Math.PI / 180.0)));
            double worldDx = (delta.PanX * cos) - (delta.PanY * sin);
            double worldDy = ((delta.PanX * sin) + (delta.PanY * cos)) / pitchScale;

            WebMercatorProjection.ProjectWorld(cur.Center.Latitude, cur.Center.Longitude, cur.Zoom, out double cx, out double cy, tileSize: 512);
            nextCenter = WebMercatorProjection.UnprojectWorld(cx - worldDx, cy - worldDy, cur.Zoom, tileSize: 512);
        }

        if (delta.HasAnchor && Math.Abs(delta.ZoomDelta) > 1e-6 && _logicalWidth > 0f && _logicalHeight > 0f)
        {
            double dx = delta.AnchorX - (_logicalWidth * 0.5);
            double dy = delta.AnchorY - (_logicalHeight * 0.5);
            double scale = Math.Pow(2.0, nextZoom - cur.Zoom);
            double shiftX = dx * (1.0 - (1.0 / scale));
            double shiftY = dy * (1.0 - (1.0 / scale));
            WebMercatorProjection.ProjectWorld(nextCenter.Latitude, nextCenter.Longitude, nextZoom, out double cx, out double cy, tileSize: 512);
            nextCenter = WebMercatorProjection.UnprojectWorld(cx + shiftX, cy + shiftY, nextZoom, tileSize: 512);
        }

        _targetCamera = ClampToActiveBounds(new MapCameraState(nextCenter, nextZoom, nextPitch, nextBearing, cur.Projection).Normalized());
        ScheduleDemand();
    }

    /// <inheritdoc />
    public void CancelAnimations()
    {
        _targetCamera = _renderedCamera;
        _pendingCameraDidChange = false;
        _pendingCameraDidChangeAnimated = false;
        DropQueuedEvents(MapLibreEngineEventKind.CameraWillChange);
    }

    private void DropQueuedEvents(MapLibreEngineEventKind kind)
    {
        int remaining = _eventCount;
        if (remaining == 0)
        {
            return;
        }

        int read = _eventHead;
        int write = _eventHead;
        int kept = 0;
        for (int i = 0; i < remaining; i++)
        {
            MapLibreEngineEvent ev = _eventRing[read];
            _eventRing[read] = default;
            read = (read + 1) % EventRingCapacity;
            if (ev.Kind != kind)
            {
                _eventRing[write] = ev;
                write = (write + 1) % EventRingCapacity;
                kept++;
            }
        }

        _eventCount = kept;
    }

    /// <inheritdoc />
    public Task SetGeoJsonSourceAsync(string sourceId, string geoJson, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        ArgumentNullException.ThrowIfNull(geoJson);
        _geoJsonSources[sourceId] = geoJson;
        ScheduleDemand();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task AddVectorSourceAsync(MapVectorSourceSpec spec, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.Id);
        _vectorSources[spec.Id] = spec;
        ScheduleDemand();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task AddLayerAsync(MapLayerSpec spec, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.Id);
        AddLayerMetadata(in spec);
        ScheduleDemand();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task RemoveLayerAsync(string layerId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RemoveLayerMetadata(layerId);
        ScheduleDemand();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task RemoveSourceAsync(string sourceId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _ = _geoJsonSources.Remove(sourceId);
        _ = _vectorSources.Remove(sourceId);
        ClearFeatureStateForSource(sourceId);
        ScheduleDemand();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<MapRenderedFeature>> QueryRenderedFeaturesAsync(
        float screenX,
        float screenY,
        IReadOnlyList<string>? layerIds = null,
        CancellationToken ct = default)
    {
        _ = screenX;
        _ = screenY;
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(FilterMockFeatures(layerIds));
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<MapRenderedFeature>> QueryRenderedFeaturesInBoxAsync(
        float minX,
        float minY,
        float maxX,
        float maxY,
        IReadOnlyList<string>? layerIds = null,
        CancellationToken ct = default)
    {
        _ = minX;
        _ = minY;
        _ = maxX;
        _ = maxY;
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(FilterMockFeatures(layerIds));
    }

    /// <inheritdoc />
    public bool TryProject(double latitude, double longitude, out float localX, out float localY)
    {
        if (!double.IsFinite(latitude) || !double.IsFinite(longitude) || _logicalWidth <= 0f || _logicalHeight <= 0f)
        {
            localX = float.NaN;
            localY = float.NaN;
            return false;
        }

        MapCameraState cam = _renderedCamera;
        if (cam.Projection == MapProjectionKind.Globe)
        {
            return TryProjectGlobe(cam, latitude, longitude, out localX, out localY);
        }

        WebMercatorProjection.ProjectToViewport(
            latitude,
            longitude,
            cam.Center.Latitude,
            cam.Center.Longitude,
            cam.Zoom,
            _logicalWidth,
            _logicalHeight,
            tileSize: 512,
            out float rawX,
            out float rawY);

        double dx = rawX - (_logicalWidth * 0.5);
        double dy = rawY - (_logicalHeight * 0.5);
        double rad = -cam.Bearing * (Math.PI / 180.0);
        double cos = Math.Cos(rad);
        double sin = Math.Sin(rad);
        double pitchScale = Math.Max(0.35, Math.Cos(cam.Pitch * (Math.PI / 180.0)));
        double rx = (dx * cos) - (dy * sin);
        double ry = ((dx * sin) + (dy * cos)) * pitchScale;

        localX = (float)((_logicalWidth * 0.5) + rx);
        localY = (float)((_logicalHeight * 0.5) + ry);
        return float.IsFinite(localX) && float.IsFinite(localY);
    }

    /// <inheritdoc />
    public GeoPoint Unproject(float localX, float localY)
    {
        if (_logicalWidth <= 0f || _logicalHeight <= 0f)
        {
            return _renderedCamera.Center;
        }

        MapCameraState cam = _renderedCamera;
        if (cam.Projection == MapProjectionKind.Globe)
        {
            return UnprojectGlobe(cam, localX, localY);
        }

        double rx = localX - (_logicalWidth * 0.5);
        double ry = localY - (_logicalHeight * 0.5);
        double pitchScale = Math.Max(0.35, Math.Cos(cam.Pitch * (Math.PI / 180.0)));
        double unpitchedY = ry / pitchScale;
        double rad = cam.Bearing * (Math.PI / 180.0);
        double cos = Math.Cos(rad);
        double sin = Math.Sin(rad);
        double dx = (rx * cos) - (unpitchedY * sin);
        double dy = (rx * sin) + (unpitchedY * cos);

        return WebMercatorProjection.UnprojectFromViewport(
            (float)((_logicalWidth * 0.5) + dx),
            (float)((_logicalHeight * 0.5) + dy),
            cam.Center.Latitude,
            cam.Center.Longitude,
            cam.Zoom,
            _logicalWidth,
            _logicalHeight,
            tileSize: 512);
    }

    /// <inheritdoc />
    public double MetersPerPixelAt(double latitude) =>
        WebMercatorProjection.MetersPerLogicalPixel(latitude, _renderedCamera.Zoom, tileSize: 512);

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _hasStashedFrame = false;
        _host = null;
        _onEvent = null;
        if (_pixelSlab is not null)
        {
            NativeMemory.Free(_pixelSlab);
            _pixelSlab = null;
            _pixelSlabBytes = 0;
        }
    }

    private bool TryProjectGlobe(in MapCameraState cam, double latDeg, double lonDeg, out float localX, out float localY)
    {
        const double Deg2Rad = Math.PI / 180.0;
        double lat0 = cam.Center.Latitude * Deg2Rad;
        double lon0 = cam.Center.Longitude * Deg2Rad;
        double lat = Math.Clamp(latDeg, -90.0, 90.0) * Deg2Rad;
        double lon = lonDeg * Deg2Rad;
        double dLon = lon - lon0;

        double sinLat0 = Math.Sin(lat0);
        double cosLat0 = Math.Cos(lat0);
        double sinLat = Math.Sin(lat);
        double cosLat = Math.Cos(lat);
        double cosDLon = Math.Cos(dLon);

        // Front-hemisphere visibility check (dot product on unit sphere).
        double cosC = (sinLat0 * sinLat) + (cosLat0 * cosLat * cosDLon);
        if (cosC < 0.0)
        {
            localX = float.NaN;
            localY = float.NaN;
            return false;
        }

        double ex = cosLat * Math.Sin(dLon);
        double ey = (cosLat0 * sinLat) - (sinLat0 * cosLat * cosDLon);
        double bearRad = cam.Bearing * Deg2Rad;
        double cosB = Math.Cos(bearRad);
        double sinB = Math.Sin(bearRad);
        double rx = (ex * cosB) + (ey * sinB);
        double ry = (-ex * sinB) + (ey * cosB);

        double radius = GlobeRadiusPx(cam.Zoom);
        localX = (float)((_logicalWidth * 0.5) + (rx * radius));
        localY = (float)((_logicalHeight * 0.5) - (ry * radius));
        return float.IsFinite(localX) && float.IsFinite(localY);
    }

    private GeoPoint UnprojectGlobe(in MapCameraState cam, float localX, float localY)
    {
        const double Deg2Rad = Math.PI / 180.0;
        double radius = GlobeRadiusPx(cam.Zoom);
        double rx = (localX - (_logicalWidth * 0.5)) / radius;
        double ry = ((_logicalHeight * 0.5) - localY) / radius;
        double bearRad = -cam.Bearing * Deg2Rad;
        double cosB = Math.Cos(bearRad);
        double sinB = Math.Sin(bearRad);
        double x = (rx * cosB) + (ry * sinB);
        double y = (-rx * sinB) + (ry * cosB);

        double rho = Math.Sqrt((x * x) + (y * y));
        if (rho < 1e-9)
        {
            return cam.Center;
        }

        if (rho > 1.0)
        {
            x /= rho;
            y /= rho;
            rho = 1.0;
        }

        double c = Math.Asin(rho);
        double sinC = Math.Sin(c);
        double cosC = Math.Cos(c);
        double lat0 = cam.Center.Latitude * Deg2Rad;
        double lon0 = cam.Center.Longitude * Deg2Rad;
        double sinLat0 = Math.Sin(lat0);
        double cosLat0 = Math.Cos(lat0);

        double lat = Math.Asin(Math.Clamp((cosC * sinLat0) + ((y * sinC * cosLat0) / rho), -1.0, 1.0));
        double lon = lon0 + Math.Atan2(x * sinC, (rho * cosLat0 * cosC) - (y * sinLat0 * sinC));
        return new GeoPoint(lat / Deg2Rad, WebMercatorProjection.NormalizeLongitude(lon / Deg2Rad));
    }

    private double GlobeRadiusPx(double zoom) =>
        Math.Min(_logicalWidth, _logicalHeight) * 0.42 * Math.Pow(2.0, Math.Clamp(zoom - 1.5, -1.0, 14.0));

    private void ScheduleDemand()
    {
        if (_disposed)
        {
            return;
        }

        _isIdle = false;
        _needsDemand = true;
        _host?.RequestWake();
    }

    private void EnqueueEvent(MapLibreEngineEvent ev)
    {
        if (_eventCount >= EventRingCapacity)
        {
            _eventHead = (_eventHead + 1) % EventRingCapacity;
            _eventCount--;
        }

        int tail = (_eventHead + _eventCount) % EventRingCapacity;
        _eventRing[tail] = ev;
        _eventCount++;
    }

    private IReadOnlyList<MapRenderedFeature> FilterMockFeatures(IReadOnlyList<string>? layerIds)
    {
        if (_mockFeatures.Count == 0)
        {
            return Array.Empty<MapRenderedFeature>();
        }

        if (layerIds is null || layerIds.Count == 0)
        {
            return _mockFeatures.ToArray();
        }

        var result = new List<MapRenderedFeature>(_mockFeatures.Count);
        for (int i = 0; i < _mockFeatures.Count; i++)
        {
            MapRenderedFeature f = _mockFeatures[i];
            for (int j = 0; j < layerIds.Count; j++)
            {
                if (string.Equals(f.LayerId, layerIds[j], StringComparison.Ordinal))
                {
                    result.Add(f);
                    break;
                }
            }
        }

        return result;
    }

    private void RenderProceduralRgba8(uint width, uint height)
    {
        nuint needed = (nuint)width * height * 4u;
        if (_pixelSlab is null || _pixelSlabBytes < needed)
        {
            if (_pixelSlab is not null)
            {
                NativeMemory.Free(_pixelSlab);
            }

            _pixelSlab = (byte*)NativeMemory.Alloc(needed);
            _pixelSlabBytes = needed;
        }

        ProceduralRenderCount++;
        bool globe = _renderedCamera.Projection == MapProjectionKind.Globe;
        int w = (int)width;
        int h = (int)height;
        double cx = w * 0.5;
        double cy = h * 0.5;
        double globeR = Math.Min(w, h) * 0.42;
        double globeR2 = globeR * globeR;
        int shiftX = (int)Math.Round(_renderedCamera.Center.Longitude * 4.0) + (int)(_tileRevision * 7u);
        int shiftY = (int)Math.Round(_renderedCamera.Center.Latitude * 4.0);
        int hasCustomLayers = _layers.Count > 0 ? 1 : 0;

        byte* dst = _pixelSlab;
        for (int y = 0; y < h; y++)
        {
            int rowOffset = y * w * 4;
            for (int x = 0; x < w; x++)
            {
                int idx = rowOffset + (x * 4);
                byte r;
                byte g;
                byte b;

                if (globe)
                {
                    double dx = x - cx;
                    double dy = y - cy;
                    double d2 = (dx * dx) + (dy * dy);
                    if (d2 > globeR2)
                    {
                        // Deep space background outside globe limb.
                        r = 14;
                        g = 22;
                        b = 38;
                    }
                    else
                    {
                        double limb = 1.0 - (Math.Sqrt(d2) / Math.Max(1.0, globeR));
                        bool grid = ((x + shiftX) & 31) == 0 || ((y + shiftY) & 31) == 0;
                        bool land = (((x + shiftX) / 24 + (y + shiftY) / 24) & 1) == 0;
                        if (grid)
                        {
                            r = 120;
                            g = 178;
                            b = 220;
                        }
                        else if (land)
                        {
                            r = (byte)Math.Clamp((int)(186 + (limb * 42)), 0, 255);
                            g = (byte)Math.Clamp((int)(206 + (limb * 32)), 0, 255);
                            b = (byte)Math.Clamp((int)(168 + (limb * 24)), 0, 255);
                        }
                        else
                        {
                            r = (byte)Math.Clamp((int)(52 + (limb * 36)), 0, 255);
                            g = (byte)Math.Clamp((int)(122 + (limb * 48)), 0, 255);
                            b = (byte)Math.Clamp((int)(192 + (limb * 40)), 0, 255);
                        }
                    }
                }
                else
                {
                    bool grid = ((x + shiftX) & 31) == 0 || ((y + shiftY) & 31) == 0;
                    bool water = ((x + shiftX + y + shiftY) & 63) < 18;
                    if (grid)
                    {
                        r = 212;
                        g = 218;
                        b = 226;
                    }
                    else if (water)
                    {
                        r = 164;
                        g = 208;
                        b = 236;
                    }
                    else
                    {
                        r = 236;
                        g = (byte)(234 - (hasCustomLayers * 8));
                        b = 224;
                    }
                }

                dst[idx] = r;
                dst[idx + 1] = g;
                dst[idx + 2] = b;
                dst[idx + 3] = 255;
            }
        }
    }
}
