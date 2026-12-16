using Ravia.Maps;

namespace Ravia.MapLibre.Web;

/// <summary>Configuration options for <c>Ravia.MapLibre.Web</c> browser <c>maplibre-gl</c> integration.</summary>
public sealed record WebMapLibreOptions
{
    /// <summary>Default browser MapLibre options (CSP-safe: zero implicit third-party CDN fetches).</summary>
    public static readonly WebMapLibreOptions Default = new();

    /// <summary>
    /// Optional ES module URL for <c>maplibre-gl</c> (self-hosted vendor asset or pinned CDN).
    /// When <c>null</c>, uses preloaded <c>globalThis.maplibregl</c> and never fetches third-party CDNs
    /// unless <see cref="AllowDefaultCdnFallback"/> is explicitly enabled.
    /// </summary>
    public string? MapLibreModuleUrl { get; init; }

    /// <summary>Optional stylesheet URL for <c>maplibre-gl.css</c>.</summary>
    public string? MapLibreCssUrl { get; init; }

    /// <summary>When <c>true</c>, permits loading pinned <c>maplibre-gl</c> from jsDelivr when <see cref="MapLibreModuleUrl"/> is null (default <c>false</c>).</summary>
    public bool AllowDefaultCdnFallback { get; init; }

    /// <summary>When <c>true</c>, displays <c>maplibre-gl</c>'s built-in attribution control (default <c>false</c>; Ravia renders its own attribution pill).</summary>
    public bool ShowAttributionControl { get; init; }

    /// <summary>When <c>true</c>, enables WebGL <c>preserveDrawingBuffer</c> on the map canvas.</summary>
    public bool PreserveDrawingBuffer { get; init; }
}

/// <summary>Lifecycle event discriminants emitted from <c>ravia-web-maplibre.js</c>.</summary>
public static class WebMapLibreLifecycleEvents
{
    /// <summary>Active style finished loading.</summary>
    public const int StyleLoaded = 0;

    /// <summary>Active style failed to load.</summary>
    public const int StyleLoadFailed = 1;

    /// <summary>Map entered idle state.</summary>
    public const int MapIdle = 2;

    /// <summary>Recoverable engine error.</summary>
    public const int Error = 3;

    /// <summary>Initial map load completed.</summary>
    public const int MapLoaded = 4;

    /// <summary>Camera movement started.</summary>
    public const int CameraWillChange = 5;

    /// <summary>Camera movement ended.</summary>
    public const int CameraDidChange = 6;

    /// <summary>Missing sprite image ID requested.</summary>
    public const int StyleImageMissing = 7;

    /// <summary>Style source data loaded.</summary>
    public const int SourceData = 8;
}

/// <summary>Real-time camera, resize, and pointer event discriminants emitted from <c>ravia-web-maplibre.js</c>.</summary>
public static class WebMapLibreRealtimeEvents
{
    /// <summary>Camera center/zoom/pitch/bearing/padding updated.</summary>
    public const int CameraUpdate = 1;

    /// <summary>Container resized (observed by JS <c>ResizeObserver</c>).</summary>
    public const int Resize = 2;

    /// <summary>Primary map click.</summary>
    public const int Click = 3;

    /// <summary>Map double-click.</summary>
    public const int DoubleClick = 4;

    /// <summary>Secondary context-menu click.</summary>
    public const int ContextMenu = 5;

    /// <summary>Pointer moved across map.</summary>
    public const int MouseMove = 6;

    /// <summary>Pointer entered map viewport.</summary>
    public const int MouseEnter = 7;

    /// <summary>Pointer left map viewport.</summary>
    public const int MouseLeave = 8;

    /// <summary>Primary pan drag started.</summary>
    public const int DragStart = 9;

    /// <summary>Primary pan drag updated.</summary>
    public const int Drag = 10;

    /// <summary>Primary pan drag ended.</summary>
    public const int DragEnd = 11;
}

/// <summary>DOM overlay anchor entry synchronized into <c>ravia-web-maplibre-overlays.js</c> for 120 Hz projection.</summary>
public readonly record struct WebMapOverlayAnchor(
    uint ComponentId,
    uint StableKey,
    double Longitude,
    double Latitude,
    float AnchorX,
    float AnchorY,
    bool IsPopup,
    bool IsOpen);

/// <summary>
/// Pluggable browser interop seam for <c>Ravia.MapLibre.Web</c>, implemented by
/// <see cref="BrowserWebMapLibreInterop"/> (<c>[JSImport]</c>) and <see cref="InMemoryWebMapLibreInterop"/>.
/// </summary>
public interface IWebMapLibreInterop : IDisposable
{
    /// <summary>True when backed by a live browser runtime or deterministic test fake.</summary>
    bool IsSupported { get; }

