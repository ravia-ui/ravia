using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using Ravia.Maps;

namespace Ravia.MapLibre.Web;

/// <summary>
/// Standalone trim-safe loader for <c>_content/Ravia.MapLibre.Web/ravia-web-maplibre.js</c> on browser WASM hosts.
/// </summary>
[SupportedOSPlatform("browser")]
[ExcludeFromCodeCoverage]
public static partial class WebMapLibreModule
{
    /// <summary>Logical <c>[JSImport]</c> module name.</summary>
    public const string ModuleName = "ravia-web-maplibre";

    /// <summary>Loads the <c>ravia-web-maplibre.js</c> ES module on browser WASM hosts.</summary>
    public static Task EnsureLoadedAsync(string moduleUrl = "../_content/Ravia.MapLibre.Web/ravia-web-maplibre.js") =>
        JSHost.ImportAsync(ModuleName, moduleUrl);
}

/// <summary>
/// <c>[JSImport]</c> browser implementation of <see cref="IWebMapLibreInterop"/> targeting
/// <c>_content/Ravia.MapLibre.Web/ravia-web-maplibre.js</c>. Strictly <c>SYSLIB1072</c>-clean.
/// </summary>
[SupportedOSPlatform("browser")]
[ExcludeFromCodeCoverage]
public sealed partial class BrowserWebMapLibreInterop : IWebMapLibreInterop
{
    private static readonly List<Action<int, int, string?>> s_lifecycleListeners = new(2);
    private static readonly List<Action<int, int, int>> s_realtimeListeners = new(2);
    private static readonly List<Action> s_afterEventListeners = new(2);
    private static bool s_jsCallbacksWired;

    private Action? _onAfterEvent;
    private Action<int, int, string?>? _onLifecycle;
    private Action<int, int, int>? _onRealtime;
    private bool _disposed;

    /// <inheritdoc />
    public bool IsSupported => true;

    /// <inheritdoc />
    public void SetAfterEventCallback(Action? onAfterEvent)
    {
        if (_onAfterEvent is not null) _ = s_afterEventListeners.Remove(_onAfterEvent);
        _onAfterEvent = onAfterEvent;
        if (onAfterEvent is not null && !s_afterEventListeners.Contains(onAfterEvent))
        {
            s_afterEventListeners.Add(onAfterEvent);
        }
    }

    /// <inheritdoc />
    public void RegisterCallbacks(
        Action<int, int, string?> onLifecycleEvent,
        Action<int, int, int> onRealtimeEvent)
    {
        ArgumentNullException.ThrowIfNull(onLifecycleEvent);
        ArgumentNullException.ThrowIfNull(onRealtimeEvent);
        if (_onLifecycle is not null) _ = s_lifecycleListeners.Remove(_onLifecycle);
        if (_onRealtime is not null) _ = s_realtimeListeners.Remove(_onRealtime);

        _onLifecycle = onLifecycleEvent;
        _onRealtime = onRealtimeEvent;
        s_lifecycleListeners.Add(onLifecycleEvent);
        s_realtimeListeners.Add(onRealtimeEvent);

        if (!s_jsCallbacksWired)
        {
            s_jsCallbacksWired = true;
            RegisterCallbacksJs(DispatchLifecycleFromJs, DispatchRealtimeFromJs);
        }
    }

    /// <inheritdoc />
    public void CreateMap(int mapId, uint componentId, uint surfaceKey, string optionsJson)
    {
        if (!_disposed)
        {
            CreateMapJs(mapId, unchecked((int)componentId), unchecked((int)surfaceKey), optionsJson);
        }
    }

    /// <inheritdoc />
    public void DestroyMap(int mapId) => DestroyMapJs(mapId);

    /// <inheritdoc />
    public bool ReadCameraSnapshot(int mapId, Span<double> destination) =>
        destination.Length >= 10 && ReadCameraSnapshotJs(mapId, destination.Slice(0, 10));

    /// <inheritdoc />
    public bool ReadPointerSnapshot(int mapId, Span<double> destination) =>
        destination.Length >= 6 && ReadPointerSnapshotJs(mapId, destination.Slice(0, 6));

    /// <inheritdoc />
    public bool ReadViewportMetrics(int mapId, Span<double> destination) =>
        destination.Length >= 3 && ReadViewportMetricsJs(mapId, destination.Slice(0, 3));

    /// <inheritdoc />
    public void SetInteractionFlags(int mapId, int flagsMask) => SetInteractionFlagsJs(mapId, flagsMask);

    /// <inheritdoc />
    public void SetStyleUrl(int mapId, string styleUrl) => SetStyleUrlJs(mapId, styleUrl);

    /// <inheritdoc />
    public void SetStyleJson(int mapId, string styleJson) => SetStyleJsonJs(mapId, styleJson);

    /// <inheritdoc />
    public void SetProjection(int mapId, MapProjectionKind projection) => SetProjectionJs(mapId, (int)projection);

