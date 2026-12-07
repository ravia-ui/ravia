using System.Text;
using Ravia.Maps;

namespace Ravia.MapLibre.Native;

internal sealed unsafe partial class NativeMapLibreEngine
{
    private readonly Dictionary<string, MapGeoJsonSourceOptions?> _geoJsonSourceOptions = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public MapEdgeInsets RenderedPadding => _renderedPadding;

    /// <inheritdoc />
    public void SetPadding(in MapEdgeInsets padding, int durationMs)
    {
        padding.ValidateOrThrow(nameof(padding));
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        int clampedMs = Math.Max(0, durationMs);
        if (Volatile.Read(ref _isMapReady) == 0)
        {
            _deferredPadding = padding;
            _deferredPaddingDurationMs = clampedMs;
            if (_deferredFitBounds is DeferredFitBounds fit && fit.Padding.HasValue)
            {
                _deferredFitBounds = fit with { Padding = padding };
            }

            return;
        }

        SendSetPadding(in padding, clampedMs);
    }

    private void SendSetPadding(in MapEdgeInsets padding, int durationMs)
    {
        MlnCameraUpdateMode mode = durationMs > 0 ? MlnCameraUpdateMode.Ease : MlnCameraUpdateMode.Jump;
        MlnCameraUpdate update = MlnCameraUpdate.Create(mode);
        update.Camera.Fields = MlnCameraOptionFields.Padding;
        update.Camera.Padding = padding.ToMlnEdgeInsets();
        if (durationMs > 0)
        {
            update.Animation.Fields = MlnAnimationOptionFields.Duration;
            update.Animation.DurationMs = durationMs;
        }

        MlnCompletion voidComp = MlnCompletion.Create(MapLibreNativeCallbacks.VoidCompletionCallbackPtr, (nint)_engineToken);
        MlnDiagnostic diag = MlnDiagnostic.Create();
        _ = _api.MapUpdateCamera(_map, &update, &voidComp, &diag);
        RequestDemand();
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
        ThrowIfDisposed();
        if (!bounds.IsValid)
        {
            throw new ArgumentOutOfRangeException(nameof(bounds), "Geographic bounds must be finite and valid.");
        }

        padding.ValidateOrThrow(nameof(padding));
        if (margin is MapEdgeInsets m)
        {
            m.ValidateOrThrow(nameof(margin));
        }

        if (!IsReadyForGeometryQueries())
        {
            return EnqueueDeferredQuery(
                token => CameraForBoundsCoreAsync(bounds, padding, margin, maxZoom, bearing, pitch, token),
                ct);
        }

        return CameraForBoundsCoreAsync(bounds, padding, margin, maxZoom, bearing, pitch, ct);
    }

    /// <inheritdoc />
    public Task AddGeoJsonSourceAsync(
        string sourceId,
        string? geoJson = null,
        MapGeoJsonSourceOptions? options = null,
        string? attribution = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        if (options is MapGeoJsonSourceOptions opts)
        {
            opts.ValidateOrThrow(nameof(options));
        }

        lock (_geoJsonLock)
        {
            if (!_addedGeoJsonSources.Add(sourceId))
            {
                throw new InvalidOperationException($"GeoJSON source '{sourceId}' already exists in this style.");
            }

            _geoJsonSourceOptions[sourceId] = options;
        }

        Task addTask = AddGeoJsonSourceCoreAsync(sourceId, options, attribution, ct);
        if (addTask.IsFaulted || addTask.IsCanceled)
        {
            RollbackAddedGeoJsonSource(sourceId);
            return addTask;
        }

        if (geoJson is null)
        {
            return GeoJsonTier2Awaiter.CompleteAddOnlyAsync(this, sourceId, addTask);
        }

        // Dispatch SetData synchronously onto MapLibre's FIFO queue immediately after Add so a
        // concurrent SetGeoJsonSourceAsync can never interleave ahead of initial data.
        Task dataTask = SetGeoJsonSourceDataCoreAsync(sourceId, geoJson, ct);
        return GeoJsonTier2Awaiter.CompleteAddAndFollowupAsync(this, sourceId, addTask, dataTask, allowAlreadyExistsFallback: false);
    }

