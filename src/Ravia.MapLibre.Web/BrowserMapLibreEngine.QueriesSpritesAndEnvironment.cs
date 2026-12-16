using System.Text;
using System.Text.Json;
using Ravia.Maps;

namespace Ravia.MapLibre.Web;

public sealed partial class BrowserMapLibreEngine
{
    private readonly Dictionary<string, MapImageQuad> _imageSourceQuads = new(StringComparer.Ordinal);
    private IReadOnlyList<MapHttpHeaderRule>? _headerRules;
    private IReadOnlyList<MapUrlQueryRule>? _queryRules;
    private MapHttpHeaderTransformCallback? _dynamicHeaderTransform;
    private MapUrlTransformCallback? _dynamicUrlTransform;

    /// <inheritdoc />
    public Task<IReadOnlyList<MapRenderedFeature>> QueryRenderedFeaturesAsync(
        float screenX,
        float screenY,
        IReadOnlyList<string>? layerIds = null,
        CancellationToken ct = default) =>
        QueryRenderedFeaturesAsync(screenX, screenY, layerIds, filterJson: null, ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<MapRenderedFeature>> QueryRenderedFeaturesAsync(
        float screenX,
        float screenY,
        IReadOnlyList<string>? layerIds,
        string? filterJson,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        using var ms = new MemoryStream(160);
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteBoolean("isBox", false);
            w.WriteNumber("x", screenX);
            w.WriteNumber("y", screenY);
            WriteLayerListAndFilter(w, layerIds, filterJson);
            w.WriteEndObject();
        }

        string raw = _interop.InvokeStyleCommand(_mapId, "queryRendered", Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length));
        return Task.FromResult(ParseRenderedFeatures(raw));
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<MapRenderedFeature>> QueryRenderedFeaturesInBoxAsync(
        float minX,
        float minY,
        float maxX,
        float maxY,
        IReadOnlyList<string>? layerIds = null,
        CancellationToken ct = default) =>
        QueryRenderedFeaturesInBoxAsync(minX, minY, maxX, maxY, layerIds, filterJson: null, ct);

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
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        using var ms = new MemoryStream(192);
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteBoolean("isBox", true);
            w.WriteNumber("minX", minX);
            w.WriteNumber("minY", minY);
            w.WriteNumber("maxX", maxX);
            w.WriteNumber("maxY", maxY);
            WriteLayerListAndFilter(w, layerIds, filterJson);
            w.WriteEndObject();
        }

        string raw = _interop.InvokeStyleCommand(_mapId, "queryRendered", Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length));
        return Task.FromResult(ParseRenderedFeatures(raw));
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<MapSourceFeature>> QuerySourceFeaturesAsync(
        string sourceId,
        IReadOnlyList<string>? sourceLayerIds = null,
        string? filterJson = null,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);

        using var ms = new MemoryStream(160);
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("sourceId", sourceId);
            if (sourceLayerIds is { Count: > 0 })
            {
                w.WriteString("sourceLayer", sourceLayerIds[0]);
            }

            if (!string.IsNullOrWhiteSpace(filterJson))
            {
                w.WriteString("filterJson", filterJson);
            }

            w.WriteEndObject();
        }

        string raw = _interop.InvokeStyleCommand(_mapId, "querySource", Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length));
        return Task.FromResult(ParseSourceFeatures(raw));
    }

    /// <inheritdoc />
    public Task AddImageAsync(
        string imageId,
        MapImageData image,
        MapStyleImageOptions? options = null,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(imageId);
        image.ValidateOrThrow(nameof(image));
        MapStyleImageOptions opts = options ?? new MapStyleImageOptions();
        opts.ValidateOrThrow(nameof(options));

        int tightBytes = checked((int)(image.Width * image.Height * 4u));
        byte[] pixels = new byte[tightBytes];
        CopyTightRgba8(in image, pixels);
        _interop.AddSpriteImage(_mapId, imageId, image.Width, image.Height, pixels.AsSpan(), opts.PixelRatio, opts.Sdf);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task RemoveImageAsync(string imageId, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(imageId);
        _ = _interop.InvokeStyleCommand(_mapId, "removeImage", BuildIdJson(imageId));
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<bool> HasImageAsync(string imageId, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(imageId);
        string raw = _interop.InvokeStyleCommand(_mapId, "hasImage", BuildIdJson(imageId));
        return Task.FromResult(string.Equals(raw, "1", StringComparison.Ordinal));
    }

    /// <inheritdoc />
    public Task AddImageSourceAsync(string sourceId, MapImageQuad coordinates, MapImageData image, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        coordinates.ValidateOrThrow(nameof(coordinates));
        image.ValidateOrThrow(nameof(image));
        string dataUrl = EncodeRgbaDataUrl(in image);
        return AddImageSourceFromUrlAsync(sourceId, coordinates, dataUrl, ct);
    }

    /// <inheritdoc />
    public Task AddImageSourceFromUrlAsync(string sourceId, MapImageQuad coordinates, string url, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        coordinates.ValidateOrThrow(nameof(coordinates));

        _imageSourceQuads[sourceId] = coordinates;
        using var ms = new MemoryStream(256);
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("id", sourceId);
            w.WriteString("url", url);
            WriteQuadCoordinates(w, in coordinates);
            w.WriteEndObject();
        }

        _ = _interop.InvokeStyleCommand(_mapId, "addImageSourceUrl", Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length));
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task UpdateImageSourceImageAsync(string sourceId, MapImageData image, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        image.ValidateOrThrow(nameof(image));
        return SetImageSourceUrlAsync(sourceId, EncodeRgbaDataUrl(in image), ct);
    }

    /// <inheritdoc />
    public Task SetImageSourceUrlAsync(string sourceId, string url, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(url);

        using var ms = new MemoryStream(160);
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("id", sourceId);
            w.WriteString("url", url);
            w.WriteEndObject();
        }

        _ = _interop.InvokeStyleCommand(_mapId, "setImageSourceUrl", Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length));
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task SetImageSourceCoordinatesAsync(string sourceId, MapImageQuad coordinates, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        coordinates.ValidateOrThrow(nameof(coordinates));

        _imageSourceQuads[sourceId] = coordinates;
        using var ms = new MemoryStream(192);
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("id", sourceId);
            WriteQuadCoordinates(w, in coordinates);
            w.WriteEndObject();
        }

        _ = _interop.InvokeStyleCommand(_mapId, "setImageSourceCoords", Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length));
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<MapImageQuad> GetImageSourceCoordinatesAsync(string sourceId, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        if (_imageSourceQuads.TryGetValue(sourceId, out MapImageQuad quad))
        {
            return Task.FromResult(quad);
        }

        throw new KeyNotFoundException($"Image source '{sourceId}' was not found.");
    }

    /// <inheritdoc />
    public Task SetHttpHeaderRulesAsync(IReadOnlyList<MapHttpHeaderRule> rules, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        MapLibreTier2Validation.ValidateHttpHeaderRules(rules, nameof(rules));
        _headerRules = rules;
        _dynamicHeaderTransform = null;
        ApplyTransformRulesToInterop();
        UpdateDynamicTransformInterop();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task SetHttpHeaderTransformAsync(MapHttpHeaderTransformCallback callback, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(callback);
        _headerRules = null;
        _dynamicHeaderTransform = callback;
        ApplyTransformRulesToInterop();
        UpdateDynamicTransformInterop();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task ClearHttpHeaderTransformAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        _headerRules = null;
        _dynamicHeaderTransform = null;
        ApplyTransformRulesToInterop();
        UpdateDynamicTransformInterop();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task SetUrlQueryRulesAsync(IReadOnlyList<MapUrlQueryRule> rules, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        MapLibreTier2Validation.ValidateUrlQueryRules(rules, nameof(rules));
        _queryRules = rules;
        _dynamicUrlTransform = null;
        ApplyTransformRulesToInterop();
        UpdateDynamicTransformInterop();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task SetUrlTransformAsync(MapUrlTransformCallback callback, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(callback);
        _queryRules = null;
        _dynamicUrlTransform = callback;
        ApplyTransformRulesToInterop();
        UpdateDynamicTransformInterop();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task ClearUrlTransformAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        _queryRules = null;
        _dynamicUrlTransform = null;
        ApplyTransformRulesToInterop();
        UpdateDynamicTransformInterop();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public void AttachOfflineEventHandlers(
        Action<MapOfflineRegionStatusEvent>? onStatusChanged,
        Action<MapOfflineRegionErrorEvent>? onError)
    {
        _ = onStatusChanged;
        _ = onError;
    }

    /// <inheritdoc />
    public MapNetworkStatus GetNetworkStatus() => _networkStatus;

    /// <inheritdoc />
    public void SetNetworkStatus(MapNetworkStatus status) => _networkStatus = status;

    /// <inheritdoc />
    public Task RunCacheDatabaseOperationAsync(MapCacheDatabaseOperation operation, CancellationToken ct = default) =>
        throw CreateOfflineNotSupportedException(nameof(RunCacheDatabaseOperationAsync));

    /// <inheritdoc />
    public Task SetMaximumAmbientCacheSizeAsync(ulong maxBytes, CancellationToken ct = default) =>
        throw CreateOfflineNotSupportedException(nameof(SetMaximumAmbientCacheSizeAsync));

    /// <inheritdoc />
    public Task<MapOfflineRegionInfo> CreateOfflineRegionAsync(MapOfflineRegionDefinition definition, ReadOnlyMemory<byte> metadata = default, CancellationToken ct = default) =>
        throw CreateOfflineNotSupportedException(nameof(CreateOfflineRegionAsync));

    /// <inheritdoc />
    public Task<MapOfflineRegionInfo?> GetOfflineRegionAsync(long regionId, CancellationToken ct = default) =>
        throw CreateOfflineNotSupportedException(nameof(GetOfflineRegionAsync));

    /// <inheritdoc />
    public Task<IReadOnlyList<MapOfflineRegionInfo>> ListOfflineRegionsAsync(CancellationToken ct = default) =>
        throw CreateOfflineNotSupportedException(nameof(ListOfflineRegionsAsync));

    /// <inheritdoc />
    public Task<IReadOnlyList<MapOfflineRegionInfo>> MergeOfflineRegionsAsync(string sideDatabasePath, CancellationToken ct = default) =>
        throw CreateOfflineNotSupportedException(nameof(MergeOfflineRegionsAsync));

    /// <inheritdoc />
    public Task<MapOfflineRegionInfo> UpdateOfflineRegionMetadataAsync(long regionId, ReadOnlyMemory<byte> metadata, CancellationToken ct = default) =>
        throw CreateOfflineNotSupportedException(nameof(UpdateOfflineRegionMetadataAsync));

    /// <inheritdoc />
    public Task<MapOfflineRegionStatus> GetOfflineRegionStatusAsync(long regionId, CancellationToken ct = default) =>
        throw CreateOfflineNotSupportedException(nameof(GetOfflineRegionStatusAsync));

    /// <inheritdoc />
    public Task<MapOfflineRegionExpiry> GetOfflineRegionExpiryAsync(long regionId, CancellationToken ct = default) =>
        throw CreateOfflineNotSupportedException(nameof(GetOfflineRegionExpiryAsync));

    /// <inheritdoc />
    public Task SetOfflineRegionObservedAsync(long regionId, bool observed, CancellationToken ct = default) =>
        throw CreateOfflineNotSupportedException(nameof(SetOfflineRegionObservedAsync));

    /// <inheritdoc />
    public Task SetOfflineRegionDownloadStateAsync(long regionId, MapOfflineRegionDownloadState state, CancellationToken ct = default) =>
        throw CreateOfflineNotSupportedException(nameof(SetOfflineRegionDownloadStateAsync));

    /// <inheritdoc />
    public Task InvalidateOfflineRegionAsync(long regionId, CancellationToken ct = default) =>
        throw CreateOfflineNotSupportedException(nameof(InvalidateOfflineRegionAsync));

    /// <inheritdoc />
    public Task DeleteOfflineRegionAsync(long regionId, CancellationToken ct = default) =>
        throw CreateOfflineNotSupportedException(nameof(DeleteOfflineRegionAsync));

    /// <inheritdoc />
    public Task AddRasterDemSourceAsync(MapRasterDemSourceSpec spec, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        spec.ValidateOrThrow(nameof(spec));

        using var ms = new MemoryStream(256);
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("id", spec.Id);
            w.WriteStartObject("spec");
            w.WriteString("type", "raster-dem");
            if (!string.IsNullOrWhiteSpace(spec.Url)) w.WriteString("url", spec.Url);
            if (spec.Tiles is { Length: > 0 })
            {
                w.WriteStartArray("tiles");
                for (int i = 0; i < spec.Tiles.Length; i++) w.WriteStringValue(spec.Tiles[i]);
                w.WriteEndArray();
            }

            w.WriteString("encoding", spec.Encoding == MapRasterDemEncoding.Mapbox ? "mapbox" : "terrarium");
            w.WriteNumber("tileSize", spec.TileSize);
            w.WriteNumber("minzoom", spec.MinZoom);
            w.WriteNumber("maxzoom", spec.MaxZoom);
            if (!string.IsNullOrWhiteSpace(spec.Attribution)) w.WriteString("attribution", spec.Attribution);
            w.WriteEndObject();
            w.WriteEndObject();
        }

        _ = _interop.InvokeStyleCommand(_mapId, "addRasterDemSource", Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length));
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task SetTerrainAsync(MapTerrainSpec? terrain, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        terrain?.ValidateOrThrow(nameof(terrain));

        using var ms = new MemoryStream(128);
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            if (terrain is MapTerrainSpec t)
            {
                w.WriteStartObject("terrain");
                w.WriteString("source", t.SourceId);
                w.WriteNumber("exaggeration", t.Exaggeration);
                w.WriteEndObject();
            }
            else
            {
                w.WriteNull("terrain");
            }

            w.WriteEndObject();
        }

        _ = _interop.InvokeStyleCommand(_mapId, "setTerrain", Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length));
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<MapTerrainSpec?> GetTerrainAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        string raw = _interop.InvokeStyleCommand(_mapId, "getTerrain", "{}");
        if (string.IsNullOrEmpty(raw))
        {
            return Task.FromResult<MapTerrainSpec?>(null);
        }

        using JsonDocument doc = JsonDocument.Parse(raw);
        string src = doc.RootElement.TryGetProperty("source", out JsonElement sEl) ? sEl.GetString() ?? string.Empty : string.Empty;
        double exag = doc.RootElement.TryGetProperty("exaggeration", out JsonElement eEl) && eEl.ValueKind == JsonValueKind.Number ? eEl.GetDouble() : 1.0;
        return Task.FromResult<MapTerrainSpec?>(string.IsNullOrEmpty(src) ? null : new MapTerrainSpec(src, exag));
    }

    /// <inheritdoc />
    public Task SetSkyAsync(MapSkySpec? sky, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        using var ms = new MemoryStream(192);
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            if (sky is MapSkySpec s)
            {
                if (!string.IsNullOrWhiteSpace(s.RawJson))
                {
                    w.WritePropertyName("sky");
                    w.WriteRawValue(s.RawJson);
                }
                else
                {
                    w.WriteStartObject("sky");
                    if (s.SkyColor is not null) w.WriteString("sky-color", s.SkyColor);
                    if (s.HorizonColor is not null) w.WriteString("horizon-color", s.HorizonColor);
                    if (s.FogColor is not null) w.WriteString("fog-color", s.FogColor);
                    if (s.SkyHorizonBlend is double shb) w.WriteNumber("sky-horizon-blend", shb);
                    if (s.HorizonFogBlend is double hfb) w.WriteNumber("horizon-fog-blend", hfb);
                    if (s.FogGroundBlend is double fgb) w.WriteNumber("fog-ground-blend", fgb);
                    if (s.AtmosphereBlend is double ab) w.WriteNumber("atmosphere-blend", ab);
                    w.WriteEndObject();
                }
            }
            else
            {
                w.WriteNull("sky");
            }

            w.WriteEndObject();
        }

        _ = _interop.InvokeStyleCommand(_mapId, "setSky", Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length));
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<MapSkySpec?> GetSkyAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        string raw = _interop.InvokeStyleCommand(_mapId, "getSky", "{}");
        if (string.IsNullOrEmpty(raw))
        {
            return Task.FromResult<MapSkySpec?>(null);
        }

        using JsonDocument doc = JsonDocument.Parse(raw);
        JsonElement r = doc.RootElement;
        return Task.FromResult<MapSkySpec?>(new MapSkySpec(
            SkyColor: r.TryGetProperty("sky-color", out JsonElement sc) ? sc.GetString() : null,
            HorizonColor: r.TryGetProperty("horizon-color", out JsonElement hc) ? hc.GetString() : null,
            FogColor: r.TryGetProperty("fog-color", out JsonElement fc) ? fc.GetString() : null,
            SkyHorizonBlend: r.TryGetProperty("sky-horizon-blend", out JsonElement shb) && shb.ValueKind == JsonValueKind.Number ? shb.GetDouble() : null,
            HorizonFogBlend: r.TryGetProperty("horizon-fog-blend", out JsonElement hfb) && hfb.ValueKind == JsonValueKind.Number ? hfb.GetDouble() : null,
            FogGroundBlend: r.TryGetProperty("fog-ground-blend", out JsonElement fgb) && fgb.ValueKind == JsonValueKind.Number ? fgb.GetDouble() : null,
            AtmosphereBlend: r.TryGetProperty("atmosphere-blend", out JsonElement ab) && ab.ValueKind == JsonValueKind.Number ? ab.GetDouble() : null,
            RawJson: raw));
    }

    /// <inheritdoc />
    public Task SetLightAsync(MapLightSpec? light, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        using var ms = new MemoryStream(192);
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            if (light is MapLightSpec l)
            {
                if (!string.IsNullOrWhiteSpace(l.RawJson))
                {
                    w.WritePropertyName("light");
                    w.WriteRawValue(l.RawJson);
                }
                else
                {
                    w.WriteStartObject("light");
                    if (l.Anchor is not null) w.WriteString("anchor", l.Anchor);
                    if (l.Color is not null) w.WriteString("color", l.Color);
                    if (l.Intensity is double intensity) w.WriteNumber("intensity", intensity);
                    if (l.PositionRadial is double pr && l.PositionAzimuthal is double pa && l.PositionPolar is double pp)
                    {
                        w.WriteStartArray("position");
                        w.WriteNumberValue(pr);
                        w.WriteNumberValue(pa);
                        w.WriteNumberValue(pp);
                        w.WriteEndArray();
                    }

                    w.WriteEndObject();
                }
            }
            else
            {
                w.WriteNull("light");
            }

            w.WriteEndObject();
        }

        _ = _interop.InvokeStyleCommand(_mapId, "setLight", Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length));
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<MapLightSpec?> GetLightAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        string raw = _interop.InvokeStyleCommand(_mapId, "getLight", "{}");
        if (string.IsNullOrEmpty(raw))
        {
            return Task.FromResult<MapLightSpec?>(null);
        }

        using JsonDocument doc = JsonDocument.Parse(raw);
        JsonElement r = doc.RootElement;
        double? pr = null, pa = null, pp = null;
        if (r.TryGetProperty("position", out JsonElement posEl) && posEl.ValueKind == JsonValueKind.Array && posEl.GetArrayLength() == 3)
        {
            pr = posEl[0].GetDouble();
            pa = posEl[1].GetDouble();
            pp = posEl[2].GetDouble();
        }

        return Task.FromResult<MapLightSpec?>(new MapLightSpec(
            Anchor: r.TryGetProperty("anchor", out JsonElement a) ? a.GetString() : null,
            Color: r.TryGetProperty("color", out JsonElement c) ? c.GetString() : null,
            Intensity: r.TryGetProperty("intensity", out JsonElement i) && i.ValueKind == JsonValueKind.Number ? i.GetDouble() : null,
            PositionRadial: pr,
            PositionAzimuthal: pa,
            PositionPolar: pp,
            RawJson: raw));
    }

    /// <inheritdoc />
    public Task<MapStillImage> RequestStillImageAsync(MapStillImageRequest resolvedRequest, CancellationToken ct = default) =>
        throw new NotSupportedException(
            "RequestStillImageAsync (MLN_MAP_MODE_STATIC) is not supported in Ravia.MapLibre.Web; enable WebMapLibreOptions.PreserveDrawingBuffer and capture the browser WebGL canvas directly.");

    private void ApplyInitialTransformOptions()
    {
        _headerRules = _mapOptions.HttpHeaderRules;
        _queryRules = _mapOptions.UrlQueryRules;
        _dynamicHeaderTransform = _mapOptions.HttpHeaderTransform;
        _dynamicUrlTransform = _mapOptions.UrlTransform;
    }

    private void ApplyTransformRulesToInterop()
    {
        if (!_isMounted)
        {
            return;
        }

        string headersJson = SerializeHeaderRulesJson(_headerRules);
        string queriesJson = SerializeQueryRulesJson(_queryRules);
        _interop.SetTransformRules(_mapId, headersJson, queriesJson);
    }

    private void UpdateDynamicTransformInterop()
    {
        if (!_isMounted)
        {
            return;
        }

        Func<string, int, string?>? cb = (_dynamicHeaderTransform is not null || _dynamicUrlTransform is not null)
            ? InvokeDynamicTransform
            : null;
        _interop.SetDynamicTransformCallback(_mapId, cb);
    }

    internal string? InvokeDynamicTransform(string url, int resourceKind)
    {
        var kind = (MapResourceKind)Math.Clamp(resourceKind, 0, (int)MapResourceKind.Plugin);
        string? nextUrl = _dynamicUrlTransform?.Invoke(kind, url);
        string effectiveUrl = !string.IsNullOrEmpty(nextUrl) ? nextUrl : url;
        IReadOnlyList<MapHttpHeader>? headers = _dynamicHeaderTransform?.Invoke(kind, effectiveUrl);

        if (string.IsNullOrEmpty(nextUrl) && (headers is null || headers.Count == 0))
        {
            return null;
        }

        using var ms = new MemoryStream(160);
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            if (!string.IsNullOrEmpty(nextUrl)) w.WriteString("url", nextUrl);
            if (headers is { Count: > 0 })
            {
                w.WriteStartObject("headers");
                for (int i = 0; i < headers.Count; i++)
                {
                    MapHttpHeader h = headers[i];
                    if (MapLibreTier2Validation.IsValidHttpHeaderToken(h.Name) &&
                        !MapLibreTier2Validation.IsForbiddenHttpHeader(h.Name) &&
                        MapLibreTier2Validation.IsValidHttpHeaderValue(h.Value))
                    {
                        w.WriteString(h.Name, h.Value);
                    }
                }

                w.WriteEndObject();
            }

            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
    }

    private static NotSupportedException CreateOfflineNotSupportedException(string memberName) =>
        new($"{memberName} requires a native SQLite tile cache and is not supported in browser maplibre-gl; use Service Worker Cache Storage for offline tiles in Ravia.MapLibre.Web.");

    private static void WriteLayerListAndFilter(Utf8JsonWriter w, IReadOnlyList<string>? layerIds, string? filterJson)
    {
        if (layerIds is { Count: > 0 })
        {
            w.WriteStartArray("layers");
            for (int i = 0; i < layerIds.Count; i++) w.WriteStringValue(layerIds[i]);
            w.WriteEndArray();
        }

        if (!string.IsNullOrWhiteSpace(filterJson))
        {
            w.WriteString("filterJson", filterJson);
        }
    }

    private static IReadOnlyList<MapRenderedFeature> ParseRenderedFeatures(string raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return Array.Empty<MapRenderedFeature>();
        }

        var list = new List<MapRenderedFeature>();
        using JsonDocument doc = JsonDocument.Parse(raw);
        if (doc.RootElement.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement el in doc.RootElement.EnumerateArray())
            {
                list.Add(new MapRenderedFeature(
                    LayerId: el.GetProperty("layerId").GetString() ?? string.Empty,
                    SourceId: el.GetProperty("sourceId").GetString() ?? string.Empty,
                    SourceLayer: el.TryGetProperty("sourceLayer", out JsonElement sl) && sl.ValueKind == JsonValueKind.String ? sl.GetString() : null,
                    FeatureGeoJson: el.GetProperty("featureGeoJson").GetString() ?? "{}",
                    PropertiesJson: el.GetProperty("propertiesJson").GetString() ?? "{}"));
            }
        }

        return list;
    }

    private static IReadOnlyList<MapSourceFeature> ParseSourceFeatures(string raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return Array.Empty<MapSourceFeature>();
        }

        var list = new List<MapSourceFeature>();
        using JsonDocument doc = JsonDocument.Parse(raw);
        if (doc.RootElement.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement el in doc.RootElement.EnumerateArray())
            {
                list.Add(new MapSourceFeature(
                    SourceId: el.GetProperty("sourceId").GetString() ?? string.Empty,
                    SourceLayer: el.TryGetProperty("sourceLayer", out JsonElement sl) && sl.ValueKind == JsonValueKind.String ? sl.GetString() : null,
                    FeatureGeoJson: el.GetProperty("featureGeoJson").GetString() ?? "{}",
                    PropertiesJson: el.GetProperty("propertiesJson").GetString() ?? "{}"));
            }
        }

        return list;
    }

    private static void CopyTightRgba8(in MapImageData image, byte[] dest)
    {
        int rowBytes = checked((int)(image.Width * 4u));
        int stride = checked((int)image.EffectiveStride);
        ReadOnlySpan<byte> src = image.Pixels.Span;
        for (int y = 0; y < image.Height; y++)
        {
            src.Slice(y * stride, rowBytes).CopyTo(dest.AsSpan(y * rowBytes, rowBytes));
        }
    }

    private static string EncodeRgbaDataUrl(in MapImageData image)
    {
        int tightBytes = checked((int)(image.Width * image.Height * 4u));
        ReadOnlySpan<byte> pixels;
        if (image.EffectiveStride == image.Width * 4u)
        {
            pixels = image.Pixels.Span.Slice(0, tightBytes);
        }
        else
        {
            byte[] packed = new byte[tightBytes];
            CopyTightRgba8(in image, packed);
            pixels = packed;
        }

        byte[] png = MapLibrePngEncoder.EncodeRgba8(pixels, image.Width, image.Height, isPremultiplied: false);
        return "data:image/png;base64," + Convert.ToBase64String(png);
    }

    private static void WriteQuadCoordinates(Utf8JsonWriter w, in MapImageQuad q)
    {
        w.WriteStartArray("coordinates");
        WriteLonLat(w, q.TopLeft);
        WriteLonLat(w, q.TopRight);
        WriteLonLat(w, q.BottomRight);
        WriteLonLat(w, q.BottomLeft);
        w.WriteEndArray();
    }

    private static void WriteLonLat(Utf8JsonWriter w, GeoPoint pt)
    {
        w.WriteStartArray();
        w.WriteNumberValue(pt.Longitude);
        w.WriteNumberValue(pt.Latitude);
        w.WriteEndArray();
    }

    private static string SerializeHeaderRulesJson(IReadOnlyList<MapHttpHeaderRule>? rules)
    {
        if (rules is null || rules.Count == 0) return "[]";
        using var ms = new MemoryStream(256);
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartArray();
            for (int i = 0; i < rules.Count; i++)
            {
                MapHttpHeaderRule r = rules[i];
                w.WriteStartObject();
                w.WriteString("pattern", r.UrlPattern);
                w.WriteBoolean("exact", r.MatchMode == MapUrlMatchMode.Exact);
                w.WriteNumber("kinds", (uint)r.Kinds);
                w.WriteStartArray("headers");
                for (int h = 0; h < r.Headers.Count; h++)
                {
                    w.WriteStartObject();
                    w.WriteString("name", r.Headers[h].Name);
                    w.WriteString("value", r.Headers[h].Value);
                    w.WriteEndObject();
                }

                w.WriteEndArray();
                w.WriteEndObject();
            }

            w.WriteEndArray();
        }

        return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
    }

    private static string SerializeQueryRulesJson(IReadOnlyList<MapUrlQueryRule>? rules)
    {
        if (rules is null || rules.Count == 0) return "[]";
        using var ms = new MemoryStream(256);
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartArray();
            for (int i = 0; i < rules.Count; i++)
            {
                MapUrlQueryRule r = rules[i];
                w.WriteStartObject();
                w.WriteString("pattern", r.UrlPattern);
                w.WriteBoolean("exact", r.MatchMode == MapUrlMatchMode.Exact);
                w.WriteNumber("kinds", (uint)r.Kinds);
                w.WriteStartArray("params");
                for (int p = 0; p < r.Parameters.Count; p++)
                {
                    w.WriteStartObject();
                    w.WriteString("name", r.Parameters[p].Name);
                    w.WriteString("value", r.Parameters[p].Value);
                    w.WriteEndObject();
                }

                w.WriteEndArray();
                w.WriteEndObject();
            }

            w.WriteEndArray();
        }

        return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
    }
}
