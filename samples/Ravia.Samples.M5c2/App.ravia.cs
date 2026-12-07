using Ravia.MapLibre;
using Ravia.Maps;

namespace Ravia.Samples.M5c2;

/// <summary>M5c.2 / M5c.3a sample application showcasing live Spotgide vector &amp; 3D globe maps with Tier 1 parity controls.</summary>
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
    private static readonly GeoBounds _polandBounds = new(49.0, 14.0, 55.0, 24.5);
    private static readonly string _routeGeoJson = MapLibreJsonHelpers.BuildLineStringGeoJson(_krakowWalkRoute, "Kraków Old Town Walk");

    private MapLibreController? _ownedController;
    private bool _globe;
    private bool _showRoute = true;
    private bool _routeLayerAdded;
    private bool _polandBoundsLocked;
    private bool _interactive = true;
    private int _routeColorIdx;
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
                },
                engineFactory: UseMockEngine ? static _ => new MockMapLibreEngine() : null);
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

    private void SelectHotspot(string id)
    {
        _selectedHotspot = id;
        for (int i = 0; i < _hotspots.Length; i++)
        {
            if (string.Equals(_hotspots[i].Id, id, StringComparison.Ordinal))
            {
                ActiveController.EaseTo(new GeoPoint(_hotspots[i].Latitude, _hotspots[i].Longitude), zoom: 14.2, durationMs: 500);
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
        _statusText = "Spotgide vector style loaded";
        StateHasChanged();
        _ = EnsureRouteLayerAsync();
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
        _ = QueryFeaturesAtAsync(tap);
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
}
