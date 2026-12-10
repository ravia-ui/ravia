---
title: "Maps (2D Slippy Map & GPX)"
description: "Render interactive zero-GC 2D slippy maps over Canvas with Web Mercator projection, pluggable disk/offline tile caches, GPX polylines, GPU-projected .ravia MapMarker overlays, and Frame-1 RaviaOffscreenRenderer static PNG export."
---

[`Ravia.Maps`](/api/ravia.maps/) delivers a pure `net11.0`, NativeAOT-compatible 2D slippy map built directly on Ravia's native `<Canvas>` draw-list (`DrawImageRect` + `DrawPolyline`), `ImageCacheManager` zero-LOH decoding, and post-layout GPU `VisualEffect.Translate` marker positioning — with **0 bytes of steady-state GC** and **0.0% idle CPU**.

## Features

- **Double-precision Web Mercator (`EPSG:3857`):** [`WebMercatorProjection`](/api/ravia.maps/webmercatorprojection/) supports continuous fractional zoom (`0..20`), horizontal world wrapping (including multi-copy low-zoom viewports), latitude clamping (`±85.05112878°`), `Project`/`Unproject`, `TilesCovering`, `TileRect`, and `FitBounds`.
- **Pluggable Tile Sources & Bounded Disk Cache:** [`IMapTileSource`](/api/ravia.maps/imaptilesource/) + [`IMapTileCache`](/api/ravia.maps/imaptilecache/) stream PNG/JPEG/WebP tiles straight into unmanaged [`UnmanagedByteBuffer`](/api/ravia/unmanagedbytebuffer/) (zero LOH allocations even for 150–175 KiB `@2x` retina tiles). Built-in presets include [`MapTileSources.CreateSpotgide`](/api/ravia.maps/maptilesources/) (`https://maps.spotgide.com/styles/Spotgide/{z}/{x}/{y}{r}.png`), `CreateOpenStreetMap`, custom `{z}/{x}/{y}{r}` / `{s}` templates, bounded LRU [`DiskMapTileCache`](/api/ravia.maps/diskmaptilecache/), [`MemoryMapTileCache`](/api/ravia.maps/memorymaptilecache/), and deterministic offline [`ProceduralMapTileSource`](/api/ravia.maps/proceduralmaptilesource/).
- **4-Level Ancestor Sub-Rect Fallback (`TileDraw`):** While higher-zoom tiles load, `<MapView>` blits normalized UV sub-rectangles from ready ancestor tiles (`z-1..z-4`) via `CanvasDrawContext.DrawImageRect` with zero blank flashes.
- **NativeAOT GPX 1.0/1.1 Parser & Polylines:** [`GpxParser`](/api/ravia.maps/gpxparser/) parses `<trk>`, `<rte>`, and `<wpt>` via reflection-free `XmlReader` (`DtdProcessing.Prohibit`). [`PolylineSimplifier`](/api/ravia.maps/polylinesimplifier/) unwraps antimeridian crossings (`±180°`), clips segments via Liang-Barsky, and simplifies with iterative Douglas-Peucker into reusable scratch buffers.
- **GPU-Projected `.ravia` `<MapMarker>` Overlays & `<MapThumbnailPin>`:** [`MapMarker`](/api/ravia.maps/mapmarker/) cascades [`MapViewportSnapshot`](/api/ravia.maps/mapviewportsnapshot/), culls off-screen markers, and positions arbitrary `.ravia` controls via GPU `VisualEffect.Translate` (zero right-edge shrink-wrap, zero marker relayouts during 120 Hz pan/zoom, full click hit-testing).
- **Identical Static PNG/JPEG Export:** [`RaviaOffscreenRenderer`](/api/ravia.gpu/raviaoffscreenrenderer/) renders `<MapView>` + tiles + GPX polylines + `<MapMarker>` overlays synchronously on Frame 1 with zero placeholder frames (pre-warm remote tiles via [`MapController.PrefetchViewportAsync`](/api/ravia.maps/mapcontroller/)).

