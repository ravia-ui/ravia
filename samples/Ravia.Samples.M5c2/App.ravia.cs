using System.Text.Json;
using Ravia.MapLibre;
using Ravia.Maps;

namespace Ravia.Samples.M5c2;

/// <summary>M5c.2 / M5c.3a / M5c.3b / M5c.3c sample application showcasing live Spotgide vector &amp; 3D globe maps with full MapLibre GL JS parity controls.</summary>
public sealed partial class App : RaviaComponent
{
    private readonly record struct Hotspot(string Id, string Code, string Name, double Latitude, double Longitude);

    private static readonly Hotspot[] _hotspots =
    [
        new("wawel", "WW", "Wawel Royal Castle", 50.0540, 19.9354),
        new("rynek", "RY", "Rynek Główny", 50.0619, 19.9368),
        new("kazimierz", "KZ", "Kazimierz", 50.0516, 19.9449),
        new("alps", "JJ", "Jungfraujoch", 46.5475, 7.9826),
    ];

    private static readonly GeoPoint[] _krakowWalkRoute =
    [
        new(50.0619, 19.9368),
        new(50.0577, 19.9372),
        new(50.0540, 19.9354),
        new(50.0516, 19.9449),
    ];

    private static readonly string[] _routeColors = ["\"#2563EB\"", "\"#EF4444\"", "\"#10B981\"", "\"#F59E0B\""];
    private static readonly string[] _clusterLayerFilter = ["krakow-poi-clusters"];
    private static readonly GeoBounds _polandBounds = new(49.0, 14.0, 55.0, 24.5);
    private static readonly MapEdgeInsets _bottomSheetInsets = new(Top: 12.0, Right: 12.0, Bottom: 140.0, Left: 12.0);
    private static readonly string _routeGeoJson = MapLibreJsonHelpers.BuildLineStringGeoJson(_krakowWalkRoute, "Kraków Old Town Walk");
    private static readonly string _clusteredPoisGeoJson = """
        {
          "type": "FeatureCollection",
          "features": [
            {"type":"Feature","properties":{"name":"Sukiennice","category":"landmark"},"geometry":{"type":"Point","coordinates":[19.9373,50.0617]}},
            {"type":"Feature","properties":{"name":"St. Mary's Basilica","category":"landmark"},"geometry":{"type":"Point","coordinates":[19.9393,50.0616]}},
            {"type":"Feature","properties":{"name":"Florian Gate","category":"landmark"},"geometry":{"type":"Point","coordinates":[19.9414,50.0648]}},
            {"type":"Feature","properties":{"name":"Barbican","category":"landmark"},"geometry":{"type":"Point","coordinates":[19.9416,50.0655]}},
            {"type":"Feature","properties":{"name":"Wawel Cathedral","category":"landmark"},"geometry":{"type":"Point","coordinates":[19.9354,50.0546]}},
            {"type":"Feature","properties":{"name":"Dragon's Den","category":"landmark"},"geometry":{"type":"Point","coordinates":[19.9336,50.0531]}},
            {"type":"Feature","properties":{"name":"Old Synagogue","category":"heritage"},"geometry":{"type":"Point","coordinates":[19.9485,50.0512]}},
            {"type":"Feature","properties":{"name":"Plac Nowy","category":"food"},"geometry":{"type":"Point","coordinates":[19.9449,50.0516]}}
          ]
        }
        """;

    private static readonly MapImageQuad _krakowOverlayQuad = new(
        TopLeft: new GeoPoint(50.0645, 19.9325),
        TopRight: new GeoPoint(50.0645, 19.9435),
        BottomRight: new GeoPoint(50.0580, 19.9435),
        BottomLeft: new GeoPoint(50.0580, 19.9325));

    private static readonly MapHttpHeaderRule[] _startupHeaderRules =
    [
        new(
            UrlPattern: "https://maps.spotgide.com/**",
            Headers: [new MapHttpHeader("X-Ravia-Client", "RaviaUi-Sample")]),
    ];

