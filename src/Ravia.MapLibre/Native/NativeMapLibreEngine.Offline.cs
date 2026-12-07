using System.Text;
using Ravia.Maps;

namespace Ravia.MapLibre.Native;

internal sealed unsafe partial class NativeMapLibreEngine
{
    private readonly Lock _offlineEventLock = new();
    private Queue<MapOfflineRegionStatusEvent>? _offlineStatusQueue;
    private Queue<MapOfflineRegionErrorEvent>? _offlineErrorQueue;
    private int _hasPendingOfflineEvents;
    private Action<MapOfflineRegionStatusEvent>? _onOfflineStatusChanged;
    private Action<MapOfflineRegionErrorEvent>? _onOfflineError;

    /// <inheritdoc />
    public void AttachOfflineEventHandlers(
        Action<MapOfflineRegionStatusEvent>? onStatusChanged,
        Action<MapOfflineRegionErrorEvent>? onError)
    {
        Volatile.Write(ref _onOfflineStatusChanged, onStatusChanged);
        Volatile.Write(ref _onOfflineError, onError);
    }

    /// <inheritdoc />
    public MapNetworkStatus GetNetworkStatus()
    {
        ThrowIfDisposed();
        MlnNetworkStatus status = MlnNetworkStatus.Online;
        MlnDiagnostic diag = MlnDiagnostic.Create();
        MlnStatus res = _api.NetworkGetStatus(&status, &diag);
        if (res != MlnStatus.Ok)
        {
            throw new InvalidOperationException($"mln_network_get_status failed ({res}): {diag.GetMessage()}");
        }

        return status == MlnNetworkStatus.Offline ? MapNetworkStatus.Offline : MapNetworkStatus.Online;
    }

    /// <inheritdoc />
    public void SetNetworkStatus(MapNetworkStatus status)
    {
        ThrowIfDisposed();
        MlnDiagnostic diag = MlnDiagnostic.Create();
        MlnStatus res = _api.NetworkSetStatus(
            status == MapNetworkStatus.Offline ? MlnNetworkStatus.Offline : MlnNetworkStatus.Online,
            &diag);
        if (res != MlnStatus.Ok)
        {
            throw new InvalidOperationException($"mln_network_set_status failed ({res}): {diag.GetMessage()}");
        }
    }

    /// <inheritdoc />
    public Task RunCacheDatabaseOperationAsync(MapCacheDatabaseOperation operation, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        MlnCacheDatabaseOperation nativeOp = operation switch
        {
            MapCacheDatabaseOperation.Clear => MlnCacheDatabaseOperation.Clear,
            MapCacheDatabaseOperation.Invalidate => MlnCacheDatabaseOperation.Invalidate,
            MapCacheDatabaseOperation.Pack => MlnCacheDatabaseOperation.Pack,
            MapCacheDatabaseOperation.Reset => MlnCacheDatabaseOperation.Reset,
            _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "Invalid cache database operation."),
        };

