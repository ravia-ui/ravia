using Ravia.Maps;

namespace Ravia.MapLibre;

/// <summary>Outcome of acquiring a completed MapLibre frame on the UI thread prior to scene render.</summary>
public enum MapLibreFrameAcquireOutcome : byte
{
    /// <summary>No new completed frame was ready to present.</summary>
    None = 0,

    /// <summary>A new frame is stashed for GPU presentation, and the rendered camera view did not change (eligible for zero-relayout <c>CachedViewportRedraw</c>).</summary>
    ViewUnchanged = 1,

    /// <summary>A new frame is stashed for GPU presentation and its rendered camera view changed (requires same-frame <c>&lt;MapMarker&gt;</c> projection sync).</summary>
    ViewChanged = 2,
}

/// <summary>UI-thread lifecycle event emitted by an <see cref="IMapLibreEngine"/>.</summary>
public enum MapLibreEngineEventKind : byte
{
    /// <summary>Active map style finished loading and is ready for dynamic sources/layers.</summary>
    StyleLoaded = 0,

    /// <summary>Style or map loading failed; queued pre-style commands must be faulted.</summary>
    StyleLoadFailed = 1,

    /// <summary>Map finished rendering all active animations and tiles and entered idle state.</summary>
    MapIdle = 2,

    /// <summary>Non-fatal or recoverable engine error diagnostic.</summary>
    Error = 3,

    /// <summary>Map finished loading its style and all visible resources and rendered a complete frame.</summary>
    MapLoaded = 4,

    /// <summary>Camera began changing (immediate or animated).</summary>
    CameraWillChange = 5,

    /// <summary>Camera finished changing (immediate or animated).</summary>
    CameraDidChange = 6,

    /// <summary>The active style requested a sprite image ID that is not yet registered.</summary>
    StyleImageMissing = 7,

    /// <summary>A style source loaded or updated its data/TileJSON.</summary>
    SourceData = 8,
}

/// <summary>Event payload dispatched from <see cref="IMapLibreEngine.DrainEventsOnUiThread"/>.</summary>
public readonly record struct MapLibreEngineEvent(
    MapLibreEngineEventKind Kind,
    string? Message = null,
    bool IsAnimated = false);

/// <summary>Relative interactive camera gesture delta applied to an <see cref="IMapLibreEngine"/> (0 B GC).</summary>
public readonly record struct MapLibreCameraDelta(
    double PanX = 0.0,
    double PanY = 0.0,
    double ZoomDelta = 0.0,
    double BearingDelta = 0.0,
    double PitchDelta = 0.0,
    float AnchorX = 0f,
    float AnchorY = 0f,
    bool HasAnchor = false);

/// <summary>
/// Pluggable vector/globe map engine seam implemented by <c>NativeMapLibreEngine</c>
/// (<c>maplibre-native-c</c> <c>v0.202612.2</c>) and <see cref="MockMapLibreEngine"/> for deterministic
/// headless <c>Ravia.Testing</c> and <c>RaviaOffscreenRenderer</c> PNG export.
/// </summary>
public interface IMapLibreEngine : IDisposable
{
    /// <summary>True once the active style has completed loading.</summary>
    bool IsStyleLoaded { get; }

    /// <summary>True when the engine has pending wake work, frames, events, or in-flight GPU retirements to advance in <see cref="IGpuViewport.Tick"/>.</summary>
    bool HasPendingWork { get; }

    /// <summary>True when all animations and tile loads have settled (<c>0.0%</c> idle CPU).</summary>
    bool IsIdle { get; }

    /// <summary>Rendered camera state matching the most recently acquired/presented GPU frame.</summary>
    MapCameraState RenderedCamera { get; }

    /// <summary>Rendered camera edge insets matching the most recently acquired/presented GPU frame.</summary>
    MapEdgeInsets RenderedPadding { get; }

    /// <summary>Frame-matched geographic projector synchronized with <see cref="RenderedCamera"/>.</summary>
    IMapProjector CurrentProjector { get; }

    /// <summary>Binds or detaches the invalidation host and UI-thread event sink.</summary>
    void AttachHost(IGpuViewportInvalidationHost? host, Action<MapLibreEngineEvent>? onEvent);

    /// <summary>Updates the target logical viewport size and DPI scale factor.</summary>
    void SetViewportSize(float logicalWidth, float logicalHeight, float dpiScale);

    /// <summary>Polls completed GPU work when producer ring frames are in flight.</summary>
    void PollRetirements(IGpuViewportInvalidationHost? host);

    /// <summary>Drains queued runtime/style/idle/error events on the UI thread.</summary>
    void DrainEventsOnUiThread();

