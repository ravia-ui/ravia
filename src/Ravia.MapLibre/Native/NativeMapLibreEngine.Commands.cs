using System.Text;
using Ravia.Maps;

namespace Ravia.MapLibre.Native;

internal sealed unsafe partial class NativeMapLibreEngine
{
    private readonly record struct DeferredFitBounds(
        GeoBounds Bounds,
        float PaddingPt,
        double? MaxZoom,
        double Bearing,
        double Pitch,
        int DurationMs);

    private static readonly byte[] s_projectionPropUtf8 = Encoding.UTF8.GetBytes("projection");

    /// <inheritdoc />
    public void SetStyleUrl(string styleUrl)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        _isStyleLoaded = false;
        lock (_geoJsonLock)
        {
            _addedGeoJsonSources.Clear();
        }

        if (Volatile.Read(ref _isMapReady) == 0)
        {
            _deferredStyleUrl = styleUrl;
            _deferredStyleJson = null;
            return;
        }

        SendSetStyleUrl(styleUrl);
    }

    /// <inheritdoc />
    public void SetStyleJson(string styleJson)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        _isStyleLoaded = false;
        lock (_geoJsonLock)
        {
            _addedGeoJsonSources.Clear();
        }

        if (Volatile.Read(ref _isMapReady) == 0)
        {
            _deferredStyleJson = styleJson;
            _deferredStyleUrl = null;
            return;
        }

        SendSetStyleJson(styleJson);
    }

    /// <inheritdoc />
    public void SetProjection(MapProjectionKind projection)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        if (Volatile.Read(ref _isMapReady) == 0)
        {
            _deferredProjection = projection;
            return;
        }

        SendSetProjection(projection);
    }

    /// <inheritdoc />
    public void JumpTo(in MapCameraState camera)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        MapCameraState norm = camera.Normalized();
        if (Volatile.Read(ref _isMapReady) == 0)
        {
            _deferredJumpCamera = norm;
            _deferredFitBounds = null;
            return;
        }

        SendCameraUpdate(in norm, MlnCameraUpdateMode.Jump, durationMs: 0);
    }

    /// <inheritdoc />
    public void EaseTo(in MapCameraState camera, int durationMs)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        MapCameraState norm = camera.Normalized();
        if (Volatile.Read(ref _isMapReady) == 0)
        {
            _deferredJumpCamera = norm;
            _deferredFitBounds = null;
            return;
        }

        SendCameraUpdate(in norm, MlnCameraUpdateMode.Ease, durationMs);
    }

    /// <inheritdoc />
    public void FlyTo(in MapCameraState camera, int durationMs)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        MapCameraState norm = camera.Normalized();
        if (Volatile.Read(ref _isMapReady) == 0)
        {
            _deferredJumpCamera = norm;
            _deferredFitBounds = null;
            return;
        }

        SendCameraUpdate(in norm, MlnCameraUpdateMode.Fly, durationMs);
    }

    /// <inheritdoc />
    public void FitBounds(GeoBounds bounds, float paddingPt, double? maxZoom, double bearing, double pitch, int durationMs)
    {
        if (Volatile.Read(ref _disposed) != 0 || !bounds.IsValid)
        {
            return;
        }

        if (Volatile.Read(ref _isMapReady) == 0)
        {
            _deferredFitBounds = new DeferredFitBounds(bounds, paddingPt, maxZoom, bearing, pitch, durationMs);
            _deferredJumpCamera = null;
            return;
        }

        SendFitBounds(bounds, paddingPt, maxZoom, bearing, pitch, durationMs);
    }

    private void SendFitBounds(GeoBounds bounds, float paddingPt, double? maxZoom, double bearing, double pitch, int durationMs)
    {
        var nativeBounds = new MlnLatLngBounds
        {
            Southwest = new MlnLatLng { Latitude = bounds.MinLatitude, Longitude = bounds.MinLongitude },
            Northeast = new MlnLatLng { Latitude = bounds.MaxLatitude, Longitude = bounds.MaxLongitude },
        };

        MlnCameraUpdateMode mode = durationMs > 0 ? MlnCameraUpdateMode.Ease : MlnCameraUpdateMode.Jump;
        MlnCameraFitUpdate update = MlnCameraFitUpdate.Create(mode);
        double pad = float.IsFinite(paddingPt) && paddingPt > 0f ? paddingPt : 0.0;
        update.Fit.Fields = MlnCameraFitOptionFields.Padding | MlnCameraFitOptionFields.Bearing | MlnCameraFitOptionFields.Pitch;
        update.Fit.Padding = new MlnEdgeInsets { Top = pad, Left = pad, Bottom = pad, Right = pad };
        update.Fit.Bearing = MapCameraState.NormalizeBearing(bearing);
        update.Fit.Pitch = MapCameraState.ClampPitch(pitch);
        if (maxZoom.HasValue && double.IsFinite(maxZoom.Value))
        {
            update.Fit.Fields |= MlnCameraFitOptionFields.MaxZoom;
            update.Fit.MaxZoom = MapCameraState.ClampZoom(maxZoom.Value);
        }

        if (durationMs > 0)
        {
            update.Animation.Fields = MlnAnimationOptionFields.Duration;
            update.Animation.DurationMs = durationMs;
        }

        MlnCompletion voidComp = MlnCompletion.Create(MapLibreNativeCallbacks.VoidCompletionCallbackPtr, (nint)_engineToken);
        MlnDiagnostic diag = MlnDiagnostic.Create();
        _ = _api.MapFitCameraToLatLngBounds(_map, nativeBounds, &update, &voidComp, &diag);
        RequestDemand();
    }

    /// <inheritdoc />
    public void ApplyCameraDelta(in MapLibreCameraDelta delta)
    {
        if (Volatile.Read(ref _disposed) != 0 || Volatile.Read(ref _isMapReady) == 0)
        {
            return;
        }

        MlnCameraDelta nativeDelta = MlnCameraDelta.Create();
        if (Math.Abs(delta.PanX) > 1e-6 || Math.Abs(delta.PanY) > 1e-6)
        {
            nativeDelta.Fields |= MlnCameraDeltaFields.Offset;
            nativeDelta.Offset = new MlnScreenPoint { X = delta.PanX, Y = delta.PanY };
        }

        if (Math.Abs(delta.ZoomDelta) > 1e-6)
        {
            nativeDelta.Fields |= MlnCameraDeltaFields.Scale;
            nativeDelta.Scale = Math.Pow(2.0, delta.ZoomDelta);
        }

        if (Math.Abs(delta.BearingDelta) > 1e-6)
        {
            nativeDelta.Fields |= MlnCameraDeltaFields.Bearing;
            nativeDelta.Bearing = delta.BearingDelta;
        }

        if (Math.Abs(delta.PitchDelta) > 1e-6)
        {
            nativeDelta.Fields |= MlnCameraDeltaFields.Pitch;
            nativeDelta.Pitch = delta.PitchDelta;
        }

        bool hasScaleBearingOrPitch = (nativeDelta.Fields & (MlnCameraDeltaFields.Scale | MlnCameraDeltaFields.Bearing | MlnCameraDeltaFields.Pitch)) != 0;
        if (delta.HasAnchor && hasScaleBearingOrPitch && float.IsFinite(delta.AnchorX) && float.IsFinite(delta.AnchorY))
        {
            nativeDelta.Fields |= MlnCameraDeltaFields.Anchor;
            nativeDelta.Anchor = new MlnScreenPoint { X = delta.AnchorX, Y = delta.AnchorY };
        }

        if (nativeDelta.Fields == MlnCameraDeltaFields.None)
        {
            return;
        }

        MlnCompletion voidComp = MlnCompletion.Create(MapLibreNativeCallbacks.VoidCompletionCallbackPtr, (nint)_engineToken);
        MlnDiagnostic diag = MlnDiagnostic.Create();
        _ = _api.MapApplyCameraDelta(_map, &nativeDelta, &voidComp, &diag);
        RequestDemand();
    }

    /// <inheritdoc />
    public void CancelAnimations()
    {
        if (Volatile.Read(ref _disposed) != 0 || Volatile.Read(ref _isMapReady) == 0)
        {
            return;
        }

        MlnCompletion voidComp = MlnCompletion.Create(MapLibreNativeCallbacks.VoidCompletionCallbackPtr, (nint)_engineToken);
        MlnDiagnostic diag = MlnDiagnostic.Create();
        _ = _api.MapCancelCameraTransitions(_map, &voidComp, &diag);
    }

    /// <inheritdoc />
    public Task SetGeoJsonSourceAsync(string sourceId, string geoJson, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();

        bool isNew;
        lock (_geoJsonLock)
        {
            isNew = _addedGeoJsonSources.Add(sourceId);
        }

        if (!isNew)
        {
            return GeoJsonUpsertHelper.SetDataOnlyAsync(this, sourceId, geoJson, ct);
        }

        return GeoJsonUpsertHelper.AddThenSetDataAsync(this, sourceId, geoJson, ct);
    }

    internal void RollbackAddedGeoJsonSource(string sourceId)
    {
        lock (_geoJsonLock)
        {
            _ = _addedGeoJsonSources.Remove(sourceId);
        }
    }

    internal Task AddGeoJsonSourceCoreAsync(string sourceId, CancellationToken ct) =>
        RunAsyncCommand(
            "mln_map_add_geo_json_source",
            (compPtr, diagPtr) =>
            {
                byte[] idBytes = Encoding.UTF8.GetBytes(sourceId);
                MlnGeoJsonSourceOptions opts = MlnGeoJsonSourceOptions.Create();
                fixed (byte* idPtr = idBytes)
                {
                    return _api.MapAddGeoJsonSource(
                        _map,
                        MlnBufferView.FromPointer(idPtr, idBytes.Length),
                        &opts,
                        default,
                        compPtr,
                        diagPtr);
                }
            },
            ct);

    internal Task SetGeoJsonSourceDataCoreAsync(string sourceId, string geoJson, CancellationToken ct) =>
        RunAsyncCommand(
            "mln_map_set_geo_json_source_data",
            (compPtr, diagPtr) =>
            {
                byte[] idBytes = Encoding.UTF8.GetBytes(sourceId);
                byte[] dataBytes = Encoding.UTF8.GetBytes(geoJson);
                fixed (byte* idPtr = idBytes)
                fixed (byte* dataPtr = dataBytes)
                {
                    return _api.MapSetGeoJsonSourceData(
                        _map,
                        MlnBufferView.FromPointer(idPtr, idBytes.Length),
                        MlnBufferView.FromPointer(dataPtr, dataBytes.Length),
                        compPtr,
                        diagPtr);
                }
            },
            ct);

    /// <inheritdoc />
    public Task AddVectorSourceAsync(MapVectorSourceSpec spec, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        string sourceJson = MapLibreJsonHelpers.BuildVectorSourceJson(in spec);

        return RunAsyncCommand(
            "mln_map_add_style_source_json",
            (compPtr, diagPtr) =>
            {
                byte[] idBytes = Encoding.UTF8.GetBytes(spec.Id);
                byte[] jsonBytes = Encoding.UTF8.GetBytes(sourceJson);
                fixed (byte* idPtr = idBytes)
                fixed (byte* jsonPtr = jsonBytes)
                {
                    return _api.MapAddStyleSourceJson(
                        _map,
                        MlnBufferView.FromPointer(idPtr, idBytes.Length),
                        MlnBufferView.FromPointer(jsonPtr, jsonBytes.Length),
                        compPtr,
                        diagPtr);
                }
            },
            ct);
    }

    /// <inheritdoc />
    public Task AddLayerAsync(MapLayerSpec spec, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        string layerJson = MapLibreJsonHelpers.BuildLayerJson(in spec);

        return RunAsyncCommand(
            "mln_map_add_style_layer_json",
            (compPtr, diagPtr) =>
            {
                byte[] jsonBytes = Encoding.UTF8.GetBytes(layerJson);
                byte[]? beforeBytes = string.IsNullOrWhiteSpace(spec.BeforeLayerId)
                    ? null
                    : Encoding.UTF8.GetBytes(spec.BeforeLayerId);
                fixed (byte* jsonPtr = jsonBytes)
                fixed (byte* beforePtr = beforeBytes)
                {
                    MlnBufferView beforeView = beforeBytes is not null
                        ? MlnBufferView.FromPointer(beforePtr, beforeBytes.Length)
                        : default;
                    return _api.MapAddStyleLayerJson(
                        _map,
                        MlnBufferView.FromPointer(jsonPtr, jsonBytes.Length),
                        beforeView,
                        compPtr,
                        diagPtr);
                }
            },
            ct);
    }

    /// <inheritdoc />
    public Task RemoveLayerAsync(string layerId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();

        return RunAsyncCommand(
            "mln_map_remove_style_layer",
            (compPtr, diagPtr) =>
            {
                byte[] idBytes = Encoding.UTF8.GetBytes(layerId);
                fixed (byte* idPtr = idBytes)
                {
                    return _api.MapRemoveStyleLayer(
                        _map,
                        MlnBufferView.FromPointer(idPtr, idBytes.Length),
                        compPtr,
                        diagPtr);
                }
            },
            ct);
    }

    /// <inheritdoc />
    public Task RemoveSourceAsync(string sourceId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        lock (_geoJsonLock)
        {
            _ = _addedGeoJsonSources.Remove(sourceId);
        }

        return RunAsyncCommand(
            "mln_map_remove_style_source",
            (compPtr, diagPtr) =>
            {
                byte[] idBytes = Encoding.UTF8.GetBytes(sourceId);
                fixed (byte* idPtr = idBytes)
                {
                    return _api.MapRemoveStyleSource(
                        _map,
                        MlnBufferView.FromPointer(idPtr, idBytes.Length),
                        compPtr,
                        diagPtr);
                }
            },
            ct);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<MapRenderedFeature>> QueryRenderedFeaturesAsync(
        float screenX,
        float screenY,
        IReadOnlyList<string>? layerIds = null,
        CancellationToken ct = default)
    {
        MlnRenderedQueryGeometry geom = MlnRenderedQueryGeometry.FromPoint(screenX, screenY);
        return QueryRenderedFeaturesCoreAsync(geom, layerIds, ct);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<MapRenderedFeature>> QueryRenderedFeaturesInBoxAsync(
        float minX,
        float minY,
        float maxX,
        float maxY,
        IReadOnlyList<string>? layerIds = null,
        CancellationToken ct = default)
    {
        MlnRenderedQueryGeometry geom = MlnRenderedQueryGeometry.FromBox(minX, minY, maxX, maxY);
        return QueryRenderedFeaturesCoreAsync(geom, layerIds, ct);
    }

    private Task<IReadOnlyList<MapRenderedFeature>> QueryRenderedFeaturesCoreAsync(
        MlnRenderedQueryGeometry geometry,
        IReadOnlyList<string>? layerIds,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        if (_session == 0 || Volatile.Read(ref _isSessionAttached) == 0)
        {
            return Task.FromResult<IReadOnlyList<MapRenderedFeature>>(Array.Empty<MapRenderedFeature>());
        }

        var tcs = new TaskCompletionSource<IReadOnlyList<MapRenderedFeature>>(TaskCreationOptions.RunContinuationsAsynchronously);
        PendingCancellation? cancel = ct.CanBeCanceled ? new PendingCancellation() : null;
        int slot = MapLibreNativeCallbacks.AllocateCompletionSlot(_engineToken, result =>
        {
            cancel?.Complete();
            if (result.Status == MlnStatus.Cancelled)
            {
                if (Volatile.Read(ref _disposed) != 0)
                {
                    _ = tcs.TrySetException(new ObjectDisposedException(nameof(NativeMapLibreEngine)));
                }
                else
                {
                    _ = tcs.TrySetCanceled(ct.IsCancellationRequested ? ct : CancellationToken.None);
                }

                return;
            }

            if (result.Status != MlnStatus.Ok)
            {
                _ = tcs.TrySetException(new InvalidOperationException(
                    $"mln_render_session_query_rendered_features failed ({result.Status}): {result.Diagnostic.DecodeUtf8()}"));
                return;
            }

            if (result.Value is null || result.ValueCount == 0)
            {
                _ = tcs.TrySetResult(Array.Empty<MapRenderedFeature>());
                return;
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

            _ = tcs.TrySetResult(list);
        });

        MlnCompletion comp = MlnCompletion.Create(MapLibreNativeCallbacks.AsyncOpCompletionCallbackPtr, (nint)slot);
        MlnDiagnostic diag = MlnDiagnostic.Create();
        MlnStatus status;

        if (layerIds is { Count: > 0 })
        {
            int n = layerIds.Count;
            byte[][] encoded = new byte[n][];
            var handles = new System.Runtime.InteropServices.GCHandle[n];
            MlnBufferView* views = stackalloc MlnBufferView[n];
            try
            {
                for (int i = 0; i < n; i++)
                {
                    encoded[i] = Encoding.UTF8.GetBytes(layerIds[i]);
                    handles[i] = System.Runtime.InteropServices.GCHandle.Alloc(encoded[i], System.Runtime.InteropServices.GCHandleType.Pinned);
                    views[i] = MlnBufferView.FromPointer((byte*)handles[i].AddrOfPinnedObject(), encoded[i].Length);
                }

                MlnRenderedFeatureQueryOptions opts = MlnRenderedFeatureQueryOptions.Create();
                opts.Fields = MlnRenderedFeatureQueryOptionFields.LayerIds;
                opts.LayerIds = views;
                opts.LayerIdCount = (nuint)n;
                status = _api.RenderSessionQueryRenderedFeatures(_session, &geometry, &opts, &comp, &diag);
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
        else
        {
            status = _api.RenderSessionQueryRenderedFeatures(_session, &geometry, null, &comp, &diag);
        }

        if (status != MlnStatus.Ok)
        {
            MapLibreNativeCallbacks.CancelCompletionSlot(slot);
            cancel?.Complete();
            _ = tcs.TrySetException(new InvalidOperationException(
                $"mln_render_session_query_rendered_features dispatch failed ({status}): {diag.GetMessage()}"));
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
                    _ = ((TaskCompletionSource<IReadOnlyList<MapRenderedFeature>>)pending.Target!).TrySetCanceled(token);
                },
                cancel));
        }

        return tcs.Task;
    }

    private delegate MlnStatus NativeAsyncCommandDispatch(MlnCompletion* completion, MlnDiagnostic* diagnostic);

    private sealed class PendingCancellation
    {
        private CancellationTokenRegistration _registration;
        private int _state;

        public int Slot;
        public object? Target;

        public void Attach(CancellationTokenRegistration registration)
        {
            _registration = registration;
            if (Interlocked.CompareExchange(ref _state, 1, 0) != 0)
            {
                _registration.Dispose();
            }
        }

        public void Complete()
        {
            if (Interlocked.Exchange(ref _state, 2) == 1)
            {
                _registration.Dispose();
            }
        }
    }

    private Task RunAsyncCommand(string opName, NativeAsyncCommandDispatch dispatch, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        PendingCancellation? cancel = ct.CanBeCanceled ? new PendingCancellation() : null;
        int slot = MapLibreNativeCallbacks.AllocateCompletionSlot(_engineToken, result =>
        {
            cancel?.Complete();
            if (result.Status == MlnStatus.Ok)
            {
                _ = tcs.TrySetResult();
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
        MlnStatus status = dispatch(&comp, &diag);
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
                    _ = ((TaskCompletionSource)pending.Target!).TrySetCanceled(token);
                },
                cancel));
        }

        return tcs.Task;
    }

    private void FlushDeferredMapCommands()
    {
        ApplyMapTilePolicy();
        FlushDeferredBounds();

        if (_deferredFitBounds is DeferredFitBounds fit)
        {
            _deferredFitBounds = null;
            _deferredJumpCamera = null;
            SendFitBounds(fit.Bounds, fit.PaddingPt, fit.MaxZoom, fit.Bearing, fit.Pitch, fit.DurationMs);
        }
        else if (_deferredJumpCamera is MapCameraState jump)
        {
            _deferredJumpCamera = null;
            SendCameraUpdate(in jump, MlnCameraUpdateMode.Jump, durationMs: 0);
        }

        if (_deferredStyleJson is not null)
        {
            string json = _deferredStyleJson;
            _deferredStyleJson = null;
            SendSetStyleJson(json);
        }
        else if (_deferredStyleUrl is not null)
        {
            string url = _deferredStyleUrl;
            _deferredStyleUrl = null;
            SendSetStyleUrl(url);
        }

        if (_deferredProjection is MapProjectionKind proj)
        {
            _deferredProjection = null;
            SendSetProjection(proj);
        }

        FlushDeferredQueriesIfReady();
    }

    private void SendSetStyleUrl(string styleUrl)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(styleUrl);
        MlnCompletion voidComp = MlnCompletion.Create(MapLibreNativeCallbacks.VoidCompletionCallbackPtr, (nint)_engineToken);
        MlnDiagnostic diag = MlnDiagnostic.Create();
        fixed (byte* ptr = bytes)
        {
            _ = _api.MapSetStyleUrl(_map, MlnBufferView.FromPointer(ptr, bytes.Length), &voidComp, &diag);
        }

        RequestDemand();
    }

    private void SendSetStyleJson(string styleJson)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(styleJson);
        MlnCompletion voidComp = MlnCompletion.Create(MapLibreNativeCallbacks.VoidCompletionCallbackPtr, (nint)_engineToken);
        MlnDiagnostic diag = MlnDiagnostic.Create();
        fixed (byte* ptr = bytes)
        {
            _ = _api.MapSetStyleJson(_map, MlnBufferView.FromPointer(ptr, bytes.Length), &voidComp, &diag);
        }

        RequestDemand();
    }

    private void SendSetProjection(MapProjectionKind projection)
    {
        byte[] valBytes = Encoding.UTF8.GetBytes(MapLibreJsonHelpers.GetProjectionJson(projection));
        MlnCompletion voidComp = MlnCompletion.Create(MapLibreNativeCallbacks.VoidCompletionCallbackPtr, (nint)_engineToken);
        MlnDiagnostic diag = MlnDiagnostic.Create();
        fixed (byte* propPtr = s_projectionPropUtf8)
        fixed (byte* valPtr = valBytes)
        {
            _ = _api.MapSetStyleRootProperty(
                _map,
                MlnBufferView.FromPointer(propPtr, s_projectionPropUtf8.Length),
                MlnBufferView.FromPointer(valPtr, valBytes.Length),
                &voidComp,
                &diag);
        }

        RequestDemand();
    }

    private void SendCameraUpdate(in MapCameraState camera, MlnCameraUpdateMode mode, int durationMs)
    {
        MlnCameraUpdate update = MlnCameraUpdate.Create(mode);
        update.Camera.Fields =
            MlnCameraOptionFields.Center |
            MlnCameraOptionFields.Zoom |
            MlnCameraOptionFields.Bearing |
            MlnCameraOptionFields.Pitch;
        update.Camera.Center = new MlnLatLng { Latitude = camera.Center.Latitude, Longitude = camera.Center.Longitude };
        update.Camera.Zoom = camera.Zoom;
        update.Camera.Bearing = camera.Bearing;
        update.Camera.Pitch = camera.Pitch;

        if (mode != MlnCameraUpdateMode.Jump && durationMs > 0)
        {
            update.Animation.Fields = MlnAnimationOptionFields.Duration;
            update.Animation.DurationMs = durationMs;
        }

        MlnCompletion voidComp = MlnCompletion.Create(MapLibreNativeCallbacks.VoidCompletionCallbackPtr, (nint)_engineToken);
        MlnDiagnostic diag = MlnDiagnostic.Create();
        _ = _api.MapUpdateCamera(_map, &update, &voidComp, &diag);
        RequestDemand();
    }

    private void ThrowIfDisposed()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            throw new ObjectDisposedException(nameof(NativeMapLibreEngine));
        }
    }

    /// <inheritdoc />
    public bool TryProject(double latitude, double longitude, out float localX, out float localY)
    {
        ulong proj = _projectionHandle;
        if (proj != 0 && Volatile.Read(ref _disposed) == 0)
        {
            var coord = new MlnLatLng { Latitude = latitude, Longitude = longitude };
            byte occluded = 0;
            if (_api.MapProjectionIsLocationOccluded(proj, coord, &occluded, null) == MlnStatus.Ok && occluded != 0)
            {
                localX = float.NaN;
                localY = float.NaN;
                return false;
            }

            MlnScreenPoint pt = default;
            if (_api.MapProjectionPixelForLatLng(proj, coord, &pt, null) == MlnStatus.Ok &&
                double.IsFinite(pt.X) && double.IsFinite(pt.Y))
            {
                // Keep markers locked 1:1 with the PixelCentered map texture during live resize
                // frames while MapLibre finishes rendering the new extent.
                float offsetX = _renderedExtent.Width > 0 ? (_logicalWidth - _renderedExtent.Width) * 0.5f : 0f;
                float offsetY = _renderedExtent.Height > 0 ? (_logicalHeight - _renderedExtent.Height) * 0.5f : 0f;
                localX = (float)pt.X + offsetX;
                localY = (float)pt.Y + offsetY;
                return true;
            }

            localX = float.NaN;
            localY = float.NaN;
            return false;
        }

        WebMercatorProjection.ProjectToViewport(
            latitude,
            longitude,
            _renderedCamera.Center.Latitude,
            _renderedCamera.Center.Longitude,
            _renderedCamera.Zoom,
            _logicalWidth,
            _logicalHeight,
            tileSize: 512,
            out localX,
            out localY);
        return float.IsFinite(localX) && float.IsFinite(localY);
    }

    /// <inheritdoc />
    public GeoPoint Unproject(float localX, float localY)
    {
        ulong proj = _projectionHandle;
        if (proj != 0 && Volatile.Read(ref _disposed) == 0)
        {
            float offsetX = _renderedExtent.Width > 0 ? (_logicalWidth - _renderedExtent.Width) * 0.5f : 0f;
            float offsetY = _renderedExtent.Height > 0 ? (_logicalHeight - _renderedExtent.Height) * 0.5f : 0f;
            var pt = new MlnScreenPoint { X = localX - offsetX, Y = localY - offsetY };
            MlnLatLng coord = default;
            if (_api.MapProjectionLatLngForPixel(proj, pt, &coord, null) == MlnStatus.Ok)
            {
                return new GeoPoint(coord.Latitude, coord.Longitude);
            }
        }

        return WebMercatorProjection.UnprojectFromViewport(
            localX,
            localY,
            _renderedCamera.Center.Latitude,
            _renderedCamera.Center.Longitude,
            _renderedCamera.Zoom,
            _logicalWidth,
            _logicalHeight,
            tileSize: 512);
    }

    /// <inheritdoc />
    public double MetersPerPixelAt(double latitude)
    {
        ulong proj = _projectionHandle;
        if (proj != 0 && Volatile.Read(ref _disposed) == 0)
        {
            double mpp = 0.0;
            if (_api.MapProjectionMetersPerPixelAtLatitude(proj, latitude, &mpp, null) == MlnStatus.Ok &&
                double.IsFinite(mpp) && mpp > 0.0)
            {
                return mpp;
            }
        }

        return WebMercatorProjection.MetersPerLogicalPixel(latitude, _renderedCamera.Zoom, tileSize: 512);
    }

    private bool UpdateRenderedViewAndProjection(in MlnMapView view)
    {
        MapProjectionKind projKind = view.Projection.To is MlnProjectionType.Globe or MlnProjectionType.VerticalPerspective
            ? MapProjectionKind.Globe
            : MapProjectionKind.Mercator;
        var nextCamera = new MapCameraState(
            new GeoPoint(view.Camera.Center.Latitude, view.Camera.Center.Longitude),
            view.Camera.Zoom,
            view.Camera.Pitch,
            view.Camera.Bearing,
            projKind).Normalized();

        bool hadProjection = _projectionHandle != 0;
        bool cameraChanged = _renderedCamera.DiffersFrom(in nextCamera);
        bool extentChanged =
            _renderedExtent.Width != view.Extent.Width ||
            _renderedExtent.Height != view.Extent.Height ||
            Math.Abs(_renderedExtent.ScaleFactor - view.Extent.ScaleFactor) > 0.001;
        bool changed = !hadProjection || extentChanged || cameraChanged;
        if (cameraChanged)
        {
            NotifyCameraMovedForMemoryTrim();
        }

        _renderedCamera = nextCamera;
        _renderedExtent = view.Extent;

        if (Volatile.Read(ref _isMapReady) != 0 && _map != 0 && (changed || !hadProjection))
        {
            MlnMapView copy = view;
            ulong nextProj = 0;
            if (_api.MapProjectionCreate(_map, &copy, &nextProj, null) == MlnStatus.Ok && nextProj != 0)
            {
                ulong oldProj = _projectionHandle;
                _projectionHandle = nextProj;
                if (oldProj != 0)
                {
                    _api.MapProjectionRelease(oldProj);
                }
            }
        }

        return changed;
    }
}

internal static class GeoJsonUpsertHelper
{
    public static async Task AddThenSetDataAsync(
        NativeMapLibreEngine engine,
        string sourceId,
        string geoJson,
        CancellationToken ct)
    {
        try
        {
            await engine.AddGeoJsonSourceCoreAsync(sourceId, ct).ConfigureAwait(false);
        }
        catch
        {
            engine.RollbackAddedGeoJsonSource(sourceId);
            throw;
        }

        await engine.SetGeoJsonSourceDataCoreAsync(sourceId, geoJson, ct).ConfigureAwait(false);
        engine.RequestDemand();
    }

    public static async Task SetDataOnlyAsync(
        NativeMapLibreEngine engine,
        string sourceId,
        string geoJson,
        CancellationToken ct)
    {
        await engine.SetGeoJsonSourceDataCoreAsync(sourceId, geoJson, ct).ConfigureAwait(false);
        engine.RequestDemand();
    }
}
