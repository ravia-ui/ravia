using System.Text;
using System.Text.Json;
using Ravia.Maps;

namespace Ravia.MapLibre.Web;

/// <summary>
/// Browser <c>maplibre-gl</c> implementation of <see cref="IMapLibreEngine"/> matching <c>M5c.3</c>
/// camera, bounds, GeoJSON/clustering, style/layer/filter, feature-state, sprite, image-source,
/// transform, 3D environment, and lifecycle event parity with <c>0 B</c> steady-state GC.
/// </summary>
public sealed partial class BrowserMapLibreEngine : IMapLibreEngine
{
    private static int s_nextMapId;

    private readonly int _mapId;
    private readonly IWebMapLibreInterop _interop;
    private readonly WebMapLibreOptions _webOptions;
    private readonly MapLibreOptions _mapOptions;
    private readonly Queue<MapLibreEngineEvent> _pendingEvents = new(8);
    private readonly double[] _cameraScratch = new double[10];
    private readonly double[] _viewportScratch = new double[3];
    private readonly WebMapProjector _projector = new();

    private IGpuViewportInvalidationHost? _invalidationHost;
    private Action<MapLibreEngineEvent>? _onEvent;
    private Action<BrowserMapLibreEngine>? _onStateActivity;
    private MapCameraState _renderedCamera = MapCameraState.Default;
    private MapEdgeInsets _renderedPadding;
    private MapCameraBoundsOptions _activeBounds;
    private float _viewportWidth = 800f;
    private float _viewportHeight = 450f;
    private float _dpiScale = 1f;
    private string? _pendingStyleUrl;
    private string? _pendingStyleJson;
    private bool _isMounted;
    private bool _isStyleLoaded;
    private bool _isIdle = true;
    private bool _hasCameraFramePending;
    private MapNetworkStatus _networkStatus = MapNetworkStatus.Online;
    private bool _disposed;

    /// <summary>Creates a <see cref="BrowserMapLibreEngine"/> backed by <paramref name="interop"/>.</summary>
    public BrowserMapLibreEngine(
        IWebMapLibreInterop interop,
        WebMapLibreOptions? webOptions = null,
        MapLibreOptions? mapOptions = null)
    {
        ArgumentNullException.ThrowIfNull(interop);
        _interop = interop;
        _webOptions = webOptions ?? WebMapLibreOptions.Default;
        _mapOptions = mapOptions ?? MapLibreOptions.Default;
        _mapId = Interlocked.Increment(ref s_nextMapId);
        _projector.Update(in _renderedCamera, _viewportWidth, _viewportHeight);
        ApplyInitialTransformOptions();
    }

    /// <summary>Unique runtime map handle registered with <see cref="IWebMapLibreInterop"/>.</summary>
    public int MapId => _mapId;

    internal IWebMapLibreInterop Interop => _interop;

    internal bool IsMounted => _isMounted;

    /// <inheritdoc />
    public bool IsStyleLoaded => _isStyleLoaded;

    /// <inheritdoc />
    public bool HasPendingWork => !_disposed && (_pendingEvents.Count > 0 || _hasCameraFramePending);

    /// <inheritdoc />
    public bool IsIdle => _isIdle;

    /// <inheritdoc />
    public MapCameraState RenderedCamera => _renderedCamera;

    /// <inheritdoc />
    public MapEdgeInsets RenderedPadding => _renderedPadding;

    /// <inheritdoc />
    public IMapProjector CurrentProjector => _projector;

    internal void AttachActivitySink(Action<BrowserMapLibreEngine>? sink) => _onStateActivity = sink;

    internal void MountDomContainer(uint componentId, uint surfaceKey)
    {
        ThrowIfDisposed();
        _isMounted = true;
        string optsJson = BuildCreateMapOptionsJson();
        _interop.CreateMap(_mapId, componentId, surfaceKey, optsJson);
        ApplyTransformRulesToInterop();
        if (_dynamicHeaderTransform is not null || _dynamicUrlTransform is not null)
        {
            _interop.SetDynamicTransformCallback(_mapId, InvokeDynamicTransform);
        }
    }

    internal void UnmountDomContainer()
    {
        if (!_isMounted)
        {
            return;
        }

        _isMounted = false;
        _interop.DestroyMap(_mapId);
    }