    /// <summary>
    /// Drains completed render results and acquires/stashes the latest frame on the UI thread
    /// before scene rendering so <c>&lt;MapMarker&gt;</c> overlays sync with 0-frame lag.
    /// </summary>
    MapLibreFrameAcquireOutcome AcquireAndStashFrameOnUiThread();

    /// <summary>Demands at most one frame per vsync tick when redraw work is pending.</summary>
    void DemandFrameOnUiThread();

    /// <summary>
    /// Presents the already-stashed frame into <paramref name="context"/> via Apple zero-copy
    /// <c>IOSurface</c> import or premultiplied RGBA8 upload. Must be idempotent on retry.
    /// </summary>
    bool TryPresentStashedFrame(ref GpuViewportRenderContext context);

    /// <summary>Notifies the engine that the GPU surface was lost or purged (e.g., mobile background).</summary>
    void NotifySurfacePurged();

    /// <summary>Trims rebuildable native renderer/tile caches without forcing an extra redraw.</summary>
    void ReduceMemoryUse();

    /// <summary>Synchronously drains external GPU retirements on <paramref name="handle"/> before teardown.</summary>
    void ClearExternalBacking(IGpuViewportInvalidationHost? host, GpuViewportHandle handle);

    /// <summary>Loads a MapLibre style JSON from a remote/local URL.</summary>
    void SetStyleUrl(string styleUrl);

    /// <summary>Loads an inline MapLibre style JSON document.</summary>
    void SetStyleJson(string styleJson);

    /// <summary>Switches between flat/2.5D Mercator and 3D spherical Globe projection without reloading the style.</summary>
    void SetProjection(MapProjectionKind projection);

    /// <summary>Immediately moves the camera to <paramref name="camera"/> with zero animation and optional padding.</summary>
    void JumpTo(in MapCameraState camera, MapEdgeInsets? padding = null);

    /// <summary>Smoothly eases the camera to <paramref name="camera"/> over <paramref name="durationMs"/> milliseconds with optional padding.</summary>
    void EaseTo(in MapCameraState camera, int durationMs, MapEdgeInsets? padding = null);

    /// <summary>Flies the camera along a parabolic zoom/pan curve to <paramref name="camera"/> over <paramref name="durationMs"/> milliseconds with optional padding.</summary>
    void FlyTo(in MapCameraState camera, int durationMs, MapEdgeInsets? padding = null);

    /// <summary>Sets or animates the persistent camera edge insets without moving the target center, zoom, bearing, or pitch.</summary>
    void SetPadding(in MapEdgeInsets padding, int durationMs);

    /// <summary>Fits geographic <paramref name="bounds"/> inside the currently padded viewport using uniform <paramref name="paddingPt"/> margin (preserving active <see cref="RenderedPadding"/>).</summary>
    void FitBounds(GeoBounds bounds, float paddingPt, double? maxZoom, double bearing, double pitch, int durationMs);

    /// <summary>Fits geographic <paramref name="bounds"/> while explicitly updating camera <paramref name="padding"/> and optional extra <paramref name="margin"/>.</summary>
    void FitBounds(GeoBounds bounds, MapEdgeInsets padding, double? maxZoom, double bearing, double pitch, int durationMs, MapEdgeInsets? margin = null);

    /// <summary>Applies an interactive pan, zoom, bearing, or 3D pitch delta with 0 B managed allocations.</summary>
    void ApplyCameraDelta(in MapLibreCameraDelta delta);

    /// <summary>Cancels any active camera animation immediately.</summary>
    void CancelAnimations();

    /// <summary>Constrains the camera center, zoom range, and pitch range (partial-update merge).</summary>
    void SetBounds(in MapCameraBoundsOptions options);

    /// <summary>Computes the geographic bounding box currently visible in the viewport.</summary>
    Task<GeoBounds> GetBoundsAsync(CancellationToken ct = default);

    /// <summary>Computes a camera that fits <paramref name="bounds"/> inside the currently padded viewport using uniform <paramref name="paddingPt"/> margin.</summary>
    Task<MapCameraState> CameraForBoundsAsync(
        GeoBounds bounds,
        float paddingPt = 32f,
        double? maxZoom = null,
        double? bearing = null,
        double? pitch = null,
        CancellationToken ct = default);

    /// <summary>Computes a camera that fits <paramref name="bounds"/> with explicit asymmetric camera <paramref name="padding"/> and optional <paramref name="margin"/>.</summary>
    Task<MapCameraState> CameraForBoundsAsync(
        GeoBounds bounds,
        MapEdgeInsets padding,
        double? maxZoom = null,
        double? bearing = null,
        double? pitch = null,
        MapEdgeInsets? margin = null,
        CancellationToken ct = default);

    /// <summary>Adds a new GeoJSON source with optional clustering/tiling <paramref name="options"/>, <paramref name="attribution"/>, and optional initial <paramref name="geoJson"/>.</summary>
    Task AddGeoJsonSourceAsync(
        string sourceId,
        string? geoJson = null,
        MapGeoJsonSourceOptions? options = null,
        string? attribution = null,
        CancellationToken ct = default);