    /// <inheritdoc />
    public void MoveCamera(int mapId, int mode, in MapCameraState camera, int durationMs, MapEdgeInsets? padding)
    {
        MapEdgeInsets pad = padding ?? default;
        MoveCameraJs(
            mapId,
            mode,
            camera.Center.Latitude,
            camera.Center.Longitude,
            camera.Zoom,
            camera.Pitch,
            camera.Bearing,
            durationMs,
            padding.HasValue,
            pad.Top,
            pad.Right,
            pad.Bottom,
            pad.Left);
    }

    /// <inheritdoc />
    public void SetPadding(int mapId, in MapEdgeInsets padding, int durationMs) =>
        SetPaddingJs(mapId, padding.Top, padding.Right, padding.Bottom, padding.Left, durationMs);

    /// <inheritdoc />
    public void FitBounds(int mapId, GeoBounds bounds, in MapEdgeInsets padding, double? maxZoom, double bearing, double pitch, int durationMs) =>
        FitBoundsJs(
            mapId,
            bounds.MinLatitude,
            bounds.MinLongitude,
            bounds.MaxLatitude,
            bounds.MaxLongitude,
            padding.Top,
            padding.Right,
            padding.Bottom,
            padding.Left,
            maxZoom ?? -1.0,
            bearing,
            pitch,
            durationMs);

    /// <inheritdoc />
    public void CancelAnimations(int mapId) => CancelAnimationsJs(mapId);

    /// <inheritdoc />
    public void SetBounds(int mapId, string boundsJson) => SetBoundsJs(mapId, boundsJson);

    /// <inheritdoc />
    public string GetBoundsJson(int mapId) => GetBoundsJsonJs(mapId) ?? string.Empty;

    /// <inheritdoc />
    public string CameraForBoundsJson(int mapId, GeoBounds bounds, in MapEdgeInsets padding, double? maxZoom, double bearing, double pitch) =>
        CameraForBoundsJsonJs(
            mapId,
            bounds.MinLatitude,
            bounds.MinLongitude,
            bounds.MaxLatitude,
            bounds.MaxLongitude,
            padding.Top,
            padding.Right,
            padding.Bottom,
            padding.Left,
            maxZoom ?? -1.0,
            bearing,
            pitch) ?? string.Empty;

    /// <inheritdoc />
    public string InvokeStyleCommand(int mapId, string commandName, string payloadJson) =>
        InvokeStyleCommandJs(mapId, commandName, payloadJson) ?? string.Empty;

    /// <inheritdoc />
    public async ValueTask<string> QueryClusterAsync(int mapId, int opKind, string sourceId, uint clusterId, uint limit, uint offset, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return await QueryClusterJs(mapId, opKind, sourceId, unchecked((int)clusterId), unchecked((int)limit), unchecked((int)offset)).ConfigureAwait(false) ?? string.Empty;
    }

    /// <inheritdoc />
    public void AddSpriteImage(int mapId, string imageId, uint width, uint height, Span<byte> rgbaPixels, float pixelRatio, bool sdf) =>
        AddSpriteImageJs(mapId, imageId, unchecked((int)width), unchecked((int)height), rgbaPixels, pixelRatio, sdf);

    /// <inheritdoc />
    public void SetTransformRules(int mapId, string headerRulesJson, string queryRulesJson) =>
        SetTransformRulesJs(mapId, headerRulesJson, queryRulesJson);

    /// <inheritdoc />
    public void SetDynamicTransformCallback(int mapId, Func<string, int, string?>? onTransformRequest) =>
        SetDynamicTransformCallbackJs(mapId, onTransformRequest);

