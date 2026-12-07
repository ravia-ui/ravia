using System.Text;
using Ravia.Maps;

namespace Ravia.MapLibre;

public sealed unsafe partial class MockMapLibreEngine
{
    private sealed record MockSpriteEntry(
        uint Width,
        uint Height,
        byte[] PremultipliedRgba,
        MapStyleImageOptions Options);

    private sealed class MockImageSourceEntry
    {
        public MapImageQuad Coordinates;
        public string? Url;
        public uint Width;
        public uint Height;
        public byte[]? PremultipliedRgba;
    }

    private readonly Dictionary<string, MockSpriteEntry> _sprites = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MockImageSourceEntry> _imageSources = new(StringComparer.Ordinal);

    private IReadOnlyList<MapHttpHeaderRule>? _httpHeaderRules;
    private MapHttpHeaderTransformCallback? _httpHeaderTransform;
    private IReadOnlyList<MapUrlQueryRule>? _urlQueryRules;
    private MapUrlTransformCallback? _urlTransform;

    /// <summary>Active declarative HTTP header rules configured on this mock engine.</summary>
    public IReadOnlyList<MapHttpHeaderRule>? ActiveHttpHeaderRules => _httpHeaderRules;

    /// <summary>Active declarative URL query rules configured on this mock engine.</summary>
    public IReadOnlyList<MapUrlQueryRule>? ActiveUrlQueryRules => _urlQueryRules;

    /// <summary>Currently registered custom sprite IDs.</summary>
    public IReadOnlyCollection<string> RegisteredImageIds => _sprites.Keys;

    /// <summary>Simulates a <c>MLN_RUNTIME_EVENT_MAP_STYLE_IMAGE_MISSING</c> event without demanding a render frame.</summary>
    public void SimulateStyleImageMissing(string imageId)
    {
        if (_disposed || string.IsNullOrEmpty(imageId))
        {
            return;
        }

        EnqueueEvent(new MapLibreEngineEvent(MapLibreEngineEventKind.StyleImageMissing, imageId));
        _host?.RequestWake();
    }

    /// <summary>Simulates a <c>MLN_RUNTIME_EVENT_MAP_SOURCE_CHANGED</c> event without demanding a render frame.</summary>
    public void SimulateSourceData(string sourceId)
    {
        if (_disposed || string.IsNullOrEmpty(sourceId))
        {
            return;
        }

        EnqueueEvent(new MapLibreEngineEvent(MapLibreEngineEventKind.SourceData, sourceId));
        _host?.RequestWake();
    }

    /// <summary>Returns the premultiplied RGBA8 pixels stored for <paramref name="imageId"/>, or <c>null</c> if absent.</summary>
    public byte[]? TryGetRegisteredImagePixels(string imageId) =>
        _sprites.TryGetValue(imageId, out MockSpriteEntry? entry) ? entry.PremultipliedRgba : null;

    /// <summary>Evaluates active URL query rules or callback against (<paramref name="kind"/>, <paramref name="url"/>).</summary>
    public string SimulateUrlTransform(MapResourceKind kind, string url)
    {
        ArgumentException.ThrowIfNullOrEmpty(url);
        if (_urlTransform is { } cb)
        {
            string? rewritten = cb(kind, url);
            return string.IsNullOrEmpty(rewritten) ? url : rewritten;
        }

        if (_urlQueryRules is { Count: > 0 } rules)
        {
            for (int i = 0; i < rules.Count; i++)
            {
                MapUrlQueryRule rule = rules[i];
                if (MatchesResourceKind(rule.Kinds, kind) && MatchesUrlPattern(rule.UrlPattern, rule.MatchMode, url))
                {
                    return AppendQueryParameters(url, rule.Parameters);
                }
            }
        }

        return url;
    }