        return RunRuntimeAsyncCommand(
            "mln_runtime_run_cache_database_operation",
            (rt, compPtr, diagPtr) => _api.RuntimeRunCacheDatabaseOperation(rt, nativeOp, compPtr, diagPtr),
            ct);
    }

    /// <inheritdoc />
    public Task SetMaximumAmbientCacheSizeAsync(ulong maxBytes, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        return RunRuntimeAsyncCommand(
            "mln_runtime_set_maximum_ambient_cache_size",
            (rt, compPtr, diagPtr) => _api.RuntimeSetMaximumAmbientCacheSize(rt, maxBytes, compPtr, diagPtr),
            ct);
    }

    /// <inheritdoc />
    public Task<MapOfflineRegionInfo> CreateOfflineRegionAsync(
        MapOfflineRegionDefinition definition,
        ReadOnlyMemory<byte> metadata = default,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        definition.ValidateOrThrow(nameof(definition));

        byte[] styleBytes = Encoding.UTF8.GetBytes(definition.StyleUrl);
        byte[]? geometryBytes = definition.Kind == MapOfflineRegionDefinitionKind.Geometry
            ? Encoding.UTF8.GetBytes(definition.GeometryJson!)
            : null;
        byte[]? metadataCopy = metadata.IsEmpty ? null : metadata.ToArray();

        return RunRuntimeAsyncQuery(
            "mln_runtime_create_offline_region",
            (rt, compPtr, diagPtr) =>
            {
                fixed (byte* stylePtr = styleBytes)
                fixed (byte* geoPtr = geometryBytes)
                fixed (byte* metaPtr = metadataCopy)
                {
                    MlnOfflineRegionDefinition nativeDef = BuildNativeOfflineDefinition(
                        in definition,
                        stylePtr,
                        styleBytes.Length,
                        geoPtr,
                        geometryBytes?.Length ?? 0);
                    nuint metaLen = metadataCopy is not null ? (nuint)metadataCopy.Length : 0;
                    return _api.RuntimeCreateOfflineRegion(rt, &nativeDef, metaPtr, metaLen, compPtr, diagPtr);
                }
            },
            DecodeSingleOfflineRegionInfo,
            ct);
    }

    /// <inheritdoc />
    public Task<MapOfflineRegionInfo?> GetOfflineRegionAsync(long regionId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        return RunRuntimeAsyncQuery<MapOfflineRegionInfo?>(
            "mln_runtime_get_offline_region",
            (rt, compPtr, diagPtr) => _api.RuntimeGetOfflineRegion(rt, regionId, compPtr, diagPtr),
            DecodeNullableOfflineRegionInfo,
            ct,
            returnDefaultOnNotFound: true);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<MapOfflineRegionInfo>> ListOfflineRegionsAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        return RunRuntimeAsyncQuery(
            "mln_runtime_list_offline_regions",
            (rt, compPtr, diagPtr) => _api.RuntimeListOfflineRegions(rt, compPtr, diagPtr),
            DecodeOfflineRegionList,
            ct);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<MapOfflineRegionInfo>> MergeOfflineRegionsAsync(string sideDatabasePath, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(sideDatabasePath);
        byte[] pathBytes = Encoding.UTF8.GetBytes(sideDatabasePath);
        return RunRuntimeAsyncQuery(
            "mln_runtime_merge_offline_regions",
            (rt, compPtr, diagPtr) =>
            {
                fixed (byte* pathPtr = pathBytes)
                {
                    return _api.RuntimeMergeOfflineRegions(
                        rt,
                        MlnBufferView.FromPointer(pathPtr, pathBytes.Length),
                        compPtr,
                        diagPtr);
                }
            },
            DecodeOfflineRegionList,
            ct);
    }

    /// <inheritdoc />
    public Task<MapOfflineRegionInfo> UpdateOfflineRegionMetadataAsync(
        long regionId,
        ReadOnlyMemory<byte> metadata,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        byte[]? metadataCopy = metadata.IsEmpty ? null : metadata.ToArray();
        return RunRuntimeAsyncQuery(
            "mln_runtime_update_offline_region_metadata",
            (rt, compPtr, diagPtr) =>
            {
                fixed (byte* metaPtr = metadataCopy)
                {
                    nuint metaLen = metadataCopy is not null ? (nuint)metadataCopy.Length : 0;
                    return _api.RuntimeUpdateOfflineRegionMetadata(rt, regionId, metaPtr, metaLen, compPtr, diagPtr);
                }
            },
            DecodeSingleOfflineRegionInfo,
            ct);
    }

    /// <inheritdoc />
    public Task<MapOfflineRegionStatus> GetOfflineRegionStatusAsync(long regionId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        return RunRuntimeAsyncQuery(
            "mln_runtime_get_offline_region_status",
            (rt, compPtr, diagPtr) => _api.RuntimeGetOfflineRegionStatus(rt, regionId, compPtr, diagPtr),
            DecodeOfflineRegionStatus,
            ct);
    }

    /// <inheritdoc />
    public Task<MapOfflineRegionExpiry> GetOfflineRegionExpiryAsync(long regionId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        return RunRuntimeAsyncQuery(
            "mln_runtime_get_offline_region_expiry",
            (rt, compPtr, diagPtr) => _api.RuntimeGetOfflineRegionExpiry(rt, regionId, compPtr, diagPtr),
            DecodeOfflineRegionExpiry,
            ct);
    }

    /// <inheritdoc />
    public Task SetOfflineRegionObservedAsync(long regionId, bool observed, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        MlnRuntimeEventFlags flags = observed ? MlnRuntimeEventFlags.AllRuntimeEvents : MlnRuntimeEventFlags.None;
        return RunRuntimeAsyncCommand(
            "mln_runtime_set_offline_region_observed",
            (rt, compPtr, diagPtr) => _api.RuntimeSetOfflineRegionObserved(rt, regionId, flags, compPtr, diagPtr),
            ct);
    }

    /// <inheritdoc />
    public Task SetOfflineRegionDownloadStateAsync(
        long regionId,
        MapOfflineRegionDownloadState state,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        MlnOfflineRegionDownloadState nativeState = state == MapOfflineRegionDownloadState.Active
            ? MlnOfflineRegionDownloadState.Active
            : MlnOfflineRegionDownloadState.Inactive;
        return RunRuntimeAsyncCommand(
            "mln_runtime_set_offline_region_download_state",
            (rt, compPtr, diagPtr) => _api.RuntimeSetOfflineRegionDownloadState(rt, regionId, nativeState, compPtr, diagPtr),
            ct);
    }

    /// <inheritdoc />
    public Task InvalidateOfflineRegionAsync(long regionId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        return RunRuntimeAsyncCommand(
            "mln_runtime_invalidate_offline_region",
            (rt, compPtr, diagPtr) => _api.RuntimeInvalidateOfflineRegion(rt, regionId, compPtr, diagPtr),
            ct);
    }

    /// <inheritdoc />
    public Task DeleteOfflineRegionAsync(long regionId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        return RunRuntimeAsyncCommand(
            "mln_runtime_delete_offline_region",
            (rt, compPtr, diagPtr) => _api.RuntimeDeleteOfflineRegion(rt, regionId, compPtr, diagPtr),
            ct);
    }

    private void EnqueueOfflineStatusEvent(in MapOfflineRegionStatusEvent ev)
    {
        lock (_offlineEventLock)
        {
            _offlineStatusQueue ??= new Queue<MapOfflineRegionStatusEvent>(4);
            _offlineStatusQueue.Enqueue(ev);
        }

        Volatile.Write(ref _hasPendingOfflineEvents, 1);
        // Wake UI thread to drain event without calling RequestDemand() (0.0% idle CPU / 0 GPU frames).
        Volatile.Read(ref _host)?.RequestWake();
    }

    private void EnqueueOfflineErrorEvent(in MapOfflineRegionErrorEvent ev)
    {
        lock (_offlineEventLock)
        {
            _offlineErrorQueue ??= new Queue<MapOfflineRegionErrorEvent>(4);
            _offlineErrorQueue.Enqueue(ev);
        }

        Volatile.Write(ref _hasPendingOfflineEvents, 1);
        Volatile.Read(ref _host)?.RequestWake();
    }

    private void DrainOfflineEventsOnUiThread()
    {
        if (Interlocked.Exchange(ref _hasPendingOfflineEvents, 0) == 0)
        {
            return;
        }

        Action<MapOfflineRegionStatusEvent>? statusSink = Volatile.Read(ref _onOfflineStatusChanged);
        Action<MapOfflineRegionErrorEvent>? errorSink = Volatile.Read(ref _onOfflineError);

        while (true)
        {
            MapOfflineRegionStatusEvent ev;
            lock (_offlineEventLock)
            {
                if (_offlineStatusQueue is null || _offlineStatusQueue.Count == 0)
                {
                    break;
                }

                ev = _offlineStatusQueue.Dequeue();
            }

            statusSink?.Invoke(ev);
        }

        while (true)
        {
            MapOfflineRegionErrorEvent ev;
            lock (_offlineEventLock)
            {
                if (_offlineErrorQueue is null || _offlineErrorQueue.Count == 0)
                {
                    break;
                }

                ev = _offlineErrorQueue.Dequeue();
            }

            errorSink?.Invoke(ev);
        }
    }

    private delegate MlnStatus RuntimeAsyncDispatch(ulong runtime, MlnCompletion* completion, MlnDiagnostic* diagnostic);

    private Task RunRuntimeAsyncCommand(string opName, RuntimeAsyncDispatch dispatch, CancellationToken ct) =>
        RunAsyncCommand(
            opName,
            (compPtr, diagPtr) =>
            {
                lock (_runtimeLock)
                {
                    if (_runtime == 0 || Volatile.Read(ref _disposed) != 0)
                    {
                        return MlnStatus.InvalidState;
                    }

                    return dispatch(_runtime, compPtr, diagPtr);
                }
            },
            ct);

    private Task<T> RunRuntimeAsyncQuery<T>(
        string opName,
        RuntimeAsyncDispatch dispatch,
        NativeAsyncResultDecoder<T> decode,
        CancellationToken ct,
        bool returnDefaultOnNotFound = false) =>
        RunAsyncQuery(
            opName,
            (compPtr, diagPtr) =>
            {
                lock (_runtimeLock)
                {
                    if (_runtime == 0 || Volatile.Read(ref _disposed) != 0)
                    {
                        return MlnStatus.InvalidState;
                    }

                    return dispatch(_runtime, compPtr, diagPtr);
                }
            },
            decode,
            ct,
            returnDefaultOnNotFound);

    private static MlnOfflineRegionDefinition BuildNativeOfflineDefinition(
        in MapOfflineRegionDefinition definition,
        byte* stylePtr,
        int styleLen,
        byte* geoPtr,
        int geoLen)
    {
        MlnBufferView styleView = MlnBufferView.FromPointer(stylePtr, styleLen);
        if (definition.Kind == MapOfflineRegionDefinitionKind.TilePyramid)
        {
            var tp = new MlnOfflineTilePyramidRegionDefinition
            {
                StyleUrl = styleView,
                Bounds = new MlnLatLngBounds
                {
                    Southwest = new MlnLatLng { Latitude = definition.Bounds.MinLatitude, Longitude = definition.Bounds.MinLongitude },
                    Northeast = new MlnLatLng { Latitude = definition.Bounds.MaxLatitude, Longitude = definition.Bounds.MaxLongitude },
                },
                MinZoom = definition.MinZoom,
                MaxZoom = definition.MaxZoom,
                PixelRatio = definition.PixelRatio,
                IncludeIdeographs = definition.IncludeIdeographs ? (byte)1 : (byte)0,
            };
            return MlnOfflineRegionDefinition.CreateTilePyramid(in tp);
        }

        var geo = new MlnOfflineGeometryRegionDefinition
        {
            StyleUrl = styleView,
            Geometry = MlnBufferView.FromPointer(geoPtr, geoLen),
            MinZoom = definition.MinZoom,
            MaxZoom = definition.MaxZoom,
            PixelRatio = definition.PixelRatio,
            IncludeIdeographs = definition.IncludeIdeographs ? (byte)1 : (byte)0,
        };
        return MlnOfflineRegionDefinition.CreateGeometry(in geo);
    }

    private static MapOfflineRegionInfo DecodeSingleOfflineRegionInfo(in MlnCompletionResult result)
    {
        if (result.Value is null || result.ValueCount == 0 || result.ValueSize < (uint)sizeof(MlnOfflineRegionInfo))
        {
            throw new InvalidOperationException(
                $"Native offline region payload size ({result.ValueSize} B, count {result.ValueCount}) is smaller than expected MlnOfflineRegionInfo ({sizeof(MlnOfflineRegionInfo)} B).");
        }

        return DecodeOfflineRegionInfo((MlnOfflineRegionInfo*)result.Value);
    }

    private static MapOfflineRegionInfo? DecodeNullableOfflineRegionInfo(in MlnCompletionResult result)
    {
        if (result.Value is null || result.ValueCount == 0)
        {
            return null;
        }

        if (result.ValueSize < (uint)sizeof(MlnOfflineRegionInfo))
        {
            throw new InvalidOperationException(
                $"Native offline region payload size ({result.ValueSize} B) is smaller than expected MlnOfflineRegionInfo ({sizeof(MlnOfflineRegionInfo)} B).");
        }

        return DecodeOfflineRegionInfo((MlnOfflineRegionInfo*)result.Value);
    }

    private static IReadOnlyList<MapOfflineRegionInfo> DecodeOfflineRegionList(in MlnCompletionResult result)
    {
        if (result.Value is null || result.ValueCount == 0)
        {
            return Array.Empty<MapOfflineRegionInfo>();
        }

        if (result.ValueSize < (uint)sizeof(MlnOfflineRegionInfo))
        {
            throw new InvalidOperationException(
                $"Native offline region list payload size ({result.ValueSize} B) is smaller than expected MlnOfflineRegionInfo ({sizeof(MlnOfflineRegionInfo)} B).");
        }

        int count = result.ValueCount > (nuint)int.MaxValue ? int.MaxValue : (int)result.ValueCount;
        nuint stride = result.ValueSize;
        var list = new MapOfflineRegionInfo[count];
        for (int i = 0; i < count; i++)
        {
            MlnOfflineRegionInfo* item = (MlnOfflineRegionInfo*)(result.Value + ((nuint)i * stride));
            list[i] = DecodeOfflineRegionInfo(item);
        }

        return list;
    }

    private static MapOfflineRegionInfo DecodeOfflineRegionInfo(MlnOfflineRegionInfo* item)
    {
        if (item->Definition.Size != 0 && item->Definition.Size < (uint)sizeof(MlnOfflineRegionDefinition))
        {
            throw new InvalidOperationException(
                $"Native offline region definition size ({item->Definition.Size} B) is smaller than expected ({sizeof(MlnOfflineRegionDefinition)} B).");
        }

        MapOfflineRegionDefinition def;
        if (item->Definition.Type == MlnOfflineRegionDefinitionType.Geometry)
        {
            MlnOfflineGeometryRegionDefinition g = item->Definition.Data.Geometry;
            def = MapOfflineRegionDefinition.FromNativeUnchecked(
                MapOfflineRegionDefinitionKind.Geometry,
                g.StyleUrl.DecodeUtf8(),
                default,
                g.Geometry.DecodeUtf8(),
                g.MinZoom,
                g.MaxZoom,
                g.PixelRatio,
                g.IncludeIdeographs != 0);
        }
        else
        {
            MlnOfflineTilePyramidRegionDefinition tp = item->Definition.Data.TilePyramid;
            var bounds = new GeoBounds(
                tp.Bounds.Southwest.Latitude,
                tp.Bounds.Southwest.Longitude,
                tp.Bounds.Northeast.Latitude,
                tp.Bounds.Northeast.Longitude);
            def = MapOfflineRegionDefinition.FromNativeUnchecked(
                MapOfflineRegionDefinitionKind.TilePyramid,
                tp.StyleUrl.DecodeUtf8(),
                bounds,
                geometryJson: null,
                tp.MinZoom,
                tp.MaxZoom,
                tp.PixelRatio,
                tp.IncludeIdeographs != 0);
        }

        byte[] metadata = Array.Empty<byte>();
        if (item->Metadata is not null && item->MetadataSize > 0)
        {
            int metaLen = checked((int)item->MetadataSize);
            metadata = new byte[metaLen];
            new ReadOnlySpan<byte>(item->Metadata, metaLen).CopyTo(metadata);
        }

        return new MapOfflineRegionInfo(item->Id, def, metadata);
    }

    private static MapOfflineRegionStatus DecodeOfflineRegionStatus(in MlnCompletionResult result)
    {
        if (result.Value is null || result.ValueCount == 0 || result.ValueSize < (uint)sizeof(MlnOfflineRegionStatus))
        {
            throw new InvalidOperationException(
                $"Native offline region status payload size ({result.ValueSize} B) is smaller than expected ({sizeof(MlnOfflineRegionStatus)} B).");
        }

        return ConvertOfflineStatus(*(MlnOfflineRegionStatus*)result.Value);
    }

    private static MapOfflineRegionStatus ConvertOfflineStatus(in MlnOfflineRegionStatus s) =>
        new(
            s.DownloadState == MlnOfflineRegionDownloadState.Active
                ? MapOfflineRegionDownloadState.Active
                : MapOfflineRegionDownloadState.Inactive,
            s.CompletedResourceCount,
            s.CompletedResourceSize,
            s.CompletedTileCount,
            s.RequiredTileCount,
            s.CompletedTileSize,
            s.RequiredResourceCount,
            s.RequiredResourceCountIsPrecise != 0,
            s.Complete != 0);

    private static MapOfflineRegionExpiry DecodeOfflineRegionExpiry(in MlnCompletionResult result)
    {
        if (result.Value is null || result.ValueCount == 0 || result.ValueSize < (uint)sizeof(MlnOfflineRegionExpiry))
        {
            throw new InvalidOperationException(
                $"Native offline region expiry payload size ({result.ValueSize} B) is smaller than expected ({sizeof(MlnOfflineRegionExpiry)} B).");
        }

        MlnOfflineRegionExpiry* e = (MlnOfflineRegionExpiry*)result.Value;
        DateTimeOffset? staleAfter = (e->Fields & MlnOfflineRegionExpiryFields.StaleAfter) != 0
            ? DateTimeOffset.FromUnixTimeMilliseconds(e->StaleAfterUnixMs)
            : null;
        DateTimeOffset? usableUntil = (e->Fields & MlnOfflineRegionExpiryFields.UsableOfflineUntil) != 0
            ? DateTimeOffset.FromUnixTimeMilliseconds(e->UsableOfflineUntilUnixMs)
            : null;
        return new MapOfflineRegionExpiry(staleAfter, usableUntil, e->StaleResourceCount, e->UnusableResourceCount);
    }
}
