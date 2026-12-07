using System.Text;
using Ravia.Maps;

namespace Ravia.MapLibre.Native;

internal sealed unsafe partial class NativeMapLibreEngine
{
    private static readonly byte[] s_nullJsonUtf8 = "null"u8.ToArray();

    private readonly Lock _deferredQueryLock = new();
    private List<Action>? _deferredReadyQueries;
    private MapCameraBoundsOptions? _deferredBounds;

    private delegate T NativeAsyncResultDecoder<out T>(in MlnCompletionResult result);

    /// <inheritdoc />
    public void SetBounds(in MapCameraBoundsOptions options)
    {
        if (Volatile.Read(ref _disposed) != 0 || options.IsEmpty)
        {
            return;
        }

        if (Volatile.Read(ref _isMapReady) == 0)
        {
            _deferredBounds = MergeDeferredBounds(_deferredBounds, in options);
            return;
        }

        SendSetBounds(in options);
    }

    /// <inheritdoc />
    public Task<GeoBounds> GetBoundsAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();

        if (!IsReadyForGeometryQueries())
        {
            return EnqueueDeferredQuery(token => GetBoundsCoreAsync(token), ct);
        }

        return GetBoundsCoreAsync(ct);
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
        ThrowIfDisposed();
        if (!bounds.IsValid)
        {
            throw new ArgumentOutOfRangeException(nameof(bounds), "Geographic bounds must be finite and valid.");
        }

