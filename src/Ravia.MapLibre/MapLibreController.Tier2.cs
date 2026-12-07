using Ravia.MapLibre.Native;
using Ravia.Maps;

namespace Ravia.MapLibre;

public sealed partial class MapLibreController
{
    private sealed record GeoJsonPendingPayload(
        string? GeoJsonOrUrl,
        MapGeoJsonSourceOptions? Options,
        string? Attribution,
        bool HasExplicitOptions);

    private sealed class AddImagePendingPayload : IDisposable
    {
        public OwnedRgbaBuffer Buffer { get; }
        public MapStyleImageOptions? Options { get; }

        public AddImagePendingPayload(OwnedRgbaBuffer buffer, MapStyleImageOptions? options)
        {
            Buffer = buffer;
            Options = options;
        }

        public void Dispose() => Buffer.Dispose();
    }

    private sealed class ImageSourcePendingPayload : IDisposable
    {
        public MapImageQuad Coordinates { get; }
        public OwnedRgbaBuffer? Buffer { get; }
        public string? Url { get; }

        public ImageSourcePendingPayload(MapImageQuad coordinates, OwnedRgbaBuffer? buffer, string? url)
        {
            Coordinates = coordinates;
            Buffer = buffer;
            Url = url;
        }

        public void Dispose() => Buffer?.Dispose();
    }

    private sealed record ImageQuadPendingPayload(MapImageQuad Coordinates);

    private sealed record BoolPendingPayload(bool Flag);

    private sealed record PendingCancelState(TaskCompletionSource Completion, IDisposable? DisposablePayload);

    private Dictionary<string, MapGeoJsonSourceOptions?>? _pendingGeoJsonOptions;

    /// <summary>Target camera edge insets (may lead <see cref="RenderedPadding"/> during animated transitions).</summary>
    public MapEdgeInsets Padding => _targetPadding;

    /// <summary>Rendered camera edge insets synchronized with the most recently acquired GPU frame.</summary>
    public MapEdgeInsets RenderedPadding => _renderedPadding;

    /// <summary>
    /// Sets or animates persistent camera edge insets in logical points without modifying target center,
    /// zoom, bearing, or pitch. No-ops when <paramref name="padding"/> matches the current target padding.
    /// </summary>
    public void SetPadding(MapEdgeInsets padding, int durationMs = 0)
    {
        ThrowIfDisposed();
        padding.ValidateOrThrow(nameof(padding));
        if (!padding.DiffersFrom(in _targetPadding))
        {
            return;
        }

        int clampedMs = Math.Max(0, durationMs);
        _hasActiveTransition = clampedMs > 0;
        _targetPadding = padding;
        _cameraLifecycle.NoteProgrammaticUpdate(this, in _renderedCamera, animated: clampedMs > 0);
        _engine.SetPadding(in padding, clampedMs);
    }

    /// <summary>
    /// Fits geographic <paramref name="bounds"/> while explicitly updating persistent camera
    /// <paramref name="padding"/> and optional extra <paramref name="margin"/> inside the padded view.
    /// </summary>
    public void FitBounds(
        GeoBounds bounds,
        MapEdgeInsets padding,
        double? maxZoom = null,
        double bearing = 0.0,
        double pitch = 0.0,
        int durationMs = 600,
        MapEdgeInsets? margin = null)
    {
        ThrowIfDisposed();
        padding.ValidateOrThrow(nameof(padding));
        if (margin is MapEdgeInsets m)
        {
            m.ValidateOrThrow(nameof(margin));
        }

        if (!bounds.IsValid)
        {
            return;
        }

        int clampedMs = Math.Max(0, durationMs);
        _hasActiveTransition = clampedMs > 0;
        _targetPadding = padding;
        _cameraLifecycle.NoteProgrammaticUpdate(this, in _renderedCamera, animated: clampedMs > 0);
        _engine.FitBounds(bounds, padding, maxZoom, bearing, pitch, clampedMs, margin);
    }

