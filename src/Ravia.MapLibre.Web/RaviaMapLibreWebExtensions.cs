using System.Runtime.CompilerServices;
using Ravia.Maps;
using Ravia.Web;

namespace Ravia.MapLibre.Web;

/// <summary>Factory helpers for creating <see cref="BrowserMapLibreEngine"/> instances explicitly.</summary>
public static class WebMapLibre
{
    /// <summary>
    /// Creates an engine factory delegate for <see cref="MapLibreController"/> backed by
    /// <paramref name="interop"/> (or <see cref="BrowserWebMapLibreInterop"/> on Browser WASM).
    /// </summary>
    public static Func<MapLibreOptions, IMapLibreEngine> CreateEngineFactory(
        WebMapLibreOptions? options = null,
        IWebMapLibreInterop? interop = null)
    {
        WebMapLibreOptions resolvedOptions = options ?? WebMapLibreOptions.Default;
        return mapOptions =>
        {
            IWebMapLibreInterop? resolvedInterop = interop;
            if (resolvedInterop is null && OperatingSystem.IsBrowser())
            {
                resolvedInterop = new BrowserWebMapLibreInterop();
            }

            return resolvedInterop is not null
                ? new BrowserMapLibreEngine(resolvedInterop, resolvedOptions, mapOptions)
                : new UnavailableMapLibreEngine("Ravia.MapLibre.Web requires a Browser WASM host or an explicit IWebMapLibreInterop test double.");
        };
    }
}

/// <summary>
/// Trim-safe opt-in registration extensions for <c>Ravia.MapLibre.Web</c>.
/// Unused when uncalled (<c>0 B</c> WASM/NativeAOT overhead).
/// </summary>
public static class RaviaMapLibreWebExtensions
{
    private sealed class HostInteropMux
    {
        public IWebMapLibreInterop? Interop;
        public WebMapLibreAdapterRegistry? MapLibreRegistry;
        public WebMapsAdapterRegistry? MapsRegistry;
        public Action<int, int, string?>? MapLibreLifecycle;
        public Action<int, int, string?>? MapsLifecycle;
        public Action<int, int, int>? MapLibreRealtime;
        public Action<int, int, int>? MapsRealtime;
        public Action? MapLibreAfterEvent;
        public Action? MapsAfterEvent;
    }

    private static readonly ConditionalWeakTable<RaviaWebHost, HostInteropMux> s_muxByHost = new();

    /// <summary>
    /// Registers production <see cref="MapLibreView"/>, unified <see cref="MapMarker"/>, and
    /// <see cref="MapPopup"/> adapters on <paramref name="host"/>. Sets
    /// <see cref="MapLibreController.PlatformDefaultEngineFactory"/> only on Browser WASM when
    /// <paramref name="interop"/> is <c>null</c> (preserving mock isolation in headless tests).
    /// </summary>
    public static RaviaWebHost UseWebMapLibre(
        this RaviaWebHost host,
        WebMapLibreOptions? options = null,
        IWebMapLibreInterop? interop = null,
        Action? onAfterEvent = null)
    {
        ArgumentNullException.ThrowIfNull(host);
        WebMapLibreOptions resolvedOptions = options ?? WebMapLibreOptions.Default;
        IWebMapLibreInterop? resolvedInterop = ResolveInterop(host, interop, onAfterEvent, isMapLibre: true);
        if (resolvedInterop is null)
        {
            return host;
        }

        if (OperatingSystem.IsBrowser() && interop is null)
        {
            MapLibreController.PlatformDefaultEngineFactory = WebMapLibre.CreateEngineFactory(resolvedOptions, resolvedInterop);
        }

        WebMapOverlayCoordinator overlays = WebMapOverlayCoordinator.GetOrAttach(host);
        HostInteropMux mux = s_muxByHost.GetValue(host, static _ => new HostInteropMux());
        var dispatcher = new ForwardingInterop(resolvedInterop, mux, isMapLibre: true);
        var registry = new WebMapLibreAdapterRegistry(host, dispatcher, resolvedOptions, overlays);
        mux.MapLibreRegistry = registry;
        host.RegisterAdapter<MapLibreView>(registry.RenderMapLibreView);
        return host;
    }

