using System.Globalization;
using System.Text;
using System.Text.Json;
using Ravia.Maps;

namespace Ravia.MapLibre;

public sealed unsafe partial class MockMapLibreEngine
{
    private sealed record ParsedPointFeature(
        double Latitude,
        double Longitude,
        string FeatureGeoJson,
        string PropertiesJson);

    private sealed class MockClusterNode(
        uint clusterId,
        int zoom,
        double latitude,
        double longitude,
        List<ParsedPointFeature> leaves,
        string featureGeoJson,
        string propertiesJson)
    {
        public uint ClusterId { get; } = clusterId;
        public int Zoom { get; } = zoom;
        public double Latitude { get; } = latitude;
        public double Longitude { get; } = longitude;
        public List<ParsedPointFeature> Leaves { get; } = leaves;
        public string FeatureGeoJson { get; } = featureGeoJson;
        public string PropertiesJson { get; } = propertiesJson;
        public IReadOnlyList<MapSourceFeature>? CachedChildren { get; set; }
    }

    private sealed class MockClusterTable
    {
        public readonly Dictionary<uint, MockClusterNode> Nodes = new();
        public uint NextClusterId = 1;
    }

    private readonly Dictionary<string, MapGeoJsonSourceOptions?> _geoJsonSourceOptions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _geoJsonSourceUrls = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _geoJsonSyncTiling = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MockClusterTable> _clusterTables = new(StringComparer.Ordinal);
    private readonly List<MapSourceFeature> _mockSourceFeatures = new(8);

    /// <summary>Registers a deterministic source feature returned by <see cref="QuerySourceFeaturesAsync"/>.</summary>
    public void AddMockSourceFeature(MapSourceFeature feature) => _mockSourceFeatures.Add(feature);

    /// <summary>Clears all manually registered mock source features.</summary>
    public void ClearMockSourceFeatures() => _mockSourceFeatures.Clear();

