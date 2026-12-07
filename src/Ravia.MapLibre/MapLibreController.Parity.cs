using Ravia.MapLibre.Native;
using Ravia.Maps;

namespace Ravia.MapLibre;

public sealed partial class MapLibreController
{
    /// <summary>
    /// Constrains the camera center, zoom range, and pitch range using partial-update merge semantics
    /// (unset properties retain prior values; set <see cref="MapCameraBoundsOptions.ClearMaxBounds"/> to remove geographic bounds).
    /// </summary>
    public void SetBounds(MapCameraBoundsOptions options)
    {
        ThrowIfDisposed();
        if (options.IsEmpty)
        {
            return;
        }

        if (options.MaxBounds.HasValue && options.ClearMaxBounds)
        {
            throw new ArgumentException("MaxBounds and ClearMaxBounds cannot both be set in the same call.", nameof(options));
        }

        if (options.MaxBounds is GeoBounds b && !b.IsValid)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaxBounds must be finite and have MinLatitude <= MaxLatitude.");
        }

        ValidateZoomBound(options.MinZoom, nameof(options));
        ValidateZoomBound(options.MaxZoom, nameof(options));
        ValidatePitchBound(options.MinPitch, nameof(options));
        ValidatePitchBound(options.MaxPitch, nameof(options));