    /// <summary>
    /// Computes a camera that fits <paramref name="bounds"/> with explicit asymmetric camera
    /// <paramref name="padding"/> and optional <paramref name="margin"/> without moving the camera.
    /// </summary>
    public Task<MapCameraState> CameraForBoundsAsync(
        GeoBounds bounds,
        MapEdgeInsets padding,
        double? maxZoom = null,
        double? bearing = null,
        double? pitch = null,
        MapEdgeInsets? margin = null,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();
        padding.ValidateOrThrow(nameof(padding));
        if (margin is MapEdgeInsets m)
        {
            m.ValidateOrThrow(nameof(margin));
        }

        return _engine.CameraForBoundsAsync(bounds, padding, maxZoom, bearing, pitch, margin, ct);
    }

    /// <summary>
    /// Adds a new GeoJSON source with optional clustering/tiling <paramref name="options"/>,
    /// <paramref name="attribution"/>, and optional initial <paramref name="geoJson"/>.
    /// Buffers automatically until <see cref="IsStyleLoaded"/> completes.
    /// </summary>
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
        if (options is MapGeoJsonSourceOptions opts)
        {
            opts.ValidateOrThrow(nameof(options));
        }

        if (!_engine.IsStyleLoaded)
        {
            _pendingGeoJsonOptions ??= new Dictionary<string, MapGeoJsonSourceOptions?>(StringComparer.Ordinal);
            if (_pendingGeoJsonOptions.ContainsKey(sourceId))
            {
                throw new InvalidOperationException($"GeoJSON source '{sourceId}' is already queued for this style.");
            }

            _pendingGeoJsonOptions[sourceId] = options;
            return EnqueuePendingStyleOp(
                PendingStyleOpKind.AddGeoJsonSource,
                sourceId,
                ct,
                payload: new GeoJsonPendingPayload(geoJson, options, attribution, HasExplicitOptions: options.HasValue));
        }