    private MapLibreController? _ownedController;
    private bool _globe;
    private bool _showRoute = true;
    private bool _routeLayerAdded;
    private bool _showClusters;
    private bool _clustersAdded;
    private bool _showImageOverlay;
    private bool _imageOverlayAdded;
    private bool _bottomSheetPadding;
    private bool _atmosphereEnabled;
    private long? _offlineRegionId;
    private bool _popupOpen;
    private double _popupLat = 50.0540;
    private double _popupLon = 19.9354;
    private string _popupTitle = "Wawel Royal Castle";
    private string _popupSubtitle = "50.0540, 19.9354";
    private bool _polandBoundsLocked;
    private bool _interactive = true;
    private int _routeColorIdx;
    private int _sourceDataCount;
    private string _selectedHotspot = "wawel";
    private string _statusText = "Loading Spotgide vector style...";
    private string _featureSummary = "Tap the map to query rendered vector features";
    private MapLocationFix? _userLocation = new(new GeoPoint(50.0619, 19.9368), HeadingDegrees: 42.0, AccuracyMeters: 22.0);

    /// <summary>When <c>true</c>, forces deterministic <see cref="MockMapLibreEngine"/> instead of native <c>maplibre-native-c</c>.</summary>
    [Parameter]
    public bool UseMockEngine { get; set; }

    /// <summary>Optional externally owned controller (used by <c>--smoke-check</c>).</summary>
    [Parameter]
    public MapLibreController? ExternalController { get; set; }

    private MapLibreController ActiveController
    {
        get
        {
            if (ExternalController is not null)
            {
                return ExternalController;
            }

            return _ownedController ??= new MapLibreController(
                center: new GeoPoint(50.0580, 19.9395),
                zoom: 13.4,
                pitch: 0.0,
                bearing: 0.0,
                projection: MapProjectionKind.Mercator,
                options: new MapLibreOptions
                {
                    CachePath = Path.Combine(Path.GetTempPath(), "ravia-maplibre-m5c2-cache.sqlite"),
                    HttpHeaderRules = _startupHeaderRules,
                },
                engineFactory: UseMockEngine ? static opts => new MockMapLibreEngine(options: opts) : null);
        }
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        if (_ownedController is not null)
        {
            _ownedController.Dispose();
            _ownedController = null;
        }
    }

    private void ToggleProjection()
    {
        _globe = !_globe;
        if (_globe)
        {
            MapCameraState cur = ActiveController.RenderedCamera;
            double targetZoom = cur.Zoom > 5.0 ? 2.2 : cur.Zoom;
            ActiveController.EaseTo(cur.Center, zoom: targetZoom, pitch: 0.0, bearing: 0.0, durationMs: 500);
            _statusText = "Projection: 3D Globe";
        }
        else
        {
            _statusText = "Projection: Web Mercator";
        }

        StateHasChanged();
    }

    private void FlyToKrakow()
    {
        ActiveController.FlyTo(new GeoPoint(50.0580, 19.9395), zoom: 14.0, pitch: 38.0, bearing: -15.0, durationMs: 900);
        _statusText = "Flying to Kraków Old Town";
        StateHasChanged();
    }

    private void FlyToAlps()
    {
        ActiveController.FlyTo(new GeoPoint(46.5475, 7.9826), zoom: 11.8, pitch: 52.0, bearing: 28.0, durationMs: 1100);
        _statusText = "Flying to Swiss Alps (3D pitch 52°)";
        StateHasChanged();
    }

    private void FitDemoBounds()
    {
        if (GeoBounds.TryFromPoints(_krakowWalkRoute, out GeoBounds bounds))
        {
            ActiveController.FitBounds(bounds, paddingPt: 48f, maxZoom: 15.0, bearing: 0.0, pitch: 25.0, durationMs: 700);
            _statusText = "Fitted Kraków route bounds";
            StateHasChanged();
        }
    }

    private void ToggleRouteVisibility()
    {
        _showRoute = !_showRoute;
        _ = UpdateRouteVisibilityAsync();
        StateHasChanged();
    }

    private void CycleRouteColor()
    {
        _routeColorIdx = (_routeColorIdx + 1) % _routeColors.Length;
        _ = UpdateRouteColorAsync();
    }

    private void ToggleBoundsLock()
    {
        _polandBoundsLocked = !_polandBoundsLocked;
        ActiveController.SetBounds(_polandBoundsLocked
            ? new MapCameraBoundsOptions { MaxBounds = _polandBounds, MinZoom = 5.0, MaxZoom = 18.0 }
            : new MapCameraBoundsOptions { ClearMaxBounds = true, MinZoom = 0.0, MaxZoom = 22.0 });
        _statusText = _polandBoundsLocked ? "Camera locked to Poland bounds (z5..18)" : "Camera bounds unlocked";
        StateHasChanged();
    }