    /// <inheritdoc />
    public Task SetGeoJsonSourceAsync(string sourceId, string geoJson, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        ArgumentNullException.ThrowIfNull(geoJson);

        bool isNew;
        lock (_geoJsonLock)
        {
            isNew = _addedGeoJsonSources.Add(sourceId);
            if (isNew)
            {
                _geoJsonSourceOptions[sourceId] = null;
            }
        }

        if (!isNew)
        {
            return GeoJsonTier2Awaiter.CompleteDataOnlyAsync(this, SetGeoJsonSourceDataCoreAsync(sourceId, geoJson, ct));
        }

        Task addTask = AddGeoJsonSourceCoreAsync(sourceId, options: null, attribution: null, ct);
        if (addTask.IsFaulted && IsAlreadyExistsFault(addTask))
        {
            _ = addTask.Exception;
            return GeoJsonTier2Awaiter.CompleteDataOnlyAsync(this, SetGeoJsonSourceDataCoreAsync(sourceId, geoJson, ct));
        }

        if (addTask.IsFaulted || addTask.IsCanceled)
        {
            RollbackAddedGeoJsonSource(sourceId);
            return addTask;
        }

        Task dataTask = SetGeoJsonSourceDataCoreAsync(sourceId, geoJson, ct);
        return GeoJsonTier2Awaiter.CompleteAddAndFollowupAsync(this, sourceId, addTask, dataTask, allowAlreadyExistsFallback: true);
    }

    /// <inheritdoc />
    public Task SetGeoJsonSourceAsync(
        string sourceId,
        string geoJson,
        MapGeoJsonSourceOptions options,
        string? attribution = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        ArgumentNullException.ThrowIfNull(geoJson);
        options.ValidateOrThrow(nameof(options));

        bool isNew;
        lock (_geoJsonLock)
        {
            if (_addedGeoJsonSources.Contains(sourceId))
            {
                if (!_geoJsonSourceOptions.TryGetValue(sourceId, out MapGeoJsonSourceOptions? existing) ||
                    !(existing ?? default).Equals(options))
                {
                    throw new InvalidOperationException(
                        $"GeoJSON source '{sourceId}' already exists with different options. Remove and re-add the source to change clustering or tiling options.");
                }

                isNew = false;
            }
            else
            {
                _addedGeoJsonSources.Add(sourceId);
                _geoJsonSourceOptions[sourceId] = options;
                isNew = true;
            }
        }

        if (!isNew)
        {
            return GeoJsonTier2Awaiter.CompleteDataOnlyAsync(this, SetGeoJsonSourceDataCoreAsync(sourceId, geoJson, ct));
        }

        Task addTask = AddGeoJsonSourceCoreAsync(sourceId, options, attribution, ct);
        if (addTask.IsFaulted || addTask.IsCanceled)
        {
            RollbackAddedGeoJsonSource(sourceId);
            return addTask;
        }

        Task dataTask = SetGeoJsonSourceDataCoreAsync(sourceId, geoJson, ct);
        return GeoJsonTier2Awaiter.CompleteAddAndFollowupAsync(this, sourceId, addTask, dataTask, allowAlreadyExistsFallback: false);
    }