    internal void HandleJsLifecycleEvent(int kind, string? message)
    {
        if (_disposed)
        {
            return;
        }

        switch (kind)
        {
            case WebMapLibreLifecycleEvents.StyleLoaded:
                _isStyleLoaded = true;
                PullCameraFromInterop(markFramePending: true);
                EnqueueEvent(new MapLibreEngineEvent(MapLibreEngineEventKind.StyleLoaded));
                break;

            case WebMapLibreLifecycleEvents.StyleLoadFailed:
                _isStyleLoaded = false;
                EnqueueEvent(new MapLibreEngineEvent(MapLibreEngineEventKind.StyleLoadFailed, message));
                break;

            case WebMapLibreLifecycleEvents.MapIdle:
                _isIdle = true;
                PullCameraFromInterop(markFramePending: false);
                EnqueueEvent(new MapLibreEngineEvent(MapLibreEngineEventKind.MapIdle));
                break;

            case WebMapLibreLifecycleEvents.Error:
                EnqueueEvent(new MapLibreEngineEvent(MapLibreEngineEventKind.Error, message));
                break;

            case WebMapLibreLifecycleEvents.MapLoaded:
                PullCameraFromInterop(markFramePending: true);
                EnqueueEvent(new MapLibreEngineEvent(MapLibreEngineEventKind.MapLoaded));
                break;

            case WebMapLibreLifecycleEvents.CameraWillChange:
                _isIdle = false;
                EnqueueEvent(new MapLibreEngineEvent(
                    MapLibreEngineEventKind.CameraWillChange,
                    IsAnimated: string.Equals(message, "1", StringComparison.Ordinal)));
                break;

            case WebMapLibreLifecycleEvents.CameraDidChange:
                PullCameraFromInterop(markFramePending: true);
                EnqueueEvent(new MapLibreEngineEvent(MapLibreEngineEventKind.CameraDidChange));
                break;

            case WebMapLibreLifecycleEvents.StyleImageMissing:
                EnqueueEvent(new MapLibreEngineEvent(MapLibreEngineEventKind.StyleImageMissing, message));
                break;

            case WebMapLibreLifecycleEvents.SourceData:
                EnqueueEvent(new MapLibreEngineEvent(MapLibreEngineEventKind.SourceData, message));
                break;
        }

        _onStateActivity?.Invoke(this);
    }

    internal void HandleJsCameraUpdate()
    {
        if (_disposed)
        {
            return;
        }

        PullCameraFromInterop(markFramePending: true);
        _onStateActivity?.Invoke(this);
    }

    internal bool TryReadJsViewportMetrics(out float width, out float height, out float dpr)
    {
        if (!_disposed && _interop.ReadViewportMetrics(_mapId, _viewportScratch))
        {
            width = (float)_viewportScratch[0];
            height = (float)_viewportScratch[1];
            dpr = (float)_viewportScratch[2];
            if (width > 0f && height > 0f)
            {
                return true;
            }
        }

        width = _viewportWidth;
        height = _viewportHeight;
        dpr = _dpiScale;
        return false;
    }

    /// <inheritdoc />
    public void AttachHost(IGpuViewportInvalidationHost? host, Action<MapLibreEngineEvent>? onEvent)
    {
        _invalidationHost = host;
        _onEvent = onEvent;
    }

    /// <inheritdoc />
    public void SetViewportSize(float logicalWidth, float logicalHeight, float dpiScale)
    {
        if (logicalWidth <= 0f || logicalHeight <= 0f)
        {
            return;
        }

        _viewportWidth = logicalWidth;
        _viewportHeight = logicalHeight;
        _dpiScale = dpiScale > 0f ? dpiScale : 1f;
        _projector.Update(in _renderedCamera, _viewportWidth, _viewportHeight);
    }

    /// <inheritdoc />
    public void PollRetirements(IGpuViewportInvalidationHost? host) => _ = host;

    /// <inheritdoc />
    public void DrainEventsOnUiThread()
    {
        while (_pendingEvents.Count > 0)
        {
            MapLibreEngineEvent ev = _pendingEvents.Dequeue();
            _onEvent?.Invoke(ev);
        }
    }

    /// <inheritdoc />
    public MapLibreFrameAcquireOutcome AcquireAndStashFrameOnUiThread()
    {
        if (!_hasCameraFramePending)
        {
            return MapLibreFrameAcquireOutcome.None;
        }

        _hasCameraFramePending = false;
        return MapLibreFrameAcquireOutcome.ViewChanged;
    }

