using System.Globalization;
using System.Text;
using System.Text.Json;
using Ravia.Maps;
using Ravia.Web;

namespace Ravia.MapLibre.Web;

/// <summary>
/// Production <see cref="RaviaWebHost"/> adapter for <see cref="MapView"/> (<c>Ravia.Maps</c>),
/// replacing prototype <c>WebMediaAdapters.cs</c> with bidirectional <see cref="MapController"/> sync,
/// base raster/default tile style, hash-gated <c>Polylines</c> GeoJSON line layer, shared
/// <see cref="WebMapOverlayCoordinator"/> <see cref="MapMarker"/> projection, click callbacks,
/// and deterministic post-prune unmount teardown.
/// </summary>
public sealed class WebMapsAdapterRegistry : IDisposable
{
    /// <summary>Default open vector style URL used when <see cref="MapView.TileSource"/> is not an <see cref="HttpMapTileSource"/>.</summary>
    public const string DefaultMapsStyleUrl = "https://tiles.openfreemap.org/styles/liberty";

    private const string PolylineSourceId = "ravia-maps-polylines";
    private const uint WrapperStableKey = 0x574D_5657u; // 'WMVW'
    private const uint MapContainerKey = 0x574D_5643u;  // 'WMVC'
    private const uint OverlayLayerKey = 0x574D_564Fu;  // 'WMVO'
    private static readonly ReadOnlyMemory<byte> s_defaultWrapperClass = "relative w-full h-[360px] rounded-xl overflow-hidden bg-surface"u8.ToArray();
    private static int s_nextSimpleMapId = 100_000;

    private sealed class MountedSimpleMap
    {
        public readonly int MapId;
        public readonly ComponentId ComponentId;
        public readonly MapView View;
        public MapController? Controller;
        public uint LastCameraVersion;
        public ulong LastPolylinesHash;
        public bool HasPolylineLayer;
        public int LastAnchorCount;
        public ulong LastAnchorHash;
        public bool HasSyncedAnchors;
        public bool HasMountedDom;
        public bool LastInteractive = true;

        public MountedSimpleMap(int mapId, ComponentId componentId, MapView view)
        {
            MapId = mapId;
            ComponentId = componentId;
            View = view;
        }
    }

    private readonly RaviaWebHost _host;
    private readonly IWebMapLibreInterop _interop;
    private readonly WebMapLibreOptions _options;
    private readonly WebMapOverlayCoordinator _overlays;
    private readonly List<MountedSimpleMap> _sessions = new(4);
    private readonly double[] _cameraScratch = new double[10];
    private readonly double[] _pointerScratch = new double[6];
    private readonly RaviaCallback _sweepCallback;
    private ComponentId _armedRootId;
    private bool _sweepArmed;
    private bool _disposed;

    internal WebMapsAdapterRegistry(
        RaviaWebHost host,
        IWebMapLibreInterop interop,
        WebMapLibreOptions options,
        WebMapOverlayCoordinator overlays,
        bool wireCallbacks)
    {
        _host = host;
        _interop = interop;
        _options = options;
        _overlays = overlays;
        _sweepCallback = new RaviaCallback(this, static owner => ((WebMapsAdapterRegistry)owner).SweepUnmountedSessions());
        if (wireCallbacks)
        {
            _interop.RegisterCallbacks(OnJsLifecycleEvent, OnJsRealtimeEvent);
        }
    }

    internal void HandleForwardedRealtimeEvent(int mapId, int kind, int arg) => OnJsRealtimeEvent(mapId, kind, arg);

    private void OnJsLifecycleEvent(int mapId, int kind, string? message)
    {
        _ = message;
        if (_disposed || kind != WebMapLibreLifecycleEvents.StyleLoaded || !TryFindByMapId(mapId, out MountedSimpleMap? session) || session is null)
        {
            return;
        }

        if (session.View.Polylines is { Count: > 0 })
        {
            session.LastPolylinesHash = 0UL;
            session.HasPolylineLayer = false;
            SyncPolylinesIfChanged(session, session.View.Polylines);
        }
    }

