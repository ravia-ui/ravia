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

    /// <summary>Immediately moves the camera to <paramref name="camera"/> with zero animation.</summary>
    void JumpTo(in MapCameraState camera);

    /// <summary>Smoothly eases the camera to <paramref name="camera"/> over <paramref name="durationMs"/> milliseconds.</summary>
    void EaseTo(in MapCameraState camera, int durationMs);

    /// <summary>Flies the camera along a parabolic zoom/pan curve to <paramref name="camera"/> over <paramref name="durationMs"/> milliseconds.</summary>
    void FlyTo(in MapCameraState camera, int durationMs);

    /// <summary>Fits geographic <paramref name="bounds"/> inside the viewport with logical <paramref name="paddingPt"/>.</summary>
    void FitBounds(GeoBounds bounds, float paddingPt, double? maxZoom, double bearing, double pitch, int durationMs);

    /// <summary>Applies an interactive pan, zoom, bearing, or 3D pitch delta with 0 B managed allocations.</summary>
    void ApplyCameraDelta(in MapLibreCameraDelta delta);

    /// <summary>Cancels any active camera animation immediately.</summary>
    void CancelAnimations();

    /// <summary>Constrains the camera center, zoom range, and pitch range (partial-update merge).</summary>
    void SetBounds(in MapCameraBoundsOptions options);

    /// <summary>Computes the geographic bounding box currently visible in the viewport.</summary>
    Task<GeoBounds> GetBoundsAsync(CancellationToken ct = default);

    /// <summary>Computes a camera that fits <paramref name="bounds"/> inside the viewport without moving the camera.</summary>
    Task<MapCameraState> CameraForBoundsAsync(
        GeoBounds bounds,
        float paddingPt = 32f,
        double? maxZoom = null,
        double? bearing = null,
        double? pitch = null,
        CancellationToken ct = default);

    /// <summary>Adds or updates a named GeoJSON source in the active style.</summary>
    Task SetGeoJsonSourceAsync(string sourceId, string geoJson, CancellationToken ct = default);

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

    /// <summary>Queries rendered vector features intersecting the viewport-local logical box.</summary>
    Task<IReadOnlyList<MapRenderedFeature>> QueryRenderedFeaturesInBoxAsync(
        float minX,
        float minY,
        float maxX,
        float maxY,
        IReadOnlyList<string>? layerIds = null,
        CancellationToken ct = default);
}
