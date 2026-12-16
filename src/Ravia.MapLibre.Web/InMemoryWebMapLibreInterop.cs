using System.Globalization;
using System.Text;
using System.Text.Json;
using Ravia.Maps;

namespace Ravia.MapLibre.Web;

/// <summary>
/// Deterministic in-memory test double for <see cref="IWebMapLibreInterop"/> enabling headless
/// verification of <see cref="BrowserMapLibreEngine"/> (<c>M5c.3</c> parity), <c>ResizeObserver</c>
/// viewport metrics, 120 Hz overlay anchors, pointer/camera lifecycle events, and <c>0 B</c> GC.
/// </summary>
public sealed class InMemoryWebMapLibreInterop : IWebMapLibreInterop
{
    /// <summary>Simulated map state for a single mounted <c>maplibre-gl</c> instance.</summary>
    public sealed class MapRecord
    {
        /// <summary>Assigned runtime map ID.</summary>
        public int MapId { get; init; }

        /// <summary>Mounted component ID.</summary>
        public uint ComponentId { get; set; }

        /// <summary>Mounted container stable key.</summary>
        public uint SurfaceKey { get; set; }

        /// <summary>Last style URL set.</summary>
        public string? StyleUrl { get; set; }

        /// <summary>Last inline style JSON set.</summary>
        public string? StyleJson { get; set; }

        /// <summary>Current camera state.</summary>
        public MapCameraState Camera { get; set; } = MapCameraState.Default;

        /// <summary>Current edge padding.</summary>
        public MapEdgeInsets Padding { get; set; }

        /// <summary>Simulated viewport width from <c>ResizeObserver</c>.</summary>
        public double ViewportWidth { get; set; } = 800.0;

        /// <summary>Simulated viewport height from <c>ResizeObserver</c>.</summary>
        public double ViewportHeight { get; set; } = 450.0;

        /// <summary>Simulated device pixel ratio.</summary>
        public double DpiScale { get; set; } = 2.0;

        /// <summary>Last pointer snapshot <c>[lat, lon, x, y, buttons, mods]</c>.</summary>
        public double[] Pointer { get; } = new double[6];

        /// <summary>Active interaction flags mask.</summary>
        public int InteractionFlags { get; set; }

        /// <summary>Number of synchronized DOM overlay anchors.</summary>
        public int OverlayAnchorCount { get; set; }

        /// <summary>Registered style sources (<c>id -> (type, rawData)</c>).</summary>
        public Dictionary<string, (string Type, string DataJson, string Attribution, string Url)> Sources { get; } = new(StringComparer.Ordinal);

        /// <summary>Registered style layers in bottom-to-top render order.</summary>
        public List<LayerRecord> Layers { get; } = new();

        /// <summary>Feature-state entries keyed by <c>source|sourceLayer|id</c>.</summary>
        public Dictionary<string, Dictionary<string, string>> FeatureStates { get; } = new(StringComparer.Ordinal);

        /// <summary>Registered sprite IDs.</summary>
        public HashSet<string> Sprites { get; } = new(StringComparer.Ordinal);

        /// <summary>Active terrain JSON.</summary>
        public string? TerrainJson { get; set; }

        /// <summary>Active sky JSON.</summary>
        public string? SkyJson { get; set; }

        /// <summary>Active light JSON.</summary>
        public string? LightJson { get; set; }

        /// <summary>Last header rules JSON.</summary>
        public string HeaderRulesJson { get; set; } = "[]";

        /// <summary>Last query rules JSON.</summary>
        public string QueryRulesJson { get; set; } = "[]";

        /// <summary>Active dynamic transform callback.</summary>
        public Func<string, int, string?>? DynamicTransform { get; set; }
    }

    /// <summary>Simulated style layer metadata and property bag.</summary>
    public sealed class LayerRecord
    {
        /// <summary>Layer ID.</summary>
        public string Id { get; init; } = string.Empty;

