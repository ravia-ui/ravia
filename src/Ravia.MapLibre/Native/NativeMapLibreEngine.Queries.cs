using System.Runtime.InteropServices;
using System.Text;

namespace Ravia.MapLibre.Native;

internal sealed unsafe partial class NativeMapLibreEngine
{
    private readonly Lock _deferredSessionQueryLock = new();
    private List<Action>? _deferredSessionQueries;

    /// <inheritdoc />
    public Task<IReadOnlyList<MapRenderedFeature>> QueryRenderedFeaturesAsync(
        float screenX,
        float screenY,
        IReadOnlyList<string>? layerIds = null,
        CancellationToken ct = default) =>
        QueryRenderedFeaturesCoreAsync(MlnRenderedQueryGeometry.FromPoint(screenX, screenY), layerIds, filterJson: null, ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<MapRenderedFeature>> QueryRenderedFeaturesAsync(
        float screenX,
        float screenY,
        IReadOnlyList<string>? layerIds,
        string? filterJson,
        CancellationToken ct = default) =>
        QueryRenderedFeaturesCoreAsync(MlnRenderedQueryGeometry.FromPoint(screenX, screenY), layerIds, filterJson, ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<MapRenderedFeature>> QueryRenderedFeaturesInBoxAsync(
        float minX,
        float minY,
        float maxX,
        float maxY,
        IReadOnlyList<string>? layerIds = null,
        CancellationToken ct = default) =>
        QueryRenderedFeaturesCoreAsync(MlnRenderedQueryGeometry.FromBox(minX, minY, maxX, maxY), layerIds, filterJson: null, ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<MapRenderedFeature>> QueryRenderedFeaturesInBoxAsync(
        float minX,
        float minY,
        float maxX,
        float maxY,
        IReadOnlyList<string>? layerIds,
        string? filterJson,
        CancellationToken ct = default) =>
        QueryRenderedFeaturesCoreAsync(MlnRenderedQueryGeometry.FromBox(minX, minY, maxX, maxY), layerIds, filterJson, ct);

    private Task<IReadOnlyList<MapRenderedFeature>> QueryRenderedFeaturesCoreAsync(
        MlnRenderedQueryGeometry geometry,
        IReadOnlyList<string>? layerIds,
        string? filterJson,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        if (_session == 0 || Volatile.Read(ref _isSessionAttached) == 0)
        {
            return Task.FromResult<IReadOnlyList<MapRenderedFeature>>(Array.Empty<MapRenderedFeature>());
        }

        return RunAsyncQuery<IReadOnlyList<MapRenderedFeature>>(
            "mln_render_session_query_rendered_features",
            (compPtr, diagPtr) => DispatchRenderedFeatureQuery(geometry, layerIds, filterJson, compPtr, diagPtr),
            static (in MlnCompletionResult result) => DecodeRenderedFeatures(in result),
            ct);
    }

    private MlnStatus DispatchRenderedFeatureQuery(
        MlnRenderedQueryGeometry geometry,
        IReadOnlyList<string>? layerIds,
        string? filterJson,
        MlnCompletion* compPtr,
        MlnDiagnostic* diagPtr)
    {
        bool hasLayers = layerIds is { Count: > 0 };
        bool hasFilter = !string.IsNullOrWhiteSpace(filterJson);
        if (!hasLayers && !hasFilter)
        {
            return _api.RenderSessionQueryRenderedFeatures(_session, &geometry, null, compPtr, diagPtr);
        }

        byte[]? filterBytes = hasFilter ? Encoding.UTF8.GetBytes(filterJson!) : null;
        fixed (byte* filterPtr = filterBytes)
        {
            MlnRenderedFeatureQueryOptions opts = MlnRenderedFeatureQueryOptions.Create();
            if (filterBytes is not null)
            {
                opts.Filter = MlnBufferView.FromPointer(filterPtr, filterBytes.Length);
            }

            if (!hasLayers)
            {
                return _api.RenderSessionQueryRenderedFeatures(_session, &geometry, &opts, compPtr, diagPtr);
            }

            MlnRenderedQueryGeometry* geomPtr = &geometry;
            MlnRenderedFeatureQueryOptions* optsPtr = &opts;
            return DispatchWithPinnedBufferViews(
                layerIds!,
                (viewsPtr, count) =>
                {
                    optsPtr->Fields = MlnRenderedFeatureQueryOptionFields.LayerIds;
                    optsPtr->LayerIds = viewsPtr;
                    optsPtr->LayerIdCount = (nuint)count;
                    return _api.RenderSessionQueryRenderedFeatures(_session, geomPtr, optsPtr, compPtr, diagPtr);
                });
        }
    }

    private static IReadOnlyList<MapRenderedFeature> DecodeRenderedFeatures(in MlnCompletionResult result)
    {
        if (result.Value is null || result.ValueCount == 0)
        {
            return Array.Empty<MapRenderedFeature>();
        }

        nuint stride = result.ValueSize >= (uint)sizeof(MlnRenderedFeature)
            ? result.ValueSize
            : (uint)sizeof(MlnRenderedFeature);
        int count = result.ValueCount > (nuint)int.MaxValue ? int.MaxValue : (int)result.ValueCount;
        var list = new MapRenderedFeature[count];
        for (int i = 0; i < count; i++)
        {
            MlnRenderedFeature* item = (MlnRenderedFeature*)(result.Value + ((nuint)i * stride));
            string featureJson = item->Feature.DecodeUtf8();
            string layerId = item->LayerId.DecodeUtf8();
            string sourceId = item->SourceId.DecodeUtf8();
            string sourceLayer = item->SourceLayerId.DecodeUtf8();
            string props = MapLibreJsonHelpers.ExtractFeaturePropertiesJson(featureJson);
            list[i] = new MapRenderedFeature(
                layerId,
                sourceId,
                string.IsNullOrEmpty(sourceLayer) ? null : sourceLayer,
                featureJson,
                props);
        }

        return list;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<MapSourceFeature>> QuerySourceFeaturesAsync(
        string sourceId,
        IReadOnlyList<string>? sourceLayerIds = null,
        string? filterJson = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);

        if (!IsReadyForSessionQueries())
        {
            return EnqueueDeferredSessionQuery(
                token => QuerySourceFeaturesCoreAsync(sourceId, sourceLayerIds, filterJson, token),
                ct);
        }

        return QuerySourceFeaturesCoreAsync(sourceId, sourceLayerIds, filterJson, ct);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<MapSourceFeature>> GetClusterChildrenAsync(
        string sourceId,
        uint clusterId,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);

        if (!IsReadyForSessionQueries())
        {
            return EnqueueDeferredSessionQuery(
                token => GetClusterChildrenCoreAsync(sourceId, clusterId, token),
                ct);
        }

        return GetClusterChildrenCoreAsync(sourceId, clusterId, ct);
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
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);

        if (!IsReadyForSessionQueries())
        {
            return EnqueueDeferredSessionQuery(
                token => GetClusterLeavesCoreAsync(sourceId, clusterId, limit, offset, token),
                ct);
        }

        return GetClusterLeavesCoreAsync(sourceId, clusterId, limit, offset, ct);
    }

    /// <inheritdoc />
    public Task<uint> GetClusterExpansionZoomAsync(
        string sourceId,
        uint clusterId,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);

        if (!IsReadyForSessionQueries())
        {
            return EnqueueDeferredSessionQuery(
                token => GetClusterExpansionZoomCoreAsync(sourceId, clusterId, token),
                ct);
        }

        return GetClusterExpansionZoomCoreAsync(sourceId, clusterId, ct);
    }

    private Task<IReadOnlyList<MapSourceFeature>> QuerySourceFeaturesCoreAsync(
        string sourceId,
        IReadOnlyList<string>? sourceLayerIds,
        string? filterJson,
        CancellationToken ct)
    {
        return RunAsyncQuery<IReadOnlyList<MapSourceFeature>>(
            "mln_render_session_query_source_features",
            (compPtr, diagPtr) => DispatchSourceFeatureQuery(sourceId, sourceLayerIds, filterJson, compPtr, diagPtr),
            (in MlnCompletionResult result) => DecodeSourceFeatures(sourceId, in result),
            ct);
    }

    private MlnStatus DispatchSourceFeatureQuery(
        string sourceId,
        IReadOnlyList<string>? sourceLayerIds,
        string? filterJson,
        MlnCompletion* compPtr,
        MlnDiagnostic* diagPtr)
    {
        byte[] srcBytes = Encoding.UTF8.GetBytes(sourceId);
        bool hasLayers = sourceLayerIds is { Count: > 0 };
        bool hasFilter = !string.IsNullOrWhiteSpace(filterJson);
        byte[]? filterBytes = hasFilter ? Encoding.UTF8.GetBytes(filterJson!) : null;
        fixed (byte* srcPtr = srcBytes)
        fixed (byte* filterPtr = filterBytes)
        {
            MlnBufferView srcView = MlnBufferView.FromPointer(srcPtr, srcBytes.Length);
            if (!hasLayers && !hasFilter)
            {
                return _api.RenderSessionQuerySourceFeatures(_session, srcView, null, compPtr, diagPtr);
            }

            MlnSourceFeatureQueryOptions opts = MlnSourceFeatureQueryOptions.Create();
            if (filterBytes is not null)
            {
                opts.Filter = MlnBufferView.FromPointer(filterPtr, filterBytes.Length);
            }

            if (!hasLayers)
            {
                return _api.RenderSessionQuerySourceFeatures(_session, srcView, &opts, compPtr, diagPtr);
            }

            MlnSourceFeatureQueryOptions* optsPtr = &opts;
            return DispatchWithPinnedBufferViews(
                sourceLayerIds!,
                (viewsPtr, count) =>
                {
                    optsPtr->Fields = MlnSourceFeatureQueryOptionFields.SourceLayerIds;
                    optsPtr->SourceLayerIds = viewsPtr;
                    optsPtr->SourceLayerIdCount = (nuint)count;
                    return _api.RenderSessionQuerySourceFeatures(_session, srcView, optsPtr, compPtr, diagPtr);
                });
        }
    }

    private static IReadOnlyList<MapSourceFeature> DecodeSourceFeatures(string sourceId, in MlnCompletionResult result)
    {
        if (result.Value is null || result.ValueCount == 0)
        {
            return Array.Empty<MapSourceFeature>();
        }

        nuint stride = result.ValueSize >= (uint)sizeof(MlnSourceFeature)
            ? result.ValueSize
            : (uint)sizeof(MlnSourceFeature);
        int count = result.ValueCount > (nuint)int.MaxValue ? int.MaxValue : (int)result.ValueCount;
        var list = new MapSourceFeature[count];
        for (int i = 0; i < count; i++)
        {
            MlnSourceFeature* item = (MlnSourceFeature*)(result.Value + ((nuint)i * stride));
            string featureJson = item->Feature.DecodeUtf8();
            string sourceLayer = item->SourceLayerId.DecodeUtf8();
            string props = MapLibreJsonHelpers.ExtractFeaturePropertiesJson(featureJson);
            list[i] = new MapSourceFeature(
                sourceId,
                string.IsNullOrEmpty(sourceLayer) ? null : sourceLayer,
                featureJson,
                props);
        }

        return list;
    }

    private Task<IReadOnlyList<MapSourceFeature>> GetClusterChildrenCoreAsync(string sourceId, uint clusterId, CancellationToken ct) =>
        RunAsyncQuery<IReadOnlyList<MapSourceFeature>>(
            "mln_render_session_get_cluster_children",
            (compPtr, diagPtr) =>
            {
                byte[] srcBytes = Encoding.UTF8.GetBytes(sourceId);
                fixed (byte* srcPtr = srcBytes)
                {
                    return _api.RenderSessionGetClusterChildren(
                        _session,
                        MlnBufferView.FromPointer(srcPtr, srcBytes.Length),
                        clusterId,
                        compPtr,
                        diagPtr);
                }
            },
            (in MlnCompletionResult result) => DecodeClusterFeatureCollection(sourceId, in result),
            ct);

    private Task<IReadOnlyList<MapSourceFeature>> GetClusterLeavesCoreAsync(
        string sourceId,
        uint clusterId,
        uint limit,
        uint offset,
        CancellationToken ct) =>
        RunAsyncQuery<IReadOnlyList<MapSourceFeature>>(
            "mln_render_session_get_cluster_leaves",
            (compPtr, diagPtr) =>
            {
                byte[] srcBytes = Encoding.UTF8.GetBytes(sourceId);
                fixed (byte* srcPtr = srcBytes)
                {
                    return _api.RenderSessionGetClusterLeaves(
                        _session,
                        MlnBufferView.FromPointer(srcPtr, srcBytes.Length),
                        clusterId,
                        limit,
                        offset,
                        compPtr,
                        diagPtr);
                }
            },
            (in MlnCompletionResult result) => DecodeClusterFeatureCollection(sourceId, in result),
            ct);

    private Task<uint> GetClusterExpansionZoomCoreAsync(string sourceId, uint clusterId, CancellationToken ct) =>
        RunAsyncQuery<uint>(
            "mln_render_session_get_cluster_expansion_zoom",
            (compPtr, diagPtr) =>
            {
                byte[] srcBytes = Encoding.UTF8.GetBytes(sourceId);
                fixed (byte* srcPtr = srcBytes)
                {
                    return _api.RenderSessionGetClusterExpansionZoom(
                        _session,
                        MlnBufferView.FromPointer(srcPtr, srcBytes.Length),
                        clusterId,
                        compPtr,
                        diagPtr);
                }
            },
            static (in MlnCompletionResult result) =>
            {
                if (result.Value is null || result.ValueCount == 0 || result.ValueSize < sizeof(uint))
                {
                    throw new InvalidOperationException("mln_render_session_get_cluster_expansion_zoom completed without zoom value.");
                }

                return *(uint*)result.Value;
            },
            ct);

    private static IReadOnlyList<MapSourceFeature> DecodeClusterFeatureCollection(string sourceId, in MlnCompletionResult result)
    {
        if (result.Value is null || result.ValueCount == 0 || result.ValueSize < (uint)sizeof(MlnBufferView))
        {
            return Array.Empty<MapSourceFeature>();
        }

        string fcJson = ((MlnBufferView*)result.Value)->DecodeUtf8();
        return MapLibreJsonHelpers.ParseFeatureCollectionToSourceFeatures(sourceId, fcJson);
    }

    private delegate MlnStatus PinnedBufferViewsDispatch(MlnBufferView* views, int count);

    private static MlnStatus DispatchWithPinnedBufferViews(IReadOnlyList<string> items, PinnedBufferViewsDispatch dispatch)
    {
        int n = items.Count;
        byte[][] encoded = new byte[n][];
        var handles = new GCHandle[n];
        MlnBufferView[]? heapViews = n > 16 ? new MlnBufferView[n] : null;
        MlnBufferView* stackViews = stackalloc MlnBufferView[n <= 16 ? n : 0];
        try
        {
            fixed (MlnBufferView* heapPtr = heapViews)
            {
                MlnBufferView* views = heapViews is not null ? heapPtr : stackViews;
                for (int i = 0; i < n; i++)
                {
                    encoded[i] = Encoding.UTF8.GetBytes(items[i]);
                    handles[i] = GCHandle.Alloc(encoded[i], GCHandleType.Pinned);
                    views[i] = MlnBufferView.FromPointer((byte*)handles[i].AddrOfPinnedObject(), encoded[i].Length);
                }

                return dispatch(views, n);
            }
        }
        finally
        {
            for (int i = 0; i < n; i++)
            {
                if (handles[i].IsAllocated)
                {
                    handles[i].Free();
                }
            }
        }
    }

    private bool IsReadyForSessionQueries() =>
        Volatile.Read(ref _isSessionAttached) != 0 && _session != 0;

    private void FlushDeferredSessionQueries()
    {
        if (!IsReadyForSessionQueries())
        {
            return;
        }

        Action[]? pending = null;
        lock (_deferredSessionQueryLock)
        {
            if (_deferredSessionQueries is { Count: > 0 })
            {
                pending = _deferredSessionQueries.ToArray();
                _deferredSessionQueries.Clear();
            }
        }

        if (pending is null)
        {
            return;
        }

        for (int i = 0; i < pending.Length; i++)
        {
            pending[i]();
        }
    }

    private void FailDeferredSessionQueriesOnDispose()
    {
        Action[]? pending = null;
        lock (_deferredSessionQueryLock)
        {
            if (_deferredSessionQueries is { Count: > 0 })
            {
                pending = _deferredSessionQueries.ToArray();
                _deferredSessionQueries.Clear();
            }
        }

        if (pending is null)
        {
            return;
        }

        for (int i = 0; i < pending.Length; i++)
        {
            pending[i]();
        }
    }

    private Task<T> EnqueueDeferredSessionQuery<T>(Func<CancellationToken, Task<T>> execute, CancellationToken ct)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenRegistration ctr = default;
        if (ct.CanBeCanceled)
        {
            ctr = ct.Register(static (state, token) => ((TaskCompletionSource<T>)state!).TrySetCanceled(token), tcs);
        }

        void Run()
        {
            ctr.Dispose();
            if (tcs.Task.IsCanceled)
            {
                return;
            }

            if (Volatile.Read(ref _disposed) != 0)
            {
                _ = tcs.TrySetException(new ObjectDisposedException(nameof(NativeMapLibreEngine)));
                return;
            }

            try
            {
                Task<T> inner = execute(ct);
                _ = DeferredQueryForwarder.ForwardAsync(inner, tcs);
            }
            catch (Exception ex)
            {
                _ = tcs.TrySetException(ex);
            }
        }

        lock (_deferredSessionQueryLock)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                ctr.Dispose();
                return Task.FromException<T>(new ObjectDisposedException(nameof(NativeMapLibreEngine)));
            }

            if (IsReadyForSessionQueries())
            {
                ctr.Dispose();
                return execute(ct);
            }

            _deferredSessionQueries ??= new List<Action>(4);
            _deferredSessionQueries.Add(Run);
        }

        return tcs.Task;
    }
}
