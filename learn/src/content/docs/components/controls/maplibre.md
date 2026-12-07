---
title: "MapLibre (Vector & 3D Globe Maps)"
description: "Opt-in NativeAOT vector & 3D globe maps via maplibre-native-c over Ravia's zero-copy <GpuViewport>, with curved SDF labels, dynamic GeoJSON/layer mutation, feature state, camera/pointer events, bounds constraints, interaction toggles, heading puck, globe-occluded <MapMarker> overlays, and MockMapLibreEngine for headless tests."
---

[`Ravia.MapLibre`](/api/ravia.maplibre/) is an opt-in, NativeAOT-compatible vector and 3D globe map package (`0 B` overhead for apps that do not reference it) backed by pinned `maplibre-native-c` (`v0.202612.2`, BSD-2-Clause) composited directly inside Ravia's single-pass `<GpuViewport>` via zero-copy Apple Metal `IOSurfaceRef` import (`MTLDevice::newTextureWithDescriptor:iosurface:plane:`) on macOS/iOS and zero-LOH premultiplied RGBA8 upload elsewhere.

For lightweight 2D raster slippy maps and 300 DPI static print export with zero external native library, see [Maps (2D Slippy Map & GPX)](/components/controls/maps/).

## Features

- **Full MapLibre Vector Styles & 3D Globe:** Renders live multi-layer vector styles such as [`MapLibreStylePresets.SpotgideStyleUrl`](/api/ravia.maplibre/maplibrestylepresets/) (`https://maps.spotgide.com/styles/Spotgide/style.json` — 102 layers, 19 curved SDF symbol layers) and toggles [`MapProjectionKind.Mercator`](/api/ravia.maplibre/mapprojectionkind/) ↔ `MapProjectionKind.Globe` without reloading the style.
- **Zero-Copy Apple Metal Transport & `0 B` Steady-State GC:** Imports `IOSurfaceRef` frames directly into `wgpu::Texture` (`Bgra8Unorm`/`Rgba8Unorm`), retires frames via a process-static lock-free 64-slot pool, composites stationary tile updates via zero-relayout `CachedViewportRedraw`, and drops to `0.0%` idle CPU once `OnMapIdle` settles.
- **Frame-Exact `.ravia` `<MapMarker>` Overlays & Globe Occlusion:** Reuses [`MapMarker`](/api/ravia.maps/mapmarker/) and [`MapThumbnailPin`](/api/ravia.maps/mapthumbnailpin/) via [`IMapProjector`](/api/ravia.maps/imapprojector/) + [`MapViewportSnapshot.TryProject`](/api/ravia.maps/mapviewportsnapshot/), keeping marker transforms locked to the rendered frame with `0`-frame lag and automatically culling far-hemisphere markers in 3D globe mode.
- **MapLibre GL JS Tier 1 Events, Bounds, Layer Mutation, Feature State & Toggles:**
  - **Lifecycle & Camera Events (view + controller):** `OnLoad` / `Loaded` (single-fire initial full load), post-prune `OnResize` / `Resized`, and balanced `OnMoveStart`/`OnMove`/`OnMoveEnd`, `OnZoomStart`/`OnZoom`/`OnZoomEnd`, `OnRotateStart`/`OnRotate`/`OnRotateEnd`, `OnPitchStart`/`OnPitch`/`OnPitchEnd` (`MapLibreCameraEvent` with `Origin` `UserGesture` vs. `Programmatic`).
  - **Pointer & Drag Events (`<MapLibreView>`):** Primary-only `OnDragStart`/`OnDrag`/`OnDragEnd`, `OnMouseMove` (zero hit-test cost when unbound), deduplicated `OnMouseEnter`/`OnMouseLeave`, `OnDoubleClick`, and `OnContextMenu` (coexisting with right-drag 3D tilt/rotate via a `4 pt` movement slop).
  - **Camera Bounds & Constraints:** Partial-update merged `SetBounds(MapCameraBoundsOptions)` (`MaxBounds`, `ClearMaxBounds`, `MinZoom`, `MaxZoom`, `MinPitch`, `MaxPitch`), `GetBoundsAsync`, and `CameraForBoundsAsync`.
  - **Runtime Layer & Source Mutation:** `SetPaintPropertyAsync`, `SetLayoutPropertyAsync`, `GetLayerPropertyAsync`, `SetLayerFilterAsync` (pass `null` to reset), `SetLayerVisibilityAsync`, `MoveLayerAsync`, `ListLayersAsync`, and `ListSourcesAsync`.
  - **120 Hz Vector Feature State:** Non-boxing `MapFeatureId` (`string`, `long`, `ulong`, finite `double`) with `SetFeatureStateAsync`, `GetFeatureStateAsync`, and `RemoveFeatureStateAsync`.
  - **Interaction Toggles:** `Interactive`, `DragPanEnabled`, `ScrollZoomEnabled`, `DragRotateEnabled`, `DoubleClickZoomEnabled`, and `TouchZoomRotateEnabled` dynamically gate viewport gestures and wheel scroll-bubbling while keeping `ShowNavigationControl` and pointer inspection callbacks active.