    private void ToggleInteractive()
    {
        _interactive = !_interactive;
        _statusText = _interactive ? "Map gestures enabled" : "Map gestures locked (nav buttons & click still active)";
        StateHasChanged();
    }

    private void ToggleClusters()
    {
        _showClusters = !_showClusters;
        _ = UpdateClustersAsync();
        StateHasChanged();
    }

    private void ToggleImageOverlay()
    {
        _showImageOverlay = !_showImageOverlay;
        _ = UpdateImageOverlayAsync();
        StateHasChanged();
    }

    private void ToggleBottomPadding()
    {
        _bottomSheetPadding = !_bottomSheetPadding;
        _statusText = _bottomSheetPadding ? "Camera padding: bottom 140pt (optical center shifted)" : "Camera padding: reset to 0pt";
        StateHasChanged();
    }

    private void ToggleSkyAndLight()
    {
        _atmosphereEnabled = !_atmosphereEnabled;
        _ = UpdateSkyAndLightAsync();
        StateHasChanged();
    }

    private void ToggleOfflinePack()
    {
        _ = ToggleOfflinePackAsync();
    }

    private void ExportStillSnapshot()
    {
        _ = ExportStillSnapshotAsync();
    }

    private void ClosePopup()
    {
        _popupOpen = false;
        StateHasChanged();
    }

    private void HandleOfflineStatusChanged(MapOfflineRegionStatusEvent ev)
    {
        _featureSummary = $"Offline #{ev.RegionId}: {ev.Status.CompletedResourceCount}/{ev.Status.RequiredResourceCount} ({ev.Status.DownloadState})";
        StateHasChanged();
    }

    private void HandleOfflineError(MapOfflineRegionErrorEvent ev)
    {
        _featureSummary = $"Offline #{ev.RegionId} error ({ev.Reason}): {ev.Message}";
        StateHasChanged();
    }

    private void SelectHotspot(string id)
    {
        _selectedHotspot = id;
        for (int i = 0; i < _hotspots.Length; i++)
        {
            if (string.Equals(_hotspots[i].Id, id, StringComparison.Ordinal))
            {
                ActiveController.EaseTo(new GeoPoint(_hotspots[i].Latitude, _hotspots[i].Longitude), zoom: 14.2, durationMs: 500);
                _popupLat = _hotspots[i].Latitude;
                _popupLon = _hotspots[i].Longitude;
                _popupTitle = _hotspots[i].Name;
                _popupSubtitle = $"{_hotspots[i].Latitude:F4}, {_hotspots[i].Longitude:F4}";
                _popupOpen = true;
                _statusText = $"Selected: {_hotspots[i].Name}";
                break;
            }
        }

        StateHasChanged();
    }

    private void HandleMapLoad()
    {
        _statusText = "Map fully loaded (OnLoad)";
        StateHasChanged();
    }

    private void HandleStyleLoaded()
    {
        _routeLayerAdded = false;
        _clustersAdded = false;
        _imageOverlayAdded = false;
        _statusText = "Spotgide vector style loaded";
        StateHasChanged();
        _ = EnsureRouteLayerAsync();
        if (_showClusters)
        {
            _ = UpdateClustersAsync();
        }

        if (_showImageOverlay)
        {
            _ = UpdateImageOverlayAsync();
        }

        if (_atmosphereEnabled)
        {
            _ = UpdateSkyAndLightAsync();
        }
    }

    private void HandleStyleImageMissing(string imageId)
    {
        if (string.Equals(imageId, "ravia-pin-badge", StringComparison.Ordinal))
        {
            _ = AddProceduralSpriteAsync(imageId);
        }
    }

    private void HandleSourceData(MapSourceDataEvent ev)
    {
        _sourceDataCount++;
        StateHasChanged();
    }

    private void HandleMapResize(MapLibreResizeEvent ev)
    {
        _featureSummary = $"Viewport resized: {ev.Width:F0}×{ev.Height:F0} @{ev.DpiScale:F1}x";
        StateHasChanged();
    }

    private void HandleMoveEnd(MapLibreCameraEvent ev)
    {
        _statusText = $"{ev.Origin} · ({ev.Camera.Center.Latitude:F4}, {ev.Camera.Center.Longitude:F4}) · z{ev.Camera.Zoom:F1} · pitch {ev.Camera.Pitch:F0}°";
        StateHasChanged();
    }