    /// <summary>Adds or updates a named GeoJSON source in the active style.</summary>
    Task SetGeoJsonSourceAsync(string sourceId, string geoJson, CancellationToken ct = default);

    /// <summary>Adds (with fixed <paramref name="options"/>) or updates a named GeoJSON source when its existing options match.</summary>
    Task SetGeoJsonSourceAsync(
        string sourceId,
        string geoJson,
        MapGeoJsonSourceOptions options,
        string? attribution = null,
        CancellationToken ct = default);

    /// <summary>Adds (if absent) and configures a GeoJSON source to load its data from <paramref name="url"/>.</summary>
    Task SetGeoJsonSourceUrlAsync(
        string sourceId,
        string url,
        MapGeoJsonSourceOptions? options = null,
        string? attribution = null,
        CancellationToken ct = default);

    /// <summary>Sets whether a GeoJSON source builds its tiles synchronously while rendering.</summary>
    Task SetGeoJsonSourceSynchronousTilingAsync(string sourceId, bool enabled, CancellationToken ct = default);

    /// <summary>Adds a named vector tile source to the active style.</summary>
    Task AddVectorSourceAsync(MapVectorSourceSpec spec, CancellationToken ct = default);

    /// <summary>Adds a style layer to the active style.</summary>
    Task AddLayerAsync(MapLayerSpec spec, CancellationToken ct = default);

    /// <summary>Removes a style layer by identifier.</summary>
    Task RemoveLayerAsync(string layerId, CancellationToken ct = default);

    /// <summary>Removes a style source by identifier.</summary>
    Task RemoveSourceAsync(string sourceId, CancellationToken ct = default);

    /// <summary>Sets or resets (when <paramref name="valueJson"/> is <c>null</c>) a paint, layout, filter, or visibility property on a style layer.</summary>
    Task SetLayerPropertyAsync(string layerId, string propertyName, string? valueJson, CancellationToken ct = default);

    /// <summary>Reads a style layer property as a JSON value, or <c>null</c> when unset.</summary>
    Task<string?> GetLayerPropertyAsync(string layerId, string propertyName, CancellationToken ct = default);

    /// <summary>Moves a style layer below <paramref name="beforeLayerId"/>, or to the top when <c>null</c>.</summary>
    Task MoveLayerAsync(string layerId, string? beforeLayerId = null, CancellationToken ct = default);

    /// <summary>Lists all style layers in bottom-to-top render order.</summary>
    Task<IReadOnlyList<MapStyleLayerInfo>> ListLayersAsync(CancellationToken ct = default);

    /// <summary>Lists all sources registered in the active style.</summary>
    Task<IReadOnlyList<MapStyleSourceInfo>> ListSourcesAsync(CancellationToken ct = default);

    /// <summary>Merges JSON keys into the runtime feature state of a vector or GeoJSON feature.</summary>
    Task SetFeatureStateAsync(MapFeatureTarget target, string stateJson, CancellationToken ct = default);

    /// <summary>Reads the runtime feature state of a vector or GeoJSON feature as a JSON object.</summary>
    Task<string> GetFeatureStateAsync(MapFeatureTarget target, CancellationToken ct = default);

    /// <summary>Removes a single state key, all keys on a feature, or all feature states in a source/source-layer.</summary>
    Task RemoveFeatureStateAsync(MapFeatureTarget target, string? stateKey = null, CancellationToken ct = default);

    /// <summary>Queries rendered vector features at viewport-local logical coordinates (<paramref name="screenX"/>, <paramref name="screenY"/>).</summary>
    Task<IReadOnlyList<MapRenderedFeature>> QueryRenderedFeaturesAsync(
        float screenX,
        float screenY,
        IReadOnlyList<string>? layerIds = null,
        CancellationToken ct = default);

    /// <summary>Queries rendered vector features at viewport-local logical coordinates with an optional MapLibre expression <paramref name="filterJson"/>.</summary>
    Task<IReadOnlyList<MapRenderedFeature>> QueryRenderedFeaturesAsync(
        float screenX,
        float screenY,
        IReadOnlyList<string>? layerIds,
        string? filterJson,
        CancellationToken ct = default);

    /// <summary>Queries rendered vector features intersecting the viewport-local logical box.</summary>
    Task<IReadOnlyList<MapRenderedFeature>> QueryRenderedFeaturesInBoxAsync(
        float minX,
        float minY,
        float maxX,
        float maxY,
        IReadOnlyList<string>? layerIds = null,
        CancellationToken ct = default);