    /// <summary>Registers the demand-frame wakeup callback invoked after async JS map events.</summary>
    void SetAfterEventCallback(Action? onAfterEvent);

    /// <summary>Registers event callbacks (strictly <c>&lt;= 3</c> arguments each for <c>SYSLIB1072</c>).</summary>
    void RegisterCallbacks(
        Action<int, int, string?> onLifecycleEvent,
        Action<int, int, int> onRealtimeEvent);

    /// <summary>Mounts or rebinds a <c>maplibre-gl</c> instance inside <c>div[data-ravia-map="1"]</c>.</summary>
    void CreateMap(int mapId, uint componentId, uint surfaceKey, string optionsJson);

    /// <summary>Destroys the <c>maplibre-gl</c> instance, disconnects <c>ResizeObserver</c>, and frees WebGL resources.</summary>
    void DestroyMap(int mapId);

    /// <summary>Copies <c>[lat, lon, zoom, pitch, bearing, projKind, padTop, padRight, padBottom, padLeft]</c> with 0 B GC.</summary>
    bool ReadCameraSnapshot(int mapId, Span<double> destination);

    /// <summary>Copies <c>[lat, lon, screenX, screenY, buttons, modifiers]</c> with 0 B GC.</summary>
    bool ReadPointerSnapshot(int mapId, Span<double> destination);

    /// <summary>Copies <c>[logicalWidth, logicalHeight, dpr]</c> pushed by JS <c>ResizeObserver</c> with 0 B GC.</summary>
    bool ReadViewportMetrics(int mapId, Span<double> destination);

    /// <summary>Updates interactive pan/zoom/rotate/keyboard bitflags on the live map.</summary>
    void SetInteractionFlags(int mapId, int flagsMask);

    /// <summary>Loads a style URL.</summary>
    void SetStyleUrl(int mapId, string styleUrl);

    /// <summary>Loads an inline style JSON document.</summary>
    void SetStyleJson(int mapId, string styleJson);

    /// <summary>Switches between Mercator (<c>0</c>) and Globe (<c>1</c>) projection.</summary>
    void SetProjection(int mapId, MapProjectionKind projection);

    /// <summary>Executes JumpTo (<c>mode=0</c>), EaseTo (<c>mode=1</c>), or FlyTo (<c>mode=2</c>).</summary>
    void MoveCamera(int mapId, int mode, in MapCameraState camera, int durationMs, MapEdgeInsets? padding);

    /// <summary>Updates persistent camera padding.</summary>
    void SetPadding(int mapId, in MapEdgeInsets padding, int durationMs);

    /// <summary>Fits geographic bounds with explicit padding.</summary>
    void FitBounds(int mapId, GeoBounds bounds, in MapEdgeInsets padding, double? maxZoom, double bearing, double pitch, int durationMs);

    /// <summary>Cancels active camera animations.</summary>
    void CancelAnimations(int mapId);

    /// <summary>Applies partial-update camera bounds JSON.</summary>
    void SetBounds(int mapId, string boundsJson);

    /// <summary>Reads current visible geographic bounds JSON (<c>[s, w, n, e]</c>).</summary>
    string GetBoundsJson(int mapId);

    /// <summary>Computes camera JSON (<c>[lat, lon, zoom, pitch, bearing]</c>) for bounds.</summary>
    string CameraForBoundsJson(int mapId, GeoBounds bounds, in MapEdgeInsets padding, double? maxZoom, double bearing, double pitch);

    /// <summary>Executes a synchronous style/source/layer/feature-state/query/environment command returning optional JSON.</summary>
    string InvokeStyleCommand(int mapId, string commandName, string payloadJson);

    /// <summary>Queries cluster children (<c>opKind=0</c>), leaves (<c>1</c>), or expansion zoom (<c>2</c>).</summary>
    ValueTask<string> QueryClusterAsync(int mapId, int opKind, string sourceId, uint clusterId, uint limit, uint offset, CancellationToken ct = default);

    /// <summary>Uploads RGBA8 sprite pixels via <c>MemoryView</c> <see cref="Span{T}"/>.</summary>
    void AddSpriteImage(int mapId, string imageId, uint width, uint height, Span<byte> rgbaPixels, float pixelRatio, bool sdf);

    /// <summary>Configures declarative HTTP header and URL query-parameter transform rules.</summary>
    void SetTransformRules(int mapId, string headerRulesJson, string queryRulesJson);

    /// <summary>Attaches or clears a synchronous single-threaded dynamic <c>transformRequest</c> callback.</summary>
    void SetDynamicTransformCallback(int mapId, Func<string, int, string?>? onTransformRequest);

    /// <summary>Synchronizes packed DOM overlay anchor coordinates (<c>7</c> doubles per anchor) for 120 Hz JS projection.</summary>
    void SyncOverlayAnchors(int mapId, Span<double> packedAnchors, int anchorCount);
}