    private void HandleContextMenu(MapLibrePointerEvent ev)
    {
        _featureSummary = $"Right-click @ ({ev.Coordinate.Latitude:F4}, {ev.Coordinate.Longitude:F4})";
        StateHasChanged();
    }

    private void HandleMapIdle()
    {
        MapCameraState cam = ActiveController.RenderedCamera;
        _statusText = $"Idle · ({cam.Center.Latitude:F4}, {cam.Center.Longitude:F4}) · z{cam.Zoom:F1} · pitch {cam.Pitch:F0}°";
        StateHasChanged();
    }

    private void HandleMapError(string message)
    {
        _statusText = $"Map error: {message}";
        StateHasChanged();
    }

    private void HandleMapClick(MapLibreTapEvent tap)
    {
        _popupLat = tap.Coordinate.Latitude;
        _popupLon = tap.Coordinate.Longitude;
        _popupTitle = "Map Coordinate";
        _popupSubtitle = $"{tap.Coordinate.Latitude:F4}, {tap.Coordinate.Longitude:F4}";
        _popupOpen = true;
        StateHasChanged();
        _ = QueryFeaturesAtAsync(tap);
    }

    private async Task UpdateSkyAndLightAsync()
    {
        try
        {
            if (_atmosphereEnabled)
            {
                await ActiveController.SetSkyAsync(new MapSkySpec(
                    SkyColor: "#3B82F6",
                    HorizonColor: "#E0F2FE",
                    FogColor: "#DBEAFE",
                    SkyHorizonBlend: 0.5,
                    AtmosphereBlend: 0.75));
                await ActiveController.SetLightAsync(new MapLightSpec(
                    Anchor: "viewport",
                    Color: "#FFF7ED",
                    Intensity: 0.65,
                    PositionRadial: 1.15,
                    PositionAzimuthal: 210.0,
                    PositionPolar: 30.0));
                _statusText = "Applied 3D sky atmosphere & directional light";
            }
            else
            {
                await ActiveController.SetSkyAsync(null);
                await ActiveController.SetLightAsync(null);
                _statusText = "Reset sky & light to style defaults";
            }

            StateHasChanged();
        }
        catch (Exception ex)
        {
            _statusText = $"Sky/Light update failed: {ex.Message}";
            StateHasChanged();
        }
    }

    private async Task ToggleOfflinePackAsync()
    {
        try
        {
            if (_offlineRegionId is long existingId)
            {
                await ActiveController.DeleteOfflineRegionAsync(existingId);
                await ActiveController.RunCacheDatabaseOperationAsync(MapCacheDatabaseOperation.Pack);
                _offlineRegionId = null;
                _statusText = $"Deleted offline pack #{existingId} & packed SQLite cache";
            }
            else
            {
                var bounds = new GeoBounds(50.045, 19.920, 50.072, 19.960);
                MapOfflineRegionDefinition def = MapOfflineRegionDefinition.FromBounds(
                    MapLibreStylePresets.SpotgideStyleUrl,
                    bounds,
                    minZoom: 12.0,
                    maxZoom: 13.0,
                    pixelRatio: 1f);
                MapOfflineRegionInfo region = await ActiveController.CreateOfflineRegionAsync(def, "Krakow Old Town"u8.ToArray());
                _offlineRegionId = region.Id;
                await ActiveController.StartOfflineRegionDownloadAsync(region.Id, observeEvents: true);
                IReadOnlyList<MapOfflineRegionInfo> all = await ActiveController.ListOfflineRegionsAsync();
                _statusText = $"Started offline pack #{region.Id} ({all.Count} stored)";
            }

            StateHasChanged();
        }
        catch (Exception ex)
        {
            _statusText = $"Offline pack failed: {ex.Message}";
            StateHasChanged();
        }
    }

    private async Task ExportStillSnapshotAsync()
    {
        try
        {
            using MapStillImage img = await ActiveController.RequestStillImageAsync(
                new MapStillImageRequest(Width: 640, Height: 480, ScaleFactor: 1f));
            byte[] png = img.EncodePng();
            string outPath = Path.Combine(Path.GetTempPath(), "ravia-maplibre-snapshot.png");
            await File.WriteAllBytesAsync(outPath, png);
            _featureSummary = $"Exported {img.Width}×{img.Height} static PNG ({png.Length:N0} B) → {outPath}";
            StateHasChanged();
        }
        catch (Exception ex)
        {
            _featureSummary = $"Snapshot failed: {ex.Message}";
            StateHasChanged();
        }
    }

