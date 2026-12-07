using System.Text.Json;
using Ravia.MapLibre.Native;
using Ravia.Maps;

namespace Ravia.MapLibre;

public sealed unsafe partial class MockMapLibreEngine
{
    private readonly List<string> _layerOrder = new(16);
    private readonly Dictionary<string, Dictionary<string, string>> _layerProperties = new(StringComparer.Ordinal);
    private readonly Dictionary<(string SourceId, string SourceLayer, string FeatureKey), string> _featureStates = new();
    private MapCameraBoundsOptions _activeBounds;

    /// <summary>Most recently merged camera bounds constraints applied to this mock engine.</summary>
    public MapCameraBoundsOptions ActiveBounds => _activeBounds;

    /// <summary>Ordered layer IDs from bottom to top in this mock engine.</summary>
    public IReadOnlyList<string> LayerOrder => _layerOrder;

    /// <inheritdoc />
    public void SetBounds(in MapCameraBoundsOptions options)
    {
        if (_disposed || options.IsEmpty)
        {
            return;
        }

        _activeBounds = MergeBoundsOptions(in _activeBounds, in options);
        MapCameraState clamped = ClampToActiveBounds(_targetCamera);
        if (clamped.DiffersFrom(in _targetCamera))
        {
            _targetCamera = clamped;
            ScheduleDemand();
        }
    }

