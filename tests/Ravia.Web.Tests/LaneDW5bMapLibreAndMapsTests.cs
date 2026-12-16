using Ravia.Bridge;
using Ravia.MapLibre;
using Ravia.MapLibre.Web;
using Ravia.Maps;
using Xunit;

namespace Ravia.Web.Tests;

[Collection("WebZeroGc")]
public sealed class LaneDW5bMapLibreAndMapsTests
{
    private sealed class MapLibreHostComponent : RaviaComponent, IRaviaWebRenderable
    {
        public MapLibreController Controller { get; }
        public bool Mounted = true;
        public bool PopupOpen = true;
        public int ClickCount;
        public List<string> EventOrder { get; } = [];

        public MapLibreHostComponent(MapLibreController controller)
        {
            Controller = controller;
        }

        public void TriggerRender() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b, ComponentId id) { }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId id)
        {
            if (!Mounted)
            {
                return;
            }

            if (!b.TryGetChild(id, 1u, 1u, out MapLibreView? view, out ComponentId viewId))
            {
                view = new MapLibreView();
                viewId = b.MountChild(id, 1u, 1u, view);
            }

            view.Controller = Controller;
            view.StyleUrl = "https://demotiles.maplibre.org/style.json";
            view.OnMapClick = new RaviaCallback<MapLibreTapEvent>(this, static (o, _) =>
            {
                var self = (MapLibreHostComponent)o;
                self.ClickCount++;
                self.EventOrder.Add("OnMapClick");
            });

            var frag = new RenderFragment(this, id, static (object _, scoped ref FrameBuilder _, ComponentId _, uint _) => { });
            b.RegisterWebFragment(in frag, static (object o, scoped ref WebTreeBuilder wb, ComponentId ownerId, uint _) =>
            {
                var self = (MapLibreHostComponent)o;
                if (!wb.TryGetChild(ownerId, 10u, 10u, out MapMarker? m, out ComponentId markerId))
                {
                    m = new MapMarker();
                    markerId = wb.MountChild(ownerId, 10u, 10u, m);
                }

                m.Latitude = 52.2297;
                m.Longitude = 21.0122;
                m.AnchorX = 0.5f;
                m.AnchorY = 1.0f;
                var mFrag = new RenderFragment(o, ownerId, static (object _, scoped ref FrameBuilder _, ComponentId _, uint _) => { }, 11u);
                wb.RegisterWebFragment(in mFrag, static (object _, scoped ref WebTreeBuilder mb, ComponentId oid, uint _) =>
                {
                    mb.Text(oid.Value, 11u, "text-xs"u8, "Warsaw"u8);
                });
                m.ChildContent = mFrag;
                wb.RenderChild(m, markerId, paramsChanged: true);

                if (!wb.TryGetChild(ownerId, 20u, 20u, out MapPopup? popup, out ComponentId popupId))
                {
                    popup = new MapPopup();
                    popupId = wb.MountChild(ownerId, 20u, 20u, popup);
                }

                popup.Latitude = 52.2297;
                popup.Longitude = 21.0122;
                popup.IsOpen = self.PopupOpen;
                popup.CloseOnMapClick = true;
                popup.OnClose = new RaviaCallback(self, static owner =>
                {
                    var hostComp = (MapLibreHostComponent)owner;
                    hostComp.PopupOpen = false;
                    hostComp.EventOrder.Add("PopupClosed");
                    hostComp.TriggerRender();
                });
                var pFrag = new RenderFragment(o, ownerId, static (object _, scoped ref FrameBuilder _, ComponentId _, uint _) => { }, 21u);
                wb.RegisterWebFragment(in pFrag, static (object _, scoped ref WebTreeBuilder pb, ComponentId oid, uint _) =>
                {
                    pb.Text(oid.Value, 21u, "text-xs"u8, "Popup Body"u8);
                });
                popup.ChildContent = pFrag;
                wb.RenderChild(popup, popupId, paramsChanged: true);
            });
            view.ChildContent = frag;
            b.RenderChild(view, viewId, paramsChanged: true);
        }
    }

    private sealed class LegacyMapsHostComponent : RaviaComponent, IRaviaWebRenderable
    {
        public MapController Controller { get; } = new(new GeoPoint(50.0647, 19.9450), 12.0);
        public IMapTileSource? TileSource;
        public IReadOnlyList<MapPolyline>? Polylines;
        public bool Mounted = true;
        public int ClickCount;

        public void TriggerRender() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b, ComponentId id) { }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId id)
        {
            if (!Mounted)
            {
                return;
            }

            if (!b.TryGetChild(id, 1u, 1u, out MapView? view, out ComponentId viewId))
            {
                view = new MapView();
                viewId = b.MountChild(id, 1u, 1u, view);
            }

            view.Controller = Controller;
            view.TileSource = TileSource;
            view.Polylines = Polylines;
            view.OnMapClick = new RaviaCallback<GeoPoint>(this, static (o, _) => ((LegacyMapsHostComponent)o).ClickCount++);
            var frag = new RenderFragment(this, id, static (object _, scoped ref FrameBuilder _, ComponentId _, uint _) => { }, 30u);
            b.RegisterWebFragment(in frag, static (object o, scoped ref WebTreeBuilder wb, ComponentId ownerId, uint _) =>
            {
                if (!wb.TryGetChild(ownerId, 30u, 30u, out MapMarker? m, out ComponentId markerId))
                {
                    m = new MapMarker();
                    markerId = wb.MountChild(ownerId, 30u, 30u, m);
                }

                m.Latitude = 50.0647;
                m.Longitude = 19.9450;
                var mFrag = new RenderFragment(o, ownerId, static (object _, scoped ref FrameBuilder _, ComponentId _, uint _) => { }, 31u);
                wb.RegisterWebFragment(in mFrag, static (object _, scoped ref WebTreeBuilder mb, ComponentId oid, uint _) =>
                {
                    mb.Text(oid.Value, 31u, "text-xs"u8, "Krakow"u8);
                });
                m.ChildContent = mFrag;
                wb.RenderChild(m, markerId, paramsChanged: true);
            });
            view.ChildContent = frag;
            b.RenderChild(view, viewId, paramsChanged: true);
        }
    }

    // MF-2: Full BrowserMapLibreEngine M5c.3 parity (camera, bounds, GeoJSON, clustering,
    // layers/filters/feature-state, sprites, queries, transforms, terrain/sky/light, ResizeObserver, Bridge.Tick(0f))
    [Fact]
    public async Task BrowserMapLibreEngine_FullM5c3ParityAndControllerLifecycle()
    {
        using var interop = new InMemoryWebMapLibreInterop();
        Func<MapLibreOptions, IMapLibreEngine> factory = WebMapLibre.CreateEngineFactory(interop: interop);
        using var controller = new MapLibreController(
            center: new GeoPoint(52.2297, 21.0122),
            zoom: 11.0,
            options: MapLibreOptions.Default,
            engineFactory: factory);

        int styleLoadedCount = 0;
        int mapIdleCount = 0;
        controller.StyleLoaded += () => styleLoadedCount++;
        controller.MapIdle += () => mapIdleCount++;

        var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend, new RaviaBridgeServices());
        host.UseWebMapLibre(interop: interop);
        var hostComp = new MapLibreHostComponent(controller);
        host.MountRoot(hostComp, "#app");
        host.RenderFrame();

        var engine = Assert.IsType<BrowserMapLibreEngine>(controller.Engine);
        Assert.Equal(1, interop.ActiveMapCount);

        int mapId = engine.MapId;
        engine.DrainEventsOnUiThread();
        Assert.True(styleLoadedCount >= 1);

        // Camera & bounds APIs (including FitBounds + SetBounds + GetBoundsAsync + CameraForBoundsAsync)
        controller.JumpTo(new GeoPoint(48.8566, 2.3522), zoom: 12.0, pitch: 20.0, bearing: 15.0);
        controller.EaseTo(new GeoPoint(51.5074, -0.1278), zoom: 10.0, durationMs: 200);
        controller.FlyTo(new GeoPoint(52.2297, 21.0122), zoom: 13.0, durationMs: 300);
        controller.FitBounds(new GeoBounds(52.1, 20.8, 52.3, 21.2), padding: new MapEdgeInsets(16f, 16f, 16f, 16f), maxZoom: 15.0, durationMs: 0);
        controller.SetBounds(new MapCameraBoundsOptions
        {
            MinZoom = 2.0,
            MaxZoom = 18.0,
            MaxBounds = new GeoBounds(49.0, 14.0, 55.0, 24.0),
        });

        GeoBounds visibleBounds = await controller.GetBoundsAsync();
        Assert.True(visibleBounds.MaxLatitude > visibleBounds.MinLatitude);
        MapCameraState fitted = await controller.CameraForBoundsAsync(new GeoBounds(52.1, 20.8, 52.3, 21.2));
        Assert.True(fitted.Zoom > 0);

        // GeoJSON + clustering + layers + filters + feature-state
        const string geoJson = """{"type":"FeatureCollection","features":[{"type":"Feature","id":1,"geometry":{"type":"Point","coordinates":[21.0122,52.2297]},"properties":{"name":"Warsaw"}}]}""";
        await controller.AddGeoJsonSourceAsync("pois", geoJson, new MapGeoJsonSourceOptions { Cluster = true, ClusterRadius = 40 });
        await controller.AddLayerAsync(new MapLayerSpec("pois-layer", MapLayerKind.Circle, "pois", PaintJson: """{"circle-color":"#38bdf8","circle-radius":8}"""));
        await controller.SetPaintPropertyAsync("pois-layer", "circle-radius", "12");
        await controller.SetLayerFilterAsync("pois-layer", """["==",["get","name"],"Warsaw"]""");
        string? prop = await controller.GetLayerPropertyAsync("pois-layer", "circle-radius");
        Assert.Equal("12", prop);
        string? filterProp = await controller.GetLayerPropertyAsync("pois-layer", "filter");
        Assert.Contains("Warsaw", filterProp);

        IReadOnlyList<MapStyleLayerInfo> layers = await controller.ListLayersAsync();
        Assert.Contains(layers, l => l.Id == "pois-layer");
        IReadOnlyList<MapStyleSourceInfo> sources = await controller.ListSourcesAsync();
        Assert.Contains(sources, s => s.Id == "pois");

        var featureTarget = new MapFeatureTarget("pois", FeatureId: "1");
        await controller.SetFeatureStateAsync(featureTarget, """{"selected":true}""");
        string stateJson = await controller.GetFeatureStateAsync(featureTarget);
        Assert.Contains("selected", stateJson);
        await controller.RemoveFeatureStateAsync(featureTarget, "selected");

        // Cluster queries + rendered/source feature queries
        IReadOnlyList<MapSourceFeature> children = await controller.GetClusterChildrenAsync("pois", 1);
        Assert.NotEmpty(children);
        IReadOnlyList<MapSourceFeature> leaves = await controller.GetClusterLeavesAsync("pois", 1, limit: 5, offset: 0);
        Assert.NotEmpty(leaves);
        uint expZoom = await controller.GetClusterExpansionZoomAsync("pois", 1);
        Assert.True(expZoom > 0);

        IReadOnlyList<MapRenderedFeature> rendered = await controller.QueryRenderedFeaturesAsync(100f, 100f);
        Assert.NotEmpty(rendered);
        IReadOnlyList<MapSourceFeature> sourceFeats = await controller.QuerySourceFeaturesAsync("pois");
        Assert.NotEmpty(sourceFeats);

        // Sprites & image sources
        byte[] rgba = new byte[4 * 4 * 4];
        var sprite = new MapImageData(4, 4, rgba);
        await controller.AddImageAsync("pin", sprite);
        Assert.True(await controller.HasImageAsync("pin"));
        await controller.RemoveImageAsync("pin");
        Assert.False(await controller.HasImageAsync("pin"));

        // Transforms & 3D environment
        await engine.SetHttpHeaderRulesAsync([new MapHttpHeaderRule("https://tiles.example/", [new MapHttpHeader("X-Ravia", "1")])]);
        await engine.SetUrlQueryRulesAsync([new MapUrlQueryRule("https://tiles.example/", [new MapUrlQueryParameter("token", "abc")])]);
        await controller.AddRasterDemSourceAsync(new MapRasterDemSourceSpec("dem", "https://dem.example/tiles.json"));
        await controller.SetTerrainAsync(new MapTerrainSpec("dem", Exaggeration: 1.5f));
        MapTerrainSpec? terrain = await controller.GetTerrainAsync();
        Assert.NotNull(terrain);
        Assert.Equal("dem", terrain.Value.SourceId);

        // Offline SQLite regions & native still image must fail with NotSupportedException cleanly
        _ = await Assert.ThrowsAsync<NotSupportedException>(async () => _ = await controller.ListOfflineRegionsAsync());
        _ = await Assert.ThrowsAsync<NotSupportedException>(async () => _ = await controller.RequestStillImageAsync());

        // JS ResizeObserver -> SyncViewportMetrics & camera move lifecycle (WebMapLibreAdapterRegistry auto-ticks Bridge.Tick(0f)!)
        interop.SimulateResize(mapId, 800, 600, 2.0);
        Assert.Equal(800f, controller.ViewportWidth, precision: 1);
        Assert.Equal(600f, controller.ViewportHeight, precision: 1);

        interop.SimulateCameraMove(mapId, new MapCameraState(new GeoPoint(52.23, 21.02), 13.5, 0, 0, MapProjectionKind.Mercator));
        Assert.Equal(13.5, controller.RenderedCamera.Zoom, precision: 2);
        Assert.Equal(13.5, engine.RenderedCamera.Zoom, precision: 2);
        engine.DrainEventsOnUiThread();
        Assert.True(mapIdleCount >= 1);
    }

    // MF-2: Unified <MapMarker> / <MapPopup> across UseWebMapLibre + UseWebMaps (no clobbering!),
    // CloseOnMapClick ordering before OnMapClick, zero SyncMap collision, and post-prune unmount.
    [Fact]
    public void UnifiedMapOverlayCoordinator_DoesNotClobberAcrossUseWebMapLibreAndUseWebMaps()
    {
        var bridge = new RaviaBridgeServices();
        var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend, bridge);
        using var interop = new InMemoryWebMapLibreInterop();

        int mapLibreAfterEvents = 0;
        int mapsAfterEvents = 0;

        // Register BOTH in order: UseWebMapLibre followed by UseWebMaps (must NOT clobber <MapMarker> OR onAfterEvent!)
        host.UseWebMapLibre(interop: interop, onAfterEvent: () => mapLibreAfterEvents++);
        host.UseWebMaps(interop: interop, onAfterEvent: () => mapsAfterEvents++);

        Func<MapLibreOptions, IMapLibreEngine> factory = WebMapLibre.CreateEngineFactory(interop: interop);
        using var controller = new MapLibreController(options: MapLibreOptions.Default, engineFactory: factory);
        var root = new MapLibreHostComponent(controller);
        host.MountRoot(root, "#app");
        host.RenderFrame();

        Assert.Equal(1, interop.ActiveMapCount);

        // MapView WebNode emitted with EMPTY SecondaryPayloadUtf8 so ravia-web-parity.js SyncMap never collides!
        string mapHtml = backend.RenderHtmlSnapshot();
        Assert.Contains("data-ravia-map=\"1\"", mapHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("data-map-sync=", mapHtml, StringComparison.Ordinal);

        // Both MapMarker and MapPopup anchors were synced
        int mapId = ((BrowserMapLibreEngine)controller.Engine).MapId;
        Assert.True(interop.TryGetMap(mapId, out InMemoryWebMapLibreInterop.MapRecord? rec));
        Assert.True(rec!.OverlayAnchorCount >= 2);

        // Click on map -> Popup CloseOnMapClick MUST run BEFORE OnMapClick, and BOTH onAfterEvent callbacks fire!
        interop.SimulatePointerEvent(mapId, WebMapLibreRealtimeEvents.Click, 52.2297, 21.0122, 120f, 120f);
        host.RenderFrame();
        Assert.False(root.PopupOpen);
        Assert.Equal(1, root.ClickCount);
        Assert.Equal(["PopupClosed", "OnMapClick"], root.EventOrder);
        Assert.True(mapLibreAfterEvents > 0);
        Assert.True(mapsAfterEvents > 0);
        // After popup closed, OverlayAnchorCount dropped from 2 -> 1 (stale popup anchor cleared!)
        Assert.Equal(1, rec.OverlayAnchorCount);

        // Unmount destroys map cleanly via post-prune sweep
        root.Mounted = false;
        root.TriggerRender();
        host.RenderFrame();
        Assert.Equal(0, interop.ActiveMapCount);
        Assert.Equal(1, interop.DestroyCount);

        // Verify non-browser MapLibreController passed to MapLibreView is NOT destroyed/recreated on subsequent frames!
        var nonBrowserBackend = new InMemoryWebDomBackend();
        using var nonBrowserHost = new RaviaWebHost(nonBrowserBackend, new RaviaBridgeServices());
        using var nonBrowserInterop = new InMemoryWebMapLibreInterop();
        nonBrowserHost.UseWebMapLibre(interop: nonBrowserInterop);
        using var nonBrowserCtrl = new MapLibreController(
            options: MapLibreOptions.Default,
            engineFactory: _ => new MockMapLibreEngine());
        var nonBrowserRoot = new MapLibreHostComponent(nonBrowserCtrl);
        nonBrowserHost.MountRoot(nonBrowserRoot, "#app");
        nonBrowserHost.RenderFrame();
        int initialDestroys = nonBrowserInterop.DestroyCount;
        for (int i = 0; i < 4; i++)
        {
            nonBrowserRoot.TriggerRender();
            nonBrowserHost.RenderFrame();
        }

        Assert.Equal(initialDestroys, nonBrowserInterop.DestroyCount);
        Assert.Equal(1, nonBrowserInterop.ActiveMapCount);

        // Now verify legacy Ravia.Maps.MapView base tile style (HttpMapTileSource raster + default style),
        // Polylines GeoJSON sync, and unified <MapMarker> adapter!
        var legacyBackend = new InMemoryWebDomBackend();
        using var legacyHost = new RaviaWebHost(legacyBackend, new RaviaBridgeServices());
        using var legacyInterop = new InMemoryWebMapLibreInterop();
        legacyHost.UseWebMaps(interop: legacyInterop);

        var legacyRoot = new LegacyMapsHostComponent
        {
            TileSource = MapTileSources.CreateUrlTemplate(new MapTileOptions
            {
                UrlTemplate = "https://tile.example.org/{z}/{x}/{y}.png",
                Attribution = "© Example Tiles",
            }),
            Polylines =
            [
                new MapPolyline(
                    [new GeoPoint(50.0647, 19.9450), new GeoPoint(52.2297, 21.0122)],
                    ColorToken.FromRgba(59, 130, 246, 255),
                    strokeWidth: 4f),
            ],
        };
        legacyHost.MountRoot(legacyRoot, "#app");
        legacyHost.RenderFrame();
        Assert.Equal(1, legacyInterop.ActiveMapCount);

        // Verify inline raster styleJson & polyline GeoJSON source + line layer were synced!
        InMemoryWebMapLibreInterop.MapRecord? legacyMap = FindSingleMapRecord(legacyInterop);
        Assert.NotNull(legacyMap);
        Assert.Contains("https://tile.example.org/{z}/{x}/{y}.png", legacyMap!.StyleJson);
        Assert.True(legacyMap.Sources.ContainsKey("ravia-maps-polylines"));
        Assert.Contains(legacyMap.Layers, l => l.Id == "ravia-maps-polylines-layer");

        legacyRoot.Mounted = false;
        legacyRoot.TriggerRender();
        legacyHost.RenderFrame();
        Assert.Equal(0, legacyInterop.ActiveMapCount);
    }

    private static InMemoryWebMapLibreInterop.MapRecord? FindSingleMapRecord(InMemoryWebMapLibreInterop interop)
    {
        for (int id = 100_000; id < 100_500; id++)
        {
            if (interop.TryGetMap(id, out InMemoryWebMapLibreInterop.MapRecord? rec))
            {
                return rec;
            }
        }

        return null;
    }
}