        if (!float.IsFinite(paddingPt) || paddingPt < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(paddingPt), "Padding must be finite and non-negative.");
        }

        MapEdgeInsets margin = MapEdgeInsets.Uniform(paddingPt);
        if (!IsReadyForGeometryQueries())
        {
            return EnqueueDeferredQuery(token => CameraForBoundsCoreAsync(bounds, padding: null, margin, maxZoom, bearing, pitch, token), ct);
        }

        return CameraForBoundsCoreAsync(bounds, padding: null, margin, maxZoom, bearing, pitch, ct);
    }

    /// <inheritdoc />
    public Task SetLayerPropertyAsync(string layerId, string propertyName, string? valueJson, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();

        Task task = RunAsyncCommand(
            "mln_map_set_style_layer_property",
            (compPtr, diagPtr) =>
            {
                byte[] layerBytes = Encoding.UTF8.GetBytes(layerId);
                byte[] propBytes = Encoding.UTF8.GetBytes(propertyName);
                byte[] valBytes = valueJson is null ? s_nullJsonUtf8 : Encoding.UTF8.GetBytes(valueJson);
                fixed (byte* layerPtr = layerBytes)
                fixed (byte* propPtr = propBytes)
                fixed (byte* valPtr = valBytes)
                {
                    return _api.MapSetStyleLayerProperty(
                        _map,
                        MlnBufferView.FromPointer(layerPtr, layerBytes.Length),
                        MlnBufferView.FromPointer(propPtr, propBytes.Length),
                        MlnBufferView.FromPointer(valPtr, valBytes.Length),
                        compPtr,
                        diagPtr);
                }
            },
            ct);
        RequestDemand();
        return task;
    }

    /// <inheritdoc />
    public Task<string?> GetLayerPropertyAsync(string layerId, string propertyName, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();

        return RunAsyncQuery<string?>(
            "mln_map_get_style_layer_property",
            (compPtr, diagPtr) =>
            {
                byte[] layerBytes = Encoding.UTF8.GetBytes(layerId);
                byte[] propBytes = Encoding.UTF8.GetBytes(propertyName);
                fixed (byte* layerPtr = layerBytes)
                fixed (byte* propPtr = propBytes)
                {
                    return _api.MapGetStyleLayerProperty(
                        _map,
                        MlnBufferView.FromPointer(layerPtr, layerBytes.Length),
                        MlnBufferView.FromPointer(propPtr, propBytes.Length),
                        compPtr,
                        diagPtr);
                }
            },
            static (in MlnCompletionResult result) =>
            {
                if (result.Value is null || result.ValueCount == 0 || result.ValueSize < (uint)sizeof(MlnBufferView))
                {
                    return null;
                }

                MlnBufferView* view = (MlnBufferView*)result.Value;
                return view->DecodeUtf8();
            },
            ct);
    }

    /// <inheritdoc />
    public Task MoveLayerAsync(string layerId, string? beforeLayerId = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();

        Task task = RunAsyncCommand(
            "mln_map_move_style_layer",
            (compPtr, diagPtr) =>
            {
                byte[] layerBytes = Encoding.UTF8.GetBytes(layerId);
                byte[]? beforeBytes = string.IsNullOrEmpty(beforeLayerId) ? null : Encoding.UTF8.GetBytes(beforeLayerId);
                fixed (byte* layerPtr = layerBytes)
                fixed (byte* beforePtr = beforeBytes)
                {
                    MlnBufferView beforeView = beforeBytes is null
                        ? default
                        : MlnBufferView.FromPointer(beforePtr, beforeBytes.Length);
                    return _api.MapMoveStyleLayer(
                        _map,
                        MlnBufferView.FromPointer(layerPtr, layerBytes.Length),
                        beforeView,
                        compPtr,
                        diagPtr);
                }
            },
            ct);
        RequestDemand();
        return task;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<MapStyleLayerInfo>> ListLayersAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();

        return RunAsyncQuery<IReadOnlyList<MapStyleLayerInfo>>(
            "mln_map_list_style_layers",
            (compPtr, diagPtr) => _api.MapListStyleLayers(_map, compPtr, diagPtr),
            static (in MlnCompletionResult result) => DecodeStyleLayers(in result),
            ct);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<MapStyleSourceInfo>> ListSourcesAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();

        return RunAsyncQuery<IReadOnlyList<MapStyleSourceInfo>>(
            "mln_map_list_style_sources",
            (compPtr, diagPtr) => _api.MapListStyleSources(_map, compPtr, diagPtr),
            static (in MlnCompletionResult result) => DecodeStyleSources(in result),
            ct);
    }

    /// <inheritdoc />
    public Task SetFeatureStateAsync(MapFeatureTarget target, string stateJson, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        ValidateFeatureStateTarget(in target, requireFeatureId: true, stateKey: null);

        Task task = RunAsyncCommand(
            "mln_map_set_feature_state",
            (compPtr, diagPtr) => DispatchFeatureStateWrite(in target, stateJson, compPtr, diagPtr),
            ct);
        RequestDemand();
        return task;
    }

    /// <inheritdoc />
    public Task<string> GetFeatureStateAsync(MapFeatureTarget target, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        ValidateFeatureStateTarget(in target, requireFeatureId: true, stateKey: null);

        return RunAsyncQuery<string>(
            "mln_map_get_feature_state",
            (compPtr, diagPtr) => DispatchFeatureStateRead(in target, compPtr, diagPtr),
            static (in MlnCompletionResult result) =>
            {
                if (result.Value is null || result.ValueCount == 0 || result.ValueSize < (uint)sizeof(MlnBufferView))
                {
                    return "{}";
                }

                string decoded = ((MlnBufferView*)result.Value)->DecodeUtf8();
                return string.IsNullOrEmpty(decoded) ? "{}" : decoded;
            },
            ct);
    }

    /// <inheritdoc />
    public Task RemoveFeatureStateAsync(MapFeatureTarget target, string? stateKey = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        ValidateFeatureStateTarget(in target, requireFeatureId: false, stateKey);

        Task task = RunAsyncCommand(
            "mln_map_remove_feature_state",
            (compPtr, diagPtr) => DispatchFeatureStateRemove(in target, stateKey, compPtr, diagPtr),
            ct);
        RequestDemand();
        return task;
    }

    internal static void ValidateFeatureStateTarget(in MapFeatureTarget target, bool requireFeatureId, string? stateKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(target.SourceId);
        if (requireFeatureId && (!target.FeatureId.HasValue || !target.FeatureId.Value.IsValid))
        {
            throw new ArgumentException("A valid MapFeatureId is required for feature state get/set operations.", nameof(target));
        }

        if (target.FeatureId.HasValue && !target.FeatureId.Value.IsValid)
        {
            throw new ArgumentException("FeatureId must be a valid non-empty identifier.", nameof(target));
        }

        if (!string.IsNullOrEmpty(stateKey) && !target.FeatureId.HasValue)
        {
            throw new ArgumentException("Removing a specific state key requires a non-null FeatureId.", nameof(stateKey));
        }
    }

    private void HandleParityRuntimeEvent(in MlnRuntimeEvent ev)
    {
        switch (ev.Type)
        {
            case MlnRuntimeEventType.MapLoadingFinished:
                EnqueueEvent(MapLibreEngineEventKind.MapLoaded, null);
                break;

            case MlnRuntimeEventType.MapCameraWillChange:
                bool willAnimated =
                    ev.PayloadType == MlnRuntimeEventPayloadType.CameraChange &&
                    ev.CameraChange.Mode == MlnCameraChangeMode.Animated;
                EnqueueEvent(MapLibreEngineEventKind.CameraWillChange, null, willAnimated);
                break;

            case MlnRuntimeEventType.MapCameraDidChange:
                bool didAnimated =
                    ev.PayloadType == MlnRuntimeEventPayloadType.CameraChange &&
                    ev.CameraChange.Mode == MlnCameraChangeMode.Animated;
                EnqueueEvent(MapLibreEngineEventKind.CameraDidChange, null, didAnimated);
                break;

            case MlnRuntimeEventType.MapStyleImageMissing:
                if (ev.PayloadType == MlnRuntimeEventPayloadType.StyleImage)
                {
                    string imageId = ev.StyleImage.ImageId.DecodeUtf8();
                    if (!string.IsNullOrEmpty(imageId))
                    {
                        EnqueueEvent(MapLibreEngineEventKind.StyleImageMissing, imageId);
                    }
                }

                break;

            case MlnRuntimeEventType.MapSourceChanged:
                if (ev.PayloadType == MlnRuntimeEventPayloadType.SourceChanged)
                {
                    string sourceId = ev.SourceChanged.SourceId.DecodeUtf8();
                    if (!string.IsNullOrEmpty(sourceId))
                    {
                        EnqueueEvent(MapLibreEngineEventKind.SourceData, sourceId);
                    }
                }

                break;
        }
    }

    private void FlushDeferredBounds()
    {
        if (_deferredBounds is MapCameraBoundsOptions bounds)
        {
            _deferredBounds = null;
            SendSetBounds(in bounds);
        }
    }

    private bool IsReadyForGeometryQueries() =>
        Volatile.Read(ref _isMapReady) != 0 &&
        (!_hasPendingResize || Volatile.Read(ref _isSessionAttached) != 0);

    private void FlushDeferredQueriesIfReady()
    {
        if (!IsReadyForGeometryQueries())
        {
            return;
        }

        Action[]? pending = null;
        lock (_deferredQueryLock)
        {
            if (_deferredReadyQueries is { Count: > 0 })
            {
                pending = _deferredReadyQueries.ToArray();
                _deferredReadyQueries.Clear();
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

    private void FailDeferredQueriesOnDispose()
    {
        Action[]? pending = null;
        lock (_deferredQueryLock)
        {
            if (_deferredReadyQueries is { Count: > 0 })
            {
                pending = _deferredReadyQueries.ToArray();
                _deferredReadyQueries.Clear();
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

    private Task<T> EnqueueDeferredQuery<T>(Func<CancellationToken, Task<T>> execute, CancellationToken ct)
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

        lock (_deferredQueryLock)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                ctr.Dispose();
                return Task.FromException<T>(new ObjectDisposedException(nameof(NativeMapLibreEngine)));
            }

            if (IsReadyForGeometryQueries())
            {
                ctr.Dispose();
                return execute(ct);
            }

            _deferredReadyQueries ??= new List<Action>(4);
            _deferredReadyQueries.Add(Run);
        }

        return tcs.Task;
    }

    private Task<GeoBounds> GetBoundsCoreAsync(CancellationToken ct)
    {
        return RunAsyncQuery<GeoBounds>(
            "mln_map_lat_lng_bounds_for_camera",
            (compPtr, diagPtr) =>
            {
                MlnCameraOptions empty = MlnCameraOptions.Create();
                return _api.MapLatLngBoundsForCamera(_map, &empty, compPtr, diagPtr);
            },
            static (in MlnCompletionResult result) =>
            {
                if (result.Value is null || result.ValueCount == 0 || result.ValueSize < (uint)sizeof(MlnLatLngBounds))
                {
                    throw new InvalidOperationException("mln_map_lat_lng_bounds_for_camera completed without bounds data.");
                }

                MlnLatLngBounds* b = (MlnLatLngBounds*)result.Value;
                return new GeoBounds(b->Southwest.Latitude, b->Southwest.Longitude, b->Northeast.Latitude, b->Northeast.Longitude);
            },
            ct);
    }

    private Task<MapCameraState> CameraForBoundsCoreAsync(
        GeoBounds bounds,
        MapEdgeInsets? padding,
        MapEdgeInsets? margin,
        double? maxZoom,
        double? bearing,
        double? pitch,
        CancellationToken ct)
    {
        MapCameraState fallback = _renderedCamera;
        return RunAsyncQuery<MapCameraState>(
            "mln_map_camera_for_lat_lng_bounds",
            (compPtr, diagPtr) =>
            {
                var nativeBounds = new MlnLatLngBounds
                {
                    Southwest = new MlnLatLng { Latitude = bounds.MinLatitude, Longitude = bounds.MinLongitude },
                    Northeast = new MlnLatLng { Latitude = bounds.MaxLatitude, Longitude = bounds.MaxLongitude },
                };
                MlnCameraFitOptions fit = MlnCameraFitOptions.Create();
                if (padding is MapEdgeInsets pad)
                {
                    fit.Fields |= MlnCameraFitOptionFields.Padding;
                    fit.Padding = pad.ToMlnEdgeInsets();
                }

                if (margin is MapEdgeInsets mar)
                {
                    fit.Fields |= MlnCameraFitOptionFields.Margin;
                    fit.Margin = mar.ToMlnEdgeInsets();
                }

                if (maxZoom.HasValue && double.IsFinite(maxZoom.Value))
                {
                    fit.Fields |= MlnCameraFitOptionFields.MaxZoom;
                    fit.MaxZoom = MapCameraState.ClampZoom(maxZoom.Value);
                }

                if (bearing.HasValue && double.IsFinite(bearing.Value))
                {
                    fit.Fields |= MlnCameraFitOptionFields.Bearing;
                    fit.Bearing = MapCameraState.NormalizeBearing(bearing.Value);
                }

                if (pitch.HasValue && double.IsFinite(pitch.Value))
                {
                    fit.Fields |= MlnCameraFitOptionFields.Pitch;
                    fit.Pitch = MapCameraState.ClampPitch(pitch.Value);
                }

                return _api.MapCameraForLatLngBounds(_map, nativeBounds, &fit, compPtr, diagPtr);
            },
            (in MlnCompletionResult result) =>
            {
                if (result.Value is null || result.ValueCount == 0 || result.ValueSize < (uint)sizeof(MlnCameraOptions))
                {
                    throw new InvalidOperationException("mln_map_camera_for_lat_lng_bounds completed without camera data.");
                }

                MlnCameraOptions* cam = (MlnCameraOptions*)result.Value;
                GeoPoint center = (cam->Fields & MlnCameraOptionFields.Center) != 0
                    ? new GeoPoint(cam->Center.Latitude, cam->Center.Longitude)
                    : fallback.Center;
                double z = (cam->Fields & MlnCameraOptionFields.Zoom) != 0 ? cam->Zoom : fallback.Zoom;
                double p = (cam->Fields & MlnCameraOptionFields.Pitch) != 0 ? cam->Pitch : fallback.Pitch;
                double b = (cam->Fields & MlnCameraOptionFields.Bearing) != 0 ? cam->Bearing : fallback.Bearing;
                return new MapCameraState(center, z, p, b, fallback.Projection).Normalized();
            },
            ct);
    }

    private void SendSetBounds(in MapCameraBoundsOptions options)
    {
        MlnBoundOptions native = MlnBoundOptions.Create();
        if (options.ClearMaxBounds)
        {
            native.Fields |= MlnBoundOptionFields.Unbounded;
        }
        else if (options.MaxBounds is GeoBounds b)
        {
            native.Fields |= MlnBoundOptionFields.Bounds;
            native.Bounds = new MlnLatLngBounds
            {
                Southwest = new MlnLatLng { Latitude = b.MinLatitude, Longitude = b.MinLongitude },
                Northeast = new MlnLatLng { Latitude = b.MaxLatitude, Longitude = b.MaxLongitude },
            };
        }

        if (options.MinZoom is double minZ)
        {
            native.Fields |= MlnBoundOptionFields.MinZoom;
            native.MinZoom = minZ;
        }

        if (options.MaxZoom is double maxZ)
        {
            native.Fields |= MlnBoundOptionFields.MaxZoom;
            native.MaxZoom = maxZ;
        }

        if (options.MinPitch is double minP)
        {
            native.Fields |= MlnBoundOptionFields.MinPitch;
            native.MinPitch = minP;
        }

        if (options.MaxPitch is double maxP)
        {
            native.Fields |= MlnBoundOptionFields.MaxPitch;
            native.MaxPitch = maxP;
        }

        if (native.Fields == MlnBoundOptionFields.None)
        {
            return;
        }

        int slot = MapLibreNativeCallbacks.AllocateCompletionSlot(_engineToken, result =>
        {
            if (result.Status != MlnStatus.Ok && result.Status != MlnStatus.Cancelled && Volatile.Read(ref _disposed) == 0)
            {
                EnqueueEvent(MapLibreEngineEventKind.Error, $"mln_map_set_bounds failed ({result.Status}): {result.Diagnostic.DecodeUtf8()}");
            }
        });

        MlnCompletion comp = MlnCompletion.Create(MapLibreNativeCallbacks.AsyncOpCompletionCallbackPtr, (nint)slot);
        MlnDiagnostic diag = MlnDiagnostic.Create();
        MlnStatus status = _api.MapSetBounds(_map, &native, &comp, &diag);
        if (status != MlnStatus.Ok)
        {
            MapLibreNativeCallbacks.CancelCompletionSlot(slot);
            EnqueueEvent(MapLibreEngineEventKind.Error, $"mln_map_set_bounds dispatch failed ({status}): {diag.GetMessage()}");
            return;
        }

        RequestDemand();
    }

    private static MapCameraBoundsOptions MergeDeferredBounds(
        MapCameraBoundsOptions? existing,
        in MapCameraBoundsOptions next)
    {
        if (existing is not MapCameraBoundsOptions prev)
        {
            return next;
        }

        GeoBounds? mergedMaxBounds = next.ClearMaxBounds
            ? null
            : (next.MaxBounds ?? prev.MaxBounds);
        bool mergedClear = next.ClearMaxBounds || (!next.MaxBounds.HasValue && prev.ClearMaxBounds);

        return new MapCameraBoundsOptions
        {
            MaxBounds = mergedMaxBounds,
            ClearMaxBounds = mergedClear,
            MinZoom = next.MinZoom ?? prev.MinZoom,
            MaxZoom = next.MaxZoom ?? prev.MaxZoom,
            MinPitch = next.MinPitch ?? prev.MinPitch,
            MaxPitch = next.MaxPitch ?? prev.MaxPitch,
        };
    }

    private MlnStatus DispatchFeatureStateWrite(
        in MapFeatureTarget target,
        string stateJson,
        MlnCompletion* compPtr,
        MlnDiagnostic* diagPtr)
    {
        byte[] srcBytes = Encoding.UTF8.GetBytes(target.SourceId);
        byte[]? layerBytes = string.IsNullOrEmpty(target.SourceLayer) ? null : Encoding.UTF8.GetBytes(target.SourceLayer);
        byte[]? fidStrBytes = target.FeatureId is { Kind: MapFeatureIdKind.String, StringValue: { Length: > 0 } s }
            ? Encoding.UTF8.GetBytes(s)
            : null;
        byte[] stateBytes = Encoding.UTF8.GetBytes(stateJson);

        fixed (byte* srcPtr = srcBytes)
        fixed (byte* layerPtr = layerBytes)
        fixed (byte* fidStrPtr = fidStrBytes)
        fixed (byte* statePtr = stateBytes)
        {
            MlnFeatureStateSelector selector = BuildFeatureStateSelector(
                in target,
                srcPtr,
                srcBytes.Length,
                layerPtr,
                layerBytes?.Length ?? 0,
                fidStrPtr,
                fidStrBytes?.Length ?? 0,
                keyPtr: null,
                keyLen: 0);
            return _api.MapSetFeatureState(
                _map,
                &selector,
                MlnBufferView.FromPointer(statePtr, stateBytes.Length),
                compPtr,
                diagPtr);
        }
    }

    private MlnStatus DispatchFeatureStateRead(
        in MapFeatureTarget target,
        MlnCompletion* compPtr,
        MlnDiagnostic* diagPtr)
    {
        byte[] srcBytes = Encoding.UTF8.GetBytes(target.SourceId);
        byte[]? layerBytes = string.IsNullOrEmpty(target.SourceLayer) ? null : Encoding.UTF8.GetBytes(target.SourceLayer);
        byte[]? fidStrBytes = target.FeatureId is { Kind: MapFeatureIdKind.String, StringValue: { Length: > 0 } s }
            ? Encoding.UTF8.GetBytes(s)
            : null;

        fixed (byte* srcPtr = srcBytes)
        fixed (byte* layerPtr = layerBytes)
        fixed (byte* fidStrPtr = fidStrBytes)
        {
            MlnFeatureStateSelector selector = BuildFeatureStateSelector(
                in target,
                srcPtr,
                srcBytes.Length,
                layerPtr,
                layerBytes?.Length ?? 0,
                fidStrPtr,
                fidStrBytes?.Length ?? 0,
                keyPtr: null,
                keyLen: 0);
            return _api.MapGetFeatureState(_map, &selector, compPtr, diagPtr);
        }
    }

    private MlnStatus DispatchFeatureStateRemove(
        in MapFeatureTarget target,
        string? stateKey,
        MlnCompletion* compPtr,
        MlnDiagnostic* diagPtr)
    {
        byte[] srcBytes = Encoding.UTF8.GetBytes(target.SourceId);
        byte[]? layerBytes = string.IsNullOrEmpty(target.SourceLayer) ? null : Encoding.UTF8.GetBytes(target.SourceLayer);
        byte[]? fidStrBytes = target.FeatureId is { Kind: MapFeatureIdKind.String, StringValue: { Length: > 0 } s }
            ? Encoding.UTF8.GetBytes(s)
            : null;
        byte[]? keyBytes = string.IsNullOrEmpty(stateKey) ? null : Encoding.UTF8.GetBytes(stateKey);

        fixed (byte* srcPtr = srcBytes)
        fixed (byte* layerPtr = layerBytes)
        fixed (byte* fidStrPtr = fidStrBytes)
        fixed (byte* keyPtr = keyBytes)
        {
            MlnFeatureStateSelector selector = BuildFeatureStateSelector(
                in target,
                srcPtr,
                srcBytes.Length,
                layerPtr,
                layerBytes?.Length ?? 0,
                fidStrPtr,
                fidStrBytes?.Length ?? 0,
                keyPtr,
                keyBytes?.Length ?? 0);
            return _api.MapRemoveFeatureState(_map, &selector, compPtr, diagPtr);
        }
    }

    private static MlnFeatureStateSelector BuildFeatureStateSelector(
        in MapFeatureTarget target,
        byte* srcPtr,
        int srcLen,
        byte* layerPtr,
        int layerLen,
        byte* fidStrPtr,
        int fidStrLen,
        byte* keyPtr,
        int keyLen)
    {
        MlnFeatureStateSelector selector = MlnFeatureStateSelector.Create();
        selector.SourceId = MlnBufferView.FromPointer(srcPtr, srcLen);
        if (layerPtr is not null && layerLen > 0)
        {
            selector.SourceLayerId = MlnBufferView.FromPointer(layerPtr, layerLen);
        }

        if (target.FeatureId is MapFeatureId fid)
        {
            selector.Fields |= MlnFeatureStateSelectorFields.FeatureId;
            switch (fid.Kind)
            {
                case MapFeatureIdKind.String:
                    selector.FeatureId.Type = MlnFeatureIdType.String;
                    selector.FeatureId.Data.StringValue = MlnBufferView.FromPointer(fidStrPtr, fidStrLen);
                    break;
                case MapFeatureIdKind.UInt64:
                    selector.FeatureId.Type = MlnFeatureIdType.UInt;
                    selector.FeatureId.Data.UIntValue = fid.UInt64Value;
                    break;
                case MapFeatureIdKind.Int64:
                    selector.FeatureId.Type = MlnFeatureIdType.Int;
                    selector.FeatureId.Data.IntValue = fid.Int64Value;
                    break;
                case MapFeatureIdKind.Double:
                    selector.FeatureId.Type = MlnFeatureIdType.Double;
                    selector.FeatureId.Data.DoubleValue = fid.DoubleValue;
                    break;
            }
        }

        if (keyPtr is not null && keyLen > 0)
        {
            selector.StateKey = MlnBufferView.FromPointer(keyPtr, keyLen);
        }

        return selector;
    }

    private static IReadOnlyList<MapStyleLayerInfo> DecodeStyleLayers(in MlnCompletionResult result)
    {
        if (result.Value is null || result.ValueCount == 0)
        {
            return Array.Empty<MapStyleLayerInfo>();
        }

        if (result.ValueSize < (uint)sizeof(MlnStyleLayerInfo))
        {
            throw new InvalidOperationException(
                $"Native layer list payload size ({result.ValueSize} B) is smaller than expected MlnStyleLayerInfo ({sizeof(MlnStyleLayerInfo)} B).");
        }

        int count = result.ValueCount > (nuint)int.MaxValue ? int.MaxValue : (int)result.ValueCount;
        nuint stride = result.ValueSize;
        var list = new MapStyleLayerInfo[count];
        for (int i = 0; i < count; i++)
        {
            MlnStyleLayerInfo* item = (MlnStyleLayerInfo*)(result.Value + ((nuint)i * stride));
            list[i] = new MapStyleLayerInfo(
                item->Id.DecodeUtf8(),
                item->Type.DecodeUtf8(),
                item->SourceId.DecodeUtf8(),
                item->SourceLayer.DecodeUtf8(),
                item->MinZoom,
                item->MaxZoom,
                item->Visibility == MlnStyleLayerVisibility.Visible);
        }

        return list;
    }

    private static IReadOnlyList<MapStyleSourceInfo> DecodeStyleSources(in MlnCompletionResult result)
    {
        if (result.Value is null || result.ValueCount == 0)
        {
            return Array.Empty<MapStyleSourceInfo>();
        }

        if (result.ValueSize < (uint)sizeof(MlnStyleSourceInfo))
        {
            throw new InvalidOperationException(
                $"Native source list payload size ({result.ValueSize} B) is smaller than expected MlnStyleSourceInfo ({sizeof(MlnStyleSourceInfo)} B).");
        }

        int count = result.ValueCount > (nuint)int.MaxValue ? int.MaxValue : (int)result.ValueCount;
        nuint stride = result.ValueSize;
        var list = new MapStyleSourceInfo[count];
        for (int i = 0; i < count; i++)
        {
            MlnStyleSourceInfo* item = (MlnStyleSourceInfo*)(result.Value + ((nuint)i * stride));
            MapStyleSourceKind kind = item->Type switch
            {
                MlnStyleSourceType.Vector => MapStyleSourceKind.Vector,
                MlnStyleSourceType.Raster => MapStyleSourceKind.Raster,
                MlnStyleSourceType.RasterDem => MapStyleSourceKind.RasterDem,
                MlnStyleSourceType.GeoJson => MapStyleSourceKind.GeoJson,
                MlnStyleSourceType.Image => MapStyleSourceKind.Image,
                MlnStyleSourceType.Video => MapStyleSourceKind.Video,
                _ => MapStyleSourceKind.Unknown,
            };
            list[i] = new MapStyleSourceInfo(
                item->Id.DecodeUtf8(),
                kind,
                item->IsVolatile != 0,
                item->Attribution.DecodeUtf8(),
                item->Url.DecodeUtf8());
        }

        return list;
    }

    private Task<T> RunAsyncQuery<T>(
        string opName,
        NativeAsyncCommandDispatch dispatch,
        NativeAsyncResultDecoder<T> decode,
        CancellationToken ct,
        bool returnDefaultOnNotFound = false)
    {
        ct.ThrowIfCancellationRequested();
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        PendingCancellation? cancel = ct.CanBeCanceled ? new PendingCancellation() : null;
        int slot = MapLibreNativeCallbacks.AllocateCompletionSlot(_engineToken, result =>
        {
            cancel?.Complete();
            if (result.Status == MlnStatus.Ok)
            {
                try
                {
                    _ = tcs.TrySetResult(decode(in result));
                }
                catch (Exception ex)
                {
                    _ = tcs.TrySetException(ex);
                }
            }
            else if (returnDefaultOnNotFound && result.Status == MlnStatus.NotFound)
            {
                _ = tcs.TrySetResult(default!);
            }
            else if (result.Status == MlnStatus.Cancelled)
            {
                if (Volatile.Read(ref _disposed) != 0)
                {
                    _ = tcs.TrySetException(new ObjectDisposedException(nameof(NativeMapLibreEngine)));
                }
                else
                {
                    _ = tcs.TrySetCanceled(ct.IsCancellationRequested ? ct : CancellationToken.None);
                }
            }
            else
            {
                _ = tcs.TrySetException(new InvalidOperationException(
                    $"{opName} failed ({result.Status}): {result.Diagnostic.DecodeUtf8()}"));
            }
        });

        MlnCompletion comp = MlnCompletion.Create(MapLibreNativeCallbacks.AsyncOpCompletionCallbackPtr, (nint)slot);
        MlnDiagnostic diag = MlnDiagnostic.Create();
        MlnStatus status;
        try
        {
            status = dispatch(&comp, &diag);
        }
        catch
        {
            MapLibreNativeCallbacks.CancelCompletionSlot(slot);
            cancel?.Complete();
            throw;
        }
        if (status != MlnStatus.Ok)
        {
            MapLibreNativeCallbacks.CancelCompletionSlot(slot);
            cancel?.Complete();
            _ = tcs.TrySetException(new InvalidOperationException(
                $"{opName} dispatch failed ({status}): {diag.GetMessage()}"));
        }
        else if (cancel is not null && !tcs.Task.IsCompleted)
        {
            cancel.Slot = slot;
            cancel.Target = tcs;
            cancel.Attach(ct.Register(
                static (state, token) =>
                {
                    var pending = (PendingCancellation)state!;
                    MapLibreNativeCallbacks.CancelCompletionSlot(pending.Slot);
                    _ = ((TaskCompletionSource<T>)pending.Target!).TrySetCanceled(token);
                },
                cancel));
        }

        return tcs.Task;
    }
}

internal static class DeferredQueryForwarder
{
    public static async Task ForwardAsync<T>(Task<T> source, TaskCompletionSource<T> target)
    {
        try
        {
            T value = await source.ConfigureAwait(false);
            _ = target.TrySetResult(value);
        }
        catch (OperationCanceledException oce)
        {
            _ = target.TrySetCanceled(oce.CancellationToken);
        }
        catch (Exception ex)
        {
            _ = target.TrySetException(ex);
        }
    }
}
