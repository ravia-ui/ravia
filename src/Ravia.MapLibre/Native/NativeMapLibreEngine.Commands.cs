using System.Text;
using Ravia.Maps;

namespace Ravia.MapLibre.Native;

internal sealed unsafe partial class NativeMapLibreEngine
{
    private readonly record struct DeferredFitBounds(
        GeoBounds Bounds,
        MapEdgeInsets? Padding,
        MapEdgeInsets? Margin,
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
            _geoJsonSourceOptions.Clear();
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
            _geoJsonSourceOptions.Clear();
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
    public void JumpTo(in MapCameraState camera, MapEdgeInsets? padding = null)
    {
        if (padding is MapEdgeInsets p)
        {
            p.ValidateOrThrow(nameof(padding));
        }

        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        MapCameraState norm = camera.Normalized();
        if (Volatile.Read(ref _isMapReady) == 0)
        {
            _deferredJumpCamera = norm;
            _deferredFitBounds = null;
            if (padding.HasValue)
            {
                _deferredPadding = padding.Value;
                _deferredPaddingDurationMs = 0;
            }

            return;
        }

        SendCameraUpdate(in norm, MlnCameraUpdateMode.Jump, durationMs: 0, padding);
    }

    /// <inheritdoc />
    public void EaseTo(in MapCameraState camera, int durationMs, MapEdgeInsets? padding = null)
    {
        if (padding is MapEdgeInsets p)
        {
            p.ValidateOrThrow(nameof(padding));
        }

        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        MapCameraState norm = camera.Normalized();
        if (Volatile.Read(ref _isMapReady) == 0)
        {
            _deferredJumpCamera = norm;
            _deferredFitBounds = null;
            if (padding.HasValue)
            {
                _deferredPadding = padding.Value;
                _deferredPaddingDurationMs = 0;
            }

            return;
        }

        SendCameraUpdate(in norm, MlnCameraUpdateMode.Ease, durationMs, padding);
    }

    /// <inheritdoc />
    public void FlyTo(in MapCameraState camera, int durationMs, MapEdgeInsets? padding = null)
    {
        if (padding is MapEdgeInsets p)
        {
            p.ValidateOrThrow(nameof(padding));
        }

        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        MapCameraState norm = camera.Normalized();
        if (Volatile.Read(ref _isMapReady) == 0)
        {
            _deferredJumpCamera = norm;
            _deferredFitBounds = null;
            if (padding.HasValue)
            {
                _deferredPadding = padding.Value;
                _deferredPaddingDurationMs = 0;
            }

            return;
        }

        SendCameraUpdate(in norm, MlnCameraUpdateMode.Fly, durationMs, padding);
    }

    /// <inheritdoc />
    public void FitBounds(GeoBounds bounds, float paddingPt, double? maxZoom, double bearing, double pitch, int durationMs)
    {
        if (Volatile.Read(ref _disposed) != 0 || !bounds.IsValid)
        {
            return;
        }

        double marginVal = float.IsFinite(paddingPt) && paddingPt > 0f ? paddingPt : 0.0;
        MapEdgeInsets margin = MapEdgeInsets.Uniform(marginVal);
        if (Volatile.Read(ref _isMapReady) == 0)
        {
            _deferredFitBounds = new DeferredFitBounds(bounds, Padding: null, Margin: margin, maxZoom, bearing, pitch, durationMs);
            _deferredJumpCamera = null;
            return;
        }

        SendFitBounds(bounds, padding: null, margin: margin, maxZoom, bearing, pitch, durationMs);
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

        if (Volatile.Read(ref _disposed) != 0 || !bounds.IsValid)
        {
            return;
        }

        if (Volatile.Read(ref _isMapReady) == 0)
        {
            _deferredFitBounds = new DeferredFitBounds(bounds, padding, margin, maxZoom, bearing, pitch, durationMs);
            _deferredJumpCamera = null;
            _deferredPadding = padding;
            _deferredPaddingDurationMs = 0;
            return;
        }

        SendFitBounds(bounds, padding, margin, maxZoom, bearing, pitch, durationMs);
    }

    private void SendFitBounds(
        GeoBounds bounds,
        MapEdgeInsets? padding,
        MapEdgeInsets? margin,
        double? maxZoom,
        double bearing,
        double pitch,
        int durationMs)
    {
        var nativeBounds = new MlnLatLngBounds
        {
            Southwest = new MlnLatLng { Latitude = bounds.MinLatitude, Longitude = bounds.MinLongitude },
            Northeast = new MlnLatLng { Latitude = bounds.MaxLatitude, Longitude = bounds.MaxLongitude },
        };

        MlnCameraUpdateMode mode = durationMs > 0 ? MlnCameraUpdateMode.Ease : MlnCameraUpdateMode.Jump;
        MlnCameraFitUpdate update = MlnCameraFitUpdate.Create(mode);
        update.Fit.Fields = MlnCameraFitOptionFields.Bearing | MlnCameraFitOptionFields.Pitch;
        if (padding is MapEdgeInsets pad)
        {
            update.Fit.Fields |= MlnCameraFitOptionFields.Padding;
            update.Fit.Padding = pad.ToMlnEdgeInsets();
        }

        if (margin is MapEdgeInsets mar)
        {
            update.Fit.Fields |= MlnCameraFitOptionFields.Margin;
            update.Fit.Margin = mar.ToMlnEdgeInsets();
        }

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

        bool hasOffset = (nativeDelta.Fields & MlnCameraDeltaFields.Offset) != 0;
        bool isAnimated = delta.DurationMs > 0;
        bool hasScaleBearingOrPitch = (nativeDelta.Fields & (MlnCameraDeltaFields.Scale | MlnCameraDeltaFields.Bearing | MlnCameraDeltaFields.Pitch)) != 0;
        // Per camera.h:68 / map.h:519, Anchor cannot combine with Offset when DurationMs > 0.
        if (delta.HasAnchor &&
            hasScaleBearingOrPitch &&
            !(hasOffset && isAnimated) &&
            float.IsFinite(delta.AnchorX) &&
            float.IsFinite(delta.AnchorY))
        {
            nativeDelta.Fields |= MlnCameraDeltaFields.Anchor;
            nativeDelta.Anchor = new MlnScreenPoint { X = delta.AnchorX, Y = delta.AnchorY };
        }

        if (nativeDelta.Fields == MlnCameraDeltaFields.None)
        {
            return;
        }

        if (isAnimated)
        {
            nativeDelta.Animation.Fields = MlnAnimationOptionFields.Duration;
            nativeDelta.Animation.DurationMs = delta.DurationMs;
            if (delta.UseEaseOut)
            {
                nativeDelta.Animation.Fields |= MlnAnimationOptionFields.Easing;
                nativeDelta.Animation.Easing = new MlnUnitBezier { X1 = 0.25, Y1 = 1.0, X2 = 0.5, Y2 = 1.0 };
            }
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

    internal void RollbackAddedGeoJsonSource(string sourceId)
    {
        lock (_geoJsonLock)
        {
            _ = _addedGeoJsonSources.Remove(sourceId);
            _ = _geoJsonSourceOptions.Remove(sourceId);
        }
    }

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
            _ = _geoJsonSourceOptions.Remove(sourceId);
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

        MapEdgeInsets? pendingPad = _deferredPadding;
        int pendingPadDuration = _deferredPaddingDurationMs;
        _deferredPadding = null;
        _deferredPaddingDurationMs = 0;

        if (_deferredFitBounds is DeferredFitBounds fit)
        {
            _deferredFitBounds = null;
            _deferredJumpCamera = null;
            if (pendingPad is MapEdgeInsets p && !fit.Padding.HasValue)
            {
                SendSetPadding(in p, durationMs: 0);
            }

            SendFitBounds(fit.Bounds, fit.Padding, fit.Margin, fit.MaxZoom, fit.Bearing, fit.Pitch, fit.DurationMs);
        }
        else if (_deferredJumpCamera is MapCameraState jump)
        {
            _deferredJumpCamera = null;
            SendCameraUpdate(in jump, MlnCameraUpdateMode.Jump, durationMs: 0, padding: pendingPad);
        }
        else if (pendingPad is MapEdgeInsets p)
        {
            SendSetPadding(in p, pendingPadDuration);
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

    private void SendCameraUpdate(in MapCameraState camera, MlnCameraUpdateMode mode, int durationMs, MapEdgeInsets? padding = null)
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
        if (padding is MapEdgeInsets pad)
        {
            update.Camera.Fields |= MlnCameraOptionFields.Padding;
            update.Camera.Padding = pad.ToMlnEdgeInsets();
        }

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

        MapEdgeInsets nextPadding = MapEdgeInsets.FromMlnEdgeInsets(in view.Camera.Padding);
        bool hadProjection = _projectionHandle != 0;
        bool cameraChanged = _renderedCamera.DiffersFrom(in nextCamera);
        bool paddingChanged = _renderedPadding.DiffersFrom(in nextPadding);
        bool extentChanged =
            _renderedExtent.Width != view.Extent.Width ||
            _renderedExtent.Height != view.Extent.Height ||
            Math.Abs(_renderedExtent.ScaleFactor - view.Extent.ScaleFactor) > 0.001;
        bool changed = !hadProjection || extentChanged || cameraChanged || paddingChanged;
        if (cameraChanged || paddingChanged)
        {
            NotifyCameraMovedForMemoryTrim();
        }

        _renderedCamera = nextCamera;
        _renderedPadding = nextPadding;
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
