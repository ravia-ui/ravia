using System.Text;
using System.Text.Json;

namespace Ravia.MapLibre.Web;

public sealed partial class BrowserMapLibreEngine
{
    /// <inheritdoc />
    public Task AddGeoJsonSourceAsync(
        string sourceId,
        string? geoJson = null,
        MapGeoJsonSourceOptions? options = null,
        string? attribution = null,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        options?.ValidateOrThrow(nameof(options));

        string payload = BuildGeoJsonCommandJson(sourceId, geoJson, url: null, options, attribution);
        _ = _interop.InvokeStyleCommand(_mapId, "setGeoJson", payload);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task SetGeoJsonSourceAsync(string sourceId, string geoJson, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        ArgumentNullException.ThrowIfNull(geoJson);

        string payload = BuildGeoJsonCommandJson(sourceId, geoJson, url: null, options: null, attribution: null);
        _ = _interop.InvokeStyleCommand(_mapId, "setGeoJson", payload);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task SetGeoJsonSourceAsync(
        string sourceId,
        string geoJson,
        MapGeoJsonSourceOptions options,
        string? attribution = null,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        ArgumentNullException.ThrowIfNull(geoJson);
        options.ValidateOrThrow(nameof(options));

        string payload = BuildGeoJsonCommandJson(sourceId, geoJson, url: null, options, attribution);
        _ = _interop.InvokeStyleCommand(_mapId, "setGeoJson", payload);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task SetGeoJsonSourceUrlAsync(
        string sourceId,
        string url,
        MapGeoJsonSourceOptions? options = null,
        string? attribution = null,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        options?.ValidateOrThrow(nameof(options));

        string payload = BuildGeoJsonCommandJson(sourceId, geoJson: null, url, options, attribution);
        _ = _interop.InvokeStyleCommand(_mapId, "setGeoJson", payload);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task SetGeoJsonSourceSynchronousTilingAsync(string sourceId, bool enabled, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        // maplibre-gl tiles GeoJSON in its Web Worker automatically; accept cleanly as a no-op.
        _ = enabled;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task AddVectorSourceAsync(MapVectorSourceSpec spec, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.Id);

        string specJson = MapLibreJsonHelpers.BuildVectorSourceJson(in spec);
        using var ms = new MemoryStream(256);
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("id", spec.Id);
            w.WriteString("specJson", specJson);
            w.WriteEndObject();
        }

        _ = _interop.InvokeStyleCommand(_mapId, "addVectorSource", Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length));
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task AddLayerAsync(MapLayerSpec spec, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.Id);

        string layerJson = MapLibreJsonHelpers.BuildLayerJson(in spec);
        using var ms = new MemoryStream(256);
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("layerJson", layerJson);
            if (!string.IsNullOrWhiteSpace(spec.BeforeLayerId))
            {
                w.WriteString("beforeLayerId", spec.BeforeLayerId);
            }

            w.WriteEndObject();
        }

        _ = _interop.InvokeStyleCommand(_mapId, "addLayer", Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length));
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task RemoveLayerAsync(string layerId, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(layerId);
        _ = _interop.InvokeStyleCommand(_mapId, "removeLayer", BuildIdJson(layerId));
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task RemoveSourceAsync(string sourceId, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        _ = _interop.InvokeStyleCommand(_mapId, "removeSource", BuildIdJson(sourceId));
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task SetLayerPropertyAsync(string layerId, string propertyName, string? valueJson, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(layerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(propertyName);

        using var ms = new MemoryStream(160);
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("id", layerId);
            w.WriteString("prop", propertyName);
            if (valueJson is null)
            {
                w.WriteNull("valueJson");
            }
            else
            {
                w.WriteString("valueJson", valueJson);
            }

            w.WriteEndObject();
        }

        _ = _interop.InvokeStyleCommand(_mapId, "setLayerProperty", Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length));
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<string?> GetLayerPropertyAsync(string layerId, string propertyName, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(layerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(propertyName);

        using var ms = new MemoryStream(128);
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("id", layerId);
            w.WriteString("prop", propertyName);
            w.WriteEndObject();
        }

        string raw = _interop.InvokeStyleCommand(_mapId, "getLayerProperty", Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length));
        return Task.FromResult<string?>(string.IsNullOrEmpty(raw) ? null : raw);
    }

    /// <inheritdoc />
    public Task MoveLayerAsync(string layerId, string? beforeLayerId = null, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(layerId);

        using var ms = new MemoryStream(128);
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("id", layerId);
            if (!string.IsNullOrWhiteSpace(beforeLayerId))
            {
                w.WriteString("beforeLayerId", beforeLayerId);
            }

            w.WriteEndObject();
        }

        _ = _interop.InvokeStyleCommand(_mapId, "moveLayer", Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length));
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<MapStyleLayerInfo>> ListLayersAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        string raw = _interop.InvokeStyleCommand(_mapId, "listLayers", "{}");
        if (string.IsNullOrEmpty(raw))
        {
            return Task.FromResult<IReadOnlyList<MapStyleLayerInfo>>(Array.Empty<MapStyleLayerInfo>());
        }

        var result = new List<MapStyleLayerInfo>();
        using JsonDocument doc = JsonDocument.Parse(raw);
        if (doc.RootElement.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement el in doc.RootElement.EnumerateArray())
            {
                result.Add(new MapStyleLayerInfo(
                    Id: el.GetProperty("id").GetString() ?? string.Empty,
                    Type: el.GetProperty("type").GetString() ?? string.Empty,
                    SourceId: el.GetProperty("sourceId").GetString() ?? string.Empty,
                    SourceLayer: el.GetProperty("sourceLayer").GetString() ?? string.Empty,
                    MinZoom: el.GetProperty("minZoom").GetDouble(),
                    MaxZoom: el.GetProperty("maxZoom").GetDouble(),
                    Visible: el.GetProperty("visible").GetBoolean()));
            }
        }