    internal void RenderMapView(MapView mapView, scoped ref WebTreeBuilder b, ComponentId selfId)
    {
        if (_disposed)
        {
            return;
        }

        if (!TryFindByComponent(selfId.Value, out MountedSimpleMap? session) || session is null)
        {
            int mapId = Interlocked.Increment(ref s_nextSimpleMapId);
            session = new MountedSimpleMap(mapId, selfId, mapView);
            _sessions.Add(session);
        }

        session.Controller = mapView.Controller;
        ArmPostPruneSweep(b.ComponentHost);

        ReadOnlySpan<byte> wrapperClass = b.CurrentChildClassHint.IsEmpty
            ? s_defaultWrapperClass.Span
            : b.CurrentChildClassHint;

        _ = b.OpenElement(
            WebNodeKind.Box,
            selfId.Value,
            WrapperStableKey,
            wrapperClass,
            ariaLabel: mapView.AriaLabel,
            testId: mapView.TestId);

        b.MapView(
            selfId.Value,
            MapContainerKey,
            "w-full h-full"u8,
            ReadOnlySpan<byte>.Empty,
            syncHash: 0UL,
            mapView.AriaLabel,
            mapView.TestId);

        _overlays.BeginCollect(popupHost: null);
        try
        {
            if (mapView.ChildContent.HasValue)
            {
                _ = b.OpenElement(
                    WebNodeKind.Box,
                    selfId.Value,
                    OverlayLayerKey,
                    "absolute inset-0 pointer-events-none overflow-hidden"u8);
                RenderFragment content = mapView.ChildContent;
                b.InvokeFragment(in content);
                b.CloseElement();
            }
        }
        finally
        {
            int anchorCount = _overlays.EndCollectAndPack(out Span<double> packed);
            MapController? ctrl = mapView.Controller;
            GeoPoint center = ctrl?.Center ?? GeoPoint.Zero;
            double zoom = ctrl?.Zoom ?? 2.0;

            if (!session.HasMountedDom)
            {
                session.HasMountedDom = true;
                session.LastCameraVersion = ctrl?.CameraVersion ?? 0u;
                session.LastInteractive = mapView.Interactive;
                _interop.CreateMap(session.MapId, selfId.Value, MapContainerKey, BuildSimpleMapOptionsJson(mapView, center, zoom));
                _interop.SetInteractionFlags(session.MapId, mapView.Interactive ? 0b111111 : 0);
            }
            else
            {
                uint ver = ctrl?.CameraVersion ?? 0u;
                if (ver != session.LastCameraVersion)
                {
                    session.LastCameraVersion = ver;
                    var cam = new MapCameraState(center, zoom, 0.0, 0.0, MapProjectionKind.Mercator).Normalized();
                    _interop.MoveCamera(session.MapId, mode: 0, in cam, durationMs: 0, padding: null);
                }

                if (session.LastInteractive != mapView.Interactive)
                {
                    session.LastInteractive = mapView.Interactive;
                    _interop.SetInteractionFlags(session.MapId, mapView.Interactive ? 0b111111 : 0);
                }
            }

            SyncPolylinesIfChanged(session, mapView.Polylines);

            ulong anchorHash = WebMapOverlayCoordinator.ComputePackedHash(packed, anchorCount);
            if ((anchorCount > 0 || session.LastAnchorCount > 0) &&
                (!session.HasSyncedAnchors || session.LastAnchorCount != anchorCount || session.LastAnchorHash != anchorHash))
            {
                session.HasSyncedAnchors = true;
                session.LastAnchorCount = anchorCount;
                session.LastAnchorHash = anchorHash;
                _interop.SyncOverlayAnchors(session.MapId, packed, anchorCount);
            }
        }

        b.CloseElement();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        for (int i = 0; i < _sessions.Count; i++)
        {
            _interop.DestroyMap(_sessions[i].MapId);
        }

        _sessions.Clear();
    }

    private bool TryFindByComponent(uint componentId, out MountedSimpleMap? session)
    {
        for (int i = 0; i < _sessions.Count; i++)
        {
            MountedSimpleMap s = _sessions[i];
            if (s.ComponentId.Value == componentId)
            {
                session = s;
                return true;
            }
        }

        session = null;
        return false;
    }

    private bool TryFindByMapId(int mapId, out MountedSimpleMap? session)
    {
        for (int i = 0; i < _sessions.Count; i++)
        {
            MountedSimpleMap s = _sessions[i];
            if (s.MapId == mapId)
            {
                if (!_host.Components.IsMounted(s.ComponentId))
                {
                    _sessions.RemoveAt(i);
                    _interop.DestroyMap(s.MapId);
                    session = null;
                    return false;
                }

                session = s;
                return true;
            }
        }

        session = null;
        return false;
    }