- **3D Tilt, Bearing, Navigation Controls & Heading Puck:** Bare drag pans, right-click drag (macOS `Control+Drag`) or `Shift+Drag` / `Alt+Drag` adjusts 3D pitch (`0°..60°`) & bearing, two-finger pinch zooms & rotates around the focal point, `ShowNavigationControl="true"` (default) renders top-right Zoom `+/-`, live-rotating Compass (`ResetNorth`), and `2D`/`3D` (`TogglePitch`) buttons, and `ShowHeadingPuck="true"` renders a zero-GC projected GPS accuracy ring + compass arrow.
- **Deterministic Headless Testing:** [`MockMapLibreEngine`](/api/ravia.maplibre/mockmaplibreengine/) powers offline `Ravia.Testing` and `RaviaOffscreenRenderer` PNG export without downloading native binaries.

## Fetching the Pinned Native Binary

`Ravia.MapLibre` uses a single-RID SHA-256-verified fetch script so CI and offline builds stay fast and self-contained:

```bash
make fetch-maplibre
# or explicitly choose a target RID:
./tools/fetch-maplibre-native.sh macos-arm64
```

Cached binaries are automatically copied on desktop builds/publishes via `Ravia.MapLibre.targets` and probed by [`MapLibreNativeLoader`](/api/ravia.maplibre.native/maplibrenativeloader/) (`AppContext.BaseDirectory` → `MAPLIBRE_NATIVE_C_DIR` → `~/.cache/ravia/maplibre-native-c/v0.202612.2/<rid>/lib/`).

## Declarative `.ravia` Usage

```razor
@using Ravia.Maps
@using Ravia.MapLibre

<MapLibreView Controller="@_map"
              StyleUrl="@MapLibreStylePresets.SpotgideStyleUrl"
              Projection="@(_globe ? MapProjectionKind.Globe : MapProjectionKind.Mercator)"
              Interactive="@_interactive"
              DragPanEnabled="true"
              ScrollZoomEnabled="true"
              DragRotateEnabled="true"
              UserLocation="@_userLocation"
              ShowHeadingPuck="true"
              ShowScaleBar="true"
              WheelZoomMode="WheelZoomMode.Always"
              OnLoad="HandleMapLoad"
              OnStyleLoaded="HandleStyleLoaded"
              OnMoveEnd="HandleMoveEnd"
              OnContextMenu="HandleContextMenu"
              OnMapClick="HandleMapClick"
              TestId="spotgide-map"
              Class="w-full h-[420px] rounded-xl border border-subtle overflow-hidden">
    <MapMarker Latitude="50.0540" Longitude="19.9354" AnchorX="0.5" AnchorY="1.0" Width="44" Height="44">
        <MapThumbnailPin Label="WW" Selected="true" />
    </MapMarker>
</MapLibreView>
```

## Controller, Bounds, Runtime Layer Mutation, Feature State & Headless Testing

```csharp
using Ravia.MapLibre;
using Ravia.Maps;
using Ravia.Testing;

var mock = new MockMapLibreEngine();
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

map.SetBounds(new MapCameraBoundsOptions { MinZoom = 4.0, MaxZoom = 18.0 });
map.MoveEnded += ev => { /* ViewModel camera hook (0 B GC) */ };

await map.SetGeoJsonSourceAsync("route-src", MapLibreJsonHelpers.BuildLineStringGeoJson(
    [new GeoPoint(50.0619, 19.9368), new GeoPoint(50.0540, 19.9354)],
    "Old Town Walk"));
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
IReadOnlyList<MapRenderedFeature> hits = await map.QueryRenderedFeaturesAsync(400f, 300f, ["poi-label"]);
```

## Memory & Resize Behavior

- **Zero-squeeze live resize (`GpuViewportFlags.PixelCentered`):** During window resizes, `<MapLibreView>` crops or centers the active GPU texture at 1:1 physical pixels while MapLibre renders the new extent, keeping zoom constant and `<MapMarker>` pins locked to the map without stretching.
- **Bounded native tile/renderer caches (`MapLibreOptions`):** By default, `TileCacheEnabled` is `false` (offscreen parsed vector tiles and Metal GPU buffers are released immediately), `PrefetchZoomDelta` is `1`, `MaxAmbientCacheBytes` is `16 MiB`, and `AutoReduceMemoryOnIdle` trims rebuildable MapLibre caches when the map settles to idle. Supply a file-backed `CachePath` for fast disk-cached tile reloads with zero SQLite RAM overhead, or call `controller.ReduceMemoryUse()` manually on memory pressure.