        return Task.FromResult<IReadOnlyList<MapStyleLayerInfo>>(result);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<MapStyleSourceInfo>> ListSourcesAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        string raw = _interop.InvokeStyleCommand(_mapId, "listSources", "{}");
        if (string.IsNullOrEmpty(raw))
        {
            return Task.FromResult<IReadOnlyList<MapStyleSourceInfo>>(Array.Empty<MapStyleSourceInfo>());
        }

        var result = new List<MapStyleSourceInfo>();
        using JsonDocument doc = JsonDocument.Parse(raw);
        if (doc.RootElement.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement el in doc.RootElement.EnumerateArray())
            {
                string kindStr = el.GetProperty("type").GetString() ?? string.Empty;
                result.Add(new MapStyleSourceInfo(
                    Id: el.GetProperty("id").GetString() ?? string.Empty,
                    Kind: ParseSourceKind(kindStr),
                    IsVolatile: false,
                    Attribution: el.GetProperty("attribution").GetString() ?? string.Empty,
                    Url: el.GetProperty("url").GetString() ?? string.Empty));
            }
        }

        return Task.FromResult<IReadOnlyList<MapStyleSourceInfo>>(result);
    }

    /// <inheritdoc />
    public Task SetFeatureStateAsync(MapFeatureTarget target, string stateJson, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(target.SourceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(stateJson);

        using var ms = new MemoryStream(160);
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            WriteFeatureTarget(w, in target);
            w.WriteString("stateJson", stateJson);
            w.WriteEndObject();
        }

        _ = _interop.InvokeStyleCommand(_mapId, "setFeatureState", Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length));
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<string> GetFeatureStateAsync(MapFeatureTarget target, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(target.SourceId);

        using var ms = new MemoryStream(128);
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            WriteFeatureTarget(w, in target);
            w.WriteEndObject();
        }

        string raw = _interop.InvokeStyleCommand(_mapId, "getFeatureState", Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length));
        return Task.FromResult(string.IsNullOrEmpty(raw) ? "{}" : raw);
    }

    /// <inheritdoc />
    public Task RemoveFeatureStateAsync(MapFeatureTarget target, string? stateKey = null, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(target.SourceId);

        using var ms = new MemoryStream(128);
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            WriteFeatureTarget(w, in target);
            if (!string.IsNullOrEmpty(stateKey))
            {
                w.WriteString("stateKey", stateKey);
            }

            w.WriteEndObject();
        }

        _ = _interop.InvokeStyleCommand(_mapId, "removeFeatureState", Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length));
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<MapSourceFeature>> GetClusterChildrenAsync(string sourceId, uint clusterId, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        string raw = await _interop.QueryClusterAsync(_mapId, opKind: 0, sourceId, clusterId, limit: 0u, offset: 0u, ct).ConfigureAwait(false);
        return ParseSourceFeatures(raw);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<MapSourceFeature>> GetClusterLeavesAsync(string sourceId, uint clusterId, uint limit = 10, uint offset = 0, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        string raw = await _interop.QueryClusterAsync(_mapId, opKind: 1, sourceId, clusterId, limit, offset, ct).ConfigureAwait(false);
        return ParseSourceFeatures(raw);
    }

    /// <inheritdoc />
    public async Task<uint> GetClusterExpansionZoomAsync(string sourceId, uint clusterId, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        string raw = await _interop.QueryClusterAsync(_mapId, opKind: 2, sourceId, clusterId, limit: 0u, offset: 0u, ct).ConfigureAwait(false);
        return uint.TryParse(raw, out uint z) ? z : 0u;
    }

    private static string BuildGeoJsonCommandJson(
        string sourceId,
        string? geoJson,
        string? url,
        MapGeoJsonSourceOptions? options,
        string? attribution)
    {
        using var ms = new MemoryStream(256);
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("id", sourceId);
            if (geoJson is not null) w.WriteString("geoJson", geoJson);
            if (!string.IsNullOrEmpty(url)) w.WriteString("url", url);
            w.WriteStartObject("options");
            if (!string.IsNullOrEmpty(attribution)) w.WriteString("attribution", attribution);
            if (options is MapGeoJsonSourceOptions o)
            {
                if (o.MinZoom is double minZ) w.WriteNumber("minzoom", minZ);
                if (o.MaxZoom is double maxZ) w.WriteNumber("maxzoom", maxZ);
                if (o.Tolerance is double tol) w.WriteNumber("tolerance", tol);
                if (o.Buffer is uint buf) w.WriteNumber("buffer", buf);
                if (o.LineMetrics is bool lm) w.WriteBoolean("lineMetrics", lm);
                if (o.Cluster is bool cl) w.WriteBoolean("cluster", cl);
                if (o.ClusterRadius is uint cr) w.WriteNumber("clusterRadius", cr);
                if (o.ClusterMaxZoom is double cmz) w.WriteNumber("clusterMaxZoom", cmz);
                if (o.ClusterMinPoints is ulong cmp) w.WriteNumber("clusterMinPoints", cmp);
                if (!string.IsNullOrWhiteSpace(o.ClusterPropertiesJson))
                {
                    w.WritePropertyName("clusterProperties");
                    w.WriteRawValue(o.ClusterPropertiesJson);
                }
            }

            w.WriteEndObject();
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
    }

    private static void WriteFeatureTarget(Utf8JsonWriter w, in MapFeatureTarget target)
    {
        w.WriteStartObject("target");
        w.WriteString("source", target.SourceId);
        if (!string.IsNullOrWhiteSpace(target.SourceLayer))
        {
            w.WriteString("sourceLayer", target.SourceLayer);
        }

        if (target.FeatureId is MapFeatureId fid && fid.IsValid)
        {
            switch (fid.Kind)
            {
                case MapFeatureIdKind.String:
                    w.WriteString("id", fid.StringValue);
                    break;
                case MapFeatureIdKind.UInt64:
                    w.WriteNumber("id", fid.UInt64Value);
                    break;
                case MapFeatureIdKind.Int64:
                    w.WriteNumber("id", fid.Int64Value);
                    break;
                case MapFeatureIdKind.Double:
                    w.WriteNumber("id", fid.DoubleValue);
                    break;
            }
        }

        w.WriteEndObject();
    }

    private static string BuildIdJson(string id)
    {
        using var ms = new MemoryStream(64);
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("id", id);
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
    }

    private static MapStyleSourceKind ParseSourceKind(string kind) => kind switch
    {
        "vector" => MapStyleSourceKind.Vector,
        "raster" => MapStyleSourceKind.Raster,
        "raster-dem" => MapStyleSourceKind.RasterDem,
        "geojson" => MapStyleSourceKind.GeoJson,
        "image" => MapStyleSourceKind.Image,
        "video" => MapStyleSourceKind.Video,
        _ => MapStyleSourceKind.Unknown,
    };
}