    /// <inheritdoc />
    public void SyncOverlayAnchors(int mapId, Span<double> packedAnchors, int anchorCount) =>
        SyncOverlayAnchorsJs(mapId, packedAnchors, anchorCount);

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_onLifecycle is not null) _ = s_lifecycleListeners.Remove(_onLifecycle);
        if (_onRealtime is not null) _ = s_realtimeListeners.Remove(_onRealtime);
        if (_onAfterEvent is not null) _ = s_afterEventListeners.Remove(_onAfterEvent);
        _onLifecycle = null;
        _onRealtime = null;
        _onAfterEvent = null;
    }

    private static void DispatchLifecycleFromJs(int mapId, int kind, string message)
    {
        string? msg = string.IsNullOrEmpty(message) ? null : message;
        for (int i = 0; i < s_lifecycleListeners.Count; i++)
        {
            s_lifecycleListeners[i](mapId, kind, msg);
        }

        for (int i = 0; i < s_afterEventListeners.Count; i++)
        {
            s_afterEventListeners[i]();
        }
    }

    private static void DispatchRealtimeFromJs(int mapId, int kind, int arg)
    {
        for (int i = 0; i < s_realtimeListeners.Count; i++)
        {
            s_realtimeListeners[i](mapId, kind, arg);
        }

        for (int i = 0; i < s_afterEventListeners.Count; i++)
        {
            s_afterEventListeners[i]();
        }
    }

    [JSImport("registerCallbacks", WebMapLibreModule.ModuleName)]
    private static partial void RegisterCallbacksJs(
        [JSMarshalAs<JSType.Function<JSType.Number, JSType.Number, JSType.String>>] Action<int, int, string> onLifecycle,
        [JSMarshalAs<JSType.Function<JSType.Number, JSType.Number, JSType.Number>>] Action<int, int, int> onRealtime);

    [JSImport("createMap", WebMapLibreModule.ModuleName)]
    private static partial void CreateMapJs(int mapId, int compId, int surfaceKey, string optionsJson);

    [JSImport("destroyMap", WebMapLibreModule.ModuleName)]
    private static partial void DestroyMapJs(int mapId);

    [JSImport("readCameraSnapshot", WebMapLibreModule.ModuleName)]
    private static partial bool ReadCameraSnapshotJs(int mapId, [JSMarshalAs<JSType.MemoryView>] Span<double> dest);

    [JSImport("readPointerSnapshot", WebMapLibreModule.ModuleName)]
    private static partial bool ReadPointerSnapshotJs(int mapId, [JSMarshalAs<JSType.MemoryView>] Span<double> dest);

    [JSImport("readViewportMetrics", WebMapLibreModule.ModuleName)]
    private static partial bool ReadViewportMetricsJs(int mapId, [JSMarshalAs<JSType.MemoryView>] Span<double> dest);

    [JSImport("setInteractionFlags", WebMapLibreModule.ModuleName)]
    private static partial void SetInteractionFlagsJs(int mapId, int flagsMask);

    [JSImport("setStyleUrl", WebMapLibreModule.ModuleName)]
    private static partial void SetStyleUrlJs(int mapId, string styleUrl);

    [JSImport("setStyleJson", WebMapLibreModule.ModuleName)]
    private static partial void SetStyleJsonJs(int mapId, string styleJson);

    [JSImport("setProjection", WebMapLibreModule.ModuleName)]
    private static partial void SetProjectionJs(int mapId, int projKind);

    [JSImport("moveCamera", WebMapLibreModule.ModuleName)]
    private static partial void MoveCameraJs(
        int mapId, int mode, double lat, double lon, double zoom, double pitch, double bearing,
        int durationMs, bool hasPad, double top, double right, double bottom, double left);

    [JSImport("setPadding", WebMapLibreModule.ModuleName)]
    private static partial void SetPaddingJs(int mapId, double top, double right, double bottom, double left, int durationMs);

    [JSImport("fitBounds", WebMapLibreModule.ModuleName)]
    private static partial void FitBoundsJs(
        int mapId, double south, double west, double north, double east,
        double top, double right, double bottom, double left, double maxZoom, double bearing, double pitch, int durationMs);

    [JSImport("cancelAnimations", WebMapLibreModule.ModuleName)]
    private static partial void CancelAnimationsJs(int mapId);

    [JSImport("setBounds", WebMapLibreModule.ModuleName)]
    private static partial void SetBoundsJs(int mapId, string boundsJson);

    [JSImport("getBoundsJson", WebMapLibreModule.ModuleName)]
    private static partial string? GetBoundsJsonJs(int mapId);

    [JSImport("cameraForBoundsJson", WebMapLibreModule.ModuleName)]
    private static partial string? CameraForBoundsJsonJs(
        int mapId, double south, double west, double north, double east,
        double top, double right, double bottom, double left, double maxZoom, double bearing, double pitch);

    [JSImport("invokeStyleCommand", WebMapLibreModule.ModuleName)]
    private static partial string? InvokeStyleCommandJs(int mapId, string cmdName, string payloadJson);

    [JSImport("queryClusterAsync", WebMapLibreModule.ModuleName)]
    private static partial Task<string?> QueryClusterJs(int mapId, int opKind, string sourceId, int clusterId, int limit, int offset);

    [JSImport("addSpriteImage", WebMapLibreModule.ModuleName)]
    private static partial void AddSpriteImageJs(
        int mapId, string imageId, int width, int height,
        [JSMarshalAs<JSType.MemoryView>] Span<byte> rgbaPixels, double pixelRatio, bool sdf);

    [JSImport("setTransformRules", WebMapLibreModule.ModuleName)]
    private static partial void SetTransformRulesJs(int mapId, string headerRulesJson, string queryRulesJson);

    [JSImport("setDynamicTransformCallback", WebMapLibreModule.ModuleName)]
    private static partial void SetDynamicTransformCallbackJs(
        int mapId,
        [JSMarshalAs<JSType.Function<JSType.String, JSType.Number, JSType.String>>] Func<string, int, string?>? cb);

    [JSImport("syncOverlayAnchors", WebMapLibreModule.ModuleName)]
    private static partial void SyncOverlayAnchorsJs(
        int mapId,
        [JSMarshalAs<JSType.MemoryView>] Span<double> packedAnchors,
        int anchorCount);
}