    private void OnJsRealtimeEvent(int mapId, int kind, int arg)
    {
        _ = arg;
        if (_disposed || !TryFindByMapId(mapId, out MountedSimpleMap? session) || session is null)
        {
            return;
        }

        if (kind == WebMapLibreRealtimeEvents.CameraUpdate &&
            session.Controller is { } ctrl &&
            _interop.ReadCameraSnapshot(mapId, _cameraScratch))
        {
            ctrl.SetView(new GeoPoint(_cameraScratch[0], _cameraScratch[1]), _cameraScratch[2]);
            session.LastCameraVersion = ctrl.CameraVersion;
            _host.Components.MarkComponentDirty(session.ComponentId);
        }
        else if (kind == WebMapLibreRealtimeEvents.Click &&
                 session.View.OnMapClick.HasValue &&
                 _interop.ReadPointerSnapshot(mapId, _pointerScratch))
        {
            session.View.OnMapClick.Invoke(new GeoPoint(_pointerScratch[0], _pointerScratch[1]));
        }
    }

    private void SyncPolylinesIfChanged(MountedSimpleMap session, IReadOnlyList<MapPolyline>? polylines)
    {
        ulong hash = ComputePolylinesHash(polylines);
        if (hash == session.LastPolylinesHash)
        {
            return;
        }

        session.LastPolylinesHash = hash;
        string geoJson = BuildPolylinesGeoJson(polylines);

        using var ms = new MemoryStream(geoJson.Length + 64);
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("id", PolylineSourceId);
            w.WriteString("geoJson", geoJson);
            w.WriteEndObject();
        }

        string srcPayload = Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
        _ = _interop.InvokeStyleCommand(session.MapId, "setGeoJson", srcPayload);