    /// <summary>Evaluates active HTTP header rules or callback against (<paramref name="kind"/>, <paramref name="url"/>).</summary>
    public IReadOnlyList<MapHttpHeader> SimulateHttpHeaders(MapResourceKind kind, string url)
    {
        ArgumentException.ThrowIfNullOrEmpty(url);
        string resolvedUrl = SimulateUrlTransform(kind, url);
        if (_httpHeaderTransform is { } cb)
        {
            IReadOnlyList<MapHttpHeader>? headers = cb(kind, resolvedUrl);
            if (headers is null || headers.Count == 0)
            {
                return Array.Empty<MapHttpHeader>();
            }

            for (int i = 0; i < headers.Count; i++)
            {
                MapLibreTier2Validation.ValidateHttpHeader(headers[i], nameof(headers));
            }

            return headers;
        }

        if (_httpHeaderRules is { Count: > 0 } rules)
        {
            for (int i = 0; i < rules.Count; i++)
            {
                MapHttpHeaderRule rule = rules[i];
                if (MatchesResourceKind(rule.Kinds, kind) && MatchesUrlPattern(rule.UrlPattern, rule.MatchMode, resolvedUrl))
                {
                    return rule.Headers;
                }
            }
        }

        return Array.Empty<MapHttpHeader>();
    }

    /// <inheritdoc />
    public void SetPadding(in MapEdgeInsets padding, int durationMs)
    {
        padding.ValidateOrThrow(nameof(padding));
        if (_disposed)
        {
            return;
        }

        bool animated = durationMs > 0;
        _targetPadding = padding;
        if (animated)
        {
            EnqueueEvent(new MapLibreEngineEvent(MapLibreEngineEventKind.CameraWillChange, null, IsAnimated: true));
            _pendingCameraDidChange = true;
            _pendingCameraDidChangeAnimated = true;
        }

        ScheduleDemand();
    }

    /// <inheritdoc />
    public void FitBounds(
        GeoBounds bounds,
        MapEdgeInsets padding,
        double? maxZoom,
        double bearing,
        double pitch,
        int durationMs,
        MapEdgeInsets? margin = null)
    {
        padding.ValidateOrThrow(nameof(padding));
        if (margin is MapEdgeInsets m)
        {
            m.ValidateOrThrow(nameof(margin));
        }

        _targetPadding = padding;
        ApplyMockFitBounds(bounds, padding, margin ?? MapEdgeInsets.Zero, maxZoom, bearing, pitch, durationMs);
    }

    /// <inheritdoc />
    public Task<MapCameraState> CameraForBoundsAsync(
        GeoBounds bounds,
        MapEdgeInsets padding,
        double? maxZoom = null,
        double? bearing = null,
        double? pitch = null,
        MapEdgeInsets? margin = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!bounds.IsValid)
        {
            throw new ArgumentOutOfRangeException(nameof(bounds), "Geographic bounds must be finite and valid.");
        }

        padding.ValidateOrThrow(nameof(padding));
        if (margin is MapEdgeInsets m)
        {
            m.ValidateOrThrow(nameof(margin));
        }

