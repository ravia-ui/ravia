using Ravia.Gpu;
using Ravia.Maps;

namespace Ravia.Learn.Snippets;

/// <summary>Compile-checked snippets demonstrating M5c.1 Ravia.Maps slippy maps, GPX parsing, and static export.</summary>
public static class M5c1MapsSnippets
{
    public static MapPolyline[] ParseGpxRoute(string gpxXml)
    {
        GpxDocument doc = GpxParser.Parse(gpxXml);
        return doc.ToPolylines(
            strokeColor: ColorToken.FromHexRgba(0x2563EBFFu),
            strokeWidth: 4f,
            casingColor: ColorToken.FromHexRgba(0xFFFFFFFFu),
            casingWidth: 6.5f);
    }

    public static byte[] ExportOfflineMapPng(MapController controller, MapPolyline[] tracks)
    {
        ProceduralMapTileSource tiles = MapTileSources.CreateProcedural(darkTheme: false);
        using var offscreen = RaviaOffscreenRenderer.CreateStandalone(
            new OffscreenRenderOptions(width: 800, height: 600, dpiScale: 2f, theme: ThemePalettes.Light));

        var view = new MapView
        {
            Controller = controller,
            TileSource = tiles,
            Polylines = tracks,
            ShowScaleBar = true,
            Style = StyleOverride.Empty.WithWidth(Dimension.Percent(100f)).WithHeight(Dimension.Percent(100f)),
        };

        using RaviaEncodedImage png = offscreen.RenderComponentToPng(view);
        return png.AsSpan().ToArray();
    }

    public static async Task<int> PrefetchSpotgideViewportAsync(
        MapController controller,
        IMapTileCache cache,
        CancellationToken ct = default)
    {
        using HttpMapTileSource spotgide = MapTileSources.CreateSpotgide(cache: cache);
        return await controller.PrefetchViewportAsync(spotgide, logicalWidth: 800f, logicalHeight: 600f, dpiScale: 2f, ct);
    }
}
