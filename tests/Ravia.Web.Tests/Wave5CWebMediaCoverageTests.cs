using Ravia.Audio;
using Ravia.Audio.Web;
using Ravia.Bridge;
using Ravia.Camera;
using Ravia.Camera.Web;
using Ravia.MapLibre;
using Ravia.MapLibre.Web;
using Ravia.Maps;
using Ravia.Video;
using Ravia.Video.Web;
using Xunit;

namespace Ravia.Web.Tests;

[Collection("WebZeroGc")]
public sealed class Wave5CWebMediaCoverageTests
{
    // =========================================================================
    // 1. Ravia.MapLibre.Web — Queries, Sprites, Image Sources, 3D Environment,
    //    Transforms, Offline/StillImage Guards, Core Camera/Bounds/Projector,
    //    Sources/Layers/FeatureState, Adapter Registries & Overlay Coordinator
    // =========================================================================

    [Fact]
    public async Task MapLibreEngine_QueriesSpritesImageSourcesAnd3dEnvironment()
    {
        using var inner = new InMemoryWebMapLibreInterop();
        using var interop = new WrappingWebMapLibreInterop(inner);
        using var engine = new BrowserMapLibreEngine(interop);

        const string geoJson = """{"type":"FeatureCollection","features":[{"type":"Feature","id":1,"geometry":{"type":"Point","coordinates":[21.0,52.2]},"properties":{"name":"A"}}]}""";
        await engine.AddGeoJsonSourceAsync(
            "pois",
            geoJson,
            new MapGeoJsonSourceOptions
            {
                MinZoom = 0,
                MaxZoom = 18,
                Tolerance = 0.25,
                Buffer = 64,
                LineMetrics = true,
                Cluster = true,
                ClusterRadius = 48,
                ClusterMaxZoom = 14,
                ClusterMinPoints = 2,
                ClusterPropertiesJson = """{"sum":["+",["get","count"]]}""",
            },
            attribution: "© Ravia");

        await engine.AddLayerAsync(new MapLayerSpec(
            "pois-circle",
            MapLayerKind.Circle,
            "pois",
            PaintJson: """{"circle-radius":6}""",
            LayoutJson: """{"visibility":"visible"}""",
            SourceLayer: "poi_sl",
            FilterJson: """["==",["get","name"],"A"]"""));

        // Point + box rendered feature queries (both overloads, with layers + filterJson)
        IReadOnlyList<MapRenderedFeature> ptFeats = await engine.QueryRenderedFeaturesAsync(10f, 20f, ["pois-circle"], """["has","name"]""");
        Assert.Single(ptFeats);
        Assert.Equal("pois-circle", ptFeats[0].LayerId);
        Assert.Equal("pois", ptFeats[0].SourceId);
        Assert.Equal("poi_sl", ptFeats[0].SourceLayer);

        IReadOnlyList<MapRenderedFeature> boxDefault = await engine.QueryRenderedFeaturesInBoxAsync(0f, 0f, 50f, 50f);
        Assert.Single(boxDefault);

        IReadOnlyList<MapRenderedFeature> boxFiltered = await engine.QueryRenderedFeaturesInBoxAsync(0f, 0f, 50f, 50f, ["pois-circle"], """["has","name"]""");
        Assert.Single(boxFiltered);
        Assert.Contains("\"isBox\":true", interop.LastStyleCommandPayload);
        Assert.Contains("\"layers\":[\"pois-circle\"]", interop.LastStyleCommandPayload);
        Assert.Contains("\"filterJson\":", interop.LastStyleCommandPayload);

        // Source feature queries (with sourceLayerIds + filterJson + empty response + invalid arg)
        IReadOnlyList<MapSourceFeature> srcFeats = await engine.QuerySourceFeaturesAsync("pois", ["poi_sl"], """["has","name"]""");
        Assert.Single(srcFeats);
        Assert.Equal("pois", srcFeats[0].SourceId);
        Assert.Contains("\"sourceLayer\":\"poi_sl\"", interop.LastStyleCommandPayload);

        interop.StyleCommandOverrides["queryRendered"] = string.Empty;
        interop.StyleCommandOverrides["querySource"] = string.Empty;
        Assert.Empty(await engine.QueryRenderedFeaturesAsync(5f, 5f));
        Assert.Empty(await engine.QuerySourceFeaturesAsync("pois"));
        _ = interop.StyleCommandOverrides.Remove("queryRendered");
        _ = interop.StyleCommandOverrides.Remove("querySource");

        _ = await Assert.ThrowsAsync<ArgumentException>(async () => _ = await engine.QuerySourceFeaturesAsync(" "));

        // Cluster queries including non-numeric expansion zoom fallback -> 0u and cancelled token
        IReadOnlyList<MapSourceFeature> children = await engine.GetClusterChildrenAsync("pois", 1u);
        Assert.Equal(2, children.Count);
        IReadOnlyList<MapSourceFeature> leaves = await engine.GetClusterLeavesAsync("pois", 1u, limit: 2u, offset: 1u);
        Assert.Equal(2, leaves.Count);
        Assert.Equal(12u, await engine.GetClusterExpansionZoomAsync("pois", 1u));

        interop.ClusterQueryOverride = "invalid-uint";
        Assert.Equal(0u, await engine.GetClusterExpansionZoomAsync("pois", 1u));
        interop.ClusterQueryOverride = string.Empty;
        Assert.Empty(await engine.GetClusterLeavesAsync("pois", 1u));
        interop.ClusterQueryOverride = null;

        // Sprites: padded stride (> Width * 4) exercises CopyTightRgba8 row loop + SDF/PixelRatio
        byte[] paddedPixels = new byte[2 * 16]; // 2x2 RGBA8 with stride 16 (min row = 8)
        paddedPixels[0] = 255;
        paddedPixels[3] = 255;
        paddedPixels[16] = 128;
        paddedPixels[19] = 255;
        var paddedImage = new MapImageData(2u, 2u, paddedPixels, Stride: 16u);
        await engine.AddImageAsync("pin-sdf", paddedImage, new MapStyleImageOptions { PixelRatio = 2f, Sdf = true });
        Assert.True(await engine.HasImageAsync("pin-sdf"));
        await engine.RemoveImageAsync("pin-sdf");
        Assert.False(await engine.HasImageAsync("pin-sdf"));

        // Image sources: tight stride, padded stride, URL, update image, set URL, set/get coordinates, missing key
        var quad1 = new MapImageQuad(
            new GeoPoint(53.0, 20.0),
            new GeoPoint(53.0, 22.0),
            new GeoPoint(51.0, 22.0),
            new GeoPoint(51.0, 20.0));
        var tightImage = new MapImageData(2u, 2u, new byte[2 * 2 * 4]);
        await engine.AddImageSourceAsync("img-tight", quad1, tightImage);
        Assert.Equal(quad1, await engine.GetImageSourceCoordinatesAsync("img-tight"));
        Assert.Contains("data:image/png;base64,", interop.LastStyleCommandPayload);

        await engine.AddImageSourceAsync("img-padded", quad1, paddedImage);
        Assert.Contains("data:image/png;base64,", interop.LastStyleCommandPayload);

        await engine.AddImageSourceFromUrlAsync("img-url", quad1, "https://cdn.example/overlay.png");
        Assert.Equal(quad1, await engine.GetImageSourceCoordinatesAsync("img-url"));

        await engine.UpdateImageSourceImageAsync("img-url", tightImage);
        Assert.Equal("setImageSourceUrl", interop.LastStyleCommandName);
        Assert.Contains("data:image/png;base64,", interop.LastStyleCommandPayload);

        await engine.SetImageSourceUrlAsync("img-url", "https://cdn.example/overlay2.png");
        Assert.Contains("overlay2.png", interop.LastStyleCommandPayload);

        var quad2 = new MapImageQuad(
            new GeoPoint(54.0, 19.0),
            new GeoPoint(54.0, 23.0),
            new GeoPoint(50.0, 23.0),
            new GeoPoint(50.0, 19.0));
        await engine.SetImageSourceCoordinatesAsync("img-url", quad2);
        Assert.Equal(quad2, await engine.GetImageSourceCoordinatesAsync("img-url"));

        _ = await Assert.ThrowsAsync<KeyNotFoundException>(async () => _ = await engine.GetImageSourceCoordinatesAsync("does-not-exist"));

        // 3D Environment: Raster-DEM (Mapbox + Tiles + Attribution, Terrarium + Url), Terrain, Sky, Light
        await engine.AddRasterDemSourceAsync(new MapRasterDemSourceSpec(
            Id: "dem-mapbox",
            Tiles: ["https://dem.example/{z}/{x}/{y}.png"],
            Encoding: MapRasterDemEncoding.Mapbox,
            TileSize: 512,
            MinZoom: 1.0,
            MaxZoom: 15.0,
            Attribution: "© DEM"));
        Assert.Contains("\"encoding\":\"mapbox\"", interop.LastStyleCommandPayload);
        Assert.Contains("\"attribution\":\"", interop.LastStyleCommandPayload);

        await engine.AddRasterDemSourceAsync(new MapRasterDemSourceSpec(
            Id: "dem-terrarium",
            Url: "https://dem.example/terrarium.json",
            Encoding: MapRasterDemEncoding.Terrarium));
        Assert.Contains("\"encoding\":\"terrarium\"", interop.LastStyleCommandPayload);

        Assert.Null(await engine.GetTerrainAsync());
        await engine.SetTerrainAsync(new MapTerrainSpec("dem-mapbox", Exaggeration: 2.25));
        MapTerrainSpec? terrain = await engine.GetTerrainAsync();
        Assert.NotNull(terrain);
        Assert.Equal("dem-mapbox", terrain.Value.SourceId);
        Assert.Equal(2.25, terrain.Value.Exaggeration, precision: 3);

        interop.StyleCommandOverrides["getTerrain"] = """{"source":""}""";
        Assert.Null(await engine.GetTerrainAsync());
        _ = interop.StyleCommandOverrides.Remove("getTerrain");

        await engine.SetTerrainAsync(null);
        Assert.Null(await engine.GetTerrainAsync());

        // Sky: typed fields, raw JSON, null clear
        Assert.Null(await engine.GetSkyAsync());
        await engine.SetSkyAsync(new MapSkySpec(
            SkyColor: "#112233",
            HorizonColor: "#445566",
            FogColor: "#778899",
            SkyHorizonBlend: 0.5,
            HorizonFogBlend: 0.4,
            FogGroundBlend: 0.3,
            AtmosphereBlend: 0.8));
        MapSkySpec? sky = await engine.GetSkyAsync();
        Assert.NotNull(sky);
        Assert.Equal("#112233", sky.Value.SkyColor);
        Assert.Equal("#445566", sky.Value.HorizonColor);
        Assert.Equal("#778899", sky.Value.FogColor);
        Assert.Equal(0.5, sky.Value.SkyHorizonBlend);
        Assert.Equal(0.4, sky.Value.HorizonFogBlend);
        Assert.Equal(0.3, sky.Value.FogGroundBlend);
        Assert.Equal(0.8, sky.Value.AtmosphereBlend);

        await engine.SetSkyAsync(new MapSkySpec(RawJson: """{"sky-color":"#abcdef"}"""));
        MapSkySpec? rawSky = await engine.GetSkyAsync();
        Assert.NotNull(rawSky);
        Assert.Equal("#abcdef", rawSky.Value.SkyColor);

        await engine.SetSkyAsync(null);
        Assert.Null(await engine.GetSkyAsync());

        // Light: typed fields with 3D spherical position, raw JSON, null clear
        Assert.Null(await engine.GetLightAsync());
        await engine.SetLightAsync(new MapLightSpec(
            Anchor: "viewport",
            Color: "#ffffff",
            Intensity: 0.65,
            PositionRadial: 1.5,
            PositionAzimuthal: 180.0,
            PositionPolar: 45.0));
        MapLightSpec? light = await engine.GetLightAsync();
        Assert.NotNull(light);
        Assert.Equal("viewport", light.Value.Anchor);
        Assert.Equal("#ffffff", light.Value.Color);
        Assert.Equal(0.65, light.Value.Intensity);
        Assert.Equal(1.5, light.Value.PositionRadial);
        Assert.Equal(180.0, light.Value.PositionAzimuthal);
        Assert.Equal(45.0, light.Value.PositionPolar);

        await engine.SetLightAsync(new MapLightSpec(RawJson: """{"anchor":"map","intensity":0.3}"""));
        MapLightSpec? rawLight = await engine.GetLightAsync();
        Assert.NotNull(rawLight);
        Assert.Equal("map", rawLight.Value.Anchor);
        Assert.Equal(0.3, rawLight.Value.Intensity);

        await engine.SetLightAsync(null);
        Assert.Null(await engine.GetLightAsync());
    }

    [Fact]
    public async Task MapLibreEngine_TransformsOfflineGuardsAndNetworkStatus()
    {
        using var interop = new InMemoryWebMapLibreInterop();
        var mapOpts = new MapLibreOptions
        {
            HttpHeaderRules =
            [
                new MapHttpHeaderRule(
                    "https://tiles.example/exact",
                    [new MapHttpHeader("X-Exact", "true")],
                    MapUrlMatchMode.Exact,
                    MapResourceKindFlags.Tile),
            ],
            UrlQueryRules =
            [
                new MapUrlQueryRule(
                    "https://tiles.example/**",
                    [new MapUrlQueryParameter("api_key", "secret")],
                    MapUrlMatchMode.Glob,
                    MapResourceKindFlags.Style | MapResourceKindFlags.Tile),
            ],
        };

        Func<MapLibreOptions, IMapLibreEngine> factory = WebMapLibre.CreateEngineFactory(
            options: new WebMapLibreOptions
            {
                MapLibreModuleUrl = "https://cdn.local/maplibre.js",
                MapLibreCssUrl = "https://cdn.local/maplibre.css",
                AllowDefaultCdnFallback = true,
                ShowAttributionControl = true,
                PreserveDrawingBuffer = true,
            },
            interop: interop);

        using var controller = new MapLibreController(options: mapOpts, engineFactory: factory);
        var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend, new RaviaBridgeServices());
        host.UseWebMapLibre(interop: interop);
        var root = new RichMapLibreHostComponent(controller);
        host.MountRoot(root, "#app");
        host.RenderFrame();