        if (!session.HasPolylineLayer && polylines is { Count: > 0 })
        {
            session.HasPolylineLayer = true;
            const string layerSpec =
                """{"id":"ravia-maps-polylines-layer","type":"line","source":"ravia-maps-polylines","layout":{"line-join":"round","line-cap":"round"},"paint":{"line-color":["coalesce",["get","color"],"#3b82f6"],"line-width":["coalesce",["get","width"],3.5]}}""";
            using var layerMs = new MemoryStream(layerSpec.Length + 64);
            using (var lw = new Utf8JsonWriter(layerMs))
            {
                lw.WriteStartObject();
                lw.WriteString("layerJson", layerSpec);
                lw.WriteEndObject();
            }

            string layerPayload = Encoding.UTF8.GetString(layerMs.GetBuffer(), 0, (int)layerMs.Length);
            _ = _interop.InvokeStyleCommand(session.MapId, "addLayer", layerPayload);
        }
    }

    private static ulong ComputePolylinesHash(IReadOnlyList<MapPolyline>? polylines)
    {
        if (polylines is null || polylines.Count == 0)
        {
            return 0UL;
        }

        ulong h = 14695981039346656037UL;
        for (int i = 0; i < polylines.Count; i++)
        {
            MapPolyline p = polylines[i];
            h = (h ^ (ulong)p.Points.Length) * 1099511628211UL;
            h = (h ^ (ulong)BitConverter.SingleToUInt32Bits(p.StrokeWidth)) * 1099511628211UL;
            h = (h ^ (ulong)p.StrokeColor.GetHashCode()) * 1099511628211UL;
            h = (h ^ (p.Closed ? 1UL : 0UL)) * 1099511628211UL;
            for (int j = 0; j < p.Points.Length; j++)
            {
                h = (h ^ (ulong)BitConverter.DoubleToInt64Bits(p.Points[j].Latitude)) * 1099511628211UL;
                h = (h ^ (ulong)BitConverter.DoubleToInt64Bits(p.Points[j].Longitude)) * 1099511628211UL;
            }
        }

        return h == 0UL ? 1UL : h;
    }

    private static string BuildPolylinesGeoJson(IReadOnlyList<MapPolyline>? polylines)
    {
        using var ms = new MemoryStream(256);
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("type", "FeatureCollection");
            w.WriteStartArray("features");
            if (polylines is not null)
            {
                for (int i = 0; i < polylines.Count; i++)
                {
                    MapPolyline p = polylines[i];
                    if (p.Points.Length < 2)
                    {
                        continue;
                    }

                    w.WriteStartObject();
                    w.WriteString("type", "Feature");
                    w.WriteStartObject("properties");
                    w.WriteNumber("width", p.StrokeWidth);
                    if (p.StrokeColor.IsLiteral)
                    {
                        uint rgba = p.StrokeColor.LiteralRgba8;
                        byte r = (byte)(rgba >> 24);
                        byte g = (byte)(rgba >> 16);
                        byte bl = (byte)(rgba >> 8);
                        w.WriteString("color", string.Create(CultureInfo.InvariantCulture, $"#{r:X2}{g:X2}{bl:X2}"));
                    }

                    w.WriteEndObject();
                    w.WriteStartObject("geometry");
                    w.WriteString("type", "LineString");
                    w.WriteStartArray("coordinates");
                    for (int j = 0; j < p.Points.Length; j++)
                    {
                        w.WriteStartArray();
                        w.WriteNumberValue(p.Points[j].Longitude);
                        w.WriteNumberValue(p.Points[j].Latitude);
                        w.WriteEndArray();
                    }

                    if (p.Closed)
                    {
                        w.WriteStartArray();
                        w.WriteNumberValue(p.Points[0].Longitude);
                        w.WriteNumberValue(p.Points[0].Latitude);
                        w.WriteEndArray();
                    }

                    w.WriteEndArray();
                    w.WriteEndObject();
                    w.WriteEndObject();
                }
            }

            w.WriteEndArray();
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
    }

    private void ArmPostPruneSweep(ComponentHost components)
    {
        if (_sweepArmed && components.RootId != _armedRootId)
        {
            _sweepArmed = false;
            SweepUnmountedSessions();
        }

        if (!_sweepArmed && _sessions.Count > 0)
        {
            _sweepArmed = true;
            _armedRootId = components.RootId;
            components.EnqueuePostPruneCallback(_sweepCallback);
        }
    }

    private void SweepUnmountedSessions()
    {
        _sweepArmed = false;
        if (_disposed || _sessions.Count == 0)
        {
            return;
        }

        for (int i = _sessions.Count - 1; i >= 0; i--)
        {
            MountedSimpleMap session = _sessions[i];
            if (!_host.Components.IsMounted(session.ComponentId))
            {
                _sessions.RemoveAt(i);
                _interop.DestroyMap(session.MapId);
            }
        }

        if (_sessions.Count > 0)
        {
            ArmPostPruneSweep(_host.Components);
        }
    }

    private string BuildSimpleMapOptionsJson(MapView mapView, GeoPoint center, double zoom)
    {
        string? inlineRasterStyle = TryBuildRasterStyleJson(mapView.TileSource);
        using var ms = new MemoryStream(256);
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            if (!string.IsNullOrEmpty(_options.MapLibreModuleUrl)) w.WriteString("moduleUrl", _options.MapLibreModuleUrl);
            if (!string.IsNullOrEmpty(_options.MapLibreCssUrl)) w.WriteString("cssUrl", _options.MapLibreCssUrl);
            w.WriteBoolean("allowCdnFallback", _options.AllowDefaultCdnFallback);
            w.WriteBoolean("showAttributionControl", _options.ShowAttributionControl);
            if (!string.IsNullOrEmpty(inlineRasterStyle))
            {
                w.WriteString("styleJson", inlineRasterStyle);
            }
            else
            {
                w.WriteString("styleUrl", DefaultMapsStyleUrl);
            }

            w.WriteNumber("lat", center.Latitude);
            w.WriteNumber("lon", center.Longitude);
            w.WriteNumber("zoom", zoom);
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
    }

    private static string? TryBuildRasterStyleJson(IMapTileSource? tileSource)
    {
        if (tileSource is not HttpMapTileSource httpSource)
        {
            return null;
        }

        string sample = httpSource.FormatTileUrl(new MapTileKey(17, 54321, 65432));
        string template = sample
            .Replace("54321", "{x}", StringComparison.Ordinal)
            .Replace("65432", "{y}", StringComparison.Ordinal)
            .Replace("/17/", "/{z}/", StringComparison.Ordinal);

        using var ms = new MemoryStream(256);
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteNumber("version", 8);
            w.WriteStartObject("sources");
            w.WriteStartObject("ravia-raster");
            w.WriteString("type", "raster");
            w.WriteStartArray("tiles");
            w.WriteStringValue(template);
            w.WriteEndArray();
            w.WriteNumber("tileSize", httpSource.TileSize);
            w.WriteNumber("minzoom", httpSource.MinZoom);
            w.WriteNumber("maxzoom", httpSource.MaxZoom);
            if (!string.IsNullOrEmpty(httpSource.Attribution))
            {
                w.WriteString("attribution", httpSource.Attribution);
            }

            w.WriteEndObject();
            w.WriteEndObject();
            w.WriteStartArray("layers");
            w.WriteStartObject();
            w.WriteString("id", "ravia-raster-layer");
            w.WriteString("type", "raster");
            w.WriteString("source", "ravia-raster");
            w.WriteEndObject();
            w.WriteEndArray();
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
    }
}