    /// <inheritdoc />
    public Task AddGeoJsonSourceAsync(
        string sourceId,
        string? geoJson = null,
        MapGeoJsonSourceOptions? options = null,
        string? attribution = null,
        CancellationToken ct = default)
    {
        _ = attribution;
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        if (options is MapGeoJsonSourceOptions opts)
        {
            opts.ValidateOrThrow(nameof(options));
        }

        if (_geoJsonSources.ContainsKey(sourceId) || _vectorSources.ContainsKey(sourceId) || _imageSources.ContainsKey(sourceId))
        {
            throw new InvalidOperationException($"Style source '{sourceId}' already exists.");
        }

        _geoJsonSources[sourceId] = geoJson ?? """{"type":"FeatureCollection","features":[]}""";
        _geoJsonSourceOptions[sourceId] = options;
        _ = _clusterTables.Remove(sourceId);
        EnqueueEvent(new MapLibreEngineEvent(MapLibreEngineEventKind.SourceData, sourceId));
        ScheduleDemand();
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
        _ = attribution;
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        ArgumentNullException.ThrowIfNull(geoJson);
        options.ValidateOrThrow(nameof(options));

        if (_geoJsonSources.ContainsKey(sourceId))
        {
            if (!_geoJsonSourceOptions.TryGetValue(sourceId, out MapGeoJsonSourceOptions? existing) ||
                !(existing ?? default).Equals(options))
            {
                throw new InvalidOperationException(
                    $"GeoJSON source '{sourceId}' already exists with different options. Remove and re-add the source to change clustering or tiling options.");
            }
        }
        else
        {
            _geoJsonSourceOptions[sourceId] = options;
        }

        _geoJsonSources[sourceId] = geoJson;
        _ = _clusterTables.Remove(sourceId);
        EnqueueEvent(new MapLibreEngineEvent(MapLibreEngineEventKind.SourceData, sourceId));
        ScheduleDemand();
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
        _ = attribution;
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        if (options is MapGeoJsonSourceOptions opts)
        {
            opts.ValidateOrThrow(nameof(options));
        }

        if (_geoJsonSources.ContainsKey(sourceId))
        {
            if (options.HasValue &&
                (!_geoJsonSourceOptions.TryGetValue(sourceId, out MapGeoJsonSourceOptions? existing) ||
                 !(existing ?? default).Equals(options.Value)))
            {
                throw new InvalidOperationException(
                    $"GeoJSON source '{sourceId}' already exists with different options.");
            }
        }
        else
        {
            _geoJsonSources[sourceId] = """{"type":"FeatureCollection","features":[]}""";
            _geoJsonSourceOptions[sourceId] = options;
        }

        _geoJsonSourceUrls[sourceId] = url;
        _ = _clusterTables.Remove(sourceId);
        EnqueueEvent(new MapLibreEngineEvent(MapLibreEngineEventKind.SourceData, sourceId));
        ScheduleDemand();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task SetGeoJsonSourceSynchronousTilingAsync(string sourceId, bool enabled, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        if (!_geoJsonSources.ContainsKey(sourceId))
        {
            return Task.FromException(new InvalidOperationException($"GeoJSON source '{sourceId}' not found."));
        }

        _geoJsonSyncTiling[sourceId] = enabled;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<MapRenderedFeature>> QueryRenderedFeaturesAsync(
        float screenX,
        float screenY,
        IReadOnlyList<string>? layerIds,
        string? filterJson,
        CancellationToken ct = default)
    {
        _ = screenX;
        _ = screenY;
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(FilterMockFeatures(layerIds, filterJson));
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<MapRenderedFeature>> QueryRenderedFeaturesInBoxAsync(
        float minX,
        float minY,
        float maxX,
        float maxY,
        IReadOnlyList<string>? layerIds,
        string? filterJson,
        CancellationToken ct = default)
    {
        _ = minX;
        _ = minY;
        _ = maxX;
        _ = maxY;
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(FilterMockFeatures(layerIds, filterJson));
    }

    private IReadOnlyList<MapRenderedFeature> FilterMockFeatures(IReadOnlyList<string>? layerIds, string? filterJson)
    {
        IReadOnlyList<MapRenderedFeature> baseList = FilterMockFeatures(layerIds);
        if (baseList.Count == 0 || string.IsNullOrWhiteSpace(filterJson))
        {
            return baseList;
        }

        var filtered = new List<MapRenderedFeature>(baseList.Count);
        for (int i = 0; i < baseList.Count; i++)
        {
            if (MapLibreFilterEvaluator.Matches(filterJson, baseList[i].FeatureGeoJson))
            {
                filtered.Add(baseList[i]);
            }
        }

        return filtered;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<MapSourceFeature>> QuerySourceFeaturesAsync(
        string sourceId,
        IReadOnlyList<string>? sourceLayerIds = null,
        string? filterJson = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);

        var candidates = new List<MapSourceFeature>(16);

        if (_geoJsonSources.TryGetValue(sourceId, out string? geoJson))
        {
            if (TryGetClusterOptions(sourceId, out MapGeoJsonSourceOptions clusterOpts))
            {
                IReadOnlyList<MapSourceFeature> clustered = BuildClusteredSourceFeatures(sourceId, geoJson, in clusterOpts, (int)Math.Floor(_renderedCamera.Zoom));
                candidates.AddRange(clustered);
            }
            else
            {
                candidates.AddRange(MapLibreJsonHelpers.ParseFeatureCollectionToSourceFeatures(sourceId, geoJson));
            }
        }

        for (int i = 0; i < _mockSourceFeatures.Count; i++)
        {
            if (string.Equals(_mockSourceFeatures[i].SourceId, sourceId, StringComparison.Ordinal))
            {
                candidates.Add(_mockSourceFeatures[i]);
            }
        }

        if (candidates.Count == 0)
        {
            return Task.FromResult<IReadOnlyList<MapSourceFeature>>(Array.Empty<MapSourceFeature>());
        }

        var filtered = new List<MapSourceFeature>(candidates.Count);
        for (int i = 0; i < candidates.Count; i++)
        {
            MapSourceFeature f = candidates[i];
            if (sourceLayerIds is { Count: > 0 } && !ContainsOrdinal(sourceLayerIds, f.SourceLayer))
            {
                continue;
            }

            if (!MapLibreFilterEvaluator.Matches(filterJson, f.FeatureGeoJson))
            {
                continue;
            }

            filtered.Add(f);
        }

        return Task.FromResult<IReadOnlyList<MapSourceFeature>>(filtered);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<MapSourceFeature>> GetClusterChildrenAsync(
        string sourceId,
        uint clusterId,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);

        MockClusterNode cluster = ResolveClusterNode(sourceId, clusterId, out MapGeoJsonSourceOptions opts, out MockClusterTable table);
        if (cluster.CachedChildren is not null)
        {
            return Task.FromResult(cluster.CachedChildren);
        }

        int nextZoom = cluster.Zoom + 1;
        IReadOnlyList<MapSourceFeature> children = BuildClustersForPoints(sourceId, cluster.Leaves, in opts, nextZoom, table);
        cluster.CachedChildren = children;
        return Task.FromResult(children);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<MapSourceFeature>> GetClusterLeavesAsync(
        string sourceId,
        uint clusterId,
        uint limit = 10,
        uint offset = 0,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);

        MockClusterNode cluster = ResolveClusterNode(sourceId, clusterId, out _, out _);
        if (limit == 0 || offset >= (uint)cluster.Leaves.Count)
        {
            return Task.FromResult<IReadOnlyList<MapSourceFeature>>(Array.Empty<MapSourceFeature>());
        }

        int start = (int)offset;
        int count = (int)Math.Min(limit, (uint)(cluster.Leaves.Count - start));
        var leaves = new MapSourceFeature[count];
        for (int i = 0; i < count; i++)
        {
            ParsedPointFeature leaf = cluster.Leaves[start + i];
            leaves[i] = new MapSourceFeature(sourceId, null, leaf.FeatureGeoJson, leaf.PropertiesJson);
        }

        return Task.FromResult<IReadOnlyList<MapSourceFeature>>(leaves);
    }

    /// <inheritdoc />
    public Task<uint> GetClusterExpansionZoomAsync(
        string sourceId,
        uint clusterId,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);

        MockClusterNode cluster = ResolveClusterNode(sourceId, clusterId, out MapGeoJsonSourceOptions opts, out _);
        int maxClusterZoom = (int)(opts.ClusterMaxZoom ?? ((opts.MaxZoom ?? 18.0) - 1.0));
        int expansion = maxClusterZoom + 1;
        for (int z = cluster.Zoom + 1; z <= maxClusterZoom + 1; z++)
        {
            IReadOnlyList<MapSourceFeature> next = BuildClustersForPoints(sourceId, cluster.Leaves, in opts, z, table: null);
            if (next.Count >= 2)
            {
                expansion = z;
                break;
            }
        }

        return Task.FromResult((uint)Math.Max(0, expansion));
    }

    private bool TryGetClusterOptions(string sourceId, out MapGeoJsonSourceOptions opts)
    {
        if (_geoJsonSourceOptions.TryGetValue(sourceId, out MapGeoJsonSourceOptions? nullable) &&
            nullable is { Cluster: true } o)
        {
            opts = o;
            return true;
        }

        opts = default;
        return false;
    }

    private MockClusterNode ResolveClusterNode(
        string sourceId,
        uint clusterId,
        out MapGeoJsonSourceOptions opts,
        out MockClusterTable table)
    {
        if (!_geoJsonSources.TryGetValue(sourceId, out string? geoJson))
        {
            throw new InvalidOperationException($"GeoJSON source '{sourceId}' not found.");
        }

        if (!TryGetClusterOptions(sourceId, out opts))
        {
            throw new InvalidOperationException($"GeoJSON source '{sourceId}' does not have clustering enabled.");
        }

        if (!_clusterTables.TryGetValue(sourceId, out MockClusterTable? existing))
        {
            _ = BuildClusteredSourceFeatures(sourceId, geoJson, in opts, (int)Math.Floor(_renderedCamera.Zoom));
            existing = _clusterTables[sourceId];
        }

        table = existing;
        if (!table.Nodes.TryGetValue(clusterId, out MockClusterNode? node))
        {
            throw new InvalidOperationException($"Cluster ID {clusterId} not found in source '{sourceId}'.");
        }

        return node;
    }

    private IReadOnlyList<MapSourceFeature> BuildClusteredSourceFeatures(
        string sourceId,
        string geoJson,
        in MapGeoJsonSourceOptions opts,
        int zoom)
    {
        List<ParsedPointFeature> points = ParsePointFeatures(geoJson);
        if (!_clusterTables.TryGetValue(sourceId, out MockClusterTable? table))
        {
            table = new MockClusterTable();
            _clusterTables[sourceId] = table;
        }

        return BuildClustersForPoints(sourceId, points, in opts, zoom, table);
    }

    private static IReadOnlyList<MapSourceFeature> BuildClustersForPoints(
        string sourceId,
        List<ParsedPointFeature> points,
        in MapGeoJsonSourceOptions opts,
        int zoom,
        MockClusterTable? table)
    {
        int maxClusterZoom = (int)(opts.ClusterMaxZoom ?? ((opts.MaxZoom ?? 18.0) - 1.0));
        ulong minPoints = opts.ClusterMinPoints ?? 2UL;
        double radiusPx = Math.Max(1.0, opts.ClusterRadius ?? 50u);

        if (points.Count == 0)
        {
            return Array.Empty<MapSourceFeature>();
        }

        if (zoom > maxClusterZoom)
        {
            var raw = new MapSourceFeature[points.Count];
            for (int i = 0; i < points.Count; i++)
            {
                raw[i] = new MapSourceFeature(sourceId, null, points[i].FeatureGeoJson, points[i].PropertiesJson);
            }

            return raw;
        }

        double cellPx = radiusPx * 2.0;
        var buckets = new Dictionary<(long CellX, long CellY), List<ParsedPointFeature>>();
        var bucketOrder = new List<(long CellX, long CellY)>();
        for (int i = 0; i < points.Count; i++)
        {
            ParsedPointFeature pt = points[i];
            WebMercatorProjection.ProjectWorld(pt.Latitude, pt.Longitude, zoom, out double wx, out double wy, tileSize: 512);
            var cell = ((long)Math.Floor(wx / cellPx), (long)Math.Floor(wy / cellPx));
            if (!buckets.TryGetValue(cell, out List<ParsedPointFeature>? list))
            {
                list = new List<ParsedPointFeature>(4);
                buckets[cell] = list;
                bucketOrder.Add(cell);
            }

            list.Add(pt);
        }

        var result = new List<MapSourceFeature>(bucketOrder.Count);
        uint ephemeralId = 1;
        for (int i = 0; i < bucketOrder.Count; i++)
        {
            List<ParsedPointFeature> group = buckets[bucketOrder[i]];
            if ((ulong)group.Count < minPoints)
            {
                for (int p = 0; p < group.Count; p++)
                {
                    result.Add(new MapSourceFeature(sourceId, null, group[p].FeatureGeoJson, group[p].PropertiesJson));
                }

                continue;
            }

            uint id = table is not null ? table.NextClusterId++ : ephemeralId++;
            double sumLat = 0.0;
            double sumLon = 0.0;
            for (int p = 0; p < group.Count; p++)
            {
                sumLat += group[p].Latitude;
                sumLon += group[p].Longitude;
            }

            double avgLat = sumLat / group.Count;
            double avgLon = sumLon / group.Count;
            (string featureJson, string propsJson) = BuildClusterFeatureJson(id, group, avgLat, avgLon, opts.ClusterPropertiesJson);
            if (table is not null)
            {
                table.Nodes[id] = new MockClusterNode(id, zoom, avgLat, avgLon, group, featureJson, propsJson);
            }

            result.Add(new MapSourceFeature(sourceId, null, featureJson, propsJson));
        }

        return result;
    }

    private static List<ParsedPointFeature> ParsePointFeatures(string geoJson)
    {
        var points = new List<ParsedPointFeature>();
        if (string.IsNullOrWhiteSpace(geoJson))
        {
            return points;
        }

        using JsonDocument doc = JsonDocument.Parse(geoJson);
        if (doc.RootElement.ValueKind != JsonValueKind.Object ||
            !doc.RootElement.TryGetProperty("features", out JsonElement features) ||
            features.ValueKind != JsonValueKind.Array)
        {
            return points;
        }

        foreach (JsonElement f in features.EnumerateArray())
        {
            if (f.ValueKind != JsonValueKind.Object ||
                !f.TryGetProperty("geometry", out JsonElement geom) ||
                geom.ValueKind != JsonValueKind.Object ||
                !geom.TryGetProperty("type", out JsonElement typeEl) ||
                !string.Equals(typeEl.GetString(), "Point", StringComparison.Ordinal) ||
                !geom.TryGetProperty("coordinates", out JsonElement coords) ||
                coords.ValueKind != JsonValueKind.Array ||
                coords.GetArrayLength() < 2)
            {
                continue;
            }

            double lon = coords[0].GetDouble();
            double lat = coords[1].GetDouble();
            string raw = f.GetRawText();
            string props = f.TryGetProperty("properties", out JsonElement pEl) && pEl.ValueKind == JsonValueKind.Object
                ? pEl.GetRawText()
                : "{}";
            points.Add(new ParsedPointFeature(lat, lon, raw, props));
        }

        return points;
    }

    private static (string FeatureJson, string PropsJson) BuildClusterFeatureJson(
        uint clusterId,
        List<ParsedPointFeature> leaves,
        double avgLat,
        double avgLon,
        string? clusterPropertiesJson)
    {
        Dictionary<string, double>? extraAggs = EvaluateClusterProperties(leaves, clusterPropertiesJson);

        using var propsStream = new MemoryStream(128);
        using (var pw = new Utf8JsonWriter(propsStream))
        {
            pw.WriteStartObject();
            pw.WriteBoolean("cluster", true);
            pw.WriteNumber("cluster_id", clusterId);
            pw.WriteNumber("point_count", leaves.Count);
            pw.WriteString("point_count_abbreviated", leaves.Count.ToString(CultureInfo.InvariantCulture));
            if (extraAggs is not null)
            {
                foreach (KeyValuePair<string, double> kvp in extraAggs)
                {
                    pw.WriteNumber(kvp.Key, kvp.Value);
                }
            }

            pw.WriteEndObject();
        }

        string propsJson = Encoding.UTF8.GetString(propsStream.GetBuffer(), 0, (int)propsStream.Length);

        using var featStream = new MemoryStream(256);
        using (var fw = new Utf8JsonWriter(featStream))
        {
            fw.WriteStartObject();
            fw.WriteString("type", "Feature");
            fw.WriteNumber("id", clusterId);
            fw.WritePropertyName("properties");
            fw.WriteRawValue(propsJson);
            fw.WriteStartObject("geometry");
            fw.WriteString("type", "Point");
            fw.WriteStartArray("coordinates");
            fw.WriteNumberValue(avgLon);
            fw.WriteNumberValue(avgLat);
            fw.WriteEndArray();
            fw.WriteEndObject();
            fw.WriteEndObject();
        }

        string featureJson = Encoding.UTF8.GetString(featStream.GetBuffer(), 0, (int)featStream.Length);
        return (featureJson, propsJson);
    }

    private static Dictionary<string, double>? EvaluateClusterProperties(
        List<ParsedPointFeature> leaves,
        string? clusterPropertiesJson)
    {
        if (string.IsNullOrWhiteSpace(clusterPropertiesJson))
        {
            return null;
        }

        var results = new Dictionary<string, double>(StringComparer.Ordinal);
        using JsonDocument doc = JsonDocument.Parse(clusterPropertiesJson);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        foreach (JsonProperty prop in doc.RootElement.EnumerateObject())
        {
            if (prop.Value.ValueKind != JsonValueKind.Array || prop.Value.GetArrayLength() < 2)
            {
                continue;
            }

            string? op = prop.Value[0].ValueKind == JsonValueKind.String ? prop.Value[0].GetString() : null;
            JsonElement mapExpr = prop.Value[1];
            string? sourceProp = mapExpr.ValueKind == JsonValueKind.Array &&
                                 mapExpr.GetArrayLength() >= 2 &&
                                 mapExpr[0].ValueKind == JsonValueKind.String &&
                                 mapExpr[0].GetString() == "get" &&
                                 mapExpr[1].ValueKind == JsonValueKind.String
                ? mapExpr[1].GetString()
                : null;
            if (string.IsNullOrEmpty(op) || string.IsNullOrEmpty(sourceProp))
            {
                continue;
            }

            double acc = op switch
            {
                "max" => double.NegativeInfinity,
                "min" => double.PositiveInfinity,
                _ => 0.0,
            };
            bool any = false;
            for (int i = 0; i < leaves.Count; i++)
            {
                using JsonDocument pDoc = JsonDocument.Parse(leaves[i].PropertiesJson);
                if (pDoc.RootElement.ValueKind == JsonValueKind.Object &&
                    pDoc.RootElement.TryGetProperty(sourceProp, out JsonElement valEl) &&
                    valEl.ValueKind == JsonValueKind.Number &&
                    valEl.TryGetDouble(out double d))
                {
                    any = true;
                    acc = op switch
                    {
                        "+" => acc + d,
                        "max" => Math.Max(acc, d),
                        "min" => Math.Min(acc, d),
                        _ => acc,
                    };
                }
            }

            if (any)
            {
                results[prop.Name] = acc;
            }
        }

        return results.Count > 0 ? results : null;
    }

    private static bool ContainsOrdinal(IReadOnlyList<string> list, string? value)
    {
        if (value is null)
        {
            return false;
        }

        for (int i = 0; i < list.Count; i++)
        {
            if (string.Equals(list[i], value, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