    /// <inheritdoc />
    public Task SetGeoJsonSourceUrlAsync(
        string sourceId,
        string url,
        MapGeoJsonSourceOptions? options = null,
        string? attribution = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        if (options is MapGeoJsonSourceOptions opts)
        {
            opts.ValidateOrThrow(nameof(options));
        }

        bool isNew;
        lock (_geoJsonLock)
        {
            if (_addedGeoJsonSources.Contains(sourceId))
            {
                if (options.HasValue &&
                    (!_geoJsonSourceOptions.TryGetValue(sourceId, out MapGeoJsonSourceOptions? existing) ||
                     !(existing ?? default).Equals(options.Value)))
                {
                    throw new InvalidOperationException(
                        $"GeoJSON source '{sourceId}' already exists with different options. Remove and re-add the source to change clustering or tiling options.");
                }

                isNew = false;
            }
            else
            {
                _addedGeoJsonSources.Add(sourceId);
                _geoJsonSourceOptions[sourceId] = options;
                isNew = true;
            }
        }

        if (!isNew)
        {
            return GeoJsonTier2Awaiter.CompleteDataOnlyAsync(this, SetGeoJsonSourceUrlCoreAsync(sourceId, url, ct));
        }

        Task addTask = AddGeoJsonSourceCoreAsync(sourceId, options, attribution, ct);
        if (!options.HasValue && addTask.IsFaulted && IsAlreadyExistsFault(addTask))
        {
            _ = addTask.Exception;
            return GeoJsonTier2Awaiter.CompleteDataOnlyAsync(this, SetGeoJsonSourceUrlCoreAsync(sourceId, url, ct));
        }

        if (addTask.IsFaulted || addTask.IsCanceled)
        {
            RollbackAddedGeoJsonSource(sourceId);
            return addTask;
        }

        Task urlTask = SetGeoJsonSourceUrlCoreAsync(sourceId, url, ct);
        return GeoJsonTier2Awaiter.CompleteAddAndFollowupAsync(this, sourceId, addTask, urlTask, allowAlreadyExistsFallback: !options.HasValue);
    }

    private static bool IsAlreadyExistsFault(Task task) =>
        task.Exception?.InnerException is InvalidOperationException ioe &&
        ioe.Message.Contains("AlreadyExists", StringComparison.Ordinal);

    /// <inheritdoc />
    public Task SetGeoJsonSourceSynchronousTilingAsync(string sourceId, bool enabled, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);