    /// <inheritdoc />
    public void DemandFrameOnUiThread()
    {
    }

    /// <inheritdoc />
    public bool TryPresentStashedFrame(ref GpuViewportRenderContext context)
    {
        _ = context;
        return false;
    }

    /// <inheritdoc />
    public void NotifySurfacePurged()
    {
    }

    /// <inheritdoc />
    public void ReduceMemoryUse()
    {
    }

    /// <inheritdoc />
    public void ClearExternalBacking(IGpuViewportInvalidationHost? host, GpuViewportHandle handle)
    {
        _ = host;
        _ = handle;
    }

    /// <inheritdoc />
    public void SetStyleUrl(string styleUrl)
    {
        ThrowIfDisposed();
        _pendingStyleUrl = styleUrl;
        _pendingStyleJson = null;
        _isStyleLoaded = false;
        if (_isMounted)
        {
            _interop.SetStyleUrl(_mapId, styleUrl);
        }
    }

    /// <inheritdoc />
    public void SetStyleJson(string styleJson)
    {
        ThrowIfDisposed();
        _pendingStyleJson = styleJson;
        _pendingStyleUrl = null;
        _isStyleLoaded = false;
        if (_isMounted)
        {
            _interop.SetStyleJson(_mapId, styleJson);
        }
    }

    /// <inheritdoc />
    public void SetProjection(MapProjectionKind projection)
    {
        ThrowIfDisposed();
        _renderedCamera = _renderedCamera with { Projection = projection };
        _projector.Update(in _renderedCamera, _viewportWidth, _viewportHeight);
        if (_isMounted)
        {
            _interop.SetProjection(_mapId, projection);
        }
    }

    /// <inheritdoc />
    public void JumpTo(in MapCameraState camera, MapEdgeInsets? padding = null)
    {
        ThrowIfDisposed();
        ApplyLocalCameraMove(in camera, padding);
        _interop.MoveCamera(_mapId, mode: 0, in _renderedCamera, durationMs: 0, padding);
    }

    /// <inheritdoc />
    public void EaseTo(in MapCameraState camera, int durationMs, MapEdgeInsets? padding = null)
    {
        ThrowIfDisposed();
        int ms = Math.Max(0, durationMs);
        _isIdle = ms == 0;
        ApplyLocalCameraMove(in camera, padding);
        _interop.MoveCamera(_mapId, mode: 1, in _renderedCamera, ms, padding);
    }

    /// <inheritdoc />
    public void FlyTo(in MapCameraState camera, int durationMs, MapEdgeInsets? padding = null)
    {
        ThrowIfDisposed();
        int ms = Math.Max(0, durationMs);
        _isIdle = ms == 0;
        ApplyLocalCameraMove(in camera, padding);
        _interop.MoveCamera(_mapId, mode: 2, in _renderedCamera, ms, padding);
    }

    /// <inheritdoc />
    public void SetPadding(in MapEdgeInsets padding, int durationMs)
    {
        ThrowIfDisposed();
        _renderedPadding = padding;
        _hasCameraFramePending = true;
        _interop.SetPadding(_mapId, in padding, Math.Max(0, durationMs));
    }

    /// <inheritdoc />
    public void FitBounds(GeoBounds bounds, float paddingPt, double? maxZoom, double bearing, double pitch, int durationMs)
    {
        MapEdgeInsets effective = new(
            _renderedPadding.Top + MathF.Max(0f, paddingPt),
            _renderedPadding.Right + MathF.Max(0f, paddingPt),
            _renderedPadding.Bottom + MathF.Max(0f, paddingPt),
            _renderedPadding.Left + MathF.Max(0f, paddingPt));
        FitBounds(bounds, effective, maxZoom, bearing, pitch, durationMs, margin: null);
    }

    /// <inheritdoc />
    public void FitBounds(GeoBounds bounds, MapEdgeInsets padding, double? maxZoom, double bearing, double pitch, int durationMs, MapEdgeInsets? margin = null)
    {
        ThrowIfDisposed();
        if (!bounds.IsValid)
        {
            return;
        }

        MapEdgeInsets total = margin is MapEdgeInsets m
            ? new MapEdgeInsets(padding.Top + m.Top, padding.Right + m.Right, padding.Bottom + m.Bottom, padding.Left + m.Left)
            : padding;
        _renderedPadding = padding;
        MapCameraState computed = ComputeCameraForBoundsLocal(bounds, total, maxZoom, bearing, pitch);
        ApplyLocalCameraMove(in computed, padding);
        _interop.FitBounds(_mapId, bounds, in total, maxZoom, bearing, pitch, Math.Max(0, durationMs));
    }