        /// <summary>MapLibre layer type.</summary>
        public string Type { get; init; } = "line";

        /// <summary>Source ID.</summary>
        public string SourceId { get; init; } = string.Empty;

        /// <summary>Optional source layer.</summary>
        public string SourceLayer { get; init; } = string.Empty;

        /// <summary>Layer properties (paint, layout, filter, visibility).</summary>
        public Dictionary<string, string> Properties { get; } = new(StringComparer.Ordinal);
    }

    private readonly Dictionary<int, MapRecord> _maps = new();
    private Action? _onAfterEvent;
    private Action<int, int, string?>? _onLifecycle;
    private Action<int, int, int>? _onRealtime;

    /// <inheritdoc />
    public bool IsSupported { get; set; } = true;

    /// <summary>When <c>true</c> (default), <see cref="CreateMap"/> / <see cref="SetStyleUrl"/> / <see cref="SetStyleJson"/> emit <c>StyleLoaded</c> + <c>MapLoaded</c> immediately.</summary>
    public bool AutoCompleteStyleLoad { get; set; } = true;

    /// <summary>Number of currently active mounted maps (must reach <c>0</c> after unmount).</summary>
    public int ActiveMapCount => _maps.Count;

    /// <summary>Total <see cref="DestroyMap"/> calls recorded.</summary>
    public int DestroyCount { get; private set; }

    /// <summary>Total demand-frame after-event wakeups invoked.</summary>
    public int AfterEventWakeupCount { get; private set; }

    /// <summary>Looks up the recorded map state for <paramref name="mapId"/>.</summary>
    public bool TryGetMap(int mapId, out MapRecord? record) => _maps.TryGetValue(mapId, out record);

    /// <inheritdoc />
    public void SetAfterEventCallback(Action? onAfterEvent) => _onAfterEvent = onAfterEvent;

    /// <inheritdoc />
    public void RegisterCallbacks(Action<int, int, string?> onLifecycleEvent, Action<int, int, int> onRealtimeEvent)
    {
        _onLifecycle = onLifecycleEvent;
        _onRealtime = onRealtimeEvent;
    }

    /// <inheritdoc />
    public void CreateMap(int mapId, uint componentId, uint surfaceKey, string optionsJson)
    {
        if (!_maps.TryGetValue(mapId, out MapRecord? rec))
        {
            rec = new MapRecord { MapId = mapId };
            _maps[mapId] = rec;
        }

        rec.ComponentId = componentId;
        rec.SurfaceKey = surfaceKey;
        if (!string.IsNullOrEmpty(optionsJson))
        {
            using JsonDocument doc = JsonDocument.Parse(optionsJson);
            JsonElement root = doc.RootElement;
            double lat = root.TryGetProperty("lat", out JsonElement latEl) ? latEl.GetDouble() : 0.0;
            double lon = root.TryGetProperty("lon", out JsonElement lonEl) ? lonEl.GetDouble() : 0.0;
            double zoom = root.TryGetProperty("zoom", out JsonElement zEl) ? zEl.GetDouble() : 2.0;
            double pitch = root.TryGetProperty("pitch", out JsonElement pEl) ? pEl.GetDouble() : 0.0;
            double bearing = root.TryGetProperty("bearing", out JsonElement bEl) ? bEl.GetDouble() : 0.0;
            int proj = root.TryGetProperty("projection", out JsonElement prEl) ? prEl.GetInt32() : 0;
            rec.Camera = new MapCameraState(new GeoPoint(lat, lon), zoom, pitch, bearing, proj == 1 ? MapProjectionKind.Globe : MapProjectionKind.Mercator).Normalized();
            if (root.TryGetProperty("styleUrl", out JsonElement su)) rec.StyleUrl = su.GetString();
            if (root.TryGetProperty("styleJson", out JsonElement sj)) rec.StyleJson = sj.GetString();
        }

        _onRealtime?.Invoke(mapId, WebMapLibreRealtimeEvents.Resize, 0);
        if (AutoCompleteStyleLoad && (!string.IsNullOrEmpty(rec.StyleUrl) || !string.IsNullOrEmpty(rec.StyleJson)))
        {
            SimulateStyleLoaded(mapId);
        }
    }

