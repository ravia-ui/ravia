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
    private MapEdgeInsets _padding;

    public UnavailableMapLibreEngine(string reason) => _reason = reason;

    public bool IsStyleLoaded => false;
    public bool HasPendingWork => !_emittedError;
    public bool IsIdle => _emittedError;
    public MapCameraState RenderedCamera => _camera;
    public MapEdgeInsets RenderedPadding => _padding;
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
    public void JumpTo(in MapCameraState camera, MapEdgeInsets? padding = null)
    {
        _camera = camera.Normalized();
        if (padding.HasValue)
        {
            _padding = padding.Value;
        }
    }

    public void EaseTo(in MapCameraState camera, int durationMs, MapEdgeInsets? padding = null) => JumpTo(in camera, padding);
    public void FlyTo(in MapCameraState camera, int durationMs, MapEdgeInsets? padding = null) => JumpTo(in camera, padding);
    public void SetPadding(in MapEdgeInsets padding, int durationMs) => _padding = padding;
    public void FitBounds(GeoBounds bounds, float paddingPt, double? maxZoom, double bearing, double pitch, int durationMs) { }
    public void FitBounds(GeoBounds bounds, MapEdgeInsets padding, double? maxZoom, double bearing, double pitch, int durationMs, MapEdgeInsets? margin = null) => _padding = padding;
    public void ApplyCameraDelta(in MapLibreCameraDelta delta) { }
    public void CancelAnimations() { }
    public void SetBounds(in MapCameraBoundsOptions options) { }
    public Task<GeoBounds> GetBoundsAsync(CancellationToken ct = default) => UnavailableTask<GeoBounds>(ct);
    public Task<MapCameraState> CameraForBoundsAsync(GeoBounds bounds, float paddingPt = 32f, double? maxZoom = null, double? bearing = null, double? pitch = null, CancellationToken ct = default) => UnavailableTask<MapCameraState>(ct);
    public Task<MapCameraState> CameraForBoundsAsync(GeoBounds bounds, MapEdgeInsets padding, double? maxZoom = null, double? bearing = null, double? pitch = null, MapEdgeInsets? margin = null, CancellationToken ct = default) => UnavailableTask<MapCameraState>(ct);
    public Task AddGeoJsonSourceAsync(string sourceId, string? geoJson = null, MapGeoJsonSourceOptions? options = null, string? attribution = null, CancellationToken ct = default) => UnavailableTask(ct);
    public Task SetGeoJsonSourceAsync(string sourceId, string geoJson, CancellationToken ct = default) => UnavailableTask(ct);
    public Task SetGeoJsonSourceAsync(string sourceId, string geoJson, MapGeoJsonSourceOptions options, string? attribution = null, CancellationToken ct = default) => UnavailableTask(ct);
    public Task SetGeoJsonSourceUrlAsync(string sourceId, string url, MapGeoJsonSourceOptions? options = null, string? attribution = null, CancellationToken ct = default) => UnavailableTask(ct);
    public Task SetGeoJsonSourceSynchronousTilingAsync(string sourceId, bool enabled, CancellationToken ct = default) => UnavailableTask(ct);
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
    public Task<IReadOnlyList<MapRenderedFeature>> QueryRenderedFeaturesAsync(float screenX, float screenY, IReadOnlyList<string>? layerIds, string? filterJson, CancellationToken ct = default) => ResultOrCanceled<IReadOnlyList<MapRenderedFeature>>(Array.Empty<MapRenderedFeature>(), ct);
    public Task<IReadOnlyList<MapRenderedFeature>> QueryRenderedFeaturesInBoxAsync(float minX, float minY, float maxX, float maxY, IReadOnlyList<string>? layerIds = null, CancellationToken ct = default) => ResultOrCanceled<IReadOnlyList<MapRenderedFeature>>(Array.Empty<MapRenderedFeature>(), ct);
    public Task<IReadOnlyList<MapRenderedFeature>> QueryRenderedFeaturesInBoxAsync(float minX, float minY, float maxX, float maxY, IReadOnlyList<string>? layerIds, string? filterJson, CancellationToken ct = default) => ResultOrCanceled<IReadOnlyList<MapRenderedFeature>>(Array.Empty<MapRenderedFeature>(), ct);
    public Task<IReadOnlyList<MapSourceFeature>> QuerySourceFeaturesAsync(string sourceId, IReadOnlyList<string>? sourceLayerIds = null, string? filterJson = null, CancellationToken ct = default) => ResultOrCanceled<IReadOnlyList<MapSourceFeature>>(Array.Empty<MapSourceFeature>(), ct);
    public Task<IReadOnlyList<MapSourceFeature>> GetClusterChildrenAsync(string sourceId, uint clusterId, CancellationToken ct = default) => UnavailableTask<IReadOnlyList<MapSourceFeature>>(ct);
    public Task<IReadOnlyList<MapSourceFeature>> GetClusterLeavesAsync(string sourceId, uint clusterId, uint limit = 10, uint offset = 0, CancellationToken ct = default) => UnavailableTask<IReadOnlyList<MapSourceFeature>>(ct);
    public Task<uint> GetClusterExpansionZoomAsync(string sourceId, uint clusterId, CancellationToken ct = default) => UnavailableTask<uint>(ct);
    public Task AddImageAsync(string imageId, MapImageData image, MapStyleImageOptions? options = null, CancellationToken ct = default) => UnavailableTask(ct);
    public Task RemoveImageAsync(string imageId, CancellationToken ct = default) => UnavailableTask(ct);
    public Task<bool> HasImageAsync(string imageId, CancellationToken ct = default) => ResultOrCanceled(false, ct);
    public Task AddImageSourceAsync(string sourceId, MapImageQuad coordinates, MapImageData image, CancellationToken ct = default) => UnavailableTask(ct);
    public Task AddImageSourceFromUrlAsync(string sourceId, MapImageQuad coordinates, string url, CancellationToken ct = default) => UnavailableTask(ct);
    public Task UpdateImageSourceImageAsync(string sourceId, MapImageData image, CancellationToken ct = default) => UnavailableTask(ct);
    public Task SetImageSourceUrlAsync(string sourceId, string url, CancellationToken ct = default) => UnavailableTask(ct);
    public Task SetImageSourceCoordinatesAsync(string sourceId, MapImageQuad coordinates, CancellationToken ct = default) => UnavailableTask(ct);
    public Task<MapImageQuad> GetImageSourceCoordinatesAsync(string sourceId, CancellationToken ct = default) => UnavailableTask<MapImageQuad>(ct);
    public Task SetHttpHeaderRulesAsync(IReadOnlyList<MapHttpHeaderRule> rules, CancellationToken ct = default) => UnavailableTask(ct);
    public Task SetHttpHeaderTransformAsync(MapHttpHeaderTransformCallback callback, CancellationToken ct = default) => UnavailableTask(ct);
    public Task ClearHttpHeaderTransformAsync(CancellationToken ct = default) => UnavailableTask(ct);
    public Task SetUrlQueryRulesAsync(IReadOnlyList<MapUrlQueryRule> rules, CancellationToken ct = default) => UnavailableTask(ct);
    public Task SetUrlTransformAsync(MapUrlTransformCallback callback, CancellationToken ct = default) => UnavailableTask(ct);
    public Task ClearUrlTransformAsync(CancellationToken ct = default) => UnavailableTask(ct);
    public void AttachOfflineEventHandlers(Action<MapOfflineRegionStatusEvent>? onStatusChanged, Action<MapOfflineRegionErrorEvent>? onError) { }
    public MapNetworkStatus GetNetworkStatus() => throw new InvalidOperationException(_reason);
    public void SetNetworkStatus(MapNetworkStatus status) => throw new InvalidOperationException(_reason);
    public Task RunCacheDatabaseOperationAsync(MapCacheDatabaseOperation operation, CancellationToken ct = default) => UnavailableTask(ct);
    public Task SetMaximumAmbientCacheSizeAsync(ulong maxBytes, CancellationToken ct = default) => UnavailableTask(ct);
    public Task<MapOfflineRegionInfo> CreateOfflineRegionAsync(MapOfflineRegionDefinition definition, ReadOnlyMemory<byte> metadata = default, CancellationToken ct = default) => UnavailableTask<MapOfflineRegionInfo>(ct);
    public Task<MapOfflineRegionInfo?> GetOfflineRegionAsync(long regionId, CancellationToken ct = default) => UnavailableTask<MapOfflineRegionInfo?>(ct);
    public Task<IReadOnlyList<MapOfflineRegionInfo>> ListOfflineRegionsAsync(CancellationToken ct = default) => ResultOrCanceled<IReadOnlyList<MapOfflineRegionInfo>>(Array.Empty<MapOfflineRegionInfo>(), ct);
    public Task<IReadOnlyList<MapOfflineRegionInfo>> MergeOfflineRegionsAsync(string sideDatabasePath, CancellationToken ct = default) => UnavailableTask<IReadOnlyList<MapOfflineRegionInfo>>(ct);
    public Task<MapOfflineRegionInfo> UpdateOfflineRegionMetadataAsync(long regionId, ReadOnlyMemory<byte> metadata, CancellationToken ct = default) => UnavailableTask<MapOfflineRegionInfo>(ct);
    public Task<MapOfflineRegionStatus> GetOfflineRegionStatusAsync(long regionId, CancellationToken ct = default) => UnavailableTask<MapOfflineRegionStatus>(ct);
    public Task<MapOfflineRegionExpiry> GetOfflineRegionExpiryAsync(long regionId, CancellationToken ct = default) => UnavailableTask<MapOfflineRegionExpiry>(ct);
    public Task SetOfflineRegionObservedAsync(long regionId, bool observed, CancellationToken ct = default) => UnavailableTask(ct);
    public Task SetOfflineRegionDownloadStateAsync(long regionId, MapOfflineRegionDownloadState state, CancellationToken ct = default) => UnavailableTask(ct);
    public Task InvalidateOfflineRegionAsync(long regionId, CancellationToken ct = default) => UnavailableTask(ct);
    public Task DeleteOfflineRegionAsync(long regionId, CancellationToken ct = default) => UnavailableTask(ct);
    public Task AddRasterDemSourceAsync(MapRasterDemSourceSpec spec, CancellationToken ct = default) => UnavailableTask(ct);
    public Task SetTerrainAsync(MapTerrainSpec? terrain, CancellationToken ct = default) => UnavailableTask(ct);
    public Task<MapTerrainSpec?> GetTerrainAsync(CancellationToken ct = default) => ResultOrCanceled<MapTerrainSpec?>(null, ct);
    public Task SetSkyAsync(MapSkySpec? sky, CancellationToken ct = default) => UnavailableTask(ct);
    public Task<MapSkySpec?> GetSkyAsync(CancellationToken ct = default) => ResultOrCanceled<MapSkySpec?>(null, ct);
    public Task SetLightAsync(MapLightSpec? light, CancellationToken ct = default) => UnavailableTask(ct);
    public Task<MapLightSpec?> GetLightAsync(CancellationToken ct = default) => ResultOrCanceled<MapLightSpec?>(null, ct);
    public Task<MapStillImage> RequestStillImageAsync(MapStillImageRequest resolvedRequest, CancellationToken ct = default) => UnavailableTask<MapStillImage>(ct);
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
