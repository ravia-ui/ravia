using Ravia.Gpu;
using Ravia.MapLibre;
using Ravia.Maps;

namespace Ravia.Learn.Snippets;

public static class M5c2MapLibreSnippets
{
    public static async Task<int> QueryAndExportHeadlessAsync()
    {
        var options = new MapLibreOptions
        {
            HttpHeaderRules =
            [
                new MapHttpHeaderRule(
                    UrlPattern: "https://maps.spotgide.com/**",
                    Headers: [new MapHttpHeader("X-App-Client", "RaviaUi")]),
            ],
        };

        using var mock = new MockMapLibreEngine(options: options);
        mock.AddMockFeature(new MapRenderedFeature(
            "poi-label",
            "openmaptiles",
            "poi",
            """{"type":"Feature","properties":{"name":"Wawel","rank":1}}""",
            """{"name":"Wawel","rank":1}"""));

        using var map = new MapLibreController(
            center: new GeoPoint(50.0647, 19.9450),
            zoom: 12.5,
            pitch: 35.0,
            bearing: -15.0,
            projection: MapProjectionKind.Globe,
            options: options,
            engineFactory: _ => mock);

        map.SetStyleUrl(MapLibreStylePresets.SpotgideStyleUrl);
        map.SetBounds(new MapCameraBoundsOptions { MinZoom = 4.0, MaxZoom = 18.0 });
        map.SetPadding(new MapEdgeInsets(Top: 12, Right: 12, Bottom: 96, Left: 12));

        await map.SetGeoJsonSourceAsync(
            "route-src",
            MapLibreJsonHelpers.BuildLineStringGeoJson([new GeoPoint(50.0619, 19.9368), new GeoPoint(50.0540, 19.9354)]));
        await map.AddLayerAsync(new MapLayerSpec(
            "route-line",
            MapLayerKind.Line,
            "route-src",
            PaintJson: """{"line-color":"#2563EB","line-width":4.0}"""));

        // Tier 2: clustered GeoJSON source, source query, custom sprite, and image overlay
        await map.AddGeoJsonSourceAsync(
            "pois-src",
            """{"type":"FeatureCollection","features":[{"type":"Feature","properties":{"name":"A"},"geometry":{"type":"Point","coordinates":[19.936,50.061]}},{"type":"Feature","properties":{"name":"B"},"geometry":{"type":"Point","coordinates":[19.937,50.062]}}]}""",
            new MapGeoJsonSourceOptions { Cluster = true, ClusterRadius = 50, ClusterMaxZoom = 14 });
        IReadOnlyList<MapSourceFeature> srcFeatures = await map.QuerySourceFeaturesAsync("pois-src");

        byte[] rgba = new byte[4 * 4 * 4];
        await map.AddImageAsync("pin-badge", new MapImageData(4, 4, rgba), new MapStyleImageOptions { PixelRatio = 2f });
        await map.AddImageSourceAsync(
            "radar-src",
            new MapImageQuad(new GeoPoint(50.08, 19.91), new GeoPoint(50.08, 19.97), new GeoPoint(50.04, 19.97), new GeoPoint(50.04, 19.91)),
            new MapImageData(4, 4, rgba));

        await map.SetPaintPropertyAsync("route-line", "line-color", "\"#EF4444\"");
        await map.SetLayerVisibilityAsync("route-line", true);
        await map.SetFeatureStateAsync(
            new MapFeatureTarget("openmaptiles", MapFeatureId.FromInt64(42), SourceLayer: "building"),
            """{"hover":true}""");
        GeoBounds visible = await map.GetBoundsAsync();
        MapCameraState preview = await map.CameraForBoundsAsync(visible, paddingPt: 24f);
        IReadOnlyList<MapStyleLayerInfo> layers = await map.ListLayersAsync();

        // Filtered rendered query (supports null layerIds with expression filter)
        map.FlyTo(preview.Center, zoom: 14.0, pitch: 45.0, bearing: 20.0, durationMs: 900);
        IReadOnlyList<MapRenderedFeature> hits = await map.QueryRenderedFeaturesAsync(
            400f, 300f, ["poi-label"], filterJson: """["<=",["get","rank"],2]""");

        // Tier 3: offline regions, cache DB maintenance, 3D terrain/sky/light, and static PNG snapshot
        MapOfflineRegionDefinition offlineDef = MapOfflineRegionDefinition.FromBounds(
            MapLibreStylePresets.SpotgideStyleUrl,
            new GeoBounds(50.04, 19.92, 50.07, 19.96),
            minZoom: 10.0,
            maxZoom: 14.0);
        MapOfflineRegionInfo region = await map.CreateOfflineRegionAsync(offlineDef, "Krakow"u8.ToArray());
        await map.StartOfflineRegionDownloadAsync(region.Id, observeEvents: true);
        await map.PauseOfflineRegionDownloadAsync(region.Id);
        await map.RunCacheDatabaseOperationAsync(MapCacheDatabaseOperation.Pack);

        await map.AddRasterDemSourceAsync(new MapRasterDemSourceSpec(
            "dem-src",
            Tiles: ["https://dem.example/{z}/{x}/{y}.png"],
            Encoding: MapRasterDemEncoding.Terrarium));
        await map.SetTerrainAsync(new MapTerrainSpec("dem-src", Exaggeration: 1.4));
        await map.SetSkyAsync(new MapSkySpec(SkyColor: "#3B82F6", HorizonColor: "#E0F2FE", AtmosphereBlend: 0.75));
        await map.SetLightAsync(new MapLightSpec(Anchor: "viewport", Color: "#FFFFFF", Intensity: 0.65));

        using MapStillImage snapshot = await map.RequestStillImageAsync(new MapStillImageRequest(Width: 320, Height: 240, ScaleFactor: 1f));
        byte[] staticPng = snapshot.EncodePng();

        using var offscreen = RaviaOffscreenRenderer.CreateStandalone(
            new OffscreenRenderOptions(640, 480, dpiScale: 1f, theme: ThemePalettes.Dark));
        using RaviaEncodedImage png = offscreen.RenderComponentToPng(new MapLibreView
        {
            Controller = map,
            ShowHeadingPuck = true,
            ShowScaleBar = true,
        });

        return hits.Count + srcFeatures.Count + layers.Count + (png.ByteLength > 0 && staticPng.Length > 0 ? 1 : 0);
    }
}
