---
title: "MapLibre (Vector & 3D Globe Maps)"
description: "Opt-in NativeAOT vector & 3D globe maps via maplibre-native-c over Ravia's zero-copy <GpuViewport>, with curved SDF labels, clustering, sprites/overlays, HTTP/URL transforms, offline regions, kinetic inertia, keyboard nav, 3D terrain/sky/light, static PNG snapshots, and <MapPopup>."
---

[`Ravia.MapLibre`](/api/ravia.maplibre/) is an opt-in, NativeAOT-compatible vector and 3D globe map package (`0 B` overhead for apps that do not reference it) backed by pinned `maplibre-native-c` (`v0.202612.2`, BSD-2-Clause) composited directly inside Ravia's single-pass `<GpuViewport>` via zero-copy Apple Metal `IOSurfaceRef` import (`MTLDevice::newTextureWithDescriptor:iosurface:plane:`) on macOS/iOS and zero-LOH premultiplied RGBA8 upload elsewhere.

For lightweight 2D raster slippy maps and 300 DPI static print export with zero external native library, see [Maps (2D Slippy Map & GPX)](/components/controls/maps/).

## Features

- **Full MapLibre Vector Styles & 3D Globe:** Renders live multi-layer vector styles such as [`MapLibreStylePresets.SpotgideStyleUrl`](/api/ravia.maplibre/maplibrestylepresets/) (`https://maps.spotgide.com/styles/Spotgide/style.json` — 102 layers, 19 curved SDF symbol layers) and toggles [`MapProjectionKind.Mercator`](/api/ravia.maplibre/mapprojectionkind/) ↔ `MapProjectionKind.Globe` without reloading the style.
- **Zero-Copy Apple Metal Transport & `0 B` Steady-State GC:** Imports `IOSurfaceRef` frames directly into `wgpu::Texture` (`Bgra8Unorm`/`Rgba8Unorm`), retires frames via a process-static lock-free 64-slot pool, composites stationary tile updates via zero-relayout `CachedViewportRedraw`, and drops to `0.0%` idle CPU once `OnMapIdle` settles.
- **Frame-Exact `.ravia` `<MapMarker>` Overlays & Globe Occlusion:** Reuses [`MapMarker`](/api/ravia.maps/mapmarker/) and [`MapThumbnailPin`](/api/ravia.maps/mapthumbnailpin/) via [`IMapProjector`](/api/ravia.maps/imapprojector/) + [`MapViewportSnapshot.TryProject`](/api/ravia.maps/mapviewportsnapshot/), keeping marker transforms locked to the rendered frame with `0`-frame lag and automatically culling far-hemisphere markers in 3D globe mode.
- **MapLibre GL JS Tier 1 Parity (Events, Bounds, Layer Mutation, Feature State & Toggles):**
  - **Lifecycle & Camera Events (view + controller):** `OnLoad` / `Loaded` (single-fire initial full load), post-prune `OnResize` / `Resized`, and balanced `OnMoveStart`/`OnMove`/`OnMoveEnd`, `OnZoomStart`/`OnZoom`/`OnZoomEnd`, `OnRotateStart`/`OnRotate`/`OnRotateEnd`, `OnPitchStart`/`OnPitch`/`OnPitchEnd` (`MapLibreCameraEvent` with `Origin` `UserGesture` vs. `Programmatic`).
  - **Pointer & Drag Events (`<MapLibreView>`):** Primary-only `OnDragStart`/`OnDrag`/`OnDragEnd`, `OnMouseMove` (zero hit-test cost when unbound), deduplicated `OnMouseEnter`/`OnMouseLeave`, `OnDoubleClick`, and `OnContextMenu` (coexisting with right-drag 3D tilt/rotate via a `4 pt` movement slop).
  - **Camera Bounds & Constraints:** Partial-update merged `SetBounds(MapCameraBoundsOptions)` (`MaxBounds`, `ClearMaxBounds`, `MinZoom`, `MaxZoom`, `MinPitch`, `MaxPitch`), `GetBoundsAsync`, and `CameraForBoundsAsync`.
  - **Runtime Layer & Source Mutation:** `SetPaintPropertyAsync`, `SetLayoutPropertyAsync`, `GetLayerPropertyAsync`, `SetLayerFilterAsync` (pass `null` to reset), `SetLayerVisibilityAsync`, `MoveLayerAsync`, `ListLayersAsync`, and `ListSourcesAsync`.
  - **120 Hz Vector Feature State:** Non-boxing `MapFeatureId` (`string`, `long`, `ulong`, finite `double`) with `SetFeatureStateAsync`, `GetFeatureStateAsync`, and `RemoveFeatureStateAsync`.
  - **Interaction Toggles:** `Interactive`, `DragPanEnabled`, `ScrollZoomEnabled`, `DragRotateEnabled`, `DoubleClickZoomEnabled`, and `TouchZoomRotateEnabled`.