        Task task = RunAsyncCommand(
            "mln_map_set_geo_json_source_synchronous_tiling",
            (compPtr, diagPtr) =>
            {
                byte[] idBytes = Encoding.UTF8.GetBytes(sourceId);
                fixed (byte* idPtr = idBytes)
                {
                    return _api.MapSetGeoJsonSourceSynchronousTiling(
                        _map,
                        MlnBufferView.FromPointer(idPtr, idBytes.Length),
                        enabled ? (byte)1 : (byte)0,
                        compPtr,
                        diagPtr);
                }
            },
            ct);
        RequestDemand();
        return task;
    }

    internal Task AddGeoJsonSourceCoreAsync(
        string sourceId,
        MapGeoJsonSourceOptions? options,
        string? attribution,
        CancellationToken ct) =>
        RunAsyncCommand(
            "mln_map_add_geo_json_source",
            (compPtr, diagPtr) =>
            {
                byte[] idBytes = Encoding.UTF8.GetBytes(sourceId);
                byte[]? attrBytes = string.IsNullOrEmpty(attribution) ? null : Encoding.UTF8.GetBytes(attribution);
                byte[]? clusterPropsBytes = options is { ClusterPropertiesJson: string cp } && !string.IsNullOrWhiteSpace(cp)
                    ? Encoding.UTF8.GetBytes(cp)
                    : null;

                fixed (byte* idPtr = idBytes)
                fixed (byte* attrPtr = attrBytes)
                fixed (byte* cpPtr = clusterPropsBytes)
                {
                    MlnGeoJsonSourceOptions nativeOpts = BuildNativeGeoJsonOptions(options, cpPtr, clusterPropsBytes?.Length ?? 0);
                    MlnBufferView attrView = attrBytes is null
                        ? default
                        : MlnBufferView.FromPointer(attrPtr, attrBytes.Length);
                    return _api.MapAddGeoJsonSource(
                        _map,
                        MlnBufferView.FromPointer(idPtr, idBytes.Length),
                        &nativeOpts,
                        attrView,
                        compPtr,
                        diagPtr);
                }
            },
            ct);

    private static MlnGeoJsonSourceOptions BuildNativeGeoJsonOptions(
        MapGeoJsonSourceOptions? options,
        byte* clusterPropsPtr,
        int clusterPropsLength)
    {
        MlnGeoJsonSourceOptions native = MlnGeoJsonSourceOptions.Create();
        if (options is not MapGeoJsonSourceOptions opts)
        {
            return native;
        }

        MlnGeoJsonSourceOptionFields fields = MlnGeoJsonSourceOptionFields.None;
        if (opts.MinZoom is double minZ)
        {
            fields |= MlnGeoJsonSourceOptionFields.MinZoom;
            native.MinZoom = minZ;
        }

        if (opts.MaxZoom is double maxZ)
        {
            fields |= MlnGeoJsonSourceOptionFields.MaxZoom;
            native.MaxZoom = maxZ;
        }

        if (opts.Tolerance is double tol)
        {
            fields |= MlnGeoJsonSourceOptionFields.Tolerance;
            native.Tolerance = tol;
        }

        if (opts.ClusterMaxZoom is double cMaxZ)
        {
            fields |= MlnGeoJsonSourceOptionFields.ClusterMaxZoom;
            native.ClusterMaxZoom = cMaxZ;
        }

        if (clusterPropsPtr is not null && clusterPropsLength > 0)
        {
            native.ClusterProperties = MlnBufferView.FromPointer(clusterPropsPtr, clusterPropsLength);
        }

        if (opts.Buffer is uint buf)
        {
            fields |= MlnGeoJsonSourceOptionFields.Buffer;
            native.Buffer = buf;
        }

        if (opts.ClusterRadius is uint cRad)
        {
            fields |= MlnGeoJsonSourceOptionFields.ClusterRadius;
            native.ClusterRadius = cRad;
        }

        if (opts.ClusterMinPoints is ulong cMin)
        {
            fields |= MlnGeoJsonSourceOptionFields.ClusterMinPoints;
            native.ClusterMinPoints = cMin;
        }

        if (opts.LineMetrics is bool lm)
        {
            fields |= MlnGeoJsonSourceOptionFields.LineMetrics;
            native.LineMetrics = lm ? (byte)1 : (byte)0;
        }

        if (opts.Cluster is bool cl)
        {
            fields |= MlnGeoJsonSourceOptionFields.Cluster;
            native.Cluster = cl ? (byte)1 : (byte)0;
        }

        native.Fields = (uint)fields;
        return native;
    }

    private Task SetGeoJsonSourceUrlCoreAsync(string sourceId, string url, CancellationToken ct) =>
        RunAsyncCommand(
            "mln_map_set_geo_json_source_url",
            (compPtr, diagPtr) =>
            {
                byte[] idBytes = Encoding.UTF8.GetBytes(sourceId);
                byte[] urlBytes = Encoding.UTF8.GetBytes(url);
                fixed (byte* idPtr = idBytes)
                fixed (byte* urlPtr = urlBytes)
                {
                    return _api.MapSetGeoJsonSourceUrl(
                        _map,
                        MlnBufferView.FromPointer(idPtr, idBytes.Length),
                        MlnBufferView.FromPointer(urlPtr, urlBytes.Length),
                        compPtr,
                        diagPtr);
                }
            },
            ct);
}

internal static class GeoJsonTier2Awaiter
{
    public static async Task CompleteAddOnlyAsync(NativeMapLibreEngine engine, string sourceId, Task addTask)
    {
        try
        {
            await addTask.ConfigureAwait(false);
        }
        catch
        {
            engine.RollbackAddedGeoJsonSource(sourceId);
            throw;
        }

        engine.RequestDemand();
    }

    public static async Task CompleteAddAndFollowupAsync(
        NativeMapLibreEngine engine,
        string sourceId,
        Task addTask,
        Task followupTask,
        bool allowAlreadyExistsFallback)
    {
        try
        {
            await addTask.ConfigureAwait(false);
        }
        catch (InvalidOperationException ex) when (
            allowAlreadyExistsFallback &&
            ex.Message.Contains("AlreadyExists", StringComparison.Ordinal))
        {
            // Style-defined GeoJSON source already exists; proceed with queued data/URL update.
        }
        catch
        {
            engine.RollbackAddedGeoJsonSource(sourceId);
            _ = followupTask.ContinueWith(static t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            throw;
        }

        await followupTask.ConfigureAwait(false);
        engine.RequestDemand();
    }

    public static async Task CompleteDataOnlyAsync(NativeMapLibreEngine engine, Task dataTask)
    {
        await dataTask.ConfigureAwait(false);
        engine.RequestDemand();
    }
}