    private async Task EnsureRouteLayerAsync()
    {
        try
        {
            await ActiveController.SetGeoJsonSourceAsync("krakow-walk", _routeGeoJson);
            await ActiveController.AddLayerAsync(new MapLayerSpec(
                "krakow-walk-line",
                MapLayerKind.Line,
                "krakow-walk",
                PaintJson: """{"line-color":"#2563EB","line-width":4.5,"line-opacity":0.9}""",
                LayoutJson: """{"line-cap":"round","line-join":"round"}"""));
            _routeLayerAdded = true;
            if (!_showRoute)
            {
                await ActiveController.SetLayerVisibilityAsync("krakow-walk-line", false);
            }
        }
        catch (Exception ex)
        {
            _statusText = $"Overlay update failed: {ex.Message}";
            StateHasChanged();
        }
    }

    private async Task UpdateClustersAsync()
    {
        try
        {
            if (!_clustersAdded)
            {
                await AddProceduralSpriteAsync("ravia-pin-badge");
                await ActiveController.AddGeoJsonSourceAsync(
                    "krakow-pois",
                    _clusteredPoisGeoJson,
                    new MapGeoJsonSourceOptions
                    {
                        Cluster = true,
                        ClusterRadius = 48,
                        ClusterMaxZoom = 15.0,
                        ClusterMinPoints = 2,
                    });
                await ActiveController.AddLayerAsync(new MapLayerSpec(
                    "krakow-poi-clusters",
                    MapLayerKind.Circle,
                    "krakow-pois",
                    PaintJson: """{"circle-color":"#F59E0B","circle-radius":18,"circle-stroke-width":2,"circle-stroke-color":"#FFFFFF"}""",
                    FilterJson: """["has","point_count"]"""));
                await ActiveController.AddLayerAsync(new MapLayerSpec(
                    "krakow-poi-unclustered",
                    MapLayerKind.Symbol,
                    "krakow-pois",
                    LayoutJson: """{"icon-image":"ravia-pin-badge","icon-allow-overlap":true}""",
                    FilterJson: """["!",["has","point_count"]]"""));
                _clustersAdded = true;
            }

            await ActiveController.SetLayerVisibilityAsync("krakow-poi-clusters", _showClusters);
            await ActiveController.SetLayerVisibilityAsync("krakow-poi-unclustered", _showClusters);
            _statusText = _showClusters ? "Clustered Kraków POIs enabled (tap a cluster to expand)" : "Clustered POIs hidden";
            StateHasChanged();
        }
        catch (Exception ex)
        {
            _statusText = $"Cluster update failed: {ex.Message}";
            StateHasChanged();
        }
    }

    private async Task UpdateImageOverlayAsync()
    {
        try
        {
            if (!_imageOverlayAdded)
            {
                byte[] rgba = CreateOverlayRgba8(32, 32);
                await ActiveController.AddImageSourceAsync("krakow-overlay", _krakowOverlayQuad, new MapImageData(32, 32, rgba));
                await ActiveController.AddLayerAsync(new MapLayerSpec(
                    "krakow-overlay-raster",
                    MapLayerKind.Raster,
                    "krakow-overlay",
                    PaintJson: """{"raster-opacity":0.55}"""));
                _imageOverlayAdded = true;
            }

            await ActiveController.SetLayerVisibilityAsync("krakow-overlay-raster", _showImageOverlay);
            _statusText = _showImageOverlay ? "Geo-referenced RGBA8 image overlay visible" : "Image overlay hidden";
            StateHasChanged();
        }
        catch (Exception ex)
        {
            _statusText = $"Image overlay update failed: {ex.Message}";
            StateHasChanged();
        }
    }

    private async Task AddProceduralSpriteAsync(string imageId)
    {
        try
        {
            byte[] rgba = CreateBadgeSpriteRgba8(24, 24);
            await ActiveController.AddImageAsync(
                imageId,
                new MapImageData(24, 24, rgba),
                new MapStyleImageOptions { PixelRatio = 2.0f });
        }
        catch (Exception ex)
        {
            _statusText = $"Sprite '{imageId}' failed: {ex.Message}";
            StateHasChanged();
        }
    }