    /// <inheritdoc />
    public void ApplyCameraDelta(in MapLibreCameraDelta delta)
    {
        ThrowIfDisposed();
        double nextZoom = MapCameraState.ClampZoom(_renderedCamera.Zoom + delta.ZoomDelta);
        double nextBearing = MapCameraState.NormalizeBearing(_renderedCamera.Bearing + delta.BearingDelta);
        double nextPitch = MapCameraState.ClampPitch(_renderedCamera.Pitch + delta.PitchDelta);
        GeoPoint nextCenter = _renderedCamera.Center;
        if (Math.Abs(delta.PanX) > 1e-6 || Math.Abs(delta.PanY) > 1e-6)
        {
            WebMercatorProjection.ProjectWorld(nextCenter.Latitude, nextCenter.Longitude, nextZoom, out double wx, out double wy, 512);
            nextCenter = WebMercatorProjection.UnprojectWorld(wx - delta.PanX, wy - delta.PanY, nextZoom, 512);
        }

        MapCameraState next = new MapCameraState(nextCenter, nextZoom, nextPitch, nextBearing, _renderedCamera.Projection).Normalized();
        next = MockMapLibreEngine.ClampCameraToBounds(in next, in _activeBounds);
        ApplyLocalCameraMove(in next, padding: null);
        _interop.MoveCamera(_mapId, delta.DurationMs > 0 ? 1 : 0, in _renderedCamera, Math.Max(0, delta.DurationMs), padding: null);
    }

    /// <inheritdoc />
    public void CancelAnimations()
    {
        ThrowIfDisposed();
        _isIdle = true;
        _interop.CancelAnimations(_mapId);
    }

    /// <inheritdoc />
    public void SetBounds(in MapCameraBoundsOptions options)
    {
        ThrowIfDisposed();
        _activeBounds = MockMapLibreEngine.MergeBoundsOptions(in _activeBounds, in options);
        MapCameraState clamped = MockMapLibreEngine.ClampCameraToBounds(in _renderedCamera, in _activeBounds);
        if (clamped.DiffersFrom(in _renderedCamera))
        {
            ApplyLocalCameraMove(in clamped, padding: null);
        }

        _interop.SetBounds(_mapId, SerializeBoundsOptionsJson(in options));
    }

    /// <inheritdoc />
    public Task<GeoBounds> GetBoundsAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        string raw = _interop.GetBoundsJson(_mapId);
        if (!string.IsNullOrEmpty(raw))
        {
            using JsonDocument doc = JsonDocument.Parse(raw);
            if (doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() == 4)
            {
                return Task.FromResult(new GeoBounds(
                    doc.RootElement[0].GetDouble(),
                    doc.RootElement[1].GetDouble(),
                    doc.RootElement[2].GetDouble(),
                    doc.RootElement[3].GetDouble()));
            }
        }