        var engine = Assert.IsType<BrowserMapLibreEngine>(controller.Engine);
        Assert.True(interop.TryGetMap(engine.MapId, out InMemoryWebMapLibreInterop.MapRecord? rec));
        Assert.NotNull(rec);
        Assert.Contains("X-Exact", rec!.HeaderRulesJson);
        Assert.Contains("\"exact\":true", rec.HeaderRulesJson);
        Assert.Contains("api_key", rec.QueryRulesJson);
        Assert.Contains("\"exact\":false", rec.QueryRulesJson);

        // Dynamic transforms: URL rewrite + valid/forbidden/invalid header filtering
        await engine.SetUrlTransformAsync((kind, url) => kind == MapResourceKind.Tile ? url + "?signed=1" : null);
        await engine.SetHttpHeaderTransformAsync((_, url) => url.Contains("signed=1", StringComparison.Ordinal)
            ?
            [
                new MapHttpHeader("X-Allowed", "ok"),
                new MapHttpHeader("Host", "forbidden.example"),
                new MapHttpHeader("Bad Header!", "nope"),
                new MapHttpHeader("X-BadValue", "line1\r\nline2"),
            ]
            : null);

        Assert.NotNull(rec.DynamicTransform);
        string? transformed = rec.DynamicTransform!("https://tiles.example/1/2/3.pbf", (int)MapResourceKind.Tile);
        Assert.NotNull(transformed);
        Assert.Contains("signed=1", transformed);
        Assert.Contains("X-Allowed", transformed);
        Assert.DoesNotContain("Host", transformed);
        Assert.DoesNotContain("Bad Header!", transformed);
        Assert.DoesNotContain("X-BadValue", transformed);

        // No-op transform returns null
        string? unchanged = rec.DynamicTransform!("https://tiles.example/style.json", (int)MapResourceKind.Style);
        Assert.Null(unchanged);

        // Clear transforms removes callback and clears rules
        await engine.ClearHttpHeaderTransformAsync();
        Assert.NotNull(rec.DynamicTransform); // URL transform still active
        await engine.ClearUrlTransformAsync();
        Assert.Null(rec.DynamicTransform);
        Assert.Equal("[]", rec.HeaderRulesJson);
        Assert.Equal("[]", rec.QueryRulesJson);

        // Empty rule lists serialize as "[]"
        await engine.SetHttpHeaderRulesAsync([]);
        await engine.SetUrlQueryRulesAsync([]);
        Assert.Equal("[]", rec.HeaderRulesJson);
        Assert.Equal("[]", rec.QueryRulesJson);

        // Network status & offline event handler registration
        engine.AttachOfflineEventHandlers(null, null);
        Assert.Equal(MapNetworkStatus.Online, engine.GetNetworkStatus());
        engine.SetNetworkStatus(MapNetworkStatus.Offline);
        Assert.Equal(MapNetworkStatus.Offline, engine.GetNetworkStatus());
        engine.SetNetworkStatus(MapNetworkStatus.Online);