        MapCameraBoundsOptions merged = MockMapLibreEngine.MergeBoundsOptions(in _activeBounds, in options);
        double effectiveMinZoom = merged.MinZoom ?? MapCameraState.MinZoom;
        double effectiveMaxZoom = merged.MaxZoom ?? MapCameraState.MaxZoom;
        if (effectiveMinZoom > effectiveMaxZoom)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                $"Effective MinZoom ({effectiveMinZoom}) cannot exceed effective MaxZoom ({effectiveMaxZoom}).");
        }

        double effectiveMinPitch = merged.MinPitch ?? 0.0;
        double effectiveMaxPitch = merged.MaxPitch ?? MapCameraState.MaxPitchDegrees;
        if (effectiveMinPitch > effectiveMaxPitch)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                $"Effective MinPitch ({effectiveMinPitch}) cannot exceed effective MaxPitch ({effectiveMaxPitch}).");
        }

        _activeBounds = merged;
        MapCameraState clamped = MockMapLibreEngine.ClampCameraToBounds(in _targetCamera, in _activeBounds);
        if (clamped.DiffersFrom(in _targetCamera))
        {
            _targetCamera = clamped;
            _cameraLifecycle.NoteProgrammaticUpdate(this, in _renderedCamera, animated: false);
        }

        _engine.SetBounds(in options);
    }

    /// <summary>Computes the geographic bounding box currently visible in the map viewport.</summary>
    public Task<GeoBounds> GetBoundsAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();
        return _engine.GetBoundsAsync(ct);
    }

    /// <summary>Computes a camera that fits <paramref name="bounds"/> inside the viewport without moving the camera.</summary>
    public Task<MapCameraState> CameraForBoundsAsync(
        GeoBounds bounds,
        float paddingPt = 32f,
        double? maxZoom = null,
        double? bearing = null,
        double? pitch = null,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();
        return _engine.CameraForBoundsAsync(bounds, paddingPt, maxZoom, bearing, pitch, ct);
    }

    /// <summary>
    /// Sets or resets (when <paramref name="valueJson"/> is <c>null</c>) a paint property on <paramref name="layerId"/>.
    /// Buffers automatically until <see cref="IsStyleLoaded"/> completes.
    /// </summary>
    public Task SetPaintPropertyAsync(string layerId, string propertyName, string? valueJson, CancellationToken ct = default) =>
        SetLayerPropertyCoreAsync(layerId, propertyName, valueJson, ct);

    /// <summary>
    /// Sets or resets (when <paramref name="valueJson"/> is <c>null</c>) a layout property on <paramref name="layerId"/>.
    /// Buffers automatically until <see cref="IsStyleLoaded"/> completes.
    /// </summary>
    public Task SetLayoutPropertyAsync(string layerId, string propertyName, string? valueJson, CancellationToken ct = default) =>
        SetLayerPropertyCoreAsync(layerId, propertyName, valueJson, ct);

    /// <summary>Reads a paint, layout, filter, or zoom property of <paramref name="layerId"/> as JSON, or <c>null</c> when unset.</summary>
    public Task<string?> GetLayerPropertyAsync(string layerId, string propertyName, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(layerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(propertyName);
        return _engine.GetLayerPropertyAsync(layerId, propertyName, ct);
    }

    /// <summary>
    /// Sets or clears (when <paramref name="filterJson"/> is <c>null</c>) the expression filter on <paramref name="layerId"/>.
    /// Buffers automatically until <see cref="IsStyleLoaded"/> completes.
    /// </summary>
    public Task SetLayerFilterAsync(string layerId, string? filterJson, CancellationToken ct = default) =>
        SetLayerPropertyCoreAsync(layerId, "filter", filterJson, ct);

    /// <summary>
    /// Toggles the <c>"visibility"</c> layout property of <paramref name="layerId"/> (<c>"visible"</c> or <c>"none"</c>).
    /// Buffers automatically until <see cref="IsStyleLoaded"/> completes.
    /// </summary>
    public Task SetLayerVisibilityAsync(string layerId, bool visible, CancellationToken ct = default) =>
        SetLayerPropertyCoreAsync(layerId, "visibility", MapLibreJsonHelpers.VisibilityJson(visible), ct);

    /// <summary>
    /// Moves <paramref name="layerId"/> below <paramref name="beforeLayerId"/>, or above every layer when
    /// <paramref name="beforeLayerId"/> is <c>null</c>. Buffers automatically until <see cref="IsStyleLoaded"/> completes.
    /// </summary>
    public Task MoveLayerAsync(string layerId, string? beforeLayerId = null, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(layerId);

        if (!_engine.IsStyleLoaded)
        {
            return EnqueuePendingStyleOp(PendingStyleOpKind.MoveLayer, layerId, ct, textArg1: beforeLayerId);
        }

        return _engine.MoveLayerAsync(layerId, beforeLayerId, ct);
    }

    /// <summary>Lists all style layers in bottom-to-top render order.</summary>
    public Task<IReadOnlyList<MapStyleLayerInfo>> ListLayersAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();
        return _engine.ListLayersAsync(ct);
    }

    /// <summary>Lists all sources registered in the active style.</summary>
    public Task<IReadOnlyList<MapStyleSourceInfo>> ListSourcesAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();
        return _engine.ListSourcesAsync(ct);
    }

    /// <summary>
    /// Merges JSON keys into the runtime feature state of a vector or GeoJSON feature.
    /// Buffers automatically until <see cref="IsStyleLoaded"/> completes.
    /// </summary>
    public Task SetFeatureStateAsync(MapFeatureTarget target, string stateJson, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        NativeMapLibreEngine.ValidateFeatureStateTarget(in target, requireFeatureId: true, stateKey: null);
        ArgumentException.ThrowIfNullOrWhiteSpace(stateJson);

        if (!_engine.IsStyleLoaded)
        {
            return EnqueuePendingStyleOp(PendingStyleOpKind.SetFeatureState, target.SourceId, ct, textArg1: stateJson, featureTarget: target);
        }

        return _engine.SetFeatureStateAsync(target, stateJson, ct);
    }

    /// <summary>Reads the runtime feature state of a vector or GeoJSON feature as a JSON object (<c>"{}"</c> when empty).</summary>
    public Task<string> GetFeatureStateAsync(MapFeatureTarget target, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        NativeMapLibreEngine.ValidateFeatureStateTarget(in target, requireFeatureId: true, stateKey: null);
        return _engine.GetFeatureStateAsync(target, ct);
    }

    /// <summary>
    /// Removes a single state key, all keys on a feature, or all feature states in a source/source-layer.
    /// Buffers automatically until <see cref="IsStyleLoaded"/> completes.
    /// </summary>
    public Task RemoveFeatureStateAsync(MapFeatureTarget target, string? stateKey = null, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        NativeMapLibreEngine.ValidateFeatureStateTarget(in target, requireFeatureId: false, stateKey);

        if (!_engine.IsStyleLoaded)
        {
            return EnqueuePendingStyleOp(PendingStyleOpKind.RemoveFeatureState, target.SourceId, ct, textArg1: stateKey, featureTarget: target);
        }

        return _engine.RemoveFeatureStateAsync(target, stateKey, ct);
    }

    private Task SetLayerPropertyCoreAsync(string layerId, string propertyName, string? valueJson, CancellationToken ct)
    {
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(layerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(propertyName);

        if (!_engine.IsStyleLoaded)
        {
            return EnqueuePendingStyleOp(
                PendingStyleOpKind.SetLayerProperty,
                layerId,
                ct,
                textArg1: propertyName,
                textArg2: valueJson);
        }

        return _engine.SetLayerPropertyAsync(layerId, propertyName, valueJson, ct);
    }

    private static void ValidateZoomBound(double? value, string paramName)
    {
        if (value is double z && (!double.IsFinite(z) || z < MapCameraState.MinZoom || z > MapCameraState.MaxZoom))
        {
            throw new ArgumentOutOfRangeException(
                paramName,
                $"Zoom bound must be finite and within [{MapCameraState.MinZoom}, {MapCameraState.MaxZoom}].");
        }
    }

    private static void ValidatePitchBound(double? value, string paramName)
    {
        if (value is double p && (!double.IsFinite(p) || p < 0.0 || p > MapCameraState.MaxPitchDegrees))
        {
            throw new ArgumentOutOfRangeException(
                paramName,
                $"Pitch bound must be finite and within [0, {MapCameraState.MaxPitchDegrees}].");
        }
    }
}