        GeoPoint nw = _projector.Unproject(0f, 0f);
        GeoPoint se = _projector.Unproject(_viewportWidth, _viewportHeight);
        return Task.FromResult(new GeoBounds(
            Math.Min(nw.Latitude, se.Latitude),
            Math.Min(nw.Longitude, se.Longitude),
            Math.Max(nw.Latitude, se.Latitude),
            Math.Max(nw.Longitude, se.Longitude)));
    }

    /// <inheritdoc />
    public Task<MapCameraState> CameraForBoundsAsync(
        GeoBounds bounds,
        float paddingPt = 32f,
        double? maxZoom = null,
        double? bearing = null,
        double? pitch = null,
        CancellationToken ct = default)
    {
        MapEdgeInsets effective = new(
            _renderedPadding.Top + MathF.Max(0f, paddingPt),
            _renderedPadding.Right + MathF.Max(0f, paddingPt),
            _renderedPadding.Bottom + MathF.Max(0f, paddingPt),
            _renderedPadding.Left + MathF.Max(0f, paddingPt));
        return CameraForBoundsAsync(bounds, effective, maxZoom, bearing, pitch, margin: null, ct);
    }

    /// <inheritdoc />
    public Task<MapCameraState> CameraForBoundsAsync(
        GeoBounds bounds,
        MapEdgeInsets padding,
        double? maxZoom = null,
        double? bearing = null,
        double? pitch = null,
        MapEdgeInsets? margin = null,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        if (!bounds.IsValid)
        {
            throw new ArgumentException("Bounds must be finite and valid.", nameof(bounds));
        }

        MapEdgeInsets total = margin is MapEdgeInsets m
            ? new MapEdgeInsets(padding.Top + m.Top, padding.Right + m.Right, padding.Bottom + m.Bottom, padding.Left + m.Left)
            : padding;
        double effBearing = bearing ?? _renderedCamera.Bearing;
        double effPitch = pitch ?? _renderedCamera.Pitch;

        string raw = _interop.CameraForBoundsJson(_mapId, bounds, in total, maxZoom, effBearing, effPitch);
        if (!string.IsNullOrEmpty(raw))
        {
            using JsonDocument doc = JsonDocument.Parse(raw);
            if (doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() == 5)
            {
                var parsed = new MapCameraState(
                    new GeoPoint(doc.RootElement[0].GetDouble(), doc.RootElement[1].GetDouble()),
                    doc.RootElement[2].GetDouble(),
                    doc.RootElement[3].GetDouble(),
                    doc.RootElement[4].GetDouble(),
                    _renderedCamera.Projection).Normalized();
                return Task.FromResult(MockMapLibreEngine.ClampCameraToBounds(in parsed, in _activeBounds));
            }
        }

        return Task.FromResult(ComputeCameraForBoundsLocal(bounds, total, maxZoom, effBearing, effPitch));
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _onStateActivity = null;
        _onEvent = null;
        _invalidationHost = null;
        if (_isMounted)
        {
            _isMounted = false;
            _interop.DestroyMap(_mapId);
        }
    }

    private void ApplyLocalCameraMove(in MapCameraState camera, MapEdgeInsets? padding)
    {
        _renderedCamera = MockMapLibreEngine.ClampCameraToBounds(in camera, in _activeBounds);
        if (padding is MapEdgeInsets p)
        {
            _renderedPadding = p;
        }

        _projector.Update(in _renderedCamera, _viewportWidth, _viewportHeight);
        _hasCameraFramePending = true;
    }

    private void PullCameraFromInterop(bool markFramePending)
    {
        if (_interop.ReadCameraSnapshot(_mapId, _cameraScratch))
        {
            var cam = new MapCameraState(
                new GeoPoint(_cameraScratch[0], _cameraScratch[1]),
                _cameraScratch[2],
                _cameraScratch[3],
                _cameraScratch[4],
                (int)_cameraScratch[5] == 1 ? MapProjectionKind.Globe : MapProjectionKind.Mercator).Normalized();
            var pad = new MapEdgeInsets(_cameraScratch[6], _cameraScratch[7], _cameraScratch[8], _cameraScratch[9]);
            if (cam.DiffersFrom(in _renderedCamera) || pad.DiffersFrom(in _renderedPadding))
            {
                _renderedCamera = cam;
                _renderedPadding = pad;
                _projector.Update(in _renderedCamera, _viewportWidth, _viewportHeight);
                if (markFramePending)
                {
                    _hasCameraFramePending = true;
                }
            }
        }
    }

    private void EnqueueEvent(MapLibreEngineEvent ev)
    {
        _pendingEvents.Enqueue(ev);
        _invalidationHost?.RequestWake();
    }

    private MapCameraState ComputeCameraForBoundsLocal(GeoBounds bounds, MapEdgeInsets totalPadding, double? maxZoom, double bearing, double pitch)
    {
        float effW = MathF.Max(1f, _viewportWidth - (float)(totalPadding.Left + totalPadding.Right));
        float effH = MathF.Max(1f, _viewportHeight - (float)(totalPadding.Top + totalPadding.Bottom));
        double minZ = _activeBounds.MinZoom ?? MapCameraState.MinZoom;
        double maxZ = Math.Min(_activeBounds.MaxZoom ?? MapCameraState.MaxZoom, maxZoom ?? MapCameraState.MaxZoom);
        WebMercatorProjection.FitBounds(bounds, effW, effH, 0f, minZ, maxZ, out GeoPoint center, out double zoom, tileSize: 512);
        var state = new MapCameraState(center, zoom, pitch, bearing, _renderedCamera.Projection).Normalized();
        return MockMapLibreEngine.ClampCameraToBounds(in state, in _activeBounds);
    }

    private string BuildCreateMapOptionsJson()
    {
        using var ms = new MemoryStream(256);
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            if (!string.IsNullOrEmpty(_webOptions.MapLibreModuleUrl)) w.WriteString("moduleUrl", _webOptions.MapLibreModuleUrl);
            if (!string.IsNullOrEmpty(_webOptions.MapLibreCssUrl)) w.WriteString("cssUrl", _webOptions.MapLibreCssUrl);
            w.WriteBoolean("allowCdnFallback", _webOptions.AllowDefaultCdnFallback);
            w.WriteBoolean("showAttributionControl", _webOptions.ShowAttributionControl);
            w.WriteBoolean("preserveDrawingBuffer", _webOptions.PreserveDrawingBuffer);
            w.WriteNumber("lat", _renderedCamera.Center.Latitude);
            w.WriteNumber("lon", _renderedCamera.Center.Longitude);
            w.WriteNumber("zoom", _renderedCamera.Zoom);
            w.WriteNumber("pitch", _renderedCamera.Pitch);
            w.WriteNumber("bearing", _renderedCamera.Bearing);
            w.WriteNumber("projection", (int)_renderedCamera.Projection);
            if (!string.IsNullOrEmpty(_pendingStyleUrl)) w.WriteString("styleUrl", _pendingStyleUrl);
            if (!string.IsNullOrEmpty(_pendingStyleJson)) w.WriteString("styleJson", _pendingStyleJson);
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
    }

    private static string SerializeBoundsOptionsJson(in MapCameraBoundsOptions options)
    {
        using var ms = new MemoryStream(160);
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            if (options.ClearMaxBounds)
            {
                w.WriteBoolean("clearMaxBounds", true);
            }
            else if (options.MaxBounds is GeoBounds b)
            {
                w.WriteStartArray("maxBounds");
                w.WriteNumberValue(b.MinLatitude);
                w.WriteNumberValue(b.MinLongitude);
                w.WriteNumberValue(b.MaxLatitude);
                w.WriteNumberValue(b.MaxLongitude);
                w.WriteEndArray();
            }

            if (options.MinZoom is double minZ) w.WriteNumber("minZoom", minZ);
            if (options.MaxZoom is double maxZ) w.WriteNumber("maxZoom", maxZ);
            if (options.MinPitch is double minP) w.WriteNumber("minPitch", minP);
            if (options.MaxPitch is double maxP) w.WriteNumber("maxPitch", maxP);
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    private sealed class WebMapProjector : IMapProjector
    {
        private double _lat;
        private double _lon;
        private double _zoom = 2.0;
        private float _width = 800f;
        private float _height = 450f;

        public void Update(in MapCameraState camera, float width, float height)
        {
            _lat = camera.Center.Latitude;
            _lon = camera.Center.Longitude;
            _zoom = camera.Zoom;
            _width = width > 0f ? width : 800f;
            _height = height > 0f ? height : 450f;
        }

        public bool TryProject(double latitude, double longitude, out float localX, out float localY)
        {
            if (!double.IsFinite(latitude) || !double.IsFinite(longitude))
            {
                localX = 0f;
                localY = 0f;
                return false;
            }

            WebMercatorProjection.ProjectToViewport(latitude, longitude, _lat, _lon, _zoom, _width, _height, 512, out localX, out localY);
            return float.IsFinite(localX) && float.IsFinite(localY);
        }

        public GeoPoint Unproject(float localX, float localY) =>
            WebMercatorProjection.UnprojectFromViewport(localX, localY, _lat, _lon, _zoom, _width, _height, tileSize: 512);

        public double MetersPerPixelAt(double latitude)
        {
            double latRad = WebMercatorProjection.ClampLatitude(latitude) * (Math.PI / 180.0);
            double world = WebMercatorProjection.WorldSize(_zoom, 512);
            return world > 0.0 ? (WebMercatorProjection.EarthCircumferenceMeters * Math.Cos(latRad)) / world : 0.0;
        }
    }
}