    /// <inheritdoc />
    public Task<GeoBounds> GetBoundsAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);

        float w = _logicalWidth > 0f ? _logicalWidth : 800f;
        float h = _logicalHeight > 0f ? _logicalHeight : 600f;
        GeoPoint tl = Unproject(0f, 0f);
        GeoPoint tr = Unproject(w, 0f);
        GeoPoint bl = Unproject(0f, h);
        GeoPoint br = Unproject(w, h);

        double minLat = Math.Min(Math.Min(tl.Latitude, tr.Latitude), Math.Min(bl.Latitude, br.Latitude));
        double maxLat = Math.Max(Math.Max(tl.Latitude, tr.Latitude), Math.Max(bl.Latitude, br.Latitude));
        double minLon = Math.Min(Math.Min(tl.Longitude, tr.Longitude), Math.Min(bl.Longitude, br.Longitude));
        double maxLon = Math.Max(Math.Max(tl.Longitude, tr.Longitude), Math.Max(bl.Longitude, br.Longitude));
        return Task.FromResult(new GeoBounds(minLat, minLon, maxLat, maxLon));
    }

    /// <inheritdoc />
    public Task<MapCameraState> CameraForBoundsAsync(
        GeoBounds bounds,
        float paddingPt = 32f,
        double? maxZoom = null,
        double? bearing = null,
        double? pitch = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!bounds.IsValid)
        {
            throw new ArgumentOutOfRangeException(nameof(bounds), "Geographic bounds must be finite and valid.");
        }

        if (!float.IsFinite(paddingPt) || paddingPt < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(paddingPt), "Padding must be finite and non-negative.");
        }

        float w = _logicalWidth > 0f ? _logicalWidth : 800f;
        float h = _logicalHeight > 0f ? _logicalHeight : 600f;
        if (paddingPt * 2f >= MathF.Min(w, h))
        {
            throw new ArgumentException("Padding leaves no room inside the current map viewport.", nameof(paddingPt));
        }

        double effectiveMinZoom = _activeBounds.MinZoom ?? MapCameraState.MinZoom;
        double effectiveMaxZoom = _activeBounds.MaxZoom ?? MapCameraState.MaxZoom;
        double clampedMax = maxZoom.HasValue
            ? Math.Min(MapCameraState.ClampZoom(maxZoom.Value), effectiveMaxZoom)
            : effectiveMaxZoom;

        WebMercatorProjection.FitBounds(
            bounds,
            w,
            h,
            paddingPt,
            effectiveMinZoom,
            clampedMax,
            out GeoPoint center,
            out double zoom,
            tileSize: 512);

        MapCameraState result = ClampToActiveBounds(new MapCameraState(
            center,
            zoom,
            pitch.HasValue ? MapCameraState.ClampPitch(pitch.Value) : _targetCamera.Pitch,
            bearing.HasValue ? MapCameraState.NormalizeBearing(bearing.Value) : _targetCamera.Bearing,
            _targetCamera.Projection).Normalized());
        return Task.FromResult(result);
    }

    /// <inheritdoc />
    public Task SetLayerPropertyAsync(string layerId, string propertyName, string? valueJson, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(layerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(propertyName);

        if (!_layers.ContainsKey(layerId))
        {
            return Task.FromException(new InvalidOperationException($"Style layer '{layerId}' not found."));
        }

        if (!_layerProperties.TryGetValue(layerId, out Dictionary<string, string>? props))
        {
            props = new Dictionary<string, string>(StringComparer.Ordinal);
            _layerProperties[layerId] = props;
        }

        if (valueJson is null || string.Equals(valueJson.Trim(), "null", StringComparison.Ordinal))
        {
            _ = props.Remove(propertyName);
        }
        else
        {
            props[propertyName] = valueJson;
        }

        ScheduleDemand();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<string?> GetLayerPropertyAsync(string layerId, string propertyName, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(layerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(propertyName);

        if (!_layers.ContainsKey(layerId))
        {
            return Task.FromException<string?>(new InvalidOperationException($"Style layer '{layerId}' not found."));
        }

        if (_layerProperties.TryGetValue(layerId, out Dictionary<string, string>? props) &&
            props.TryGetValue(propertyName, out string? value))
        {
            return Task.FromResult<string?>(value);
        }

        return Task.FromResult<string?>(null);
    }

    /// <inheritdoc />
    public Task MoveLayerAsync(string layerId, string? beforeLayerId = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(layerId);

        int existingIdx = _layerOrder.IndexOf(layerId);
        if (existingIdx < 0)
        {
            return Task.FromException(new InvalidOperationException($"Style layer '{layerId}' not found."));
        }

        if (!string.IsNullOrEmpty(beforeLayerId))
        {
            if (!_layers.ContainsKey(beforeLayerId))
            {
                return Task.FromException(new InvalidOperationException($"Target before-layer '{beforeLayerId}' not found."));
            }

            if (string.Equals(layerId, beforeLayerId, StringComparison.Ordinal))
            {
                return Task.CompletedTask;
            }

            _layerOrder.RemoveAt(existingIdx);
            int targetIdx = _layerOrder.IndexOf(beforeLayerId);
            _layerOrder.Insert(targetIdx, layerId);
        }
        else
        {
            _layerOrder.RemoveAt(existingIdx);
            _layerOrder.Add(layerId);
        }

        ScheduleDemand();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<MapStyleLayerInfo>> ListLayersAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);

        var result = new MapStyleLayerInfo[_layerOrder.Count];
        for (int i = 0; i < _layerOrder.Count; i++)
        {
            string id = _layerOrder[i];
            MapLayerSpec spec = _layers[id];
            bool visible = true;
            double minZoom = double.NegativeInfinity;
            double maxZoom = double.PositiveInfinity;
            if (_layerProperties.TryGetValue(id, out Dictionary<string, string>? props))
            {
                if (props.TryGetValue("visibility", out string? visJson))
                {
                    visible = !string.Equals(visJson.Trim(), "\"none\"", StringComparison.OrdinalIgnoreCase);
                }

                if (props.TryGetValue("minzoom", out string? minZJson) &&
                    double.TryParse(minZJson, System.Globalization.CultureInfo.InvariantCulture, out double parsedMin))
                {
                    minZoom = parsedMin;
                }

                if (props.TryGetValue("maxzoom", out string? maxZJson) &&
                    double.TryParse(maxZJson, System.Globalization.CultureInfo.InvariantCulture, out double parsedMax))
                {
                    maxZoom = parsedMax;
                }
            }

            result[i] = new MapStyleLayerInfo(
                id,
                MapLibreJsonHelpers.GetLayerTypeString(spec.Kind),
                spec.SourceId ?? string.Empty,
                spec.SourceLayer ?? string.Empty,
                minZoom,
                maxZoom,
                visible);
        }

        return Task.FromResult<IReadOnlyList<MapStyleLayerInfo>>(result);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<MapStyleSourceInfo>> ListSourcesAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);

        var result = new List<MapStyleSourceInfo>(_geoJsonSources.Count + _vectorSources.Count);
        foreach (string id in _geoJsonSources.Keys)
        {
            result.Add(new MapStyleSourceInfo(id, MapStyleSourceKind.GeoJson, IsVolatile: false, string.Empty, string.Empty));
        }

        foreach (KeyValuePair<string, MapVectorSourceSpec> kvp in _vectorSources)
        {
            result.Add(new MapStyleSourceInfo(
                kvp.Key,
                MapStyleSourceKind.Vector,
                IsVolatile: false,
                string.Empty,
                kvp.Value.Url ?? string.Empty));
        }

        return Task.FromResult<IReadOnlyList<MapStyleSourceInfo>>(result);
    }

    /// <inheritdoc />
    public Task SetFeatureStateAsync(MapFeatureTarget target, string stateJson, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        NativeMapLibreEngine.ValidateFeatureStateTarget(in target, requireFeatureId: true, stateKey: null);

        var key = (target.SourceId, target.SourceLayer ?? string.Empty, target.FeatureId!.Value.ToCanonicalKey());
        _ = _featureStates.TryGetValue(key, out string? existing);
        _featureStates[key] = MapLibreJsonHelpers.MergeFeatureStateJson(existing, stateJson);
        ScheduleDemand();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<string> GetFeatureStateAsync(MapFeatureTarget target, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        NativeMapLibreEngine.ValidateFeatureStateTarget(in target, requireFeatureId: true, stateKey: null);

        var key = (target.SourceId, target.SourceLayer ?? string.Empty, target.FeatureId!.Value.ToCanonicalKey());
        string json = _featureStates.TryGetValue(key, out string? existing) ? existing : "{}";
        return Task.FromResult(json);
    }

    /// <inheritdoc />
    public Task RemoveFeatureStateAsync(MapFeatureTarget target, string? stateKey = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        NativeMapLibreEngine.ValidateFeatureStateTarget(in target, requireFeatureId: false, stateKey);

        string sourceLayer = target.SourceLayer ?? string.Empty;
        if (target.FeatureId is MapFeatureId fid)
        {
            var key = (target.SourceId, sourceLayer, fid.ToCanonicalKey());
            if (string.IsNullOrEmpty(stateKey))
            {
                _ = _featureStates.Remove(key);
            }
            else if (_featureStates.TryGetValue(key, out string? existing))
            {
                string updated = MapLibreJsonHelpers.RemoveFeatureStateKeyJson(existing, stateKey);
                if (string.Equals(updated, "{}", StringComparison.Ordinal))
                {
                    _ = _featureStates.Remove(key);
                }
                else
                {
                    _featureStates[key] = updated;
                }
            }
        }
        else
        {
            var toRemove = new List<(string, string, string)>();
            foreach ((string SourceId, string SourceLayer, string FeatureKey) key in _featureStates.Keys)
            {
                if (string.Equals(key.SourceId, target.SourceId, StringComparison.Ordinal) &&
                    (string.IsNullOrEmpty(sourceLayer) || string.Equals(key.SourceLayer, sourceLayer, StringComparison.Ordinal)))
                {
                    toRemove.Add(key);
                }
            }

            for (int i = 0; i < toRemove.Count; i++)
            {
                _ = _featureStates.Remove(toRemove[i]);
            }
        }

        ScheduleDemand();
        return Task.CompletedTask;
    }

    internal static MapCameraBoundsOptions MergeBoundsOptions(
        in MapCameraBoundsOptions existing,
        in MapCameraBoundsOptions next)
    {
        GeoBounds? maxBounds = next.ClearMaxBounds
            ? null
            : (next.MaxBounds ?? existing.MaxBounds);
        return new MapCameraBoundsOptions
        {
            MaxBounds = maxBounds,
            ClearMaxBounds = false,
            MinZoom = next.MinZoom ?? existing.MinZoom,
            MaxZoom = next.MaxZoom ?? existing.MaxZoom,
            MinPitch = next.MinPitch ?? existing.MinPitch,
            MaxPitch = next.MaxPitch ?? existing.MaxPitch,
        };
    }

    internal static MapCameraState ClampCameraToBounds(in MapCameraState camera, in MapCameraBoundsOptions bounds)
    {
        double minZoom = bounds.MinZoom ?? MapCameraState.MinZoom;
        double maxZoom = bounds.MaxZoom ?? MapCameraState.MaxZoom;
        double minPitch = bounds.MinPitch ?? 0.0;
        double maxPitch = bounds.MaxPitch ?? MapCameraState.MaxPitchDegrees;

        double zoom = Math.Clamp(camera.Zoom, minZoom, maxZoom);
        double pitch = Math.Clamp(camera.Pitch, minPitch, maxPitch);
        GeoPoint center = camera.Center;

        if (bounds.MaxBounds is GeoBounds maxB && maxB.IsValid)
        {
            double lat = Math.Clamp(center.Latitude, maxB.MinLatitude, maxB.MaxLatitude);
            double lon = ClampLongitudeToBounds(center.Longitude, maxB);
            center = new GeoPoint(lat, lon);
        }

        return new MapCameraState(center, zoom, pitch, camera.Bearing, camera.Projection).Normalized();
    }

    private static double ClampLongitudeToBounds(double lon, GeoBounds bounds)
    {
        double normLon = new GeoPoint(0.0, lon).Normalized().Longitude;
        if (!bounds.CrossesAntimeridian)
        {
            return Math.Clamp(normLon, bounds.MinLongitude, bounds.MaxLongitude);
        }

        // Antimeridian-crossing bounds: valid intervals are [MinLongitude, 180] U [-180, MaxLongitude].
        if (normLon >= bounds.MinLongitude || normLon <= bounds.MaxLongitude)
        {
            return normLon;
        }

        double distToWest = bounds.MinLongitude - normLon;
        double distToEast = normLon - bounds.MaxLongitude;
        return distToWest <= distToEast ? bounds.MinLongitude : bounds.MaxLongitude;
    }

    private MapCameraState ClampToActiveBounds(in MapCameraState camera) =>
        ClampCameraToBounds(in camera, in _activeBounds);

    private void ResetMockStyleState()
    {
        _geoJsonSources.Clear();
        _vectorSources.Clear();
        _layers.Clear();
        _layerOrder.Clear();
        _layerProperties.Clear();
        _featureStates.Clear();
    }

    private void AddLayerMetadata(in MapLayerSpec spec)
    {
        bool existed = _layers.ContainsKey(spec.Id);
        _layers[spec.Id] = spec;

        if (!existed)
        {
            if (!string.IsNullOrEmpty(spec.BeforeLayerId))
            {
                int idx = _layerOrder.IndexOf(spec.BeforeLayerId);
                if (idx >= 0)
                {
                    _layerOrder.Insert(idx, spec.Id);
                }
                else
                {
                    _layerOrder.Add(spec.Id);
                }
            }
            else
            {
                _layerOrder.Add(spec.Id);
            }
        }

        var props = new Dictionary<string, string>(StringComparer.Ordinal);
        SeedLayerPropertiesFromJson(props, spec.PaintJson);
        SeedLayerPropertiesFromJson(props, spec.LayoutJson);
        if (!string.IsNullOrWhiteSpace(spec.FilterJson))
        {
            props["filter"] = spec.FilterJson;
        }

        _layerProperties[spec.Id] = props;
    }

    private static void SeedLayerPropertiesFromJson(Dictionary<string, string> target, string? objectJson)
    {
        if (string.IsNullOrWhiteSpace(objectJson))
        {
            return;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(objectJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            foreach (JsonProperty prop in doc.RootElement.EnumerateObject())
            {
                target[prop.Name] = prop.Value.GetRawText();
            }
        }
        catch (JsonException)
        {
            // Keep resilient if mock test passes custom placeholder JSON.
        }
    }

    private void RemoveLayerMetadata(string layerId)
    {
        _ = _layers.Remove(layerId);
        _ = _layerOrder.Remove(layerId);
        _ = _layerProperties.Remove(layerId);
    }

    private void ClearFeatureStateForSource(string sourceId)
    {
        var toRemove = new List<(string, string, string)>();
        foreach ((string SourceId, string SourceLayer, string FeatureKey) key in _featureStates.Keys)
        {
            if (string.Equals(key.SourceId, sourceId, StringComparison.Ordinal))
            {
                toRemove.Add(key);
            }
        }

        for (int i = 0; i < toRemove.Count; i++)
        {
            _ = _featureStates.Remove(toRemove[i]);
        }
    }
}