- **MapLibre GL JS Tier 2 Parity (Clustering, Filtered Queries, Sprites & Overlays, Transforms & Padding):**
  - **GeoJSON Clustering & Cluster Queries:** `AddGeoJsonSourceAsync` / `SetGeoJsonSourceAsync(options)` / `SetGeoJsonSourceUrlAsync` / `SetGeoJsonSourceSynchronousTilingAsync` with `MapGeoJsonSourceOptions` (`Cluster`, `ClusterRadius`, `ClusterMaxZoom`, `ClusterMinPoints`, `ClusterPropertiesJson`, `MinZoom`, `MaxZoom`, `Tolerance`, `Buffer`, `LineMetrics`) plus `GetClusterChildrenAsync`, `GetClusterLeavesAsync(limit, offset)`, and `GetClusterExpansionZoomAsync`.
  - **Source & Expression-Filtered Queries:** `QuerySourceFeaturesAsync(sourceId, sourceLayerIds, filterJson)` and filtered `QueryRenderedFeaturesAsync` / `QueryRenderedFeaturesInBoxAsync` overloads accepting MapLibre expression JSON filters (even when `layerIds` is `null`).
  - **Runtime Custom Sprites & Geo-Referenced Image Overlays:** `AddImageAsync` (straight or premultiplied RGBA8 via `MapImageData`, auto-premultiplied off the LOH, with `MapStyleImageOptions` for pixel ratio, SDF, 9-slice `StretchX`/`StretchY`, `Content`, and text fit), `RemoveImageAsync`, `HasImageAsync`, `OnStyleImageMissing` / `StyleImageMissing`, plus 4-corner `MapImageQuad` overlays (`AddImageSourceAsync`, `AddImageSourceFromUrlAsync`, `UpdateImageSourceImageAsync`, `SetImageSourceUrlAsync`, `SetImageSourceCoordinatesAsync`, `GetImageSourceCoordinatesAsync`).
  - **HTTP Header & URL Transforms (`TransformRequest`) + `OnSourceData`:** Declarative native-evaluated `HttpHeaderRules` / `UrlQueryRules` (glob `*`/`**`/`?` + `\` escapes, `MapResourceKindFlags`, first-match-wins) and dynamic `HttpHeaderTransform` / `UrlTransform` callbacks configurable at startup on `MapLibreOptions` (applied before initial style/tile fetches) or swapped at runtime via `SetHttpHeaderRulesAsync` / `SetHttpHeaderTransformAsync` / `SetUrlQueryRulesAsync` / `SetUrlTransformAsync` / `Clear*`, alongside `OnSourceData` / `SourceData` (0.0% idle CPU, no spurious re-renders).
  - **Camera Padding & Asymmetric Fit:** `MapEdgeInsets(Top, Right, Bottom, Left)`, `SetPadding(MapEdgeInsets, durationMs)`, trailing `MapEdgeInsets? padding` on `JumpTo`/`EaseTo`/`FlyTo`, `<MapLibreView CameraPadding />`, and clean `FitBounds` margin-vs-padding separation (`FitBounds(bounds, float paddingPt)` preserves active `CameraPadding`; `FitBounds(bounds, MapEdgeInsets padding, ...)` explicitly updates padding).
- **MapLibre GL JS Tier 3 Parity (Offline Packs, Inertia, Keyboard Nav, 3D Terrain/Sky/Light, Static Snapshots & `<MapPopup>`):**
  - **Offline Region Packs, Network Status & Cache Maintenance:** Full `mln_runtime_*_offline_region*` lifecycle (`CreateOfflineRegionAsync` with non-boxing `MapOfflineRegionDefinition.FromBounds`/`FromGeometry`, `GetOfflineRegionAsync`, `ListOfflineRegionsAsync`, `MergeOfflineRegionsAsync`, `UpdateOfflineRegionMetadataAsync`, `GetOfflineRegionStatusAsync`, `GetOfflineRegionExpiryAsync`, `SetOfflineRegionObservedAsync`, `StartOfflineRegionDownloadAsync`/`PauseOfflineRegionDownloadAsync`, `InvalidateOfflineRegionAsync`, `DeleteOfflineRegionAsync`), dedicated zero-boxing `OnOfflineRegionStatusChanged`/`OnOfflineRegionError` callbacks (`0.0%` idle CPU), `GetNetworkStatus`/`SetNetworkStatus` (plus guarded static `GetGlobalNetworkStatus`/`SetGlobalNetworkStatus`), `RunCacheDatabaseOperationAsync` (`Clear`, `Invalidate`, `Pack`, `Reset`), and `SetMaximumAmbientCacheSizeAsync`.
  - **Kinetic Pan Fling Inertia & Keyboard Navigation:** Primary drag release triggers smooth ease-out inertia glide (`InertiaEnabled`, `InertiaOptions`) with a `100 ms` stop-and-hold guard, instant `PointerDown` cancellation, and unbroken `UserGesture` camera lifecycle events. Focused `<MapLibreView>` supports arrow-key panning (`KeyboardEnabled`, `KeyboardPanStepPt`), `Equal`/`Minus` (+ `Shift`) zoom, `Shift+Arrows` 3D bearing & pitch, and `Escape` to dismiss popups or cancel animations while ignoring `Ctrl`/`Alt`/`Meta` combos.
  - **3D DEM Terrain, Sky Atmosphere & Directional Light:** `AddRasterDemSourceAsync` (`MapRasterDemSourceSpec` with `Terrarium`/`Mapbox` encoding), `SetTerrainAsync`/`GetTerrainAsync`, `SetSkyAsync`/`GetSkyAsync`, `SetLightAsync`/`GetLightAsync` (pass `null` to reset via `"null"` JSON literal, auto-buffered pre-style without replay across style switches), plus `MapLibreOptions.TerrainSkirtLength` and `TerrainDrapeMemoryLimitBytes`.
  - **Static Snapshot Export (`RequestStillImageAsync`):** Renders an ephemeral `MLN_MAP_MODE_STATIC` map applying `Style + Camera + Padding + Projection`, returning a zero-LOH unmanaged `MapStillImage` (`IDisposable`) with streaming straight-RGBA8 `EncodePng()` / `WritePng(Stream)` export.
  - **Declarative `<MapPopup>` Anchored Callout:** Zero-GC GPU-projected callout (`VisualEffect.TranslateX`/`TranslateY`, `0` relayouts on pan/zoom/inertia) with automatic `Bottom`↔`Top` edge flip, horizontal viewport clamping, optional rotated SDF pointer tip (`ShowTip`), focusable close button (`ShowCloseButton`), interior click swallowing, `CloseOnMapClick`, `CloseOnEscape`, and 3D globe far-hemisphere occlusion culling.
- **3D Tilt, Bearing, Navigation Controls & Heading Puck:** Bare drag pans, right-click drag (macOS `Control+Drag`) or `Shift+Drag` / `Alt+Drag` adjusts 3D pitch (`0°..60°`) & bearing, two-finger pinch zooms & rotates around the focal point, `ShowNavigationControl="true"` (default) renders top-right Zoom `+/-`, live-rotating Compass (`ResetNorth`), and `2D`/`3D` (`TogglePitch`) buttons, and `ShowHeadingPuck="true"` renders a zero-GC projected GPS accuracy ring + compass arrow.
- **Deterministic Headless Testing:** [`MockMapLibreEngine`](/api/ravia.maplibre/mockmaplibreengine/) powers offline `Ravia.Testing` and `RaviaOffscreenRenderer` PNG export without downloading native binaries, including deterministic GeoJSON clustering, expression filter evaluation, custom sprite & image overlay registries, and `SimulateHttpHeaders`/`SimulateUrlTransform`.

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
              CameraPadding="@_bottomSheetPadding"
              Interactive="@_interactive"
              DragPanEnabled="true"
              ScrollZoomEnabled="true"
              DragRotateEnabled="true"
              InertiaEnabled="true"
              KeyboardEnabled="true"
              UserLocation="@_userLocation"
              ShowHeadingPuck="true"
              ShowScaleBar="true"
              WheelZoomMode="WheelZoomMode.Always"
              OnLoad="HandleMapLoad"
              OnStyleLoaded="HandleStyleLoaded"
              OnStyleImageMissing="HandleStyleImageMissing"
              OnSourceData="HandleSourceData"
              OnOfflineRegionStatusChanged="HandleOfflineStatus"
              OnOfflineRegionError="HandleOfflineError"
              OnMoveEnd="HandleMoveEnd"
              OnContextMenu="HandleContextMenu"
              OnMapClick="HandleMapClick"
              TestId="spotgide-map"
              Class="w-full h-[420px] rounded-xl border border-subtle overflow-hidden">
    <MapMarker Latitude="50.0540" Longitude="19.9354" AnchorX="0.5" AnchorY="1.0" Width="44" Height="44">
        <MapThumbnailPin Label="WW" Selected="true" />
    </MapMarker>
    <MapPopup IsOpen="@_popupOpen" Latitude="50.0540" Longitude="19.9354" OnClose="ClosePopup">
        <Text Class="text-xs font-semibold text-primary">Wawel Royal Castle</Text>
    </MapPopup>
</MapLibreView>
```

## Controller, Clustering, Sprites, Transforms, Padding & Headless Testing

```csharp
using Ravia.MapLibre;
using Ravia.Maps;
using Ravia.Testing;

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

map.SetBounds(new MapCameraBoundsOptions { MinZoom = 4.0, MaxZoom = 18.0 });
map.SetPadding(new MapEdgeInsets(Top: 12, Right: 12, Bottom: 140, Left: 12));
map.MoveEnded += ev => { /* ViewModel camera hook (0 B GC) */ };
map.SourceData += ev => { /* Source load hook (0.0% idle CPU) */ };

// Clustered GeoJSON source + cluster expansion query
await map.AddGeoJsonSourceAsync(
    "pois",
    """{"type":"FeatureCollection","features":[{"type":"Feature","properties":{"name":"A"},"geometry":{"type":"Point","coordinates":[19.936,50.061]}},{"type":"Feature","properties":{"name":"B"},"geometry":{"type":"Point","coordinates":[19.937,50.062]}}]}""",
    new MapGeoJsonSourceOptions { Cluster = true, ClusterRadius = 50, ClusterMaxZoom = 14 });
IReadOnlyList<MapSourceFeature> srcFeatures = await map.QuerySourceFeaturesAsync("pois");

// Custom RGBA8 sprite & geo-referenced image overlay
byte[] rgba = new byte[16 * 16 * 4];
await map.AddImageAsync("custom-pin", new MapImageData(16, 16, rgba), new MapStyleImageOptions { PixelRatio = 2f });
await map.AddImageSourceAsync(
    "radar-overlay",
    new MapImageQuad(new GeoPoint(50.08, 19.91), new GeoPoint(50.08, 19.97), new GeoPoint(50.04, 19.97), new GeoPoint(50.04, 19.91)),
    new MapImageData(16, 16, rgba));

// Filtered rendered query (supports null layerIds with expression filter)
IReadOnlyList<MapRenderedFeature> hits = await map.QueryRenderedFeaturesAsync(
    400f, 300f, layerIds: ["poi-label"], filterJson: """["<=",["get","rank"],2]""");

// Offline region download + cache compaction
MapOfflineRegionDefinition offlineDef = MapOfflineRegionDefinition.FromBounds(
    MapLibreStylePresets.SpotgideStyleUrl,
    new GeoBounds(50.04, 19.92, 50.07, 19.96),
    minZoom: 10.0,
    maxZoom: 14.0);
MapOfflineRegionInfo region = await map.CreateOfflineRegionAsync(offlineDef, "Krakow"u8.ToArray());
await map.StartOfflineRegionDownloadAsync(region.Id, observeEvents: true);
await map.RunCacheDatabaseOperationAsync(MapCacheDatabaseOperation.Pack);

// 3D raster-DEM terrain, sky atmosphere, and directional light
await map.AddRasterDemSourceAsync(new MapRasterDemSourceSpec(
    "dem-src", Tiles: ["https://dem.example/{z}/{x}/{y}.png"], Encoding: MapRasterDemEncoding.Terrarium));
await map.SetTerrainAsync(new MapTerrainSpec("dem-src", Exaggeration: 1.4));
await map.SetSkyAsync(new MapSkySpec(SkyColor: "#3B82F6", HorizonColor: "#E0F2FE", AtmosphereBlend: 0.75));
await map.SetLightAsync(new MapLightSpec(Anchor: "viewport", Color: "#FFFFFF", Intensity: 0.65));

// Static snapshot export (MLN_MAP_MODE_STATIC -> streaming straight-RGBA8 PNG)
using MapStillImage snapshot = await map.RequestStillImageAsync(
    new MapStillImageRequest(Width: 640, Height: 480, ScaleFactor: 1f));
byte[] pngBytes = snapshot.EncodePng();
```

## Memory & Resize Behavior

- **Zero-squeeze live resize (`GpuViewportFlags.PixelCentered`):** During window resizes, `<MapLibreView>` crops or centers the active GPU texture at 1:1 physical pixels while MapLibre renders the new extent, keeping zoom constant and `<MapMarker>` pins locked to the map without stretching.
- **Bounded native tile/renderer caches (`MapLibreOptions`):** By default, `TileCacheEnabled` is `false` (offscreen parsed vector tiles and Metal GPU buffers are released immediately), `PrefetchZoomDelta` is `1`, `MaxAmbientCacheBytes` is `16 MiB`, and `AutoReduceMemoryOnIdle` trims rebuildable MapLibre caches when the map settles to idle. Supply a file-backed `CachePath` for fast disk-cached tile reloads with zero SQLite RAM overhead, or call `controller.ReduceMemoryUse()` manually on memory pressure.