    /// <summary>
    /// Registers the production <see cref="MapView"/> and unified <see cref="MapMarker"/> adapter
    /// on <paramref name="host"/> (replacing prototype <c>WebMediaAdapters.cs</c>) without mutating
    /// <see cref="MapLibreController.PlatformDefaultEngineFactory"/>.
    /// </summary>
    public static RaviaWebHost UseWebMaps(
        this RaviaWebHost host,
        WebMapLibreOptions? options = null,
        IWebMapLibreInterop? interop = null,
        Action? onAfterEvent = null)
    {
        ArgumentNullException.ThrowIfNull(host);
        WebMapLibreOptions resolvedOptions = options ?? WebMapLibreOptions.Default;
        IWebMapLibreInterop? resolvedInterop = ResolveInterop(host, interop, onAfterEvent, isMapLibre: false);
        if (resolvedInterop is null)
        {
            return host;
        }

        WebMapOverlayCoordinator overlays = WebMapOverlayCoordinator.GetOrAttach(host);
        HostInteropMux mux = s_muxByHost.GetValue(host, static _ => new HostInteropMux());
        var dispatcher = new ForwardingInterop(resolvedInterop, mux, isMapLibre: false);
        var registry = new WebMapsAdapterRegistry(host, dispatcher, resolvedOptions, overlays, wireCallbacks: true);
        mux.MapsRegistry = registry;
        host.RegisterAdapter<MapView>(registry.RenderMapView);
        return host;
    }

    private static IWebMapLibreInterop? ResolveInterop(
        RaviaWebHost host,
        IWebMapLibreInterop? explicitInterop,
        Action? onAfterEvent,
        bool isMapLibre)
    {
        HostInteropMux mux = s_muxByHost.GetValue(host, static _ => new HostInteropMux());
        if (isMapLibre)
        {
            mux.MapLibreAfterEvent = onAfterEvent;
        }
        else
        {
            mux.MapsAfterEvent = onAfterEvent;
        }

        IWebMapLibreInterop? resolved = explicitInterop ?? mux.Interop;
        if (resolved is null)
        {
            if (!OperatingSystem.IsBrowser())
            {
                return null;
            }

            resolved = new BrowserWebMapLibreInterop();
        }

        if (!ReferenceEquals(mux.Interop, resolved))
        {
            mux.Interop = resolved;
            resolved.RegisterCallbacks(
                (mapId, kind, msg) =>
                {
                    mux.MapLibreLifecycle?.Invoke(mapId, kind, msg);
                    mux.MapsLifecycle?.Invoke(mapId, kind, msg);
                },
                (mapId, kind, arg) =>
                {
                    mux.MapLibreRealtime?.Invoke(mapId, kind, arg);
                    mux.MapsRealtime?.Invoke(mapId, kind, arg);
                });
            resolved.SetAfterEventCallback(() =>
            {
                if (OperatingSystem.IsBrowser() && host.NeedsFrame && host.Backend is BrowserWebDomBackend dom)
                {
                    dom.RequestDemandFrame();
                }

                mux.MapLibreAfterEvent?.Invoke();
                mux.MapsAfterEvent?.Invoke();
            });
        }

        return resolved;
    }

    private sealed class ForwardingInterop(IWebMapLibreInterop inner, HostInteropMux mux, bool isMapLibre) : IWebMapLibreInterop
    {
        public bool IsSupported => inner.IsSupported;
        public void SetAfterEventCallback(Action? onAfterEvent) => inner.SetAfterEventCallback(onAfterEvent);
        public void RegisterCallbacks(Action<int, int, string?> onLifecycleEvent, Action<int, int, int> onRealtimeEvent)
        {
            if (isMapLibre)
            {
                mux.MapLibreLifecycle = onLifecycleEvent;
                mux.MapLibreRealtime = onRealtimeEvent;
            }
            else
            {
                mux.MapsLifecycle = onLifecycleEvent;
                mux.MapsRealtime = onRealtimeEvent;
            }
        }