    private static byte[] CreateBadgeSpriteRgba8(uint width, uint height)
    {
        byte[] pixels = new byte[width * height * 4];
        float cx = (width - 1) * 0.5f;
        float cy = (height - 1) * 0.5f;
        float r2 = (width * 0.42f) * (width * 0.42f);
        for (uint y = 0; y < height; y++)
        {
            for (uint x = 0; x < width; x++)
            {
                float dx = x - cx;
                float dy = y - cy;
                int idx = (int)(((y * width) + x) * 4);
                if ((dx * dx) + (dy * dy) <= r2)
                {
                    pixels[idx] = 37;
                    pixels[idx + 1] = 99;
                    pixels[idx + 2] = 235;
                    pixels[idx + 3] = 255;
                }
            }
        }

        return pixels;
    }

    private static byte[] CreateOverlayRgba8(uint width, uint height)
    {
        byte[] pixels = new byte[width * height * 4];
        for (uint y = 0; y < height; y++)
        {
            for (uint x = 0; x < width; x++)
            {
                int idx = (int)(((y * width) + x) * 4);
                bool checker = ((x / 4) + (y / 4)) % 2 == 0;
                pixels[idx] = checker ? (byte)16 : (byte)59;
                pixels[idx + 1] = checker ? (byte)185 : (byte)130;
                pixels[idx + 2] = checker ? (byte)129 : (byte)246;
                pixels[idx + 3] = 180;
            }
        }

        return pixels;
    }

    private async Task UpdateRouteVisibilityAsync()
    {
        try
        {
            if (!_routeLayerAdded)
            {
                await EnsureRouteLayerAsync();
                return;
            }

            await ActiveController.SetLayerVisibilityAsync("krakow-walk-line", _showRoute);
        }
        catch (Exception ex)
        {
            _statusText = $"Visibility update failed: {ex.Message}";
            StateHasChanged();
        }
    }

    private async Task UpdateRouteColorAsync()
    {
        try
        {
            if (!_routeLayerAdded)
            {
                await EnsureRouteLayerAsync();
            }

            await ActiveController.SetPaintPropertyAsync("krakow-walk-line", "line-color", _routeColors[_routeColorIdx]);
            _featureSummary = $"Updated route line-color → {_routeColors[_routeColorIdx]}";
            StateHasChanged();
        }
        catch (Exception ex)
        {
            _statusText = $"Paint update failed: {ex.Message}";
            StateHasChanged();
        }
    }

    private async Task QueryFeaturesAtAsync(MapLibreTapEvent tap)
    {
        try
        {
            if (_showClusters && _clustersAdded)
            {
                IReadOnlyList<MapRenderedFeature> clusters = await ActiveController.QueryRenderedFeaturesAsync(
                    tap.ScreenX,
                    tap.ScreenY,
                    _clusterLayerFilter,
                    filterJson: """["has","point_count"]""");
                if (clusters.Count > 0 && TryExtractClusterId(clusters[0].PropertiesJson, out uint clusterId))
                {
                    uint expansionZoom = await ActiveController.GetClusterExpansionZoomAsync("krakow-pois", clusterId);
                    IReadOnlyList<MapSourceFeature> leaves = await ActiveController.GetClusterLeavesAsync("krakow-pois", clusterId, limit: 5, offset: 0);
                    ActiveController.EaseTo(tap.Coordinate, zoom: expansionZoom, durationMs: 450);
                    _featureSummary = $"Expanded cluster #{clusterId} → z{expansionZoom} ({leaves.Count} leaves sampled)";
                    StateHasChanged();
                    return;
                }
            }

            IReadOnlyList<MapRenderedFeature> hits = await ActiveController.QueryRenderedFeaturesAsync(tap.ScreenX, tap.ScreenY);
            _featureSummary = hits.Count > 0
                ? $"Hit {hits.Count} feature(s): layer={hits[0].LayerId} ({tap.Coordinate.Latitude:F4}, {tap.Coordinate.Longitude:F4})"
                : $"No vector features at ({tap.Coordinate.Latitude:F4}, {tap.Coordinate.Longitude:F4})";
            StateHasChanged();
        }
        catch (Exception ex)
        {
            _featureSummary = $"Query error: {ex.Message}";
            StateHasChanged();
        }
    }

    private static bool TryExtractClusterId(string propertiesJson, out uint clusterId)
    {
        clusterId = 0;
        if (string.IsNullOrWhiteSpace(propertiesJson))
        {
            return false;
        }

        using var doc = JsonDocument.Parse(propertiesJson);
        return doc.RootElement.TryGetProperty("cluster_id", out JsonElement el) && el.TryGetUInt32(out clusterId);
    }
}