    /// <summary>Queries rendered vector features intersecting the viewport-local logical box with an optional MapLibre expression <paramref name="filterJson"/>.</summary>
    Task<IReadOnlyList<MapRenderedFeature>> QueryRenderedFeaturesInBoxAsync(
        float minX,
        float minY,
        float maxX,
        float maxY,
        IReadOnlyList<string>? layerIds,
        string? filterJson,
        CancellationToken ct = default);

    /// <summary>Queries features loaded in <paramref name="sourceId"/> with optional <paramref name="sourceLayerIds"/> and MapLibre expression <paramref name="filterJson"/>.</summary>
    Task<IReadOnlyList<MapSourceFeature>> QuerySourceFeaturesAsync(
        string sourceId,
        IReadOnlyList<string>? sourceLayerIds = null,
        string? filterJson = null,
        CancellationToken ct = default);

    /// <summary>Reads the immediate child clusters and points of <paramref name="clusterId"/> in a clustered GeoJSON source.</summary>
    Task<IReadOnlyList<MapSourceFeature>> GetClusterChildrenAsync(
        string sourceId,
        uint clusterId,
        CancellationToken ct = default);

    /// <summary>Reads up to <paramref name="limit"/> original leaf points of <paramref name="clusterId"/> starting at <paramref name="offset"/>.</summary>
    Task<IReadOnlyList<MapSourceFeature>> GetClusterLeavesAsync(
        string sourceId,
        uint clusterId,
        uint limit = 10,
        uint offset = 0,
        CancellationToken ct = default);

    /// <summary>Reads the zoom level at which <paramref name="clusterId"/> splits into two or more children.</summary>
    Task<uint> GetClusterExpansionZoomAsync(
        string sourceId,
        uint clusterId,
        CancellationToken ct = default);

    /// <summary>Adds or replaces a custom sprite image in the active style.</summary>
    Task AddImageAsync(
        string imageId,
        MapImageData image,
        MapStyleImageOptions? options = null,
        CancellationToken ct = default);

    /// <summary>Removes a custom sprite image from the active style.</summary>
    Task RemoveImageAsync(string imageId, CancellationToken ct = default);

    /// <summary>Checks whether <paramref name="imageId"/> is currently registered in the active style.</summary>
    Task<bool> HasImageAsync(string imageId, CancellationToken ct = default);

    /// <summary>Adds a geo-referenced raster image source backed by in-memory RGBA8 pixels.</summary>
    Task AddImageSourceAsync(
        string sourceId,
        MapImageQuad coordinates,
        MapImageData image,
        CancellationToken ct = default);

    /// <summary>Adds a geo-referenced raster image source loading its asset from <paramref name="url"/>.</summary>
    Task AddImageSourceFromUrlAsync(
        string sourceId,
        MapImageQuad coordinates,
        string url,
        CancellationToken ct = default);

    /// <summary>Replaces the pixel image of an existing geo-referenced image source.</summary>
    Task UpdateImageSourceImageAsync(
        string sourceId,
        MapImageData image,
        CancellationToken ct = default);

    /// <summary>Updates the URL of an existing geo-referenced image source.</summary>
    Task SetImageSourceUrlAsync(string sourceId, string url, CancellationToken ct = default);

    /// <summary>Updates the four geographic corner coordinates of an existing geo-referenced image source.</summary>
    Task SetImageSourceCoordinatesAsync(string sourceId, MapImageQuad coordinates, CancellationToken ct = default);

    /// <summary>Reads the four geographic corner coordinates of a geo-referenced image source.</summary>
    Task<MapImageQuad> GetImageSourceCoordinatesAsync(string sourceId, CancellationToken ct = default);

    /// <summary>Replaces the runtime's HTTP header transform with declarative glob rules (empty list clears).</summary>
    Task SetHttpHeaderRulesAsync(IReadOnlyList<MapHttpHeaderRule> rules, CancellationToken ct = default);

    /// <summary>Replaces the runtime's HTTP header transform with a dynamic background-thread callback.</summary>
    Task SetHttpHeaderTransformAsync(MapHttpHeaderTransformCallback callback, CancellationToken ct = default);

    /// <summary>Clears any active HTTP header rules or callback from the runtime.</summary>
    Task ClearHttpHeaderTransformAsync(CancellationToken ct = default);

    /// <summary>Replaces the runtime's URL resource transform with declarative query-parameter rules (empty list clears).</summary>
    Task SetUrlQueryRulesAsync(IReadOnlyList<MapUrlQueryRule> rules, CancellationToken ct = default);

    /// <summary>Replaces the runtime's URL resource transform with a dynamic URL rewrite callback.</summary>
    Task SetUrlTransformAsync(MapUrlTransformCallback callback, CancellationToken ct = default);

    /// <summary>Clears any active URL query rules or rewrite callback from the runtime.</summary>
    Task ClearUrlTransformAsync(CancellationToken ct = default);
}
