using Ravia.Maps;

namespace Ravia.MapLibre;

/// <summary>
/// Fallback <see cref="IMapLibreEngine"/> used when <c>maplibre-native-c</c> is unavailable on the
/// current machine (e.g., offline environments before running <c>tools/fetch-maplibre-native.sh</c>).
/// Surfaces a single <see cref="MapLibreEngineEventKind.StyleLoadFailed"/> diagnostic on the UI thread.
/// </summary>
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
    public void SetBounds(in MapCameraBoundsOptions options) { }
    public Task<GeoBounds> GetBoundsAsync(CancellationToken ct = default) => UnavailableTask<GeoBounds>(ct);
    public Task<MapCameraState> CameraForBoundsAsync(GeoBounds bounds, float paddingPt = 32f, double? maxZoom = null, double? bearing = null, double? pitch = null, CancellationToken ct = default) => UnavailableTask<MapCameraState>(ct);
    public Task SetGeoJsonSourceAsync(string sourceId, string geoJson, CancellationToken ct = default) => UnavailableTask(ct);
    public Task AddVectorSourceAsync(MapVectorSourceSpec spec, CancellationToken ct = default) => UnavailableTask(ct);
    public Task AddLayerAsync(MapLayerSpec spec, CancellationToken ct = default) => UnavailableTask(ct);
    public Task RemoveLayerAsync(string layerId, CancellationToken ct = default) => UnavailableTask(ct);
    public Task RemoveSourceAsync(string sourceId, CancellationToken ct = default) => UnavailableTask(ct);
    public Task SetLayerPropertyAsync(string layerId, string propertyName, string? valueJson, CancellationToken ct = default) => UnavailableTask(ct);
    public Task<string?> GetLayerPropertyAsync(string layerId, string propertyName, CancellationToken ct = default) => UnavailableTask<string?>(ct);
    public Task MoveLayerAsync(string layerId, string? beforeLayerId = null, CancellationToken ct = default) => UnavailableTask(ct);
    public Task<IReadOnlyList<MapStyleLayerInfo>> ListLayersAsync(CancellationToken ct = default) => ResultOrCanceled<IReadOnlyList<MapStyleLayerInfo>>(Array.Empty<MapStyleLayerInfo>(), ct);
    public Task<IReadOnlyList<MapStyleSourceInfo>> ListSourcesAsync(CancellationToken ct = default) => ResultOrCanceled<IReadOnlyList<MapStyleSourceInfo>>(Array.Empty<MapStyleSourceInfo>(), ct);
    public Task SetFeatureStateAsync(MapFeatureTarget target, string stateJson, CancellationToken ct = default) => UnavailableTask(ct);
    public Task<string> GetFeatureStateAsync(MapFeatureTarget target, CancellationToken ct = default) => ResultOrCanceled("{}", ct);
    public Task RemoveFeatureStateAsync(MapFeatureTarget target, string? stateKey = null, CancellationToken ct = default) => UnavailableTask(ct);
    public Task<IReadOnlyList<MapRenderedFeature>> QueryRenderedFeaturesAsync(float screenX, float screenY, IReadOnlyList<string>? layerIds = null, CancellationToken ct = default) => ResultOrCanceled<IReadOnlyList<MapRenderedFeature>>(Array.Empty<MapRenderedFeature>(), ct);
    public Task<IReadOnlyList<MapRenderedFeature>> QueryRenderedFeaturesInBoxAsync(float minX, float minY, float maxX, float maxY, IReadOnlyList<string>? layerIds = null, CancellationToken ct = default) => ResultOrCanceled<IReadOnlyList<MapRenderedFeature>>(Array.Empty<MapRenderedFeature>(), ct);
    public bool TryProject(double latitude, double longitude, out float localX, out float localY) { localX = float.NaN; localY = float.NaN; return false; }
    public GeoPoint Unproject(float localX, float localY) => _camera.Center;
    public double MetersPerPixelAt(double latitude) => WebMercatorProjection.MetersPerLogicalPixel(latitude, _camera.Zoom, tileSize: 512);
    public void Dispose() { }

    private Task UnavailableTask(CancellationToken ct) =>
        ct.IsCancellationRequested ? Task.FromCanceled(ct) : Task.FromException(new DllNotFoundException(_reason));

    private Task<T> UnavailableTask<T>(CancellationToken ct) =>
        ct.IsCancellationRequested ? Task.FromCanceled<T>(ct) : Task.FromException<T>(new DllNotFoundException(_reason));

    private static Task<T> ResultOrCanceled<T>(T value, CancellationToken ct) =>
        ct.IsCancellationRequested ? Task.FromCanceled<T>(ct) : Task.FromResult(value);
}