        MapCameraState result = ComputeMockCameraForBounds(bounds, padding, margin ?? MapEdgeInsets.Zero, maxZoom, bearing, pitch);
        return Task.FromResult(result);
    }

    private void ApplyMockFitBounds(
        GeoBounds bounds,
        MapEdgeInsets padding,
        MapEdgeInsets margin,
        double? maxZoom,
        double bearing,
        double pitch,
        int durationMs)
    {
        bool animated = durationMs > 0;
        _targetCamera = ComputeMockCameraForBounds(bounds, padding, margin, maxZoom, bearing, pitch);
        if (animated)
        {
            EnqueueEvent(new MapLibreEngineEvent(MapLibreEngineEventKind.CameraWillChange, null, IsAnimated: true));
            _pendingCameraDidChange = true;
            _pendingCameraDidChangeAnimated = true;
        }

        ScheduleDemand();
    }

    private MapCameraState ComputeMockCameraForBounds(
        GeoBounds bounds,
        MapEdgeInsets padding,
        MapEdgeInsets margin,
        double? maxZoom,
        double? bearing,
        double? pitch)
    {
        float w = _logicalWidth > 0f ? _logicalWidth : 800f;
        float h = _logicalHeight > 0f ? _logicalHeight : 600f;
        double totalHoriz = padding.Left + padding.Right + margin.Left + margin.Right;
        double totalVert = padding.Top + padding.Bottom + margin.Top + margin.Bottom;
        if (totalHoriz >= w || totalVert >= h)
        {
            throw new ArgumentException("Padding and margin leave no room inside the current map viewport.");
        }

        float availW = (float)(w - totalHoriz);
        float availH = (float)(h - totalVert);
        double effectiveMinZoom = _activeBounds.MinZoom ?? MapCameraState.MinZoom;
        double effectiveMaxZoom = _activeBounds.MaxZoom ?? MapCameraState.MaxZoom;
        double clampedMax = maxZoom.HasValue
            ? Math.Min(MapCameraState.ClampZoom(maxZoom.Value), effectiveMaxZoom)
            : effectiveMaxZoom;

        WebMercatorProjection.FitBounds(
            bounds,
            availW,
            availH,
            paddingPt: 0f,
            effectiveMinZoom,
            clampedMax,
            out GeoPoint center,
            out double zoom,
            tileSize: 512);

        return ClampToActiveBounds(new MapCameraState(
            center,
            zoom,
            pitch.HasValue ? MapCameraState.ClampPitch(pitch.Value) : _targetCamera.Pitch,
            bearing.HasValue ? MapCameraState.NormalizeBearing(bearing.Value) : _targetCamera.Bearing,
            _targetCamera.Projection).Normalized());
    }

    /// <inheritdoc />
    public Task AddImageAsync(
        string imageId,
        MapImageData image,
        MapStyleImageOptions? options = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(imageId);
        image.ValidateOrThrow(nameof(image));
        MapStyleImageOptions effectiveOpts = options ?? new MapStyleImageOptions();
        effectiveOpts.ValidateOrThrow(nameof(options));

        using OwnedRgbaBuffer owned = OwnedRgbaBuffer.CreatePremultipliedCopy(in image, nameof(image));
        _sprites[imageId] = new MockSpriteEntry(owned.Width, owned.Height, owned.CopyToManagedArrayForMock(), effectiveOpts);
        ScheduleDemand();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task RemoveImageAsync(string imageId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(imageId);
        if (!_sprites.Remove(imageId))
        {
            return Task.FromException(new InvalidOperationException($"Style image '{imageId}' not found."));
        }

        ScheduleDemand();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<bool> HasImageAsync(string imageId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(imageId);
        return Task.FromResult(_sprites.ContainsKey(imageId));
    }

    /// <inheritdoc />
    public Task AddImageSourceAsync(
        string sourceId,
        MapImageQuad coordinates,
        MapImageData image,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        coordinates.ValidateOrThrow(nameof(coordinates));
        image.ValidateOrThrow(nameof(image));

        if (_imageSources.ContainsKey(sourceId) || _geoJsonSources.ContainsKey(sourceId) || _vectorSources.ContainsKey(sourceId))
        {
            return Task.FromException(new InvalidOperationException($"Style source '{sourceId}' already exists."));
        }

        using OwnedRgbaBuffer owned = OwnedRgbaBuffer.CreatePremultipliedCopy(in image, nameof(image));
        _imageSources[sourceId] = new MockImageSourceEntry
        {
            Coordinates = coordinates,
            Width = owned.Width,
            Height = owned.Height,
            PremultipliedRgba = owned.CopyToManagedArrayForMock(),
        };
        EnqueueEvent(new MapLibreEngineEvent(MapLibreEngineEventKind.SourceData, sourceId));
        ScheduleDemand();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task AddImageSourceFromUrlAsync(
        string sourceId,
        MapImageQuad coordinates,
        string url,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        coordinates.ValidateOrThrow(nameof(coordinates));
        ArgumentException.ThrowIfNullOrWhiteSpace(url);

        if (_imageSources.ContainsKey(sourceId) || _geoJsonSources.ContainsKey(sourceId) || _vectorSources.ContainsKey(sourceId))
        {
            return Task.FromException(new InvalidOperationException($"Style source '{sourceId}' already exists."));
        }

        _imageSources[sourceId] = new MockImageSourceEntry
        {
            Coordinates = coordinates,
            Url = url,
        };
        EnqueueEvent(new MapLibreEngineEvent(MapLibreEngineEventKind.SourceData, sourceId));
        ScheduleDemand();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task UpdateImageSourceImageAsync(
        string sourceId,
        MapImageData image,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        image.ValidateOrThrow(nameof(image));

        if (!_imageSources.TryGetValue(sourceId, out MockImageSourceEntry? entry))
        {
            return Task.FromException(new InvalidOperationException($"Image source '{sourceId}' not found."));
        }

        using OwnedRgbaBuffer owned = OwnedRgbaBuffer.CreatePremultipliedCopy(in image, nameof(image));
        entry.Width = owned.Width;
        entry.Height = owned.Height;
        entry.PremultipliedRgba = owned.CopyToManagedArrayForMock();
        entry.Url = null;
        EnqueueEvent(new MapLibreEngineEvent(MapLibreEngineEventKind.SourceData, sourceId));
        ScheduleDemand();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task SetImageSourceUrlAsync(string sourceId, string url, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(url);

        if (!_imageSources.TryGetValue(sourceId, out MockImageSourceEntry? entry))
        {
            return Task.FromException(new InvalidOperationException($"Image source '{sourceId}' not found."));
        }

        entry.Url = url;
        EnqueueEvent(new MapLibreEngineEvent(MapLibreEngineEventKind.SourceData, sourceId));
        ScheduleDemand();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task SetImageSourceCoordinatesAsync(string sourceId, MapImageQuad coordinates, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        coordinates.ValidateOrThrow(nameof(coordinates));

        if (!_imageSources.TryGetValue(sourceId, out MockImageSourceEntry? entry))
        {
            return Task.FromException(new InvalidOperationException($"Image source '{sourceId}' not found."));
        }

        entry.Coordinates = coordinates;
        EnqueueEvent(new MapLibreEngineEvent(MapLibreEngineEventKind.SourceData, sourceId));
        ScheduleDemand();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<MapImageQuad> GetImageSourceCoordinatesAsync(string sourceId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);

        if (!_imageSources.TryGetValue(sourceId, out MockImageSourceEntry? entry))
        {
            return Task.FromException<MapImageQuad>(new InvalidOperationException($"Image source '{sourceId}' not found."));
        }

        return Task.FromResult(entry.Coordinates);
    }

    /// <inheritdoc />
    public Task SetHttpHeaderRulesAsync(IReadOnlyList<MapHttpHeaderRule> rules, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        MapLibreTier2Validation.ValidateHttpHeaderRules(rules, nameof(rules));
        _httpHeaderTransform = null;
        _httpHeaderRules = rules.Count == 0 ? null : rules.ToArray();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task SetHttpHeaderTransformAsync(MapHttpHeaderTransformCallback callback, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(callback);
        _httpHeaderRules = null;
        _httpHeaderTransform = callback;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task ClearHttpHeaderTransformAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        _httpHeaderRules = null;
        _httpHeaderTransform = null;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task SetUrlQueryRulesAsync(IReadOnlyList<MapUrlQueryRule> rules, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        MapLibreTier2Validation.ValidateUrlQueryRules(rules, nameof(rules));
        _urlTransform = null;
        _urlQueryRules = rules.Count == 0 ? null : rules.ToArray();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task SetUrlTransformAsync(MapUrlTransformCallback callback, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(callback);
        _urlQueryRules = null;
        _urlTransform = callback;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task ClearUrlTransformAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        _urlQueryRules = null;
        _urlTransform = null;
        return Task.CompletedTask;
    }

    internal void ApplyInitialMockOptions(MapLibreOptions options)
    {
        MapLibreTier2Validation.ValidateOptions(options);
        if (options.HttpHeaderRules is { Count: > 0 } hr)
        {
            _httpHeaderRules = hr.ToArray();
        }
        else if (options.HttpHeaderTransform is { } hcb)
        {
            _httpHeaderTransform = hcb;
        }

        if (options.UrlQueryRules is { Count: > 0 } qr)
        {
            _urlQueryRules = qr.ToArray();
        }
        else if (options.UrlTransform is { } ucb)
        {
            _urlTransform = ucb;
        }
    }

    private void ResetTier2MockStyleState()
    {
        _geoJsonSourceOptions.Clear();
        _geoJsonSourceUrls.Clear();
        _geoJsonSyncTiling.Clear();
        _clusterTables.Clear();
        _sprites.Clear();
        _imageSources.Clear();
    }

    private void RemoveTier2SourceState(string sourceId)
    {
        _ = _geoJsonSourceOptions.Remove(sourceId);
        _ = _geoJsonSourceUrls.Remove(sourceId);
        _ = _geoJsonSyncTiling.Remove(sourceId);
        _ = _clusterTables.Remove(sourceId);
        _ = _imageSources.Remove(sourceId);
    }

    private void AppendTier2ImageSources(List<MapStyleSourceInfo> result)
    {
        foreach (KeyValuePair<string, MockImageSourceEntry> kvp in _imageSources)
        {
            result.Add(new MapStyleSourceInfo(
                kvp.Key,
                MapStyleSourceKind.Image,
                IsVolatile: false,
                string.Empty,
                kvp.Value.Url ?? string.Empty));
        }
    }

    private static bool MatchesResourceKind(MapResourceKindFlags mask, MapResourceKind kind)
    {
        if (mask == MapResourceKindFlags.All)
        {
            return true;
        }

        uint bit = 1u << (int)kind;
        return ((uint)mask & bit) != 0;
    }

    private static bool MatchesUrlPattern(string pattern, MapUrlMatchMode mode, string url)
    {
        if (mode == MapUrlMatchMode.Exact)
        {
            return string.Equals(pattern, url, StringComparison.Ordinal);
        }

        return MatchGlob(pattern, url);
    }

    private static bool MatchGlob(string pat, string text)
    {
        int n = text.Length;
        bool[] curr = new bool[n + 1];
        bool[] next = new bool[n + 1];
        curr[0] = true;

        int pi = 0;
        while (pi < pat.Length)
        {
            Array.Clear(next);
            char p = pat[pi];
            if (p == '\\' && pi + 1 < pat.Length)
            {
                char escaped = pat[pi + 1];
                pi += 2;
                for (int ti = 0; ti < n; ti++)
                {
                    if (curr[ti] && text[ti] == escaped)
                    {
                        next[ti + 1] = true;
                    }
                }
            }
            else if (p == '*')
            {
                bool doubleStar = pi + 1 < pat.Length && pat[pi + 1] == '*';
                pi += doubleStar ? 2 : 1;
                bool active = false;
                for (int ti = 0; ti <= n; ti++)
                {
                    if (curr[ti])
                    {
                        active = true;
                    }

                    if (active)
                    {
                        next[ti] = true;
                    }

                    if (!doubleStar && ti < n && text[ti] == '/')
                    {
                        active = false;
                    }
                }
            }
            else if (p == '?')
            {
                pi++;
                for (int ti = 0; ti < n; ti++)
                {
                    if (curr[ti] && text[ti] != '/')
                    {
                        next[ti + 1] = true;
                    }
                }
            }
            else
            {
                pi++;
                for (int ti = 0; ti < n; ti++)
                {
                    if (curr[ti] && text[ti] == p)
                    {
                        next[ti + 1] = true;
                    }
                }
            }

            (curr, next) = (next, curr);
        }

        return curr[n];
    }

    private static string AppendQueryParameters(string url, IReadOnlyList<MapUrlQueryParameter> parameters)
    {
        if (parameters.Count == 0)
        {
            return url;
        }

        int hashIdx = url.IndexOf('#');
        string basePart = hashIdx >= 0 ? url[..hashIdx] : url;
        string fragPart = hashIdx >= 0 ? url[hashIdx..] : string.Empty;
        bool hasQuery = basePart.Contains('?');

        var sb = new StringBuilder(url.Length + (parameters.Count * 16));
        sb.Append(basePart);
        for (int i = 0; i < parameters.Count; i++)
        {
            sb.Append(hasQuery ? '&' : '?');
            hasQuery = true;
            sb.Append(Uri.EscapeDataString(parameters[i].Name));
            sb.Append('=');
            sb.Append(Uri.EscapeDataString(parameters[i].Value));
        }

        sb.Append(fragPart);
        return sb.ToString();
    }
}