    /// <inheritdoc />
    public void DestroyMap(int mapId)
    {
        if (_maps.Remove(mapId))
        {
            DestroyCount++;
        }
    }

    /// <inheritdoc />
    public bool ReadCameraSnapshot(int mapId, Span<double> destination)
    {
        if (destination.Length < 10 || !_maps.TryGetValue(mapId, out MapRecord? rec)) return false;
        destination[0] = rec.Camera.Center.Latitude;
        destination[1] = rec.Camera.Center.Longitude;
        destination[2] = rec.Camera.Zoom;
        destination[3] = rec.Camera.Pitch;
        destination[4] = rec.Camera.Bearing;
        destination[5] = (double)rec.Camera.Projection;
        destination[6] = rec.Padding.Top;
        destination[7] = rec.Padding.Right;
        destination[8] = rec.Padding.Bottom;
        destination[9] = rec.Padding.Left;
        return true;
    }

    /// <inheritdoc />
    public bool ReadPointerSnapshot(int mapId, Span<double> destination)
    {
        if (destination.Length < 6 || !_maps.TryGetValue(mapId, out MapRecord? rec)) return false;
        rec.Pointer.AsSpan(0, 6).CopyTo(destination);
        return true;
    }

    /// <inheritdoc />
    public bool ReadViewportMetrics(int mapId, Span<double> destination)
    {
        if (destination.Length < 3 || !_maps.TryGetValue(mapId, out MapRecord? rec)) return false;
        destination[0] = rec.ViewportWidth;
        destination[1] = rec.ViewportHeight;
        destination[2] = rec.DpiScale;
        return true;
    }

    /// <inheritdoc />
    public void SetInteractionFlags(int mapId, int flagsMask)
    {
        if (_maps.TryGetValue(mapId, out MapRecord? rec)) rec.InteractionFlags = flagsMask;
    }

    /// <inheritdoc />
    public void SetStyleUrl(int mapId, string styleUrl)
    {
        MapRecord rec = GetOrCreate(mapId);
        rec.StyleUrl = styleUrl;
        rec.StyleJson = null;
        if (AutoCompleteStyleLoad) SimulateStyleLoaded(mapId);
    }

    /// <inheritdoc />
    public void SetStyleJson(int mapId, string styleJson)
    {
        MapRecord rec = GetOrCreate(mapId);
        rec.StyleJson = styleJson;
        rec.StyleUrl = null;
        if (AutoCompleteStyleLoad) SimulateStyleLoaded(mapId);
    }

    /// <inheritdoc />
    public void SetProjection(int mapId, MapProjectionKind projection)
    {
        MapRecord rec = GetOrCreate(mapId);
        rec.Camera = rec.Camera with { Projection = projection };
    }

    /// <inheritdoc />
    public void MoveCamera(int mapId, int mode, in MapCameraState camera, int durationMs, MapEdgeInsets? padding)
    {
        _ = mode;
        _ = durationMs;
        MapRecord rec = GetOrCreate(mapId);
        rec.Camera = camera;
        if (padding is MapEdgeInsets p) rec.Padding = p;
    }

    /// <inheritdoc />
    public void SetPadding(int mapId, in MapEdgeInsets padding, int durationMs)
    {
        _ = durationMs;
        GetOrCreate(mapId).Padding = padding;
    }

    /// <inheritdoc />
    public void FitBounds(int mapId, GeoBounds bounds, in MapEdgeInsets padding, double? maxZoom, double bearing, double pitch, int durationMs)
    {
        _ = durationMs;
        MapRecord rec = GetOrCreate(mapId);
        rec.Padding = padding;
        WebMercatorProjection.FitBounds(bounds, (float)rec.ViewportWidth, (float)rec.ViewportHeight, 0f, 0.0, maxZoom ?? 22.0, out GeoPoint c, out double z, 512);
        rec.Camera = new MapCameraState(c, z, pitch, bearing, rec.Camera.Projection).Normalized();
    }