        // All offline SQLite cache & still-image APIs throw NotSupportedException cleanly
        var def = MapOfflineRegionDefinition.FromBounds("https://demotiles.maplibre.org/style.json", new GeoBounds(50, 19, 53, 22));
        _ = await Assert.ThrowsAsync<NotSupportedException>(() => engine.RunCacheDatabaseOperationAsync(MapCacheDatabaseOperation.Clear));
        _ = await Assert.ThrowsAsync<NotSupportedException>(() => engine.SetMaximumAmbientCacheSizeAsync(1024UL));
        _ = await Assert.ThrowsAsync<NotSupportedException>(() => engine.CreateOfflineRegionAsync(def));
        _ = await Assert.ThrowsAsync<NotSupportedException>(() => engine.GetOfflineRegionAsync(1L));
        _ = await Assert.ThrowsAsync<NotSupportedException>(() => engine.ListOfflineRegionsAsync());
        _ = await Assert.ThrowsAsync<NotSupportedException>(() => engine.MergeOfflineRegionsAsync("/tmp/side.db"));
        _ = await Assert.ThrowsAsync<NotSupportedException>(() => engine.UpdateOfflineRegionMetadataAsync(1L, ReadOnlyMemory<byte>.Empty));
        _ = await Assert.ThrowsAsync<NotSupportedException>(() => engine.GetOfflineRegionStatusAsync(1L));
        _ = await Assert.ThrowsAsync<NotSupportedException>(() => engine.GetOfflineRegionExpiryAsync(1L));
        _ = await Assert.ThrowsAsync<NotSupportedException>(() => engine.SetOfflineRegionObservedAsync(1L, true));
        _ = await Assert.ThrowsAsync<NotSupportedException>(() => engine.SetOfflineRegionDownloadStateAsync(1L, MapOfflineRegionDownloadState.Active));
        _ = await Assert.ThrowsAsync<NotSupportedException>(() => engine.InvalidateOfflineRegionAsync(1L));
        _ = await Assert.ThrowsAsync<NotSupportedException>(() => engine.DeleteOfflineRegionAsync(1L));
        _ = await Assert.ThrowsAsync<NotSupportedException>(() => engine.RequestStillImageAsync(new MapStillImageRequest(Width: 100, Height: 100, ScaleFactor: 1f, StyleUrl: "https://example/style.json")));
    }

    [Fact]
    public async Task MapLibreEngine_SourcesLayersFeatureStateCameraProjectorAndDisposeGuards()
    {
        using var inner = new InMemoryWebMapLibreInterop();
        using var interop = new WrappingWebMapLibreInterop(inner);
        using var engine = new BrowserMapLibreEngine(interop);

        // Non-browser factory with null interop returns UnavailableMapLibreEngine
        IMapLibreEngine unavailable = WebMapLibre.CreateEngineFactory(interop: null)(MapLibreOptions.Default);
        Assert.Equal("UnavailableMapLibreEngine", unavailable.GetType().Name);
        unavailable.Dispose();

        // Viewport size guards & projector edge cases
        engine.SetViewportSize(0f, 400f, 2f); // ignored
        engine.SetViewportSize(640f, 480f, 0f); // dpiScale <= 0 defaults to 1f
        Assert.True(engine.CurrentProjector.TryProject(52.2297, 21.0122, out float px, out float py));
        Assert.True(float.IsFinite(px) && float.IsFinite(py));
        Assert.False(engine.CurrentProjector.TryProject(double.NaN, 21.0, out float badX, out float badY));
        Assert.Equal(0f, badX);
        Assert.Equal(0f, badY);
        GeoPoint unproj = engine.CurrentProjector.Unproject(320f, 240f);
        Assert.True(unproj.IsFinite);
        Assert.True(engine.CurrentProjector.MetersPerPixelAt(52.0) > 0.0);

        // No-op IMapLibreEngine contract methods
        var wakeHost = new CountingInvalidationHost();
        var drained = new List<MapLibreEngineEvent>();
        engine.AttachHost(wakeHost, ev => drained.Add(ev));
        engine.DrainEventsOnUiThread();
        Assert.Empty(drained);
        Assert.Equal(0, wakeHost.RedrawCount);
        engine.PollRetirements(wakeHost);
        engine.DemandFrameOnUiThread();
        engine.NotifySurfacePurged();
        engine.ReduceMemoryUse();
        engine.ClearExternalBacking(wakeHost, default);
        GpuViewportRenderContext dummyCtx = default;
        Assert.False(engine.TryPresentStashedFrame(ref dummyCtx));

        // Unmounted style + projection + camera moves + delta + bounds + fallback GetBounds/CameraForBounds
        engine.SetStyleUrl("https://example/style.json");
        engine.SetStyleJson("""{"version":8,"sources":{},"layers":[]}""");
        engine.SetProjection(MapProjectionKind.Globe);
        Assert.Equal(MapProjectionKind.Globe, engine.RenderedCamera.Projection);

        engine.EaseTo(new MapCameraState(new GeoPoint(52.2, 21.0), 10.0, 15.0, 30.0, MapProjectionKind.Globe), durationMs: 250);
        Assert.False(engine.IsIdle);
        Assert.True(engine.HasPendingWork);
        Assert.Equal(MapLibreFrameAcquireOutcome.ViewChanged, engine.AcquireAndStashFrameOnUiThread());
        Assert.Equal(MapLibreFrameAcquireOutcome.None, engine.AcquireAndStashFrameOnUiThread());

        engine.FlyTo(new MapCameraState(new GeoPoint(50.0, 19.9), 12.0, 0.0, 0.0, MapProjectionKind.Mercator), durationMs: 0);
        Assert.True(engine.IsIdle);

        engine.SetPadding(new MapEdgeInsets(10, 20, 30, 40), durationMs: 100);
        Assert.Equal(new MapEdgeInsets(10, 20, 30, 40), engine.RenderedPadding);

        // FitBounds: invalid bounds no-op, float padding overload, MapEdgeInsets + margin overload
        engine.FitBounds(new GeoBounds(double.NaN, 0, 1, 1), MapEdgeInsets.Zero, maxZoom: 14, bearing: 0, pitch: 0, durationMs: 0);
        engine.FitBounds(new GeoBounds(51.0, 20.0, 52.0, 21.0), paddingPt: 16f, maxZoom: 14.0, bearing: 10.0, pitch: 5.0, durationMs: 0);
        engine.FitBounds(
            new GeoBounds(51.0, 20.0, 52.0, 21.0),
            new MapEdgeInsets(8, 8, 8, 8),
            maxZoom: 14.0,
            bearing: 0.0,
            pitch: 0.0,
            durationMs: 0,
            margin: new MapEdgeInsets(4, 4, 4, 4));

        // ApplyCameraDelta with pan, zoom, bearing, pitch and both 0 and >0 duration
        engine.ApplyCameraDelta(new MapLibreCameraDelta(PanX: 25.0, PanY: -15.0, ZoomDelta: 0.5, BearingDelta: 12.0, PitchDelta: 5.0, DurationMs: 120));
        engine.ApplyCameraDelta(new MapLibreCameraDelta(ZoomDelta: -0.25, DurationMs: 0));
        engine.CancelAnimations();
        Assert.True(engine.IsIdle);

        // SetBounds clamping + ClearMaxBounds
        engine.SetBounds(new MapCameraBoundsOptions
        {
            MinZoom = 5.0,
            MaxZoom = 12.0,
            MinPitch = 0.0,
            MaxPitch = 45.0,
            MaxBounds = new GeoBounds(49.0, 18.0, 54.0, 23.0),
        });
        engine.SetBounds(new MapCameraBoundsOptions { ClearMaxBounds = true });

        // GetBoundsAsync + CameraForBoundsAsync fallback when interop returns empty strings
        interop.ForceEmptyBoundsJson = true;
        GeoBounds fallbackBounds = await engine.GetBoundsAsync();
        Assert.True(fallbackBounds.MaxLatitude >= fallbackBounds.MinLatitude);

        MapCameraState camPt = await engine.CameraForBoundsAsync(new GeoBounds(51.0, 20.0, 52.0, 21.0), paddingPt: 24f, maxZoom: 15.0, bearing: 5.0, pitch: 10.0);
        Assert.True(camPt.Zoom > 0);
        MapCameraState camMargin = await engine.CameraForBoundsAsync(
            new GeoBounds(51.0, 20.0, 52.0, 21.0),
            new MapEdgeInsets(10, 10, 10, 10),
            maxZoom: 15.0,
            bearing: null,
            pitch: null,
            margin: new MapEdgeInsets(5, 5, 5, 5));
        Assert.True(camMargin.Zoom > 0);

        _ = await Assert.ThrowsAsync<ArgumentException>(() =>
            engine.CameraForBoundsAsync(new GeoBounds(double.NaN, 0, 1, 1), MapEdgeInsets.Zero));
        interop.ForceEmptyBoundsJson = false;

        // GeoJSON variants + sync tiling no-op + Vector source + Layers (all kinds, beforeLayerId, move, set/get/remove)
        await engine.SetGeoJsonSourceAsync("g1", """{"type":"FeatureCollection","features":[]}""");
        await engine.SetGeoJsonSourceAsync("g2", """{"type":"FeatureCollection","features":[]}""", new MapGeoJsonSourceOptions { Cluster = false }, attribution: "attr");
        await engine.SetGeoJsonSourceUrlAsync("g3", "https://example/data.geojson", new MapGeoJsonSourceOptions { MaxZoom = 16 }, attribution: "url-attr");
        await engine.SetGeoJsonSourceSynchronousTilingAsync("g1", true);

        await engine.AddVectorSourceAsync(new MapVectorSourceSpec("vec-url", Url: "https://example/tiles.json", MinZoom: 0, MaxZoom: 14));
        await engine.AddVectorSourceAsync(new MapVectorSourceSpec("vec-tiles", Tiles: ["https://example/{z}/{x}/{y}.pbf"], MinZoom: 2, MaxZoom: 16));

        await engine.AddLayerAsync(new MapLayerSpec("bg", MapLayerKind.Background, string.Empty, PaintJson: """{"background-color":"#000"}"""));
        await engine.AddLayerAsync(new MapLayerSpec("fill", MapLayerKind.Fill, "g1", PaintJson: """{"fill-color":"#123"}"""));
        await engine.AddLayerAsync(new MapLayerSpec("line", MapLayerKind.Line, "g1", PaintJson: """{"line-color":"#fff"}""", BeforeLayerId: "fill"));
        await engine.AddLayerAsync(new MapLayerSpec("sym", MapLayerKind.Symbol, "g1"));
        await engine.AddLayerAsync(new MapLayerSpec("rast", MapLayerKind.Raster, "g1"));
        await engine.AddLayerAsync(new MapLayerSpec("ext", MapLayerKind.FillExtrusion, "g1"));
        await engine.AddLayerAsync(new MapLayerSpec("heat", MapLayerKind.Heatmap, "g1"));
        await engine.AddLayerAsync(new MapLayerSpec("hill", MapLayerKind.Hillshade, "g1"));

        await engine.MoveLayerAsync("bg", "line");
        await engine.MoveLayerAsync("bg", beforeLayerId: null);
        await engine.SetLayerPropertyAsync("line", "line-width", "4");
        Assert.Equal("4", await engine.GetLayerPropertyAsync("line", "line-width"));
        await engine.SetLayerPropertyAsync("line", "line-width", null); // removes property
        Assert.Null(await engine.GetLayerPropertyAsync("line", "line-width"));
        await engine.RemoveLayerAsync("hill");
        await engine.RemoveSourceAsync("g3");

        // ListLayers / ListSources empty fallback + all MapStyleSourceKind parsing variants
        interop.StyleCommandOverrides["listLayers"] = string.Empty;
        interop.StyleCommandOverrides["listSources"] = string.Empty;
        Assert.Empty(await engine.ListLayersAsync());
        Assert.Empty(await engine.ListSourcesAsync());

        interop.StyleCommandOverrides["listSources"] =
            """[{"id":"s1","type":"vector","attribution":"","url":""},{"id":"s2","type":"raster","attribution":"","url":""},{"id":"s3","type":"raster-dem","attribution":"","url":""},{"id":"s4","type":"geojson","attribution":"","url":""},{"id":"s5","type":"image","attribution":"","url":""},{"id":"s6","type":"video","attribution":"","url":""},{"id":"s7","type":"custom","attribution":"","url":""}]""";
        IReadOnlyList<MapStyleSourceInfo> parsedSources = await engine.ListSourcesAsync();
        Assert.Equal(7, parsedSources.Count);
        Assert.Equal(MapStyleSourceKind.Vector, parsedSources[0].Kind);
        Assert.Equal(MapStyleSourceKind.Raster, parsedSources[1].Kind);
        Assert.Equal(MapStyleSourceKind.RasterDem, parsedSources[2].Kind);
        Assert.Equal(MapStyleSourceKind.GeoJson, parsedSources[3].Kind);
        Assert.Equal(MapStyleSourceKind.Image, parsedSources[4].Kind);
        Assert.Equal(MapStyleSourceKind.Video, parsedSources[5].Kind);
        Assert.Equal(MapStyleSourceKind.Unknown, parsedSources[6].Kind);
        _ = interop.StyleCommandOverrides.Remove("listLayers");
        _ = interop.StyleCommandOverrides.Remove("listSources");

        // FeatureState across all MapFeatureId kinds (String, UInt64, Int64, Double) + SourceLayer + empty fallback + full remove
        var targets = new[]
        {
            new MapFeatureTarget("vec-url", MapFeatureId.FromString("str-1"), SourceLayer: "roads"),
            new MapFeatureTarget("vec-url", MapFeatureId.FromUInt64(42UL), SourceLayer: "roads"),
            new MapFeatureTarget("vec-url", MapFeatureId.FromInt64(-7L), SourceLayer: "roads"),
            new MapFeatureTarget("vec-url", MapFeatureId.FromDouble(3.5), SourceLayer: "roads"),
        };
        foreach (MapFeatureTarget target in targets)
        {
            await engine.SetFeatureStateAsync(target, """{"hover":true}""");
            Assert.Contains("hover", await engine.GetFeatureStateAsync(target));
            await engine.RemoveFeatureStateAsync(target, stateKey: null);
            Assert.Equal("{}", await engine.GetFeatureStateAsync(target));
        }

        interop.StyleCommandOverrides["getFeatureState"] = string.Empty;
        Assert.Equal("{}", await engine.GetFeatureStateAsync(targets[0]));
        _ = interop.StyleCommandOverrides.Remove("getFeatureState");

        // Dispose idempotency and ObjectDisposedException guards
        engine.Dispose();
        engine.Dispose();
        Assert.False(engine.HasPendingWork);
        _ = Assert.Throws<ObjectDisposedException>(() => engine.SetStyleUrl("https://example/x.json"));
        _ = Assert.Throws<ObjectDisposedException>(() => engine.SetStyleJson("{}"));
        _ = Assert.Throws<ObjectDisposedException>(() => engine.SetProjection(MapProjectionKind.Mercator));
        _ = Assert.Throws<ObjectDisposedException>(() => engine.JumpTo(MapCameraState.Default));
        _ = Assert.Throws<ObjectDisposedException>(() => engine.CancelAnimations());
        _ = await Assert.ThrowsAsync<ObjectDisposedException>(() => engine.GetBoundsAsync());
        _ = await Assert.ThrowsAsync<ObjectDisposedException>(() => engine.QueryRenderedFeaturesAsync(0f, 0f));
        _ = await Assert.ThrowsAsync<ObjectDisposedException>(() => engine.SetTerrainAsync(null));
    }

    [Fact]
    public void MapLibreAndLegacyMapsAdapters_CoverAllPointerLifecycleInteractionOverlaysAndRemount()
    {
        // Calling UseWebMapLibre / UseWebMaps with null interop on non-browser is a safe no-op
        var noopBackend = new InMemoryWebDomBackend();
        using var noopHost = new RaviaWebHost(noopBackend, new RaviaBridgeServices());
        Assert.Same(noopHost, noopHost.UseWebMapLibre(interop: null));
        Assert.Same(noopHost, noopHost.UseWebMaps(interop: null));

        // Rich MapLibreView adapter test: declarative StyleJson, Projection, CameraPadding, all 9 pointer events,
        // lifecycle events (StyleLoadFailed, Error, StyleImageMissing, SourceData), interaction bitmask,
        // MapMarker.Template + >16 anchors buffer growth, MapPopup ShowCloseButton + closed popup, controller swap, remount
        using var interop = new InMemoryWebMapLibreInterop();
        var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend, new RaviaBridgeServices());
        host.UseWebMapLibre(interop: interop);

        Func<MapLibreOptions, IMapLibreEngine> factory = WebMapLibre.CreateEngineFactory(interop: interop);
        using var ctrl1 = new MapLibreController(options: MapLibreOptions.Default, engineFactory: factory);
        using var ctrl2 = new MapLibreController(options: MapLibreOptions.Default, engineFactory: factory);

        var root = new RichMapLibreHostComponent(ctrl1)
        {
            StyleJson = """{"version":8,"sources":{},"layers":[]}""",
            Projection = MapProjectionKind.Globe,
            CameraPadding = new MapEdgeInsets(12, 16, 20, 24),
            ExtraMarkerCount = 18, // > 16 triggers WebMapOverlayCoordinator._packedScratch doubling
        };
        host.MountRoot(root, "#app");
        host.RenderFrame();

        var eng1 = Assert.IsType<BrowserMapLibreEngine>(ctrl1.Engine);
        int mapId1 = eng1.MapId;
        Assert.True(interop.TryGetMap(mapId1, out InMemoryWebMapLibreInterop.MapRecord? rec1));
        Assert.NotNull(rec1);
        Assert.Equal(19, rec1!.OverlayAnchorCount); // 18 markers + 1 open popup
        Assert.Equal(0b1111111, rec1.InteractionFlags); // all 7 interaction flags on

        // Close button rendered in popup DOM
        string html = backend.RenderHtmlSnapshot();
        Assert.Contains("Close popup", html, StringComparison.Ordinal);

        // Toggle interaction flags & WheelZoomMode.Disabled -> exact bitmask update
        root.Interactive = false;
        root.DragPanEnabled = false;
        root.WheelZoomMode = WheelZoomMode.Disabled;
        root.DragRotateEnabled = false;
        root.DoubleClickZoomEnabled = false;
        root.TouchZoomRotateEnabled = false;
        root.KeyboardEnabled = false;
        root.StyleJson = null;
        root.StyleUrl = "https://demotiles.maplibre.org/style.json";
        root.TriggerRender();
        host.RenderFrame();
        Assert.Equal(0, rec1.InteractionFlags);
        Assert.Equal("https://demotiles.maplibre.org/style.json", rec1.StyleUrl);

        // All 9 pointer event kinds dispatch cleanly
        interop.SimulatePointerEvent(mapId1, WebMapLibreRealtimeEvents.Click, 52.0, 21.0, 10f, 10f);
        interop.SimulatePointerEvent(mapId1, WebMapLibreRealtimeEvents.DoubleClick, 52.0, 21.0, 11f, 11f, KeyModifiers.Shift);
        interop.SimulatePointerEvent(mapId1, WebMapLibreRealtimeEvents.ContextMenu, 52.0, 21.0, 12f, 12f);
        interop.SimulatePointerEvent(mapId1, WebMapLibreRealtimeEvents.MouseMove, 52.0, 21.0, 13f, 13f);
        interop.SimulatePointerEvent(mapId1, WebMapLibreRealtimeEvents.MouseEnter, 52.0, 21.0, 14f, 14f);
        interop.SimulatePointerEvent(mapId1, WebMapLibreRealtimeEvents.MouseLeave, 52.0, 21.0, 15f, 15f);
        interop.SimulatePointerEvent(mapId1, WebMapLibreRealtimeEvents.DragStart, 52.0, 21.0, 16f, 16f);
        interop.SimulatePointerEvent(mapId1, WebMapLibreRealtimeEvents.Drag, 52.0, 21.0, 17f, 17f);
        interop.SimulatePointerEvent(mapId1, WebMapLibreRealtimeEvents.DragEnd, 52.0, 21.0, 18f, 18f);
        Assert.Equal(9, root.PointerEvents.Count);

        // Lifecycle events: StyleLoadFailed, Error, StyleImageMissing, SourceData, animated CameraWillChange
        interop.SimulateLifecycleEvent(mapId1, WebMapLibreLifecycleEvents.StyleLoadFailed, "404 style");
        Assert.False(eng1.IsStyleLoaded);
        interop.SimulateLifecycleEvent(mapId1, WebMapLibreLifecycleEvents.Error, "tile error");
        interop.SimulateLifecycleEvent(mapId1, WebMapLibreLifecycleEvents.StyleImageMissing, "missing-icon");
        interop.SimulateLifecycleEvent(mapId1, WebMapLibreLifecycleEvents.SourceData, "pois");
        interop.SimulateCameraMove(mapId1, new MapCameraState(new GeoPoint(52.1, 21.1), 11.5), emitIdle: true, isAnimated: true);
        Assert.Contains("missing-icon", root.MissingImages);
        Assert.Contains("pois", root.SourceDataIds);
        Assert.True(root.ErrorCount >= 1);

        // Controller swap tears down old map and mounts new controller's map
        root.Controller = ctrl2;
        root.TriggerRender();
        host.RenderFrame();
        Assert.Equal(1, interop.ActiveMapCount);
        Assert.Equal(1, interop.DestroyCount);

        // Root swap (Components.Clear + new MountRoot) sweeps old map cleanly
        host.Components.Clear();
        var rootB = new RichMapLibreHostComponent(null); // null controller -> owned internal controller
        host.MountRoot(rootB, "#app");
        host.RenderFrame();
        Assert.Equal(1, interop.ActiveMapCount);
        Assert.Equal(2, interop.DestroyCount);

        // Legacy Ravia.Maps.MapView: default style URL, bidirectional camera sync, Interactive toggle,
        // closed polyline + <2-point polyline ignored + style reload resync + click callback + remount sweep
        using var legacyInterop = new InMemoryWebMapLibreInterop();
        var legacyBackend = new InMemoryWebDomBackend();
        using var legacyHost = new RaviaWebHost(legacyBackend, new RaviaBridgeServices());
        legacyHost.UseWebMaps(
            options: new WebMapLibreOptions { MapLibreModuleUrl = "/vendor/ml.js", MapLibreCssUrl = "/vendor/ml.css" },
            interop: legacyInterop);

        var legacyRoot = new LegacyMapsExtendedHostComponent
        {
            Polylines =
            [
                new MapPolyline([new GeoPoint(50.0, 19.0)], ColorToken.FromRgba(255, 0, 0, 255)), // < 2 pts skipped
                new MapPolyline(
                    [new GeoPoint(50.0, 19.0), new GeoPoint(51.0, 20.0), new GeoPoint(50.5, 20.5)],
                    ColorToken.FromRgba(16, 185, 129, 255),
                    strokeWidth: 3f,
                    closed: true),
            ],
        };
        legacyHost.MountRoot(legacyRoot, "#app");
        legacyHost.RenderFrame();

        InMemoryWebMapLibreInterop.MapRecord? legacyRec = FindSingleSimpleMap(legacyInterop);
        Assert.NotNull(legacyRec);
        Assert.Equal(WebMapsAdapterRegistry.DefaultMapsStyleUrl, legacyRec!.StyleUrl);
        Assert.Equal(0b111111, legacyRec.InteractionFlags);

        // C# controller move -> MoveCamera; Interactive false -> flags 0
        legacyRoot.Controller.SetView(new GeoPoint(52.23, 21.01), 14.0);
        legacyRoot.Interactive = false;
        legacyRoot.TriggerRender();
        legacyHost.RenderFrame();
        Assert.Equal(14.0, legacyRec.Camera.Zoom, precision: 2);
        Assert.Equal(0, legacyRec.InteractionFlags);

        // JS CameraUpdate -> updates C# MapController; JS Click -> fires OnMapClick; StyleLoaded -> re-syncs polylines
        legacyInterop.SimulateCameraMove(legacyRec.MapId, new MapCameraState(new GeoPoint(53.0, 22.0), 9.5), emitIdle: false);
        Assert.Equal(9.5, legacyRoot.Controller.Zoom, precision: 2);
        legacyInterop.SimulatePointerEvent(legacyRec.MapId, WebMapLibreRealtimeEvents.Click, 53.0, 22.0, 50f, 50f);
        Assert.Equal(1, legacyRoot.ClickCount);
        legacyInterop.SimulateStyleLoaded(legacyRec.MapId);
        Assert.True(legacyRec.Sources.ContainsKey("ravia-maps-polylines"));

        // Clear polylines -> updates GeoJSON source to empty FeatureCollection
        legacyRoot.Polylines = null;
        legacyRoot.TriggerRender();
        legacyHost.RenderFrame();
        Assert.Contains("\"features\":[]", legacyRec.Sources["ravia-maps-polylines"].DataJson);

        // Remount clears prior legacy map
        legacyHost.Components.Clear();
        var legacyRoot2 = new LegacyMapsExtendedHostComponent();
        legacyHost.MountRoot(legacyRoot2, "#app");
        legacyHost.RenderFrame();
        Assert.Equal(1, legacyInterop.ActiveMapCount);
        Assert.Equal(1, legacyInterop.DestroyCount);
    }

    // =========================================================================
    // 2. Ravia.Camera.Web — BrowserCameraSession, BrowserCameraService,
    //    WebCameraBlobStore, RaviaCameraWebExtensions
    // =========================================================================

    [Fact]
    public async Task CameraSessionAndService_CoversDeviceSwitchingTorchRecordingLimitsErrorsAndExtensions()
    {
        try
        {
            using var inner = new InMemoryWebCameraInterop();
            using var interop = new WrappingWebCameraInterop(inner);

            // Custom devices + unsupported path
            inner.SetDevices(
            [
                new CameraDeviceInfo("cam-back", "Back Wide", CameraFacing.Back, HasTorch: true),
                new CameraDeviceInfo("cam-front", "Front Wide", CameraFacing.Front, HasTorch: false),
            ]);

            using var service = new BrowserCameraService(interop, new WebCameraOptions { MaxRetainedBlobs = 3 });
            Assert.True(service.IsSupported);
            Assert.Equal(2, (await service.RefreshDevicesAsync()).Count);

            // Unsupported interop -> RefreshDevicesAsync returns empty; session transitions to Unavailable
            inner.IsSupported = false;
            Assert.Empty(await service.RefreshDevicesAsync());
            using (ICameraSession unsupSession = service.CreateSession(new CameraOptions { CaptureModes = CameraCaptureModes.Photo | CameraCaptureModes.Video }))
            {
                Assert.Equal(CameraCapabilities.None, unsupSession.Capabilities);
                await unsupSession.StartAsync();
                Assert.Equal(CameraState.Unavailable, unsupSession.State);
            }

            inner.IsSupported = true;
            _ = await service.RefreshDevicesAsync();

            // Preview-only session: Photo and Video capture return Unsupported; idle returns NotRunning
            using (var previewSession = Assert.IsType<BrowserCameraSession>(service.CreateSession(new CameraOptions(EnableTorch: true))))
            {
                Assert.Equal(CameraPreviewMode.GpuViewport, previewSession.ActivePreviewMode);
                Assert.Equal(CameraFrameOrientation.Upright, previewSession.FrameOrientation);
                Assert.Null(previewSession.PreviewViewport);
                Assert.Null(previewSession.UnderlaySurface);
                Assert.False(previewSession.TrySetTorch(true));
                Assert.False(await previewSession.SwitchDeviceAsync("cam-front"));
                Assert.Equal(CameraCaptureStatus.NotRunning, (await previewSession.CapturePhotoAsync()).Status);
                Assert.Equal(CameraCaptureStatus.NotRunning, await previewSession.StartRecordingAsync(new CameraRecordingOptions()));
                Assert.Equal(CameraCaptureStatus.NotRunning, (await previewSession.StopRecordingAsync()).Status);

                await previewSession.StartAsync();
                await previewSession.StartAsync(); // idempotent when already Running
                Assert.Equal(CameraState.Running, previewSession.State);
                Assert.Equal("cam-back", previewSession.ActiveDeviceId);
                Assert.NotEqual(CameraCapabilities.None, previewSession.Capabilities & CameraCapabilities.Flash);
                Assert.True(previewSession.TrySetTorch(true));
                Assert.Equal(CameraCaptureStatus.Unsupported, (await previewSession.CapturePhotoAsync()).Status);
                Assert.Equal(CameraCaptureStatus.Unsupported, await previewSession.StartRecordingAsync(new CameraRecordingOptions()));

                // Device switching: empty/unknown returns false; valid switches active device
                Assert.False(await previewSession.SwitchDeviceAsync(" "));
                Assert.False(await previewSession.SwitchDeviceAsync("no-such-device"));
                Assert.True(await previewSession.SwitchDeviceAsync("cam-front"));
                Assert.Equal("cam-front", previewSession.ActiveDeviceId);
                Assert.False(previewSession.TrySetTorch(true)); // front has no torch

                // Empty barcode value is ignored cleanly
                int barcodeEvents = 0;
                previewSession.BarcodeDetected += _ => barcodeEvents++;
                inner.SimulateBarcode(previewSession.SessionId, BarcodeFormat.QrCode, string.Empty);
                Assert.Equal(0, barcodeEvents);

                // StopAsync transitions to Idle
                await previewSession.StopAsync();
                Assert.Equal(CameraState.Idle, previewSession.State);
            }

            // PermissionDenied + malformed/empty JSON + throwing StartSessionAsync -> Faulted
            inner.NextStartState = CameraState.PermissionDenied;
            using (ICameraSession deniedSession = service.CreateSession(new CameraOptions()))
            {
                await deniedSession.StartAsync();
                Assert.Equal(CameraState.PermissionDenied, deniedSession.State);
            }

            inner.NextStartState = CameraState.Running;

            interop.StartSessionOverride = string.Empty;
            using (ICameraSession emptyJsonSession = service.CreateSession(new CameraOptions()))
            {
                await emptyJsonSession.StartAsync();
                Assert.Equal(CameraState.Faulted, emptyJsonSession.State);
            }

            interop.StartSessionOverride = "{not-json";
            using (ICameraSession badJsonSession = service.CreateSession(new CameraOptions()))
            {
                await badJsonSession.StartAsync();
                Assert.Equal(CameraState.Faulted, badJsonSession.State);
            }

            interop.StartSessionOverride = null;
            interop.ThrowOnStartSession = true;
            using (ICameraSession throwingSession = service.CreateSession(new CameraOptions()))
            {
                _ = await Assert.ThrowsAsync<InvalidOperationException>(async () => await throwingSession.StartAsync());
                Assert.Equal(CameraState.Faulted, throwingSession.State);
            }

            interop.ThrowOnStartSession = false;

            // Photo error paths & video recording qualities, limits, busy, failures, and disposal with pending stop
            using (var capSession = Assert.IsType<BrowserCameraSession>(service.CreateSession(new CameraOptions
            {
                CaptureModes = CameraCaptureModes.Photo | CameraCaptureModes.Video,
            })))
            {
                await capSession.StartAsync();

                interop.CapturePhotoOverride = string.Empty;
                CameraPhotoResult emptyPhoto = await capSession.CapturePhotoAsync(new CameraPhotoOptions(Quality: 0.75f));
                Assert.Equal(CameraCaptureStatus.Failed, emptyPhoto.Status);

                interop.CapturePhotoOverride = "{malformed";
                CameraPhotoResult badPhoto = await capSession.CapturePhotoAsync();
                Assert.Equal(CameraCaptureStatus.Failed, badPhoto.Status);

                interop.CapturePhotoOverride = """{"status":6,"error":"canvas failed"}""";
                CameraPhotoResult errPhoto = await capSession.CapturePhotoAsync();
                Assert.Equal(CameraCaptureStatus.Failed, errPhoto.Status);
                Assert.Equal("canvas failed", errPhoto.ErrorMessage);
                interop.CapturePhotoOverride = null;

                // StartRecording with Low/Medium/High quality + MaxDuration + MaxFileSizeBytes + Busy + SwitchDevice blocked
                Assert.Equal(
                    CameraCaptureStatus.Succeeded,
                    await capSession.StartRecordingAsync(new CameraRecordingOptions(
                        IncludeAudio: true,
                        MaxDuration: TimeSpan.FromSeconds(10),
                        MaxFileSizeBytes: 1_000_000,
                        Quality: CameraVideoQuality.Low)));
                Assert.Equal(CameraCaptureStatus.Busy, await capSession.StartRecordingAsync(new CameraRecordingOptions()));
                Assert.False(await capSession.SwitchDeviceAsync("cam-front")); // blocked while recording

                CameraRecordingResult? limitResult = null;
                capSession.RecordingCompleted += r => limitResult = r;
                inner.SimulateRecordingLimitReached(capSession.SessionId, CameraRecordingStopReason.MaxDurationReached, 10_000);
                Assert.NotNull(limitResult);
                Assert.Equal(CameraRecordingStopReason.MaxDurationReached, limitResult!.StopReason);
                Assert.Equal(MicrophoneClient.None, MicrophoneArbiter.Shared.Owner);

                // Medium quality + MaxFileSizeReached
                Assert.Equal(
                    CameraCaptureStatus.Succeeded,
                    await capSession.StartRecordingAsync(new CameraRecordingOptions(IncludeAudio: false, Quality: CameraVideoQuality.Medium)));
                inner.SimulateRecordingLimitReached(capSession.SessionId, CameraRecordingStopReason.MaxFileSizeReached, 4_000);
                Assert.Equal(CameraRecordingStopReason.MaxFileSizeReached, limitResult.StopReason);

                // Error stop reason
                Assert.Equal(
                    CameraCaptureStatus.Succeeded,
                    await capSession.StartRecordingAsync(new CameraRecordingOptions(IncludeAudio: false, Quality: CameraVideoQuality.High)));
                inner.SimulateRecordingLimitReached(capSession.SessionId, CameraRecordingStopReason.Error, 500);
                Assert.Equal(CameraCaptureStatus.Failed, limitResult.Status);
                Assert.Equal(CameraRecordingStopReason.Error, limitResult.StopReason);

                // Non-succeeded StartRecordingAsync releases MicrophoneArbiter
                inner.NextRecordingStartStatus = CameraCaptureStatus.PermissionDenied;
                Assert.Equal(
                    CameraCaptureStatus.PermissionDenied,
                    await capSession.StartRecordingAsync(new CameraRecordingOptions(IncludeAudio: true)));
                Assert.Equal(MicrophoneClient.None, MicrophoneArbiter.Shared.Owner);
                inner.NextRecordingStartStatus = CameraCaptureStatus.Succeeded;

                // Throwing StartRecordingAsync releases MicrophoneArbiter
                interop.ThrowOnStartRecording = true;
                _ = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                    _ = await capSession.StartRecordingAsync(new CameraRecordingOptions(IncludeAudio: true)));
                Assert.Equal(MicrophoneClient.None, MicrophoneArbiter.Shared.Owner);
                interop.ThrowOnStartRecording = false;

                // StopRecording returning false cleans up state and arbiter
                Assert.Equal(
                    CameraCaptureStatus.Succeeded,
                    await capSession.StartRecordingAsync(new CameraRecordingOptions(IncludeAudio: true)));
                interop.ForceStopRecordingFalse = true;
                CameraRecordingResult stopFalse = await capSession.StopRecordingAsync();
                Assert.Equal(CameraCaptureStatus.NotRunning, stopFalse.Status);
                Assert.Equal(MicrophoneClient.None, MicrophoneArbiter.Shared.Owner);
                interop.ForceStopRecordingFalse = false;
                _ = inner.StopRecording(capSession.SessionId); // clean inner mock state

                // Malformed & empty OnRecordingStopped payloads
                interop.FireRawRecordingStopped(capSession.SessionId, (int)CameraRecordingStopReason.Error, string.Empty);
                Assert.Equal(CameraCaptureStatus.Failed, limitResult.Status);
                interop.FireRawRecordingStopped(capSession.SessionId, (int)CameraRecordingStopReason.Error, "{bad");
                Assert.Equal(CameraCaptureStatus.Failed, limitResult.Status);

                // Custom StateChanged detail event
                interop.FireRawSessionEvent(capSession.SessionId, WebCameraEvents.StateChanged, (int)CameraState.Paused);
                Assert.Equal(CameraState.Paused, capSession.State);
                interop.FireRawSessionEvent(capSession.SessionId, WebCameraEvents.StateChanged, (int)CameraState.Running);
                Assert.Equal(CameraState.Running, capSession.State);
            }

            // RaviaAppBuilder.UseWebCamera + RaviaBridgeServices.UseWebCamera(null) + SetWebCameraAfterEventCallback
            var noopBridge = new RaviaBridgeServices();
            Assert.Same(noopBridge, noopBridge.UseWebCamera(interop: null));

            int appWakeups = 0;
            RaviaAppConfiguration cfg = RaviaAppBuilder.Create()
                .UseWebCamera(new WebCameraOptions { MaxRetainedBlobs = 4 }, inner, () => appWakeups++)
                .BuildConfiguration();
            using var pluginBridge = new RaviaBridgeServices();
            using var extTex = new ExternalTextureHost();
            var hostCtx = new MinimalBridgeHostContext();
            var disposables = new List<IDisposable>();
            _ = cfg.ApplyToHost(hostCtx, pluginBridge, extTex, disposables);

            Assert.True(pluginBridge.TryGetService<ICameraService>(out ICameraService? appCam));
            Assert.IsType<BrowserCameraService>(appCam);
            Assert.True(pluginBridge.TryGetService<IWebCameraBlobStore>(out IWebCameraBlobStore? appStore));
            Assert.Equal(4, appStore!.MaxRetainedBlobs);

            int replacedWakeups = 0;
            _ = pluginBridge.SetWebCameraAfterEventCallback(() => replacedWakeups++);
            inner.SimulateLateRecordingStopped(9999, "orphan-after-replace.webm");
            Assert.Equal(0, appWakeups);
            Assert.Equal(1, replacedWakeups);
            Assert.Contains("orphan-after-replace.webm", inner.RevokedBlobIds);

            // Disposing BrowserCameraService with ownsInterop=true disposes sessions and interop; CreateSession throws
            var ownedInterop = new InMemoryWebCameraInterop();
            var ownedService = new BrowserCameraService(ownedInterop, ownsInterop: true);
            ICameraSession childSess = ownedService.CreateSession(new CameraOptions());
            await childSess.StartAsync();
            ownedService.Dispose();
            ownedService.Dispose();
            _ = Assert.Throws<ObjectDisposedException>(() => _ = ownedService.CreateSession(new CameraOptions()));
            Assert.Equal(0, ownedInterop.ActiveSessionCount);
        }
        finally
        {
            _ = MicrophoneArbiter.Shared.Release(MicrophoneClient.CameraRecording);
        }
    }

    [Fact]
    public async Task WebCameraBlobStore_CoversClampingRevokeRevokeAllDownloadAndMissingUriPaths()
    {
        using var interop = new InMemoryWebCameraInterop();
        using var clampedLow = new WebCameraBlobStore(interop, maxRetainedBlobs: 0);
        Assert.Equal(1, clampedLow.MaxRetainedBlobs);
        using var clampedHigh = new WebCameraBlobStore(interop, maxRetainedBlobs: 999);
        Assert.Equal(256, clampedHigh.MaxRetainedBlobs);

        // Missing/empty URIs behave safely
        Assert.False(clampedLow.TryGetObjectUrl(string.Empty, out string? emptyUrl));
        Assert.Null(emptyUrl);
        Assert.False(clampedLow.TryGetObjectUrl("ravia-camera-blob://missing.jpg", out string? missingUrl));
        Assert.Null(missingUrl);
        Assert.Null(await clampedLow.ReadBytesAsync(string.Empty));
        Assert.Null(await clampedLow.ReadBytesAsync("ravia-camera-blob://missing.jpg"));
        Assert.False(clampedLow.Download(string.Empty));
        Assert.False(clampedLow.Download("ravia-camera-blob://missing.jpg"));
        clampedLow.Revoke(string.Empty);
        clampedLow.Revoke("ravia-camera-blob://missing.jpg");

        // Register real captured photos via BrowserCameraService, exercise custom Download filename, Revoke, RevokeAll
        using var service = new BrowserCameraService(interop, new WebCameraOptions { MaxRetainedBlobs = 4 });
        using ICameraSession session = service.CreateSession(new CameraOptions { CaptureModes = CameraCaptureModes.Photo });
        await session.StartAsync();

        CameraPhotoResult p1 = await session.CapturePhotoAsync();
        CameraPhotoResult p2 = await session.CapturePhotoAsync();
        Assert.Equal(2, service.BlobStore.RetainedCount);
        Assert.True(service.BlobStore.Download(p1.FilePath!, "custom-photo.jpg"));
        Assert.Single(interop.DownloadedBlobIds);

        service.BlobStore.Revoke(p1.FilePath!);
        Assert.Equal(1, service.BlobStore.RetainedCount);
        Assert.False(service.BlobStore.TryGetObjectUrl(p1.FilePath!, out string? revokedUrl));
        Assert.Null(revokedUrl);

        service.BlobStore.RevokeAll();
        Assert.Equal(0, service.BlobStore.RetainedCount);
        Assert.Equal(2, interop.RevokedBlobIds.Count);
        Assert.False(service.BlobStore.TryGetObjectUrl(p2.FilePath!, out string? revokedUrl2));
        Assert.Null(revokedUrl2);
    }

    // =========================================================================
    // 3. Ravia.Audio.Web — BrowserAudioPlayer, BrowserSoundEffects,
    //    BrowserAudioSession, BrowserNowPlaying, BrowserAudioCapture, Extensions
    // =========================================================================

    [Fact]
    public async Task AudioPlayer_CoversSourcesVolumeRateLoopSeekStopErrorEndedAndDispose()
    {
        using var inner = new InMemoryWebAudioInterop();
        using var interop = new WrappingWebAudioInterop(inner);
        inner.MarkUrlNotFound("/audio/missing.mp3");

        using var service = new BrowserAudioService(interop);
        using IAudioPlayer player = service.CreatePlayer(new AudioPlayerOptions(TimeSpan.FromMilliseconds(100)));
        var browserPlayer = Assert.IsType<BrowserAudioPlayer>(player);

        // WebAudioMediaSource variants: asset://, relative with custom origin, absolute https://, local file
        AudioMediaSource assetSrc = WebAudioMediaSource.FromUrl("asset://DemoPkg/audio/theme.mp3");
        Assert.True(await player.OpenAsync(assetSrc));
        Assert.Equal("/_content/DemoPkg/audio/theme.mp3", inner.GetPlayerUrl(browserPlayer.PlayerId));

        AudioMediaSource customOriginSrc = WebAudioMediaSource.FromUrl("tracks/song.ogg", baseOrigin: "https://media.example/");
        Assert.True(await player.OpenAsync(customOriginSrc));
        Assert.Equal("https://media.example/tracks/song.ogg", inner.GetPlayerUrl(browserPlayer.PlayerId));

        AudioMediaSource httpsSrc = WebAudioMediaSource.FromUrl("https://cdn.example/live.mp3");
        Assert.True(await player.OpenAsync(httpsSrc));
        Assert.Equal("https://cdn.example/live.mp3", inner.GetPlayerUrl(browserPlayer.PlayerId));

        AudioMediaSource fileSrc = AudioMediaSource.FromFile("/tmp/sample-audio.wav");
        Assert.True(await player.OpenAsync(fileSrc));
        Assert.Equal(fileSrc.Uri.LocalPath, inner.GetPlayerUrl(browserPlayer.PlayerId));

        // Volume / Rate clamping, Loop suppression vs Ended, Seek clamping (NaN / negative), Stop
        player.Volume = 2.5f;
        Assert.Equal(1f, player.Volume);
        player.Volume = -1f;
        Assert.Equal(0f, player.Volume);

        player.Rate = 5f;
        Assert.Equal(2f, player.Rate);
        player.Rate = 0.1f;
        Assert.Equal(0.5f, player.Rate);

        player.Play();
        Assert.Equal(AudioPlayerState.Playing, player.State);
        Assert.Equal(120.0, player.DurationSeconds, precision: 2);

        player.Seek(double.NaN);
        Assert.Equal(0.0, player.PositionSeconds, precision: 2);
        player.Seek(-10.0);
        Assert.Equal(0.0, player.PositionSeconds, precision: 2);
        player.Seek(33.5);
        Assert.Equal(33.5, player.PositionSeconds, precision: 2);

        player.Loop = true;
        Assert.True(player.Loop);
        inner.SimulatePlayerEnded(browserPlayer.PlayerId);
        Assert.Equal(AudioPlayerState.Playing, player.State); // looping stays playing

        player.Loop = false;
        inner.SimulatePlayerEnded(browserPlayer.PlayerId);
        Assert.Equal(AudioPlayerState.Ended, player.State);

        player.Play();
        player.Stop();
        Assert.Equal(AudioPlayerState.Ready, player.State);
        Assert.Equal(0.0, player.PositionSeconds, precision: 2);

        // Error paths: missing URL & explicit error & silent false OpenPlayerAsync
        Assert.False(await player.OpenAsync(WebAudioMediaSource.FromUrl("/audio/missing.mp3")));
        Assert.Equal(AudioPlayerState.Failed, player.State);
        Assert.NotNull(player.LastError);
        Assert.Equal(4, player.LastError!.Value.Code);

        interop.ForceOpenPlayerFalseSilently = true;
        Assert.False(await player.OpenAsync(WebAudioMediaSource.FromUrl("/audio/silent-fail.mp3")));
        Assert.Equal(AudioPlayerState.Failed, player.State);
        Assert.Equal(-1, player.LastError!.Value.Code);
        interop.ForceOpenPlayerFalseSilently = false;

        inner.SimulatePlayerError(browserPlayer.PlayerId, 3);
        Assert.Equal(3, player.LastError!.Value.Code);

        // Dispose idempotency & post-dispose safety
        player.Dispose();
        player.Dispose();
        Assert.Equal(0, inner.ActivePlayerCount);
        player.Play();
        player.Pause();
        player.Stop();
        player.Seek(5.0);
        player.Volume = 0.5f;
        player.Rate = 1.2f;
        player.Loop = true;
        _ = await Assert.ThrowsAsync<ObjectDisposedException>(async () => _ = await player.OpenAsync(httpsSrc));
    }

    [Fact]
    public async Task SoundEffectsSessionNowPlayingAndService_CoversAllEdgeCasesAndExtensions()
    {
        using var inner = new InMemoryWebAudioInterop();
        using var interop = new WrappingWebAudioInterop(inner);
        inner.ConfigureClip("_content/DemoPkg/sfx/click.wav", decodedBytes: 2048, durationMs: 120);

        using var service = new BrowserAudioService(
            interop,
            new WebAudioOptions
            {
                MaxPolyphony = 4,
                SoundEffectIdleTimeout = TimeSpan.FromMilliseconds(300),
                EnableMediaSession = true,
                PauseOnPageHidden = false,
            });

        // Sound effects: asset:// resolution, invalid/empty sources, malformed/format replies, Unload, StopAll, CheckIdleSuspend
        BrowserSoundEffects sfx = service.BrowserSoundEffectsInstance;
        Assert.Equal(4, sfx.MaxPolyphony);
        Assert.False(sfx.IsEngineRunning);
        Assert.Equal(-1L, sfx.IdleStopDeadlineMs);

        SoundEffectLoadResult loaded = await sfx.LoadAsync(WebAudioClipSource.FromUrl("asset://DemoPkg/sfx/click.wav"));
        Assert.True(loaded.Succeeded);
        SoundEffectLoadResult directAsset = await sfx.LoadAsync(AudioClipSource.FromFile("asset://DemoPkg/sfx/click.wav"));
        Assert.True(directAsset.Succeeded);
        SoundEffectLoadResult emptySource = await sfx.LoadAsync(default);
        Assert.Equal(SoundEffectLoadStatus.NotFound, emptySource.Status);

        interop.LoadClipOverride = "2|0";
        Assert.Equal(SoundEffectLoadStatus.UnsupportedFormat, (await sfx.LoadAsync(WebAudioClipSource.FromUrl("/a.ogg"))).Status);
        interop.LoadClipOverride = "4|0";
        Assert.Equal(SoundEffectLoadStatus.Failed, (await sfx.LoadAsync(WebAudioClipSource.FromUrl("/b.ogg"))).Status);
        interop.LoadClipOverride = "5|0";
        Assert.Equal(SoundEffectLoadStatus.Unsupported, (await sfx.LoadAsync(WebAudioClipSource.FromUrl("/c.ogg"))).Status);
        interop.LoadClipOverride = string.Empty;
        Assert.Equal(SoundEffectLoadStatus.Failed, (await sfx.LoadAsync(WebAudioClipSource.FromUrl("/d.ogg"))).Status);
        interop.LoadClipOverride = "not-delimited";
        Assert.Equal(SoundEffectLoadStatus.Failed, (await sfx.LoadAsync(WebAudioClipSource.FromUrl("/e.ogg"))).Status);
        interop.LoadClipOverride = "bad|num";
        Assert.Equal(SoundEffectLoadStatus.Failed, (await sfx.LoadAsync(WebAudioClipSource.FromUrl("/f.ogg"))).Status);
        interop.LoadClipOverride = null;

        // Play invalid id, PlayClip returning false, Play valid, CheckIdleSuspend, StopAll, Unload
        Assert.False(sfx.Play(SoundEffectId.None));
        Assert.False(sfx.Play(new SoundEffectId(9999)));

        interop.ForcePlayClipFalse = true;
        Assert.False(sfx.Play(loaded.Id));
        interop.ForcePlayClipFalse = false;

        Assert.True(sfx.Play(loaded.Id, volume: 1.5f, rate: 0.25f));
        Assert.True(sfx.IsEngineRunning);
        Assert.False(sfx.CheckIdleSuspend()); // active voice still playing

        // Advance past clip duration (120 / 0.5 = 240 ms) + idle timeout (300 ms) so CheckIdleSuspend triggers true
        inner.AdvanceMilliseconds(260);
        Assert.True(sfx.IdleStopDeadlineMs > 0);
        Assert.False(sfx.CheckIdleSuspend()); // before deadline
        inner.AdvanceMilliseconds(350);
        Assert.True(sfx.CheckIdleSuspend());

        // Play again and verify StopAll clears active voices & suspends
        Assert.True(sfx.Play(loaded.Id));
        sfx.StopAll();
        Assert.Equal(0, sfx.ActiveVoices);
        Assert.True(inner.IsAudioContextSuspended);

        sfx.Unload(SoundEffectId.None); // safe no-op
        sfx.Unload(loaded.Id);
        Assert.False(sfx.Play(loaded.Id));

        // Unsupported interop LoadAsync & Play
        inner.IsSupported = false;
        Assert.Equal(SoundEffectLoadStatus.Unsupported, (await sfx.LoadAsync(WebAudioClipSource.FromUrl("/x.wav"))).Status);
        Assert.False(sfx.Play(directAsset.Id));
        inner.IsSupported = true;

        // BrowserAudioSession: Activate/Deactivate, PauseOnPageHidden=false suppresses interruption, RouteChanged fires
        Assert.Equal(AudioSessionCategory.SoloAmbient, service.Session.Category);
        Assert.Equal(AudioOutputPort.BuiltInSpeaker, service.Session.CurrentOutput);
        Assert.True(await service.Session.ActivateAsync(AudioSessionCategory.Playback, AudioSessionOptions.MixWithOthers));
        Assert.True(service.Session.IsActive);
        Assert.Equal(AudioSessionCategory.Playback, service.Session.Category);

        int interruptions = 0;
        AudioRouteChange? lastRoute = null;
        service.Session.Interrupted += _ => interruptions++;
        service.Session.RouteChanged += r => lastRoute = r;

        inner.SimulateVisibilityChange(hidden: true);
        inner.SimulateVisibilityChange(hidden: false);
        Assert.Equal(0, interruptions); // PauseOnPageHidden=false

        interop.SimulateRouteChange();
        Assert.NotNull(lastRoute);
        Assert.Equal(AudioRouteChangeReason.OldDeviceUnavailable, lastRoute!.Value.Reason);

        service.Session.Deactivate();
        Assert.False(service.Session.IsActive);

        // BrowserNowPlaying: BindPlayer, TogglePlayPause fallback, SkipForward/SkipBackward, disabled command ignored, unsupported no-ops
        var nowPlaying = Assert.IsType<BrowserNowPlaying>(service.NowPlaying);
        using IAudioPlayer p = service.CreatePlayer();
        nowPlaying.BindPlayer(p);
        Assert.Same(p, nowPlaying.BoundPlayer);

        var receivedCommands = new List<RemoteCommandEvent>();
        nowPlaying.CommandReceived += ev => receivedCommands.Add(ev);

        nowPlaying.EnabledCommands = RemoteCommands.TogglePlayPause | RemoteCommands.SkipForward | RemoteCommands.SkipBackward | RemoteCommands.ChangePlaybackPosition;
        Assert.Equal(nowPlaying.EnabledCommands, (RemoteCommands)inner.LastNowPlayingCommandMask);

        inner.SimulateRemoteCommand(RemoteCommands.Play); // mapped to TogglePlayPause!
        inner.SimulateRemoteCommand(RemoteCommands.Pause); // mapped to TogglePlayPause!
        inner.SimulateRemoteCommand(RemoteCommands.SkipForward, 15.0);
        inner.SimulateRemoteCommand(RemoteCommands.SkipBackward, 10.0);
        inner.SimulateRemoteCommand(RemoteCommands.ChangePlaybackPosition, -5.0); // clamped to 0
        inner.SimulateRemoteCommand(RemoteCommands.NextTrack); // disabled -> ignored

        Assert.Equal(5, receivedCommands.Count);
        Assert.Equal(RemoteCommands.TogglePlayPause, receivedCommands[0].Command);
        Assert.Equal(RemoteCommands.TogglePlayPause, receivedCommands[1].Command);
        Assert.Equal(15.0, receivedCommands[2].IntervalSeconds, precision: 2);
        Assert.Equal(10.0, receivedCommands[3].IntervalSeconds, precision: 2);
        Assert.Equal(0.0, receivedCommands[4].PositionSeconds, precision: 2);

        nowPlaying.Update(new NowPlayingInfo("Track", "Artist", "Album", 200, 10, 1f, "/art.png"));
        Assert.Equal("Track", inner.LastNowPlayingTitle);
        nowPlaying.Clear();
        Assert.Equal(1, inner.ClearNowPlayingCount);

        inner.IsMediaSessionSupported = false;
        Assert.False(nowPlaying.IsSupported);
        nowPlaying.Update(new NowPlayingInfo("Ignored"));
        nowPlaying.Clear();
        Assert.Null(inner.LastNowPlayingTitle);
        inner.IsMediaSessionSupported = true;

        // CreateUiNotifier posts & executes callback
        int uiRuns = 0;
        var hostCtx = new MinimalBridgeHostContext();
        SynchronizationContext? prevSyncCtx = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            using var svcWithCtx = new BrowserAudioService(new InMemoryWebAudioInterop(), hostContext: hostCtx, ownsInterop: true);
            using AudioUiNotifier notifier = svcWithCtx.CreateUiNotifier(this, _ => uiRuns++);
            Assert.True(notifier.Signal());
            Assert.Equal(1, uiRuns);
            svcWithCtx.Dispose();
            svcWithCtx.Dispose();
            _ = Assert.Throws<ObjectDisposedException>(() => _ = svcWithCtx.CreatePlayer());
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(prevSyncCtx);
        }

        // RaviaBridgeServices.UseWebAudio(null) no-op + RaviaAppBuilder.UseWebAudio plugin registration
        var noopBridge = new RaviaBridgeServices();
        Assert.Same(noopBridge, noopBridge.UseWebAudio(interop: null));

        RaviaAppConfiguration cfg = RaviaAppBuilder.Create()
            .UseWebAudio(new WebAudioOptions { MaxPolyphony = 6 }, inner)
            .BuildConfiguration();
        using var pluginBridge = new RaviaBridgeServices();
        using var extTex = new ExternalTextureHost();
        var disposables = new List<IDisposable>();
        _ = cfg.ApplyToHost(hostCtx, pluginBridge, extTex, disposables);
        Assert.True(pluginBridge.TryGetService<IAudioService>(out IAudioService? registeredAudio));
        Assert.IsType<BrowserAudioService>(registeredAudio);
    }

    [Fact]
    public async Task AudioCapture_CoversPermissionsMalformedRepliesStereoFloat32ShortReadAndDispose()
    {
        try
        {
            using var inner = new InMemoryWebAudioInterop();
            using var interop = new WrappingWebAudioInterop(inner);
            var perms = new StubPermissions { NextStatus = AppPermissionStatus.Denied };
            var sink = new RecordingAudioSink();

            using var deniedSvc = new BrowserAudioService(interop, permissions: perms);
            Assert.Equal(AudioCaptureStatus.PermissionDenied, await deniedSvc.Microphone.StartStreamAsync(new AudioCaptureOptions(), sink));
            Assert.Equal(AudioCaptureState.Idle, deniedSvc.Microphone.State);
            Assert.Equal(MicrophoneClient.None, MicrophoneArbiter.Shared.Owner);

            // Null sink throws
            _ = await Assert.ThrowsAsync<ArgumentNullException>(async () =>
                _ = await deniedSvc.Microphone.StartStreamAsync(new AudioCaptureOptions(), null!));

            // Permission check throws -> Failed
            perms.ThrowOnCheck = true;
            _ = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                _ = await deniedSvc.Microphone.StartStreamAsync(new AudioCaptureOptions(), sink));
            Assert.Equal(AudioCaptureState.Failed, deniedSvc.Microphone.State);
            perms.ThrowOnCheck = false;
            perms.NextStatus = AppPermissionStatus.Granted;

            using var service = new BrowserAudioService(interop, permissions: perms);

            // Unsupported interop -> Unavailable
            inner.IsSupported = false;
            Assert.Equal(AudioCaptureStatus.Unavailable, await service.Microphone.StartStreamAsync(new AudioCaptureOptions(), sink));
            inner.IsSupported = true;

            // Non-started statuses from interop release arbiter cleanly
            foreach (AudioCaptureStatus status in new[] { AudioCaptureStatus.PermissionDenied, AudioCaptureStatus.Unavailable, AudioCaptureStatus.Busy, AudioCaptureStatus.Failed })
            {
                inner.NextMicStartStatus = status;
                Assert.Equal(status, await service.Microphone.StartStreamAsync(new AudioCaptureOptions(), sink));
                Assert.Equal(MicrophoneClient.None, MicrophoneArbiter.Shared.Owner);
                Assert.Equal(status == AudioCaptureStatus.Failed ? AudioCaptureState.Failed : AudioCaptureState.Idle, service.Microphone.State);
            }

            inner.NextMicStartStatus = AudioCaptureStatus.Started;

            // Malformed StartMicCaptureAsync replies -> Failed & release arbiter
            foreach (string badReply in new[] { string.Empty, "bad", "0|48000", "a|b|c" })
            {
                interop.StartMicOverride = badReply;
                Assert.Equal(AudioCaptureStatus.Failed, await service.Microphone.StartStreamAsync(new AudioCaptureOptions(), sink));
                Assert.Equal(AudioCaptureState.Failed, service.Microphone.State);
                Assert.Equal(MicrophoneClient.None, MicrophoneArbiter.Shared.Owner);
            }

            interop.StartMicOverride = null;

            // Throwing StartMicCaptureAsync -> Failed & releases arbiter
            interop.ThrowOnStartMic = true;
            _ = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                _ = await service.Microphone.StartStreamAsync(new AudioCaptureOptions(), sink));
            Assert.Equal(AudioCaptureState.Failed, service.Microphone.State);
            Assert.Equal(MicrophoneClient.None, MicrophoneArbiter.Shared.Owner);
            interop.ThrowOnStartMic = false;

            // Stereo Float32 streaming + Busy when already streaming + oversized/short PCM guards + Dispose cleanup
            var states = new List<AudioCaptureState>();
            service.Microphone.StateChanged += s => states.Add(s);

            Assert.Equal(
                AudioCaptureStatus.Started,
                await service.Microphone.StartStreamAsync(
                    new AudioCaptureOptions(SampleRate: 44100, Channels: 2, Format: AudioSampleFormat.Float32, BufferFrames: 128),
                    sink));
            Assert.Equal(AudioCaptureStatus.Busy, await service.Microphone.StartStreamAsync(new AudioCaptureOptions(), sink));

            // 128 frames * 2 channels * 4 bytes = 1024 bytes
            byte[] floatPcm = new byte[128 * 2 * 4];
            BitConverter.TryWriteBytes(floatPcm.AsSpan(0, 4), 0.75f);
            inner.SimulateMicPcm(floatPcm, frameCount: 128, sampleRate: 44100, channels: 2);
            Assert.Equal(1, sink.Count);
            Assert.Equal(2, sink.LastInfo.Channels);
            Assert.Equal(44100, sink.LastInfo.SampleRate);
            Assert.Equal(AudioSampleFormat.Float32, sink.LastInfo.Format);

            // Oversized frame count (> staging buffer) and short read are safely ignored
            inner.SimulateMicPcm(floatPcm, frameCount: 4096, sampleRate: 44100, channels: 2);
            Assert.Equal(1, sink.Count);
            interop.ForceShortMicRead = true;
            inner.SimulateMicPcm(floatPcm, frameCount: 128, sampleRate: 44100, channels: 2);
            Assert.Equal(1, sink.Count);
            interop.ForceShortMicRead = false;

            // Disposing BrowserAudioCapture stops capture, releases arbiter, and rejects future starts
            var browserCapture = Assert.IsType<BrowserAudioCapture>(service.Microphone);
            browserCapture.Dispose();
            browserCapture.Dispose();
            Assert.Equal(AudioCaptureState.Idle, browserCapture.State);
            Assert.Equal(MicrophoneClient.None, MicrophoneArbiter.Shared.Owner);
            Assert.Contains(AudioCaptureState.Streaming, states);
            _ = await Assert.ThrowsAsync<ObjectDisposedException>(async () =>
                _ = await browserCapture.StartStreamAsync(new AudioCaptureOptions(), sink));
        }
        finally
        {
            _ = MicrophoneArbiter.Shared.Release(MicrophoneClient.AudioCapture);
        }
    }

    // =========================================================================
    // 4. Ravia.Video.Web — WebVideoAdapterRegistry & RaviaVideoWebExtensions
    // =========================================================================

    [Fact]
    public async Task VideoAdapterAndExtensions_CoversHlsUrlVariantsMediaSessionOverlayEventsPipAndBridgeReuse()
    {
        // Non-browser null interop on both RaviaBridgeServices & RaviaWebHost is safe no-op
        var noopBridge = new RaviaBridgeServices();
        Assert.Same(noopBridge, noopBridge.UseWebVideo(interop: null));
        using var noopHost = new RaviaWebHost(new InMemoryWebDomBackend(), noopBridge);
        Assert.Same(noopHost, noopHost.UseWebVideo(interop: null));

        // Pre-register interop via RaviaBridgeServices.UseWebVideo, then reuse it in host.UseWebVideo(interop: null)
        using var inner = new InMemoryWebVideoInterop { IsNativeHlsSupported = false, IsPictureInPictureSupported = true };
        using var interop = new WrappingWebVideoInterop(inner);
        var bridge = new RaviaBridgeServices();
        int bridgeWakeups = 0;
        _ = bridge.UseWebVideo(new WebVideoOptions { EnableHls = true, EnablePictureInPicture = true }, interop, () => bridgeWakeups++);
        Assert.True(bridge.TryGetService<IWebVideoInterop>(out IWebVideoInterop? bridgeInterop));
        Assert.Same(interop, bridgeInterop);

        var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend, bridge);
        int hostWakeups = 0;
        _ = host.UseWebVideo(new WebVideoOptions { EnableHls = true, EnablePictureInPicture = true, EnableMediaSession = true }, interop: null, onAfterEvent: () => hostWakeups++);

        var root = new ExtendedVideoHostComponent
        {
            // HLS with query string + fragment & uppercase extension
            Source = "https://cdn.example/live/playlist.M3U8?token=xyz#t=10",
            Title = "Live Concert",
            Volume = 0.8f,
            PlaybackRate = 1.25f,
            Loop = false,
            UseOverlay = true,
        };
        host.MountRoot(root, "#app");
        host.RenderFrame();

        uint compId = FindSingleVideoComponentId(inner);
        Assert.True(inner.TryGetPlayer(compId, out InMemoryWebVideoInterop.PlayerRecord? rec));
        Assert.NotNull(rec);
        Assert.True(rec!.UseHlsJs);
        Assert.Equal(0.8f, rec.Volume, precision: 2);
        Assert.Equal(1.25f, rec.PlaybackRate, precision: 2);
        Assert.False(rec.Loop);
        Assert.Equal("Live Concert", rec.Title);
        Assert.True(root.OverlayRendered);

        // MediaSession actions: Play, Pause, SeekDeltaMs, SeekToMs
        inner.SimulateTelemetry(compId, new WebVideoTelemetry(VideoPlaybackState.Playing, 20.0, 100.0, 1280, 720, false));
        inner.SimulateMediaSessionAction(compId, WebVideoEventCodes.MediaSessionPause);
        host.RenderFrame();
        Assert.False(rec.Playing);

        inner.SimulateMediaSessionAction(compId, WebVideoEventCodes.MediaSessionPlay);
        host.RenderFrame();
        Assert.True(rec.Playing);

        int seeksBefore = rec.SeekCount;
        inner.SimulateMediaSessionAction(compId, WebVideoEventCodes.MediaSessionSeekDeltaMs, 5_000);
        Assert.True(rec.SeekCount > seeksBefore);
        Assert.Equal(25.0, root.Controller.PositionSeconds, precision: 2);

        inner.SimulateMediaSessionAction(compId, WebVideoEventCodes.MediaSessionSeekToMs, 60_000);
        Assert.Equal(60.0, root.Controller.PositionSeconds, precision: 2);

        // Telemetry-only update (emitStateChange: false), Ended, Error, and ReadTelemetry returning false
        inner.SimulateTelemetry(compId, new WebVideoTelemetry(VideoPlaybackState.Playing, 65.0, 100.0, 1280, 720, false), emitStateChange: false);
        Assert.True(root.TimeUpdateCount >= 1);

        inner.SimulateEnded(compId);
        Assert.Equal(1, root.EndedCount);
        Assert.Equal(VideoPlaybackState.Ended, root.Controller.State);

        inner.SimulateError(compId, 4);
        Assert.Equal(4, root.LastErrorCode);
        Assert.Equal(VideoPlaybackState.Error, root.Controller.State);

        interop.ForceReadTelemetryFalse = true;
        inner.SimulateTelemetry(compId, new WebVideoTelemetry(VideoPlaybackState.Loading, 70.0, 100.0, 1280, 720, false), emitStateChange: false);
        interop.ForceReadTelemetryFalse = false;

        // Asset URI resolution + non-HLS MP4 switches UseHlsJs to false; mutating Title/Volume/Rate re-syncs
        int syncBefore = rec.SyncCount;
        root.Source = "asset://DemoPkg/media/intro.mp4";
        root.Title = "Intro Clip";
        root.Volume = 0.5f;
        root.PlaybackRate = 1.5f;
        root.Loop = true;
        root.TriggerRender();
        host.RenderFrame();
        Assert.False(rec.UseHlsJs);
        Assert.Equal("_content/DemoPkg/media/intro.mp4", rec.SourceUrl);
        Assert.True(rec.SyncCount > syncBefore);

        // Controller swap detaches old controller and attaches new controller
        var secondController = new VideoController();
        root.Controller = secondController;
        root.TriggerRender();
        host.RenderFrame();

        Assert.True(bridge.TryGetService<IWebVideoControllerService>(out IWebVideoControllerService? pipSvc));
        Assert.True(pipSvc!.IsPictureInPictureSupported);
        Assert.False(pipSvc.IsInPictureInPicture(new VideoController()));
        Assert.False(await pipSvc.TryEnterPictureInPictureAsync(new VideoController()));

        // PiP disabled returns false
        inner.IsPictureInPictureSupported = false;
        Assert.False(pipSvc.IsPictureInPictureSupported);
        Assert.False(await pipSvc.TryEnterPictureInPictureAsync(secondController));
        inner.IsPictureInPictureSupported = true;

        // EnableHls = false keeps .m3u8 on direct HTML5 <video src>
        using var noHlsInterop = new InMemoryWebVideoInterop { IsNativeHlsSupported = false };
        using var noHlsHost = new RaviaWebHost(new InMemoryWebDomBackend(), new RaviaBridgeServices());
        _ = noHlsHost.UseWebVideo(new WebVideoOptions { EnableHls = false }, noHlsInterop);
        var noHlsRoot = new ExtendedVideoHostComponent { Source = "https://cdn.example/stream.m3u8" };
        noHlsHost.MountRoot(noHlsRoot, "#app");
        noHlsHost.RenderFrame();
        uint noHlsId = FindSingleVideoComponentId(noHlsInterop);
        Assert.True(noHlsInterop.TryGetPlayer(noHlsId, out InMemoryWebVideoInterop.PlayerRecord? noHlsRec));
        Assert.False(noHlsRec!.UseHlsJs);

        // Root swap sweeps old player cleanly + registry Dispose cleans up remaining player
        host.Components.Clear();
        var root2 = new ExtendedVideoHostComponent { Source = "https://cdn.example/clip2.mp4" };
        host.MountRoot(root2, "#app");
        host.RenderFrame();
        Assert.Equal(1, inner.ActivePlayerCount);
        Assert.Equal(1, inner.DetachCount);
        Assert.True(hostWakeups > 0);
        Assert.Equal(0, bridgeWakeups);

        var registry = Assert.IsType<WebVideoAdapterRegistry>(pipSvc);
        registry.Dispose();
        registry.Dispose();
        Assert.Equal(0, inner.ActivePlayerCount);
    }

    // =========================================================================
    // Test Components & Deterministic Wrapper Doubles
    // =========================================================================

    private sealed class RichMapLibreHostComponent : RaviaComponent, IRaviaWebRenderable
    {
        public MapLibreController? Controller;
        public string? StyleUrl;
        public string? StyleJson;
        public MapProjectionKind? Projection;
        public MapEdgeInsets? CameraPadding;
        public bool Interactive = true;
        public bool DragPanEnabled = true;
        public WheelZoomMode WheelZoomMode = WheelZoomMode.Always;
        public bool DragRotateEnabled = true;
        public bool DoubleClickZoomEnabled = true;
        public bool TouchZoomRotateEnabled = true;
        public bool KeyboardEnabled = true;
        public int ExtraMarkerCount;
        public List<string> PointerEvents { get; } = [];
        public List<string> MissingImages { get; } = [];
        public List<string> SourceDataIds { get; } = [];
        public int ErrorCount;

        public RichMapLibreHostComponent(MapLibreController? controller) => Controller = controller;

        public void TriggerRender() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b, ComponentId id) { }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId id)
        {
            if (!b.TryGetChild(id, 1u, 1u, out MapLibreView? view, out ComponentId viewId))
            {
                view = new MapLibreView();
                viewId = b.MountChild(id, 1u, 1u, view);
            }

            view.Controller = Controller;
            view.StyleUrl = StyleUrl;
            view.StyleJson = StyleJson;
            view.Projection = Projection;
            view.CameraPadding = CameraPadding;
            view.Interactive = Interactive;
            view.DragPanEnabled = DragPanEnabled;
            view.ScrollZoomEnabled = true;
            view.WheelZoomMode = WheelZoomMode;
            view.DragRotateEnabled = DragRotateEnabled;
            view.DoubleClickZoomEnabled = DoubleClickZoomEnabled;
            view.TouchZoomRotateEnabled = TouchZoomRotateEnabled;
            view.KeyboardEnabled = KeyboardEnabled;
            view.OnMapClick = new RaviaCallback<MapLibreTapEvent>(this, static (o, _) => ((RichMapLibreHostComponent)o).PointerEvents.Add("click"));
            view.OnDoubleClick = new RaviaCallback<MapLibrePointerEvent>(this, static (o, _) => ((RichMapLibreHostComponent)o).PointerEvents.Add("dblclick"));
            view.OnContextMenu = new RaviaCallback<MapLibrePointerEvent>(this, static (o, _) => ((RichMapLibreHostComponent)o).PointerEvents.Add("contextmenu"));
            view.OnMouseMove = new RaviaCallback<MapLibrePointerEvent>(this, static (o, _) => ((RichMapLibreHostComponent)o).PointerEvents.Add("mousemove"));
            view.OnMouseEnter = new RaviaCallback<MapLibrePointerEvent>(this, static (o, _) => ((RichMapLibreHostComponent)o).PointerEvents.Add("mouseenter"));
            view.OnMouseLeave = new RaviaCallback<MapLibrePointerEvent>(this, static (o, _) => ((RichMapLibreHostComponent)o).PointerEvents.Add("mouseleave"));
            view.OnDragStart = new RaviaCallback<MapLibrePointerEvent>(this, static (o, _) => ((RichMapLibreHostComponent)o).PointerEvents.Add("dragstart"));
            view.OnDrag = new RaviaCallback<MapLibrePointerEvent>(this, static (o, _) => ((RichMapLibreHostComponent)o).PointerEvents.Add("drag"));
            view.OnDragEnd = new RaviaCallback<MapLibrePointerEvent>(this, static (o, _) => ((RichMapLibreHostComponent)o).PointerEvents.Add("dragend"));
            view.OnError = new RaviaCallback<string>(this, static (o, _) => ((RichMapLibreHostComponent)o).ErrorCount++);
            view.OnStyleImageMissing = new RaviaCallback<string>(this, static (o, img) => ((RichMapLibreHostComponent)o).MissingImages.Add(img));
            view.OnSourceData = new RaviaCallback<MapSourceDataEvent>(this, static (o, ev) => ((RichMapLibreHostComponent)o).SourceDataIds.Add(ev.SourceId));

            var frag = new RenderFragment(this, id, static (object _, scoped ref FrameBuilder _, ComponentId _, uint _) => { });
            b.RegisterWebFragment(in frag, static (object o, scoped ref WebTreeBuilder wb, ComponentId ownerId, uint _) =>
            {
                var self = (RichMapLibreHostComponent)o;
                for (int i = 0; i < self.ExtraMarkerCount; i++)
                {
                    uint key = 100u + (uint)i;
                    if (!wb.TryGetChild(ownerId, key, key, out MapMarker? m, out ComponentId markerId))
                    {
                        m = new MapMarker();
                        markerId = wb.MountChild(ownerId, key, key, m);
                    }

                    m.Latitude = 52.0 + (i * 0.01);
                    m.Longitude = 21.0 + (i * 0.01);
                    m.Index = i;
                    m.AnchorX = i == 0 ? float.NaN : 0.5f;
                    m.AnchorY = i == 0 ? float.PositiveInfinity : 1.0f;
                    var tmpl = new RenderFragment<int>(o, ownerId, static (object _, scoped ref FrameBuilder _, ComponentId _, uint _, in int _) => { }, key);
                    wb.RegisterWebFragment(in tmpl, static (object _, scoped ref WebTreeBuilder mb, ComponentId oid, uint sk, in int _) =>
                    {
                        mb.Text(oid.Value, sk, "text-xs"u8, "M"u8);
                    });
                    m.Template = tmpl;
                    wb.RenderChild(m, markerId, paramsChanged: true);
                }

                // Open popup with close button
                if (!wb.TryGetChild(ownerId, 500u, 500u, out MapPopup? openPopup, out ComponentId openPopupId))
                {
                    openPopup = new MapPopup();
                    openPopupId = wb.MountChild(ownerId, 500u, 500u, openPopup);
                }

                openPopup.Latitude = 52.2;
                openPopup.Longitude = 21.0;
                openPopup.IsOpen = true;
                openPopup.ShowCloseButton = true;
                var openFrag = new RenderFragment(o, ownerId, static (object _, scoped ref FrameBuilder _, ComponentId _, uint _) => { }, 501u);
                wb.RegisterWebFragment(in openFrag, static (object _, scoped ref WebTreeBuilder pb, ComponentId oid, uint _) =>
                {
                    pb.Text(oid.Value, 501u, "text-xs"u8, "Open"u8);
                });
                openPopup.ChildContent = openFrag;
                wb.RenderChild(openPopup, openPopupId, paramsChanged: true);

                // Closed popup (must not emit anchor)
                if (!wb.TryGetChild(ownerId, 510u, 510u, out MapPopup? closedPopup, out ComponentId closedPopupId))
                {
                    closedPopup = new MapPopup();
                    closedPopupId = wb.MountChild(ownerId, 510u, 510u, closedPopup);
                }

                closedPopup.IsOpen = false;
                wb.RenderChild(closedPopup, closedPopupId, paramsChanged: true);
            });
            view.ChildContent = frag;
            b.RenderChild(view, viewId, paramsChanged: true);
        }
    }

    private sealed class LegacyMapsExtendedHostComponent : RaviaComponent, IRaviaWebRenderable
    {
        public MapController Controller { get; } = new(new GeoPoint(50.0, 19.9), 11.0);
        public IReadOnlyList<MapPolyline>? Polylines;
        public bool Interactive = true;
        public int ClickCount;

        public void TriggerRender() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b, ComponentId id) { }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId id)
        {
            if (!b.TryGetChild(id, 1u, 1u, out MapView? view, out ComponentId viewId))
            {
                view = new MapView();
                viewId = b.MountChild(id, 1u, 1u, view);
            }

            view.Controller = Controller;
            view.Polylines = Polylines;
            view.Interactive = Interactive;
            view.OnMapClick = new RaviaCallback<GeoPoint>(this, static (o, _) => ((LegacyMapsExtendedHostComponent)o).ClickCount++);
            b.RenderChild(view, viewId, paramsChanged: true);
        }
    }

    private sealed class ExtendedVideoHostComponent : RaviaComponent, IRaviaWebRenderable
    {
        public string? Source;
        public VideoController Controller = new();
        public string? Title;
        public float Volume = 1f;
        public float PlaybackRate = 1f;
        public bool Loop = true;
        public bool UseOverlay;
        public bool OverlayRendered;
        public int TimeUpdateCount;
        public int EndedCount;
        public int LastErrorCode;

        public void TriggerRender() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b, ComponentId id) { }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId id)
        {
            if (!b.TryGetChild(id, 1u, 1u, out Ravia.Video.Video? video, out ComponentId vid))
            {
                video = new Ravia.Video.Video();
                vid = b.MountChild(id, 1u, 1u, video);
            }

            video.Source = Source;
            video.Controller = Controller;
            video.Title = Title;
            video.Volume = Volume;
            video.PlaybackRate = PlaybackRate;
            video.Loop = Loop;
            video.OnTimeUpdated = (_, _) => TimeUpdateCount++;
            video.OnEnded = () => EndedCount++;
            video.OnError = code => LastErrorCode = code;
            video.Overlay = UseOverlay
                ? new RenderFragment<VideoControlsContext>(
                    this,
                    id,
                    static (object owner, scoped ref FrameBuilder fb, ComponentId ownerId, uint _, in VideoControlsContext _) =>
                    {
                        ((ExtendedVideoHostComponent)owner).OverlayRendered = true;
                        _ = fb.Box(Style.Default, ownerId.Value, 200u);
                    })
                : default;
            b.RenderChild(video, vid, paramsChanged: true);
        }
    }

    private sealed class CountingInvalidationHost : IGpuViewportInvalidationHost
    {
        public int RedrawCount;
        public void RequestRedraw() => RedrawCount++;
    }

    private sealed class MinimalBridgeHostContext : IBridgeHostContext
    {
        public nint WindowHandle => 0;
        public nint ViewHandle => 0;
        public nint ApplicationHandle => 0;
        public string ApplicationTitle => "Wave5C Test";
        public bool IsMainThread => true;
        public void PostMainThreadAction(Action action) => action();
        public void RequestClose() { }
        public void GetLogicalContentSize(out float width, out float height)
        {
            width = 800f;
            height = 600f;
        }
    }

    private sealed class StubPermissions : IPermissions
    {
        public AppPermissionStatus NextStatus { get; set; } = AppPermissionStatus.Granted;
        public bool ThrowOnCheck { get; set; }
        public bool IsSupported => true;

        public ValueTask<AppPermissionStatus> CheckStatusAsync(AppPermission permission, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (ThrowOnCheck) throw new InvalidOperationException("Permission check failed.");
            return ValueTask.FromResult(NextStatus);
        }

        public ValueTask<AppPermissionStatus> RequestAsync(AppPermission permission, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(NextStatus);
        }

        public bool ShouldShowRationale(AppPermission permission) => false;
    }

    private sealed class RecordingAudioSink : IAudioCaptureSink
    {
        public int Count;
        public AudioBufferInfo LastInfo;

        public void OnBuffer(ReadOnlySpan<byte> interleavedPcm, in AudioBufferInfo info)
        {
            _ = interleavedPcm.Length;
            Count++;
            LastInfo = info;
        }
    }

    private sealed class WrappingWebMapLibreInterop(InMemoryWebMapLibreInterop inner) : IWebMapLibreInterop
    {
        public Dictionary<string, string> StyleCommandOverrides { get; } = new(StringComparer.Ordinal);
        public string? ClusterQueryOverride { get; set; }
        public bool ForceEmptyBoundsJson { get; set; }
        public string LastStyleCommandName { get; private set; } = string.Empty;
        public string LastStyleCommandPayload { get; private set; } = string.Empty;

        public bool IsSupported => inner.IsSupported;
        public void SetAfterEventCallback(Action? onAfterEvent) => inner.SetAfterEventCallback(onAfterEvent);
        public void RegisterCallbacks(Action<int, int, string?> onLifecycleEvent, Action<int, int, int> onRealtimeEvent) =>
            inner.RegisterCallbacks(onLifecycleEvent, onRealtimeEvent);
        public void CreateMap(int mapId, uint componentId, uint surfaceKey, string optionsJson) =>
            inner.CreateMap(mapId, componentId, surfaceKey, optionsJson);
        public void DestroyMap(int mapId) => inner.DestroyMap(mapId);
        public bool ReadCameraSnapshot(int mapId, Span<double> destination) => inner.ReadCameraSnapshot(mapId, destination);
        public bool ReadPointerSnapshot(int mapId, Span<double> destination) => inner.ReadPointerSnapshot(mapId, destination);
        public bool ReadViewportMetrics(int mapId, Span<double> destination) => inner.ReadViewportMetrics(mapId, destination);
        public void SetInteractionFlags(int mapId, int flagsMask) => inner.SetInteractionFlags(mapId, flagsMask);
        public void SetStyleUrl(int mapId, string styleUrl) => inner.SetStyleUrl(mapId, styleUrl);
        public void SetStyleJson(int mapId, string styleJson) => inner.SetStyleJson(mapId, styleJson);
        public void SetProjection(int mapId, MapProjectionKind projection) => inner.SetProjection(mapId, projection);
        public void MoveCamera(int mapId, int mode, in MapCameraState camera, int durationMs, MapEdgeInsets? padding) =>
            inner.MoveCamera(mapId, mode, in camera, durationMs, padding);
        public void SetPadding(int mapId, in MapEdgeInsets padding, int durationMs) => inner.SetPadding(mapId, in padding, durationMs);
        public void FitBounds(int mapId, GeoBounds bounds, in MapEdgeInsets padding, double? maxZoom, double bearing, double pitch, int durationMs) =>
            inner.FitBounds(mapId, bounds, in padding, maxZoom, bearing, pitch, durationMs);
        public void CancelAnimations(int mapId) => inner.CancelAnimations(mapId);
        public void SetBounds(int mapId, string boundsJson) => inner.SetBounds(mapId, boundsJson);
        public string GetBoundsJson(int mapId) => ForceEmptyBoundsJson ? string.Empty : inner.GetBoundsJson(mapId);
        public string CameraForBoundsJson(int mapId, GeoBounds bounds, in MapEdgeInsets padding, double? maxZoom, double bearing, double pitch) =>
            ForceEmptyBoundsJson ? string.Empty : inner.CameraForBoundsJson(mapId, bounds, in padding, maxZoom, bearing, pitch);

        public string InvokeStyleCommand(int mapId, string commandName, string payloadJson)
        {
            LastStyleCommandName = commandName;
            LastStyleCommandPayload = payloadJson;
            if (StyleCommandOverrides.TryGetValue(commandName, out string? forced))
            {
                return forced;
            }

            return inner.InvokeStyleCommand(mapId, commandName, payloadJson);
        }

        public ValueTask<string> QueryClusterAsync(int mapId, int opKind, string sourceId, uint clusterId, uint limit, uint offset, CancellationToken ct = default)
        {
            if (ClusterQueryOverride is not null)
            {
                return ValueTask.FromResult(ClusterQueryOverride);
            }

            return inner.QueryClusterAsync(mapId, opKind, sourceId, clusterId, limit, offset, ct);
        }

        public void AddSpriteImage(int mapId, string imageId, uint width, uint height, Span<byte> rgbaPixels, float pixelRatio, bool sdf) =>
            inner.AddSpriteImage(mapId, imageId, width, height, rgbaPixels, pixelRatio, sdf);
        public void SetTransformRules(int mapId, string headerRulesJson, string queryRulesJson) =>
            inner.SetTransformRules(mapId, headerRulesJson, queryRulesJson);
        public void SetDynamicTransformCallback(int mapId, Func<string, int, string?>? onTransformRequest) =>
            inner.SetDynamicTransformCallback(mapId, onTransformRequest);
        public void SyncOverlayAnchors(int mapId, Span<double> packedAnchors, int anchorCount) =>
            inner.SyncOverlayAnchors(mapId, packedAnchors, anchorCount);
        public void Dispose() { }
    }

    private sealed class WrappingWebCameraInterop(InMemoryWebCameraInterop inner) : IWebCameraInterop
    {
        private Action<int, int, int>? _onSessionEvent;
        private Action<int, int, string>? _onRecordingStopped;

        public string? StartSessionOverride { get; set; }
        public bool ThrowOnStartSession { get; set; }
        public string? CapturePhotoOverride { get; set; }
        public bool ThrowOnStartRecording { get; set; }
        public bool ForceStopRecordingFalse { get; set; }

        public bool IsSupported => inner.IsSupported;
        public bool IsBarcodeDetectorSupported => inner.IsBarcodeDetectorSupported;
        public void SetAfterEventCallback(Action? onAfterEvent) => inner.SetAfterEventCallback(onAfterEvent);

        public void RegisterCallbacks(
            Action<int, int, int> onSessionEvent,
            Action<int, int, string> onBarcodeDetected,
            Action<int, int, string> onRecordingStopped)
        {
            _onSessionEvent = onSessionEvent;
            _onRecordingStopped = onRecordingStopped;
            inner.RegisterCallbacks(onSessionEvent, onBarcodeDetected, onRecordingStopped);
        }

        public void FireRawSessionEvent(int sessionId, int eventKind, int detail) =>
            _onSessionEvent?.Invoke(sessionId, eventKind, detail);

        public void FireRawRecordingStopped(int sessionId, int stopReasonCode, string payloadJson) =>
            _onRecordingStopped?.Invoke(sessionId, stopReasonCode, payloadJson);

        public ValueTask<string> EnumerateDevicesAsync(CancellationToken ct = default) => inner.EnumerateDevicesAsync(ct);

        public ValueTask<string> StartSessionAsync(int sessionId, CameraFacing facing, string? deviceId, int width, int height, uint barcodeMask, int barcodeIntervalMs, CancellationToken ct = default)
        {
            if (ThrowOnStartSession) throw new InvalidOperationException("Simulated start failure.");
            if (StartSessionOverride is not null) return ValueTask.FromResult(StartSessionOverride);
            return inner.StartSessionAsync(sessionId, facing, deviceId, width, height, barcodeMask, barcodeIntervalMs, ct);
        }

        public void AttachPreview(int sessionId, uint componentId, uint surfaceKey) => inner.AttachPreview(sessionId, componentId, surfaceKey);
        public void DetachPreview(int sessionId) => inner.DetachPreview(sessionId);
        public bool SetTorch(int sessionId, bool enabled) => inner.SetTorch(sessionId, enabled);
        public ValueTask<bool> SwitchDeviceAsync(int sessionId, string deviceId, int width, int height, CancellationToken ct = default) =>
            inner.SwitchDeviceAsync(sessionId, deviceId, width, height, ct);

        public ValueTask<string> CapturePhotoAsync(int sessionId, string blobId, float quality, CancellationToken ct = default) =>
            CapturePhotoOverride is not null
                ? ValueTask.FromResult(CapturePhotoOverride)
                : inner.CapturePhotoAsync(sessionId, blobId, quality, ct);

        public ValueTask<int> StartRecordingAsync(int sessionId, string blobId, bool includeAudio, int maxDurationMs, long maxBytes, int bitrate, string preferredMimeType, CancellationToken ct = default)
        {
            if (ThrowOnStartRecording) throw new InvalidOperationException("Simulated recorder failure.");
            return inner.StartRecordingAsync(sessionId, blobId, includeAudio, maxDurationMs, maxBytes, bitrate, preferredMimeType, ct);
        }

        public bool StopRecording(int sessionId) => !ForceStopRecordingFalse && inner.StopRecording(sessionId);
        public void StopSession(int sessionId) => inner.StopSession(sessionId);
        public ValueTask<byte[]?> ReadBlobBytesAsync(string blobId, CancellationToken ct = default) => inner.ReadBlobBytesAsync(blobId, ct);
        public bool DownloadBlob(string blobId, string fileName) => inner.DownloadBlob(blobId, fileName);
        public void RevokeBlob(string blobId) => inner.RevokeBlob(blobId);
        public void Dispose() { }
    }

    private sealed class WrappingWebAudioInterop(InMemoryWebAudioInterop inner) : IWebAudioInterop
    {
        private Action<int, int>? _onVisibilityOrRoute;

        public string? LoadClipOverride { get; set; }
        public bool ForcePlayClipFalse { get; set; }
        public bool ForceOpenPlayerFalseSilently { get; set; }
        public string? StartMicOverride { get; set; }
        public bool ThrowOnStartMic { get; set; }
        public bool ForceShortMicRead { get; set; }

        public bool IsSupported => inner.IsSupported;
        public bool IsMediaSessionSupported => inner.IsMediaSessionSupported;
        public long NowMilliseconds => inner.NowMilliseconds;
        public void SetAfterEventCallback(Action? onAfterEvent) => inner.SetAfterEventCallback(onAfterEvent);
        public void RegisterCallbacks(Action<int> onSfxVoiceEnded, Action<int, int, int> onPlayerEvent, Action<int, double> onRemoteCommand) =>
            inner.RegisterCallbacks(onSfxVoiceEnded, onPlayerEvent, onRemoteCommand);

        public void RegisterSecondaryCallbacks(Action<int, int> onVisibilityOrRoute, Action<int, int, int> onMicPcmReady)
        {
            _onVisibilityOrRoute = onVisibilityOrRoute;
            inner.RegisterSecondaryCallbacks(onVisibilityOrRoute, onMicPcmReady);
        }

        public void SimulateRouteChange() => _onVisibilityOrRoute?.Invoke(2, 0);

        public ValueTask<string> LoadClipAsync(int clipId, string url, long maxDecodedBytes, CancellationToken ct = default) =>
            LoadClipOverride is not null
                ? ValueTask.FromResult(LoadClipOverride)
                : inner.LoadClipAsync(clipId, url, maxDecodedBytes, ct);

        public bool PlayClip(int clipId, int streamId, float volume, float rate, bool autoResume) =>
            !ForcePlayClipFalse && inner.PlayClip(clipId, streamId, volume, rate, autoResume);

        public void StopStream(int streamId) => inner.StopStream(streamId);
        public void StopAllClips() => inner.StopAllClips();
        public void UnloadClip(int clipId) => inner.UnloadClip(clipId);
        public void SuspendAudioContext() => inner.SuspendAudioContext();
        public void ScheduleAudioContextIdleSuspend(int delayMilliseconds) => inner.ScheduleAudioContextIdleSuspend(delayMilliseconds);
        public void ResumeAudioContext() => inner.ResumeAudioContext();
        public bool CreatePlayer(int playerId) => inner.CreatePlayer(playerId);

        public ValueTask<bool> OpenPlayerAsync(int playerId, string url, int positionIntervalMs, CancellationToken ct = default) =>
            ForceOpenPlayerFalseSilently
                ? ValueTask.FromResult(false)
                : inner.OpenPlayerAsync(playerId, url, positionIntervalMs, ct);

        public void ControlPlayer(int playerId, int command, double numericArg) => inner.ControlPlayer(playerId, command, numericArg);
        public bool ReadPlayerMetrics(int playerId, Span<double> destination) => inner.ReadPlayerMetrics(playerId, destination);
        public void DisposePlayer(int playerId) => inner.DisposePlayer(playerId);
        public void SetNowPlayingMetadata(string title, string? artist, string? album, string? artworkUrl, double duration, double elapsed, float rate) =>
            inner.SetNowPlayingMetadata(title, artist, album, artworkUrl, duration, elapsed, rate);
        public void SetNowPlayingCommands(int commandMask) => inner.SetNowPlayingCommands(commandMask);
        public void ClearNowPlaying() => inner.ClearNowPlaying();

        public ValueTask<string> StartMicCaptureAsync(int sampleRate, int channels, int formatCode, int bufferFrames, CancellationToken ct = default)
        {
            if (ThrowOnStartMic) throw new InvalidOperationException("Simulated mic start error.");
            if (StartMicOverride is not null) return ValueTask.FromResult(StartMicOverride);
            return inner.StartMicCaptureAsync(sampleRate, channels, formatCode, bufferFrames, ct);
        }

        public int ReadMicPcm(Span<byte> destination) =>
            ForceShortMicRead ? Math.Min(4, destination.Length) : inner.ReadMicPcm(destination);

        public void StopMicCapture() => inner.StopMicCapture();
        public void Dispose() { }
    }

    private sealed class WrappingWebVideoInterop(InMemoryWebVideoInterop inner) : IWebVideoInterop
    {
        public bool ForceReadTelemetryFalse { get; set; }

        public bool IsSupported => inner.IsSupported;
        public bool IsNativeHlsSupported => inner.IsNativeHlsSupported;
        public bool IsPictureInPictureSupported => inner.IsPictureInPictureSupported;
        public void SetAfterEventCallback(Action? onAfterEvent) => inner.SetAfterEventCallback(onAfterEvent);
        public void RegisterPlayerCallbacks(Action<uint, int, int> onStateOrError, Action<uint> onTelemetryUpdated) =>
            inner.RegisterPlayerCallbacks(onStateOrError, onTelemetryUpdated);
        public bool ReadTelemetry(uint componentId, Span<double> destination) =>
            !ForceReadTelemetryFalse && inner.ReadTelemetry(componentId, destination);
        public void SyncPlayer(uint componentId, uint surfaceKey, string? sourceUrl, bool useHlsJs, string? hlsModuleUrl, bool allowCdnFallback, bool playing, bool muted, bool loop, float volume, float playbackRate, bool showControls, bool enableMediaSession, string? title, string? artist) =>
            inner.SyncPlayer(componentId, surfaceKey, sourceUrl, useHlsJs, hlsModuleUrl, allowCdnFallback, playing, muted, loop, volume, playbackRate, showControls, enableMediaSession, title, artist);
        public void Seek(uint componentId, double positionSeconds) => inner.Seek(componentId, positionSeconds);
        public ValueTask<bool> SetPictureInPictureAsync(uint componentId, bool enabled, CancellationToken ct = default) =>
            inner.SetPictureInPictureAsync(componentId, enabled, ct);
        public void DetachPlayer(uint componentId) => inner.DetachPlayer(componentId);
        public void Dispose() { }
    }

    private static InMemoryWebMapLibreInterop.MapRecord? FindSingleSimpleMap(InMemoryWebMapLibreInterop interop)
    {
        for (int id = 100_000; id < 105_000; id++)
        {
            if (interop.TryGetMap(id, out InMemoryWebMapLibreInterop.MapRecord? rec))
            {
                return rec;
            }
        }

        return null;
    }

    private static uint FindSingleVideoComponentId(InMemoryWebVideoInterop interop)
    {
        foreach (uint id in interop.ActiveComponentIds)
        {
            return id;
        }

        throw new InvalidOperationException("No mounted web video component found.");
    }
}