        return _engine.AddGeoJsonSourceAsync(sourceId, geoJson, options, attribution, ct);
    }

    /// <summary>
    /// Adds (with fixed <paramref name="options"/>) or updates a named GeoJSON source when its existing
    /// options match. Throws <see cref="InvalidOperationException"/> if the source already exists with
    /// differing options. Buffers automatically until <see cref="IsStyleLoaded"/> completes.
    /// Rapid updates to the same source may complete an earlier call with <see cref="OperationCanceledException"/>.
    /// </summary>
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

        if (!_engine.IsStyleLoaded)
        {
            ValidateAndTrackPendingGeoJsonOptions(sourceId, options, hasExplicitOptions: true);
            return EnqueuePendingStyleOp(
                PendingStyleOpKind.SetGeoJsonSourceWithOptions,
                sourceId,
                ct,
                payload: new GeoJsonPendingPayload(geoJson, options, attribution, HasExplicitOptions: true));
        }

        return _engine.SetGeoJsonSourceAsync(sourceId, geoJson, options, attribution, ct);
    }

    /// <summary>
    /// Adds (if absent) and configures a GeoJSON source to load its data from <paramref name="url"/>.
    /// Buffers automatically until <see cref="IsStyleLoaded"/> completes.
    /// </summary>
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
        if (options is MapGeoJsonSourceOptions opts)
        {
            opts.ValidateOrThrow(nameof(options));
        }

        if (!_engine.IsStyleLoaded)
        {
            ValidateAndTrackPendingGeoJsonOptions(sourceId, options, hasExplicitOptions: options.HasValue);
            return EnqueuePendingStyleOp(
                PendingStyleOpKind.SetGeoJsonSourceUrl,
                sourceId,
                ct,
                payload: new GeoJsonPendingPayload(url, options, attribution, HasExplicitOptions: options.HasValue));
        }

        return _engine.SetGeoJsonSourceUrlAsync(sourceId, url, options, attribution, ct);
    }

    /// <summary>
    /// Sets whether a GeoJSON source builds tiles synchronously while rendering (useful for zero-lag
    /// cluster updates). Buffers automatically until <see cref="IsStyleLoaded"/> completes.
    /// </summary>
    public Task SetGeoJsonSourceSynchronousTilingAsync(string sourceId, bool enabled, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);

        if (!_engine.IsStyleLoaded)
        {
            return EnqueuePendingStyleOp(
                PendingStyleOpKind.SetGeoJsonSourceSynchronousTiling,
                sourceId,
                ct,
                payload: new BoolPendingPayload(enabled));
        }

        return _engine.SetGeoJsonSourceSynchronousTilingAsync(sourceId, enabled, ct);
    }

    /// <summary>
    /// Queries rendered vector features at viewport-local logical coordinates (<paramref name="screenX"/>,
    /// <paramref name="screenY"/>) matching an optional MapLibre expression <paramref name="filterJson"/>.
    /// </summary>
    public Task<IReadOnlyList<MapRenderedFeature>> QueryRenderedFeaturesAsync(
        float screenX,
        float screenY,
        IReadOnlyList<string>? layerIds,
        string? filterJson,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();
        return _engine.QueryRenderedFeaturesAsync(screenX, screenY, layerIds, filterJson, ct);
    }

    /// <summary>
    /// Queries rendered vector features intersecting a viewport-local logical box matching an optional
    /// MapLibre expression <paramref name="filterJson"/>.
    /// </summary>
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
        return _engine.QueryRenderedFeaturesInBoxAsync(minX, minY, maxX, maxY, layerIds, filterJson, ct);
    }

    /// <summary>
    /// Queries features currently loaded in <paramref name="sourceId"/> with optional
    /// <paramref name="sourceLayerIds"/> and MapLibre expression <paramref name="filterJson"/>.
    /// </summary>
    public Task<IReadOnlyList<MapSourceFeature>> QuerySourceFeaturesAsync(
        string sourceId,
        IReadOnlyList<string>? sourceLayerIds = null,
        string? filterJson = null,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        return _engine.QuerySourceFeaturesAsync(sourceId, sourceLayerIds, filterJson, ct);
    }

    /// <summary>Reads the immediate child clusters and points of <paramref name="clusterId"/> in a clustered GeoJSON source.</summary>
    public Task<IReadOnlyList<MapSourceFeature>> GetClusterChildrenAsync(
        string sourceId,
        uint clusterId,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        return _engine.GetClusterChildrenAsync(sourceId, clusterId, ct);
    }

    /// <summary>Reads up to <paramref name="limit"/> original leaf points of <paramref name="clusterId"/> starting at <paramref name="offset"/>.</summary>
    public Task<IReadOnlyList<MapSourceFeature>> GetClusterLeavesAsync(
        string sourceId,
        uint clusterId,
        uint limit = 10,
        uint offset = 0,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        return _engine.GetClusterLeavesAsync(sourceId, clusterId, limit, offset, ct);
    }

    /// <summary>Reads the zoom level at which <paramref name="clusterId"/> splits into two or more children.</summary>
    public Task<uint> GetClusterExpansionZoomAsync(
        string sourceId,
        uint clusterId,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        return _engine.GetClusterExpansionZoomAsync(sourceId, clusterId, ct);
    }

    /// <summary>
    /// Adds or replaces a custom sprite image in the active style (auto-premultiplying straight RGBA8
    /// pixels with zero LOH allocations). Buffers automatically until <see cref="IsStyleLoaded"/> completes.
    /// </summary>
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
        if (options is MapStyleImageOptions opts)
        {
            opts.ValidateOrThrow(nameof(options));
        }

        if (!_engine.IsStyleLoaded)
        {
            OwnedRgbaBuffer owned = OwnedRgbaBuffer.CreatePremultipliedCopy(in image, nameof(image));
            return EnqueuePendingStyleOp(
                PendingStyleOpKind.AddImage,
                imageId,
                ct,
                payload: new AddImagePendingPayload(owned, options));
        }

        return _engine.AddImageAsync(imageId, image, options, ct);
    }

    /// <summary>Removes a custom sprite image from the active style. Buffers until <see cref="IsStyleLoaded"/> completes.</summary>
    public Task RemoveImageAsync(string imageId, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(imageId);

        if (!_engine.IsStyleLoaded)
        {
            return EnqueuePendingStyleOp(PendingStyleOpKind.RemoveImage, imageId, ct);
        }

        return _engine.RemoveImageAsync(imageId, ct);
    }

    /// <summary>
    /// Checks whether <paramref name="imageId"/> is registered in the current style state.
    /// This is a read query and does not wait for pending style loads.
    /// </summary>
    public Task<bool> HasImageAsync(string imageId, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(imageId);
        return _engine.HasImageAsync(imageId, ct);
    }

    /// <summary>
    /// Adds a geo-referenced raster image source backed by in-memory RGBA8 pixels.
    /// Buffers automatically until <see cref="IsStyleLoaded"/> completes.
    /// </summary>
    public Task AddImageSourceAsync(
        string sourceId,
        MapImageQuad coordinates,
        MapImageData image,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        coordinates.ValidateOrThrow(nameof(coordinates));
        image.ValidateOrThrow(nameof(image));

        if (!_engine.IsStyleLoaded)
        {
            OwnedRgbaBuffer owned = OwnedRgbaBuffer.CreatePremultipliedCopy(in image, nameof(image));
            return EnqueuePendingStyleOp(
                PendingStyleOpKind.AddImageSource,
                sourceId,
                ct,
                payload: new ImageSourcePendingPayload(coordinates, owned, url: null));
        }

        return _engine.AddImageSourceAsync(sourceId, coordinates, image, ct);
    }

    /// <summary>
    /// Adds a geo-referenced raster image source loading its asset from <paramref name="url"/>.
    /// Buffers automatically until <see cref="IsStyleLoaded"/> completes.
    /// </summary>
    public Task AddImageSourceFromUrlAsync(
        string sourceId,
        MapImageQuad coordinates,
        string url,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        coordinates.ValidateOrThrow(nameof(coordinates));
        ArgumentException.ThrowIfNullOrWhiteSpace(url);

        if (!_engine.IsStyleLoaded)
        {
            return EnqueuePendingStyleOp(
                PendingStyleOpKind.AddImageSourceFromUrl,
                sourceId,
                ct,
                payload: new ImageSourcePendingPayload(coordinates, buffer: null, url));
        }

        return _engine.AddImageSourceFromUrlAsync(sourceId, coordinates, url, ct);
    }

    /// <summary>
    /// Replaces the pixel image of an existing geo-referenced image source.
    /// Buffers automatically until <see cref="IsStyleLoaded"/> completes.
    /// </summary>
    public Task UpdateImageSourceImageAsync(string sourceId, MapImageData image, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        image.ValidateOrThrow(nameof(image));

        if (!_engine.IsStyleLoaded)
        {
            OwnedRgbaBuffer owned = OwnedRgbaBuffer.CreatePremultipliedCopy(in image, nameof(image));
            return EnqueuePendingStyleOp(
                PendingStyleOpKind.UpdateImageSourceImage,
                sourceId,
                ct,
                payload: new ImageSourcePendingPayload(default, owned, url: null));
        }

        return _engine.UpdateImageSourceImageAsync(sourceId, image, ct);
    }

    /// <summary>Updates the URL of an existing geo-referenced image source. Buffers until <see cref="IsStyleLoaded"/> completes.</summary>
    public Task SetImageSourceUrlAsync(string sourceId, string url, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(url);

        if (!_engine.IsStyleLoaded)
        {
            return EnqueuePendingStyleOp(PendingStyleOpKind.SetImageSourceUrl, sourceId, ct, textArg1: url);
        }

        return _engine.SetImageSourceUrlAsync(sourceId, url, ct);
    }

    /// <summary>Updates the four geographic corners of an existing geo-referenced image source. Buffers until <see cref="IsStyleLoaded"/> completes.</summary>
    public Task SetImageSourceCoordinatesAsync(string sourceId, MapImageQuad coordinates, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        coordinates.ValidateOrThrow(nameof(coordinates));

        if (!_engine.IsStyleLoaded)
        {
            return EnqueuePendingStyleOp(
                PendingStyleOpKind.SetImageSourceCoordinates,
                sourceId,
                ct,
                payload: new ImageQuadPendingPayload(coordinates));
        }

        return _engine.SetImageSourceCoordinatesAsync(sourceId, coordinates, ct);
    }

    /// <summary>
    /// Reads the four geographic corner coordinates of a geo-referenced image source.
    /// This is a read query and does not wait for pending style loads.
    /// </summary>
    public Task<MapImageQuad> GetImageSourceCoordinatesAsync(string sourceId, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        return _engine.GetImageSourceCoordinatesAsync(sourceId, ct);
    }

    /// <summary>Replaces the runtime's HTTP header transform with declarative glob rules (empty list clears).</summary>
    public Task SetHttpHeaderRulesAsync(IReadOnlyList<MapHttpHeaderRule> rules, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        MapLibreTier2Validation.ValidateHttpHeaderRules(rules, nameof(rules));
        return _engine.SetHttpHeaderRulesAsync(rules, ct);
    }

    /// <summary>Replaces the runtime's HTTP header transform with a dynamic background-thread callback.</summary>
    public Task SetHttpHeaderTransformAsync(MapHttpHeaderTransformCallback callback, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(callback);
        return _engine.SetHttpHeaderTransformAsync(callback, ct);
    }

    /// <summary>Clears any active HTTP header rules or callback from the runtime.</summary>
    public Task ClearHttpHeaderTransformAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        return _engine.ClearHttpHeaderTransformAsync(ct);
    }

    /// <summary>Replaces the runtime's URL resource transform with declarative query-parameter rules (empty list clears).</summary>
    public Task SetUrlQueryRulesAsync(IReadOnlyList<MapUrlQueryRule> rules, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        MapLibreTier2Validation.ValidateUrlQueryRules(rules, nameof(rules));
        return _engine.SetUrlQueryRulesAsync(rules, ct);
    }

    /// <summary>Replaces the runtime's URL resource transform with a dynamic URL rewrite callback.</summary>
    public Task SetUrlTransformAsync(MapUrlTransformCallback callback, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(callback);
        return _engine.SetUrlTransformAsync(callback, ct);
    }

    /// <summary>Clears any active URL query rules or rewrite callback from the runtime.</summary>
    public Task ClearUrlTransformAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        return _engine.ClearUrlTransformAsync(ct);
    }

    private void ValidateAndTrackPendingGeoJsonOptions(string sourceId, MapGeoJsonSourceOptions? options, bool hasExplicitOptions)
    {
        _pendingGeoJsonOptions ??= new Dictionary<string, MapGeoJsonSourceOptions?>(StringComparer.Ordinal);
        if (_pendingGeoJsonOptions.TryGetValue(sourceId, out MapGeoJsonSourceOptions? existing))
        {
            if (hasExplicitOptions && !(existing ?? default).Equals(options ?? default))
            {
                throw new InvalidOperationException(
                    $"GeoJSON source '{sourceId}' is already queued with different options. Remove and re-add the source to change clustering or tiling options.");
            }
        }
        else
        {
            _pendingGeoJsonOptions[sourceId] = options;
        }
    }

    private void RemovePendingGeoJsonTracking(string sourceId) =>
        _pendingGeoJsonOptions?.Remove(sourceId);

    private void ClearPendingGeoJsonTracking() =>
        _pendingGeoJsonOptions?.Clear();

    private Task DispatchTier2PendingStyleOp(in PendingStyleCommand cmd)
    {
        switch (cmd.Kind)
        {
            case PendingStyleOpKind.AddGeoJsonSource:
                var addGj = (GeoJsonPendingPayload)cmd.Payload!;
                return _engine.AddGeoJsonSourceAsync(cmd.Id, addGj.GeoJsonOrUrl, addGj.Options, addGj.Attribution, cmd.Token);

            case PendingStyleOpKind.SetGeoJsonSourceWithOptions:
                var setGj = (GeoJsonPendingPayload)cmd.Payload!;
                return _engine.SetGeoJsonSourceAsync(cmd.Id, setGj.GeoJsonOrUrl ?? "{}", setGj.Options ?? default, setGj.Attribution, cmd.Token);

            case PendingStyleOpKind.SetGeoJsonSourceUrl:
                var urlGj = (GeoJsonPendingPayload)cmd.Payload!;
                return _engine.SetGeoJsonSourceUrlAsync(cmd.Id, urlGj.GeoJsonOrUrl ?? string.Empty, urlGj.Options, urlGj.Attribution, cmd.Token);

            case PendingStyleOpKind.SetGeoJsonSourceSynchronousTiling:
                var syncGj = (BoolPendingPayload)cmd.Payload!;
                return _engine.SetGeoJsonSourceSynchronousTilingAsync(cmd.Id, syncGj.Flag, cmd.Token);

            case PendingStyleOpKind.AddImage:
                var addImg = (AddImagePendingPayload)cmd.Payload!;
                if (_engine is NativeMapLibreEngine nativeAddImg)
                {
                    return nativeAddImg.AddImageFromOwnedBufferAsync(cmd.Id, addImg.Buffer, addImg.Options, cmd.Token);
                }

                return _engine.AddImageAsync(
                    cmd.Id,
                    new MapImageData(addImg.Buffer.Width, addImg.Buffer.Height, addImg.Buffer.CopyToManagedArrayForMock(), addImg.Buffer.Stride, IsPremultiplied: true),
                    addImg.Options,
                    cmd.Token);

            case PendingStyleOpKind.RemoveImage:
                return _engine.RemoveImageAsync(cmd.Id, cmd.Token);

            case PendingStyleOpKind.AddImageSource:
                var addSrc = (ImageSourcePendingPayload)cmd.Payload!;
                if (_engine is NativeMapLibreEngine nativeAddSrc)
                {
                    return nativeAddSrc.AddImageSourceFromOwnedBufferAsync(cmd.Id, addSrc.Coordinates, addSrc.Buffer!, cmd.Token);
                }

                return _engine.AddImageSourceAsync(
                    cmd.Id,
                    addSrc.Coordinates,
                    new MapImageData(addSrc.Buffer!.Width, addSrc.Buffer.Height, addSrc.Buffer.CopyToManagedArrayForMock(), addSrc.Buffer.Stride, IsPremultiplied: true),
                    cmd.Token);

            case PendingStyleOpKind.AddImageSourceFromUrl:
                var addUrlSrc = (ImageSourcePendingPayload)cmd.Payload!;
                return _engine.AddImageSourceFromUrlAsync(cmd.Id, addUrlSrc.Coordinates, addUrlSrc.Url ?? string.Empty, cmd.Token);

            case PendingStyleOpKind.UpdateImageSourceImage:
                var updSrc = (ImageSourcePendingPayload)cmd.Payload!;
                if (_engine is NativeMapLibreEngine nativeUpdSrc)
                {
                    return nativeUpdSrc.UpdateImageSourceFromOwnedBufferAsync(cmd.Id, updSrc.Buffer!, cmd.Token);
                }

                return _engine.UpdateImageSourceImageAsync(
                    cmd.Id,
                    new MapImageData(updSrc.Buffer!.Width, updSrc.Buffer.Height, updSrc.Buffer.CopyToManagedArrayForMock(), updSrc.Buffer.Stride, IsPremultiplied: true),
                    cmd.Token);

            case PendingStyleOpKind.SetImageSourceUrl:
                return _engine.SetImageSourceUrlAsync(cmd.Id, cmd.TextArg1 ?? string.Empty, cmd.Token);

            case PendingStyleOpKind.SetImageSourceCoordinates:
                var coordsPayload = (ImageQuadPendingPayload)cmd.Payload!;
                return _engine.SetImageSourceCoordinatesAsync(cmd.Id, coordsPayload.Coordinates, cmd.Token);

            default:
                return Task.CompletedTask;
        }
    }

    private static void DisposePendingPayload(object? payload)
    {
        if (payload is IDisposable disposable)
        {
            disposable.Dispose();
        }
    }
}