    /// <inheritdoc />
    public void CancelAnimations(int mapId) => _ = mapId;

    /// <inheritdoc />
    public void SetBounds(int mapId, string boundsJson) => _ = (mapId, boundsJson);

    /// <inheritdoc />
    public string GetBoundsJson(int mapId)
    {
        MapRecord rec = GetOrCreate(mapId);
        GeoPoint nw = WebMercatorProjection.UnprojectFromViewport(0f, 0f, rec.Camera.Center.Latitude, rec.Camera.Center.Longitude, rec.Camera.Zoom, (float)rec.ViewportWidth, (float)rec.ViewportHeight, 512);
        GeoPoint se = WebMercatorProjection.UnprojectFromViewport((float)rec.ViewportWidth, (float)rec.ViewportHeight, rec.Camera.Center.Latitude, rec.Camera.Center.Longitude, rec.Camera.Zoom, (float)rec.ViewportWidth, (float)rec.ViewportHeight, 512);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"[{Math.Min(nw.Latitude, se.Latitude):G17},{Math.Min(nw.Longitude, se.Longitude):G17},{Math.Max(nw.Latitude, se.Latitude):G17},{Math.Max(nw.Longitude, se.Longitude):G17}]");
    }

    /// <inheritdoc />
    public string CameraForBoundsJson(int mapId, GeoBounds bounds, in MapEdgeInsets padding, double? maxZoom, double bearing, double pitch)
    {
        MapRecord rec = GetOrCreate(mapId);
        float w = MathF.Max(1f, (float)(rec.ViewportWidth - padding.Left - padding.Right));
        float h = MathF.Max(1f, (float)(rec.ViewportHeight - padding.Top - padding.Bottom));
        WebMercatorProjection.FitBounds(bounds, w, h, 0f, 0.0, maxZoom ?? 22.0, out GeoPoint c, out double z, 512);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"[{c.Latitude:G17},{c.Longitude:G17},{z:G17},{pitch:G17},{bearing:G17}]");
    }

    /// <inheritdoc />
    public string InvokeStyleCommand(int mapId, string commandName, string payloadJson)
    {
        MapRecord rec = GetOrCreate(mapId);
        using JsonDocument doc = JsonDocument.Parse(string.IsNullOrEmpty(payloadJson) ? "{}" : payloadJson);
        JsonElement p = doc.RootElement;
        switch (commandName)
        {
            case "setGeoJson":
                {
                    string id = p.GetProperty("id").GetString() ?? string.Empty;
                    string data = p.TryGetProperty("geoJson", out JsonElement gj) ? gj.GetString() ?? "{}" : "{}";
                    string url = p.TryGetProperty("url", out JsonElement u) ? u.GetString() ?? string.Empty : string.Empty;
                    string attr = p.TryGetProperty("options", out JsonElement o) && o.TryGetProperty("attribution", out JsonElement a) ? a.GetString() ?? string.Empty : string.Empty;
                    rec.Sources[id] = ("geojson", data, attr, url);
                    return "ok";
                }

            case "addVectorSource":
                {
                    string id = p.GetProperty("id").GetString() ?? string.Empty;
                    rec.Sources[id] = ("vector", p.GetProperty("specJson").GetString() ?? "{}", string.Empty, string.Empty);
                    return "ok";
                }

            case "addRasterDemSource":
                {
                    string id = p.GetProperty("id").GetString() ?? string.Empty;
                    rec.Sources[id] = ("raster-dem", p.GetProperty("spec").GetRawText(), string.Empty, string.Empty);
                    return "ok";
                }

            case "addLayer":
                {
                    using JsonDocument ldoc = JsonDocument.Parse(p.GetProperty("layerJson").GetString() ?? "{}");
                    JsonElement lr = ldoc.RootElement;
                    var layer = new LayerRecord
                    {
                        Id = lr.GetProperty("id").GetString() ?? string.Empty,
                        Type = lr.TryGetProperty("type", out JsonElement t) ? t.GetString() ?? "line" : "line",
                        SourceId = lr.TryGetProperty("source", out JsonElement s) ? s.GetString() ?? string.Empty : string.Empty,
                        SourceLayer = lr.TryGetProperty("source-layer", out JsonElement sl) ? sl.GetString() ?? string.Empty : string.Empty,
                    };
                    if (lr.TryGetProperty("filter", out JsonElement f)) layer.Properties["filter"] = f.GetRawText();
                    string? before = p.TryGetProperty("beforeLayerId", out JsonElement b) ? b.GetString() : null;
                    int idx = before is not null ? rec.Layers.FindIndex(l => string.Equals(l.Id, before, StringComparison.Ordinal)) : -1;
                    if (idx >= 0) rec.Layers.Insert(idx, layer);
                    else rec.Layers.Add(layer);
                    return "ok";
                }

            case "removeLayer":
                rec.Layers.RemoveAll(l => string.Equals(l.Id, p.GetProperty("id").GetString(), StringComparison.Ordinal));
                return "ok";

            case "removeSource":
                _ = rec.Sources.Remove(p.GetProperty("id").GetString() ?? string.Empty);
                return "ok";

            case "setLayerProperty":
                {
                    string id = p.GetProperty("id").GetString() ?? string.Empty;
                    string prop = p.GetProperty("prop").GetString() ?? string.Empty;
                    LayerRecord? layer = rec.Layers.Find(l => string.Equals(l.Id, id, StringComparison.Ordinal));
                    if (layer is not null)
                    {
                        if (!p.TryGetProperty("valueJson", out JsonElement v) || v.ValueKind == JsonValueKind.Null)
                            _ = layer.Properties.Remove(prop);
                        else
                            layer.Properties[prop] = v.GetString() ?? string.Empty;
                    }

                    return "ok";
                }

            case "getLayerProperty":
                {
                    string id = p.GetProperty("id").GetString() ?? string.Empty;
                    string prop = p.GetProperty("prop").GetString() ?? string.Empty;
                    LayerRecord? layer = rec.Layers.Find(l => string.Equals(l.Id, id, StringComparison.Ordinal));
                    return layer is not null && layer.Properties.TryGetValue(prop, out string? val) ? val : string.Empty;
                }

            case "moveLayer":
                {
                    string id = p.GetProperty("id").GetString() ?? string.Empty;
                    int from = rec.Layers.FindIndex(l => string.Equals(l.Id, id, StringComparison.Ordinal));
                    if (from >= 0)
                    {
                        LayerRecord item = rec.Layers[from];
                        rec.Layers.RemoveAt(from);
                        string? before = p.TryGetProperty("beforeLayerId", out JsonElement b) ? b.GetString() : null;
                        int to = before is not null ? rec.Layers.FindIndex(l => string.Equals(l.Id, before, StringComparison.Ordinal)) : -1;
                        if (to >= 0) rec.Layers.Insert(to, item);
                        else rec.Layers.Add(item);
                    }

                    return "ok";
                }

            case "listLayers":
                return SerializeLayerList(rec.Layers);

            case "listSources":
                return SerializeSourceList(rec.Sources);

            case "setFeatureState":
                {
                    string key = FeatureTargetKey(p.GetProperty("target"));
                    if (!rec.FeatureStates.TryGetValue(key, out Dictionary<string, string>? bag))
                    {
                        bag = new Dictionary<string, string>(StringComparer.Ordinal);
                        rec.FeatureStates[key] = bag;
                    }

                    using JsonDocument sdoc = JsonDocument.Parse(p.GetProperty("stateJson").GetString() ?? "{}");
                    foreach (JsonProperty jp in sdoc.RootElement.EnumerateObject())
                    {
                        bag[jp.Name] = jp.Value.GetRawText();
                    }

                    return "ok";
                }

            case "getFeatureState":
                {
                    string key = FeatureTargetKey(p.GetProperty("target"));
                    if (!rec.FeatureStates.TryGetValue(key, out Dictionary<string, string>? bag) || bag.Count == 0) return "{}";
                    using var ms = new MemoryStream(128);
                    using (var w = new Utf8JsonWriter(ms))
                    {
                        w.WriteStartObject();
                        foreach (KeyValuePair<string, string> kv in bag)
                        {
                            w.WritePropertyName(kv.Key);
                            w.WriteRawValue(kv.Value);
                        }

                        w.WriteEndObject();
                    }

                    return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
                }

            case "removeFeatureState":
                {
                    string key = FeatureTargetKey(p.GetProperty("target"));
                    if (p.TryGetProperty("stateKey", out JsonElement sk) && sk.ValueKind == JsonValueKind.String)
                    {
                        if (rec.FeatureStates.TryGetValue(key, out Dictionary<string, string>? bag))
                            _ = bag.Remove(sk.GetString() ?? string.Empty);
                    }
                    else
                    {
                        _ = rec.FeatureStates.Remove(key);
                    }

                    return "ok";
                }

            case "queryRendered":
                return BuildSyntheticGeoJsonFeatures(rec, isRendered: true, p);

            case "querySource":
                return BuildSyntheticGeoJsonFeatures(rec, isRendered: false, p);

            case "removeImage":
                _ = rec.Sprites.Remove(p.GetProperty("id").GetString() ?? string.Empty);
                return "ok";

            case "hasImage":
                return rec.Sprites.Contains(p.GetProperty("id").GetString() ?? string.Empty) ? "1" : "0";

            case "addImageSourceUrl":
                {
                    string id = p.GetProperty("id").GetString() ?? string.Empty;
                    rec.Sources[id] = ("image", p.GetRawText(), string.Empty, p.GetProperty("url").GetString() ?? string.Empty);
                    return "ok";
                }

            case "setTerrain":
                rec.TerrainJson = p.TryGetProperty("terrain", out JsonElement te) && te.ValueKind == JsonValueKind.Object ? te.GetRawText() : null;
                return "ok";

            case "getTerrain":
                return rec.TerrainJson ?? string.Empty;

            case "setSky":
                rec.SkyJson = p.TryGetProperty("sky", out JsonElement sy) && sy.ValueKind == JsonValueKind.Object ? sy.GetRawText() : null;
                return "ok";

            case "getSky":
                return rec.SkyJson ?? string.Empty;

            case "setLight":
                rec.LightJson = p.TryGetProperty("light", out JsonElement li) && li.ValueKind == JsonValueKind.Object ? li.GetRawText() : null;
                return "ok";

            case "getLight":
                return rec.LightJson ?? string.Empty;

            default:
                return "ok";
        }
    }

    /// <inheritdoc />
    public ValueTask<string> QueryClusterAsync(int mapId, int opKind, string sourceId, uint clusterId, uint limit, uint offset, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _ = (mapId, clusterId, offset);
        if (opKind == 2) return ValueTask.FromResult("12");
        int count = opKind == 0 ? 2 : (int)Math.Min(limit, 3u);
        using var ms = new MemoryStream(256);
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartArray();
            for (int i = 0; i < count; i++)
            {
                w.WriteStartObject();
                w.WriteString("sourceId", sourceId);
                w.WriteNull("sourceLayer");
                w.WriteString("featureGeoJson", $"{{\"type\":\"Feature\",\"id\":{i + 1},\"properties\":{{\"cluster_leaf\":{i}}}}}");
                w.WriteString("propertiesJson", $"{{\"cluster_leaf\":{i}}}");
                w.WriteEndObject();
            }

            w.WriteEndArray();
        }

        return ValueTask.FromResult(Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length));
    }

    /// <inheritdoc />
    public void AddSpriteImage(int mapId, string imageId, uint width, uint height, Span<byte> rgbaPixels, float pixelRatio, bool sdf)
    {
        _ = width;
        _ = height;
        _ = rgbaPixels.Length;
        _ = pixelRatio;
        _ = sdf;
        _ = GetOrCreate(mapId).Sprites.Add(imageId);
    }

    /// <inheritdoc />
    public void SetTransformRules(int mapId, string headerRulesJson, string queryRulesJson)
    {
        MapRecord rec = GetOrCreate(mapId);
        rec.HeaderRulesJson = headerRulesJson;
        rec.QueryRulesJson = queryRulesJson;
    }

    /// <inheritdoc />
    public void SetDynamicTransformCallback(int mapId, Func<string, int, string?>? onTransformRequest) =>
        GetOrCreate(mapId).DynamicTransform = onTransformRequest;

    /// <inheritdoc />
    public void SyncOverlayAnchors(int mapId, Span<double> packedAnchors, int anchorCount)
    {
        _ = packedAnchors;
        GetOrCreate(mapId).OverlayAnchorCount = anchorCount;
    }

    /// <summary>Simulates style + initial load completion for <paramref name="mapId"/>.</summary>
    public void SimulateStyleLoaded(int mapId)
    {
        _onLifecycle?.Invoke(mapId, WebMapLibreLifecycleEvents.StyleLoaded, null);
        _onLifecycle?.Invoke(mapId, WebMapLibreLifecycleEvents.MapLoaded, null);
        NotifyAfterEvent();
    }

    /// <summary>Simulates a JS <c>ResizeObserver</c> container resize event.</summary>
    public void SimulateResize(int mapId, double logicalWidth, double logicalHeight, double dpiScale = 2.0)
    {
        MapRecord rec = GetOrCreate(mapId);
        rec.ViewportWidth = logicalWidth;
        rec.ViewportHeight = logicalHeight;
        rec.DpiScale = dpiScale;
        _onRealtime?.Invoke(mapId, WebMapLibreRealtimeEvents.Resize, 0);
        NotifyAfterEvent();
    }

    /// <summary>Simulates a full camera move + idle cycle from user interaction or animation.</summary>
    public void SimulateCameraMove(int mapId, in MapCameraState nextCamera, bool emitIdle = true, bool isAnimated = false)
    {
        MapRecord rec = GetOrCreate(mapId);
        _onLifecycle?.Invoke(mapId, WebMapLibreLifecycleEvents.CameraWillChange, isAnimated ? "1" : "0");
        rec.Camera = nextCamera;
        _onRealtime?.Invoke(mapId, WebMapLibreRealtimeEvents.CameraUpdate, 0);
        _onLifecycle?.Invoke(mapId, WebMapLibreLifecycleEvents.CameraDidChange, null);
        if (emitIdle)
        {
            _onLifecycle?.Invoke(mapId, WebMapLibreLifecycleEvents.MapIdle, null);
        }

        NotifyAfterEvent();
    }

    /// <summary>Simulates a pointer event (click, dblclick, contextmenu, mousemove, drag).</summary>
    public void SimulatePointerEvent(int mapId, int realtimeKind, double lat, double lon, float screenX, float screenY, KeyModifiers modifiers = KeyModifiers.None)
    {
        MapRecord rec = GetOrCreate(mapId);
        rec.Pointer[0] = lat;
        rec.Pointer[1] = lon;
        rec.Pointer[2] = screenX;
        rec.Pointer[3] = screenY;
        rec.Pointer[4] = 1.0;
        rec.Pointer[5] = (double)modifiers;
        _onRealtime?.Invoke(mapId, realtimeKind, (int)modifiers);
        NotifyAfterEvent();
    }

    /// <summary>Simulates a <c>styleimagemissing</c> or <c>sourcedata</c> lifecycle event.</summary>
    public void SimulateLifecycleEvent(int mapId, int lifecycleKind, string? message = null)
    {
        _onLifecycle?.Invoke(mapId, lifecycleKind, message);
        NotifyAfterEvent();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _maps.Clear();
        _onLifecycle = null;
        _onRealtime = null;
        _onAfterEvent = null;
    }

    private MapRecord GetOrCreate(int mapId)
    {
        if (!_maps.TryGetValue(mapId, out MapRecord? rec))
        {
            rec = new MapRecord { MapId = mapId };
            _maps[mapId] = rec;
        }

        return rec;
    }

    private void NotifyAfterEvent()
    {
        AfterEventWakeupCount++;
        _onAfterEvent?.Invoke();
    }

    private static string FeatureTargetKey(JsonElement target)
    {
        string src = target.GetProperty("source").GetString() ?? string.Empty;
        string sl = target.TryGetProperty("sourceLayer", out JsonElement slEl) ? slEl.GetString() ?? string.Empty : string.Empty;
        string id = target.TryGetProperty("id", out JsonElement idEl) ? idEl.ToString() : string.Empty;
        return $"{src}|{sl}|{id}";
    }

    private static string SerializeLayerList(List<LayerRecord> layers)
    {
        using var ms = new MemoryStream(256);
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartArray();
            for (int i = 0; i < layers.Count; i++)
            {
                LayerRecord l = layers[i];
                bool visible = !l.Properties.TryGetValue("visibility", out string? v) || !string.Equals(v, "\"none\"", StringComparison.Ordinal);
                w.WriteStartObject();
                w.WriteString("id", l.Id);
                w.WriteString("type", l.Type);
                w.WriteString("sourceId", l.SourceId);
                w.WriteString("sourceLayer", l.SourceLayer);
                w.WriteNumber("minZoom", 0);
                w.WriteNumber("maxZoom", 22);
                w.WriteBoolean("visible", visible);
                w.WriteEndObject();
            }

            w.WriteEndArray();
        }

        return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
    }

    private static string SerializeSourceList(Dictionary<string, (string Type, string DataJson, string Attribution, string Url)> sources)
    {
        using var ms = new MemoryStream(256);
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartArray();
            foreach (KeyValuePair<string, (string Type, string DataJson, string Attribution, string Url)> kv in sources)
            {
                w.WriteStartObject();
                w.WriteString("id", kv.Key);
                w.WriteString("type", kv.Value.Type);
                w.WriteString("attribution", kv.Value.Attribution);
                w.WriteString("url", kv.Value.Url);
                w.WriteEndObject();
            }

            w.WriteEndArray();
        }

        return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
    }

    private static string BuildSyntheticGeoJsonFeatures(MapRecord rec, bool isRendered, JsonElement p)
    {
        using var ms = new MemoryStream(256);
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartArray();
            foreach (LayerRecord layer in rec.Layers)
            {
                if (!rec.Sources.TryGetValue(layer.SourceId, out (string Type, string DataJson, string Attribution, string Url) src))
                {
                    continue;
                }

                if (!isRendered && p.TryGetProperty("sourceId", out JsonElement sidEl) &&
                    !string.Equals(layer.SourceId, sidEl.GetString(), StringComparison.Ordinal))
                {
                    continue;
                }

                w.WriteStartObject();
                if (isRendered) w.WriteString("layerId", layer.Id);
                w.WriteString("sourceId", layer.SourceId);
                if (string.IsNullOrEmpty(layer.SourceLayer)) w.WriteNull("sourceLayer");
                else w.WriteString("sourceLayer", layer.SourceLayer);
                w.WriteString("featureGeoJson", src.DataJson);
                w.WriteString("propertiesJson", "{}");
                w.WriteEndObject();
                break;
            }

            w.WriteEndArray();
        }

        return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
    }
}
