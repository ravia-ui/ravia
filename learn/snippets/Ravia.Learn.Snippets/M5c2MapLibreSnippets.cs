using Ravia.Gpu;
using Ravia.MapLibre;
using Ravia.Maps;

namespace Ravia.Learn.Snippets;

public static class M5c2MapLibreSnippets
{
    public static async Task<int> QueryAndExportHeadlessAsync()
    {
        using var mock = new MockMapLibreEngine();
        mock.AddMockFeature(new MapRenderedFeature(
            "poi-label",
            "openmaptiles",
            "poi",
            """{"type":"Feature","properties":{"name":"Wawel"}}""",
            """{"name":"Wawel"}"""));

        using var map = new MapLibreController(
            center: new GeoPoint(50.0647, 19.9450),
            zoom: 12.5,
            pitch: 35.0,
            bearing: -15.0,
            projection: MapProjectionKind.Globe,
            engineFactory: _ => mock);

        map.SetStyleUrl(MapLibreStylePresets.SpotgideStyleUrl);
        map.SetBounds(new MapCameraBoundsOptions { MinZoom = 4.0, MaxZoom = 18.0 });
        await map.SetGeoJsonSourceAsync(
            "route-src",
            MapLibreJsonHelpers.BuildLineStringGeoJson([new GeoPoint(50.0619, 19.9368), new GeoPoint(50.0540, 19.9354)]));
        await map.AddLayerAsync(new MapLayerSpec(
            "route-line",
            MapLayerKind.Line,
            "route-src",
            PaintJson: """{"line-color":"#2563EB","line-width":4.0}"""));

        await map.SetPaintPropertyAsync("route-line", "line-color", "\"#EF4444\"");
        await map.SetLayerVisibilityAsync("route-line", true);
        await map.SetFeatureStateAsync(
            new MapFeatureTarget("openmaptiles", MapFeatureId.FromInt64(42), SourceLayer: "building"),
            """{"hover":true}""");
        GeoBounds visible = await map.GetBoundsAsync();
        MapCameraState preview = await map.CameraForBoundsAsync(visible, paddingPt: 24f);
        IReadOnlyList<MapStyleLayerInfo> layers = await map.ListLayersAsync();

        map.FlyTo(preview.Center, zoom: 14.0, pitch: 45.0, bearing: 20.0, durationMs: 900);
        IReadOnlyList<MapRenderedFeature> hits = await map.QueryRenderedFeaturesAsync(400f, 300f, ["poi-label"]);

        using var offscreen = RaviaOffscreenRenderer.CreateStandalone(
            new OffscreenRenderOptions(640, 480, dpiScale: 1f, theme: ThemePalettes.Dark));
        using RaviaEncodedImage png = offscreen.RenderComponentToPng(new MapLibreView
        {
            Controller = map,
            ShowHeadingPuck = true,
            ShowScaleBar = true,
        });

        return hits.Count + layers.Count + (png.ByteLength > 0 ? 1 : 0);
    }
}