## Declarative `.ravia` Usage

```razor
@using Ravia.Maps

<MapView Controller="@_map"
         TileSource="@_tiles"
         Polylines="@_tracks"
         WheelZoomMode="WheelZoomMode.Always"
         ShowScaleBar="true"
         Class="w-full h-[420px] rounded-xl border border-subtle overflow-hidden">
    <MapMarker Latitude="46.5475" Longitude="7.9826" AnchorX="0.5" AnchorY="0.5" Width="44" Height="44">
        <MapThumbnailPin Label="JJ" Selected="true" OnClick="SelectPeak" />
    </MapMarker>

    @* Zero-GC dynamic markers in a loop (passes Index into static Template thunk): *@
    @for (int i = 0; i < _stops.Length; i++)
    {
        <MapMarker @key="@_stops[i].Id" Index="@i" Latitude="@_stops[i].Lat" Longitude="@_stops[i].Lon" AnchorX="0.5" AnchorY="0.5" Width="44" Height="44">
            <Template Context="idx">
                <MapThumbnailPin Label="@_stops[idx].Code" PinKey="@_stops[idx].Id" OnSelect="SelectStop" />
            </Template>
        </MapMarker>
    }
</MapView>
```

## Camera Control, Wheel Modes & Static Export

- **`WheelZoomMode.Always` (default):** Mouse wheel over `<MapView>` zooms smoothly around the pointer and prevents enclosing `<ScrollView>`s from scrolling.
- **`WheelZoomMode.CtrlOrMetaOnly`:** Zooms when `Ctrl`/`Cmd` is held; bare wheel events bubble cleanly to enclosing `<ScrollView>`s.
- **`WheelZoomMode.Disabled`:** Disables mouse-wheel zoom completely.
- **Static / Non-Interactive Maps (`Interactive="false"`, `ShowAttribution="false"`):** Set `Interactive="false"` when embedding `<MapView>` inside selectable cards, print pages, or offscreen exports to disable pan, pinch, double-tap, wheel capture, grab cursors, and `OnMapClick` so parent containers receive pointer and scroll input. Set `ShowAttribution="false"` to hide the attribution pill (for example when raster tiles are disabled). During synchronous [`RaviaOffscreenRenderer`](/api/ravia.gpu/raviaoffscreenrenderer/) export, missing high-zoom tiles automatically fall back to disk-cached ancestor tiles (`z-1..z-4`) on Frame 1.
- **Failed-Tile Recovery:** Transient network errors retry automatically after a 5-second cooldown or immediately via `controller.RetryFailedTiles()`.

```csharp
using Ravia.Gpu;
using Ravia.Maps;

var map = new MapController(new GeoPoint(46.575, 7.975), zoom: 10.6);
using var cache = new MemoryMapTileCache();
using var spotgide = MapTileSources.CreateSpotgide(cache: cache);

// Optional pre-warm for remote HTTP sources before synchronous offscreen export:
await map.PrefetchViewportAsync(spotgide, logicalWidth: 600f, logicalHeight: 400f, dpiScale: 2f);

using var offscreen = RaviaOffscreenRenderer.CreateStandalone(
    new OffscreenRenderOptions(width: 1200, height: 800, dpiScale: 2f, theme: ThemePalettes.Light));

using RaviaEncodedImage png = offscreen.RenderComponentToPng(new MapView
{
    Controller = map,
    TileSource = spotgide,
    ShowScaleBar = true,
});
```

## Need Vector Tiles, Curved SDF Labels, or 3D Globe Projection?

See [MapLibre (Vector & 3D Globe Maps)](/components/controls/maplibre/) for the opt-in [`Ravia.MapLibre`](/api/ravia.maplibre/) package backed by native `maplibre-native-c` over Ravia's zero-copy `<GpuViewport>`.