        public void CreateMap(int mapId, uint componentId, uint surfaceKey, string optionsJson) => inner.CreateMap(mapId, componentId, surfaceKey, optionsJson);
        public void DestroyMap(int mapId) => inner.DestroyMap(mapId);
        public bool ReadCameraSnapshot(int mapId, Span<double> destination) => inner.ReadCameraSnapshot(mapId, destination);
        public bool ReadPointerSnapshot(int mapId, Span<double> destination) => inner.ReadPointerSnapshot(mapId, destination);
        public bool ReadViewportMetrics(int mapId, Span<double> destination) => inner.ReadViewportMetrics(mapId, destination);
        public void SetInteractionFlags(int mapId, int flagsMask) => inner.SetInteractionFlags(mapId, flagsMask);
        public void SetStyleUrl(int mapId, string styleUrl) => inner.SetStyleUrl(mapId, styleUrl);
        public void SetStyleJson(int mapId, string styleJson) => inner.SetStyleJson(mapId, styleJson);
        public void SetProjection(int mapId, MapProjectionKind projection) => inner.SetProjection(mapId, projection);
        public void MoveCamera(int mapId, int mode, in MapCameraState camera, int durationMs, MapEdgeInsets? padding) => inner.MoveCamera(mapId, mode, in camera, durationMs, padding);
        public void SetPadding(int mapId, in MapEdgeInsets padding, int durationMs) => inner.SetPadding(mapId, in padding, durationMs);
        public void FitBounds(int mapId, GeoBounds bounds, in MapEdgeInsets padding, double? maxZoom, double bearing, double pitch, int durationMs) => inner.FitBounds(mapId, bounds, in padding, maxZoom, bearing, pitch, durationMs);
        public void CancelAnimations(int mapId) => inner.CancelAnimations(mapId);
        public void SetBounds(int mapId, string boundsJson) => inner.SetBounds(mapId, boundsJson);
        public string GetBoundsJson(int mapId) => inner.GetBoundsJson(mapId);
        public string CameraForBoundsJson(int mapId, GeoBounds bounds, in MapEdgeInsets padding, double? maxZoom, double bearing, double pitch) => inner.CameraForBoundsJson(mapId, bounds, in padding, maxZoom, bearing, pitch);
        public string InvokeStyleCommand(int mapId, string commandName, string payloadJson) => inner.InvokeStyleCommand(mapId, commandName, payloadJson);
        public ValueTask<string> QueryClusterAsync(int mapId, int opKind, string sourceId, uint clusterId, uint limit, uint offset, CancellationToken ct = default) => inner.QueryClusterAsync(mapId, opKind, sourceId, clusterId, limit, offset, ct);
        public void AddSpriteImage(int mapId, string imageId, uint width, uint height, Span<byte> rgbaPixels, float pixelRatio, bool sdf) => inner.AddSpriteImage(mapId, imageId, width, height, rgbaPixels, pixelRatio, sdf);
        public void SetTransformRules(int mapId, string headerRulesJson, string queryRulesJson) => inner.SetTransformRules(mapId, headerRulesJson, queryRulesJson);
        public void SetDynamicTransformCallback(int mapId, Func<string, int, string?>? onTransformRequest) => inner.SetDynamicTransformCallback(mapId, onTransformRequest);
        public void SyncOverlayAnchors(int mapId, Span<double> packedAnchors, int anchorCount) => inner.SyncOverlayAnchors(mapId, packedAnchors, anchorCount);
        public void Dispose() => inner.Dispose();
    }
}
