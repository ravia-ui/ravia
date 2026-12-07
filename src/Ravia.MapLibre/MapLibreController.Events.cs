namespace Ravia.MapLibre;

public sealed partial class MapLibreController
{
    private readonly RaviaCallback _flushPendingResizeCallback;
    private IMapLibreViewEventSink? _viewSink;
    private MapCameraLifecycleTracker _cameraLifecycle;
    private MapLibreResizeEvent _pendingResizeEvent;
    private bool _hasPendingResizeEvent;
    private bool _isLoaded;

    /// <summary>True once the map has finished its initial full load (style + visible resources + first complete frame).</summary>
    public bool IsLoaded => _isLoaded;

    /// <summary>Raised once on the UI thread when the map completes its initial full load.</summary>
    public event Action? Loaded;

    /// <summary>Raised on the UI thread whenever a map style completes loading.</summary>
    public event Action? StyleLoaded;

    /// <summary>Raised on the UI thread when all animations and tile loads settle into idle state.</summary>
    public event Action? MapIdle;

    /// <summary>Raised on the UI thread when a style or engine error occurs.</summary>
    public event Action<string>? Error;

    /// <summary>Raised post-prune on the UI thread when the settled map viewport size or DPI scale changes after initial layout.</summary>
    public event Action<MapLibreResizeEvent>? Resized;

    /// <summary>Raised on the UI thread when the camera begins moving (pan, zoom, rotate, pitch, or programmatic transition).</summary>
    public event Action<MapLibreCameraEvent>? MoveStarted;

    /// <summary>Raised on the UI thread as the rendered camera updates during movement.</summary>
    public event Action<MapLibreCameraEvent>? Moved;

    /// <summary>Raised on the UI thread when camera movement settles.</summary>
    public event Action<MapLibreCameraEvent>? MoveEnded;

    /// <summary>Raised on the UI thread when the camera zoom level begins changing.</summary>
    public event Action<MapLibreCameraEvent>? ZoomStarted;

    /// <summary>Raised on the UI thread as the rendered zoom level updates.</summary>
    public event Action<MapLibreCameraEvent>? Zoomed;

    /// <summary>Raised on the UI thread when camera zooming settles.</summary>
    public event Action<MapLibreCameraEvent>? ZoomEnded;

    /// <summary>Raised on the UI thread when the camera bearing begins rotating.</summary>
    public event Action<MapLibreCameraEvent>? RotateStarted;

    /// <summary>Raised on the UI thread as the rendered bearing updates.</summary>
    public event Action<MapLibreCameraEvent>? Rotated;

    /// <summary>Raised on the UI thread when camera rotation settles.</summary>
    public event Action<MapLibreCameraEvent>? RotateEnded;

    /// <summary>Raised on the UI thread when the camera 3D pitch angle begins changing.</summary>
    public event Action<MapLibreCameraEvent>? PitchStarted;

    /// <summary>Raised on the UI thread as the rendered 3D pitch angle updates.</summary>
    public event Action<MapLibreCameraEvent>? Pitched;

    /// <summary>Raised on the UI thread when camera pitch adjustment settles.</summary>
    public event Action<MapLibreCameraEvent>? PitchEnded;

    /// <summary>
    /// Raised on the UI thread when the style requests a sprite image ID that is not yet registered.
    /// Does not call <see cref="RaviaObservable.NotifyChanged"/> or demand a frame on its own.
    /// </summary>
    public event Action<string>? StyleImageMissing;

    /// <summary>
    /// Raised on the UI thread when a style source loads or changes (e.g. TileJSON or GeoJSON update).
    /// Does not call <see cref="RaviaObservable.NotifyChanged"/> or demand a frame on its own.
    /// </summary>
    public event Action<MapSourceDataEvent>? SourceData;

    /// <summary>
    /// Raised on the UI thread when an observed offline region's download status updates.
    /// Does not call <see cref="RaviaObservable.NotifyChanged"/> or demand a frame on its own.
    /// </summary>
    public event Action<MapOfflineRegionStatusEvent>? OfflineRegionStatusChanged;

    /// <summary>
    /// Raised on the UI thread when an observed offline region resource download encounters an error.
    /// Does not call <see cref="RaviaObservable.NotifyChanged"/> or demand a frame on its own.
    /// </summary>
    public event Action<MapOfflineRegionErrorEvent>? OfflineRegionError;

    private bool _pendingMapIdleEvent;

    internal bool HasPendingResizeEvent => _hasPendingResizeEvent;

    internal RaviaCallback FlushPendingResizeCallback => _flushPendingResizeCallback;

    internal bool HasPendingLifecycleWork =>
        !_disposed && (_hasPendingResizeEvent || _pendingMapIdleEvent || _cameraLifecycle.HasPendingFlush);

    internal void AttachViewSink(IMapLibreViewEventSink sink) => _viewSink = sink;

    internal void DetachViewSink(IMapLibreViewEventSink sink)
    {
        if (ReferenceEquals(_viewSink, sink))
        {
            _viewSink = null;
        }
    }

    internal void BeginUserGesture() =>
        _cameraLifecycle.BeginUserGesture(this, in _renderedCamera);

    internal void ApplyUserGestureDelta(in MapLibreCameraDelta delta)
    {
        ThrowIfDisposed();
        _hasActiveTransition = false;
        _cameraLifecycle.NoteUserGestureDelta(this, in _renderedCamera);
        _engine.ApplyCameraDelta(in delta);
    }

    internal void EndUserGesture() =>
        _cameraLifecycle.EndUserGesture(this);

    internal void TransitionUserGestureToAnimatedDelta(in MapLibreCameraDelta delta)
    {
        ThrowIfDisposed();
        _hasActiveTransition = delta.DurationMs > 0;
        _cameraLifecycle.TransitionUserGestureToAnimated(this, in _renderedCamera);
        _engine.ApplyCameraDelta(in delta);
    }

    internal void ApplyAnimatedUserDelta(in MapLibreCameraDelta delta)
    {
        ThrowIfDisposed();
        _hasActiveTransition = delta.DurationMs > 0;
        _cameraLifecycle.NoteAnimatedUserDelta(this, in _renderedCamera);
        _engine.ApplyCameraDelta(in delta);
    }

    internal void ApplyDiscreteInteractiveDelta(in MapLibreCameraDelta delta)
    {
        ThrowIfDisposed();
        _hasActiveTransition = false;
        _cameraLifecycle.NoteDiscreteUserDelta(in _renderedCamera);
        _engine.ApplyCameraDelta(in delta);
    }

    internal void SyncViewportMetrics(float logicalWidth, float logicalHeight, float dpiScale)
    {
        if (!float.IsFinite(logicalWidth) || !float.IsFinite(logicalHeight) || logicalWidth <= 0f || logicalHeight <= 0f)
        {
            return;
        }

        float safeDpi = float.IsFinite(dpiScale) && dpiScale > 0f ? dpiScale : 1f;
        if (!_hasInitialViewportMetrics)
        {
            _hasInitialViewportMetrics = true;
            _viewportWidth = logicalWidth;
            _viewportHeight = logicalHeight;
            _viewportDpiScale = safeDpi;
            _engine.SetViewportSize(logicalWidth, logicalHeight, safeDpi);
            return;
        }

        bool changed =
            MathF.Abs(_viewportWidth - logicalWidth) > 0.5f ||
            MathF.Abs(_viewportHeight - logicalHeight) > 0.5f ||
            MathF.Abs(_viewportDpiScale - safeDpi) > 0.001f;

        _viewportWidth = logicalWidth;
        _viewportHeight = logicalHeight;
        _viewportDpiScale = safeDpi;
        _engine.SetViewportSize(logicalWidth, logicalHeight, safeDpi);

        if (changed)
        {
            _pendingResizeEvent = new MapLibreResizeEvent(logicalWidth, logicalHeight, safeDpi);
            _hasPendingResizeEvent = true;
        }
    }

    internal void FlushPendingResize()
    {
        if (_disposed || !_hasPendingResizeEvent)
        {
            return;
        }

        MapLibreResizeEvent ev = _pendingResizeEvent;
        _hasPendingResizeEvent = false;
        Resized?.Invoke(ev);
        _viewSink?.OnControllerResized(in ev);
    }

    internal void SyncRenderedView(in MapCameraState renderedCamera, in MapEdgeInsets renderedPadding = default)
    {
        _renderedCamera = renderedCamera;
        _renderedPadding = renderedPadding;
        if (!_hasActiveTransition)
        {
            _targetCamera = renderedCamera with { Projection = _desiredProjection };
            _targetPadding = renderedPadding;
        }

        unchecked
        {
            _projectionVersion++;
            if (_projectionVersion == 0)
            {
                _projectionVersion = 1;
            }
        }

        NotifyChanged();
        _cameraLifecycle.OnRenderedCamera(this, in renderedCamera, in renderedPadding);
    }

    internal void FlushCameraLifecycleOnUiThread(bool frameAcquired)
    {
        if (_disposed)
        {
            return;
        }

        _cameraLifecycle.FlushPostAcquire(this, frameAcquired);
        if (_pendingMapIdleEvent)
        {
            _pendingMapIdleEvent = false;
            _hasActiveTransition = false;
            _targetCamera = _renderedCamera with { Projection = _desiredProjection };
            _targetPadding = _renderedPadding;
            MapIdle?.Invoke();
            _viewSink?.OnControllerMapIdle();
        }

        FlushPendingResize();
    }

    internal void HandleEngineEvent(MapLibreEngineEvent ev)
    {
        switch (ev.Kind)
        {
            case MapLibreEngineEventKind.StyleLoaded:
                _lastError = null;
                if (_desiredProjection != MapProjectionKind.Mercator)
                {
                    _engine.SetProjection(_desiredProjection);
                }

                FlushPendingStyleCommands();
                NotifyChanged();
                StyleLoaded?.Invoke();
                _viewSink?.OnControllerStyleLoaded();
                break;

            case MapLibreEngineEventKind.MapLoaded:
                if (!_isLoaded)
                {
                    _isLoaded = true;
                    NotifyChanged();
                    Loaded?.Invoke();
                    _viewSink?.OnControllerLoaded();
                }

                break;

            case MapLibreEngineEventKind.StyleLoadFailed:
                string failMsg = string.IsNullOrWhiteSpace(ev.Message)
                    ? "MapLibre style failed to load."
                    : ev.Message;
                _lastError = failMsg;
                FaultPendingStyleCommands(failMsg);
                NotifyChanged();
                Error?.Invoke(failMsg);
                _viewSink?.OnControllerError(failMsg);
                break;

            case MapLibreEngineEventKind.MapIdle:
                _pendingMapIdleEvent = true;
                _cameraLifecycle.OnNativeMapIdle();
                break;

            case MapLibreEngineEventKind.CameraWillChange:
                _cameraLifecycle.OnNativeCameraWillChange(this, in _renderedCamera, ev.IsAnimated);
                break;

            case MapLibreEngineEventKind.CameraDidChange:
                _cameraLifecycle.OnNativeCameraDidChange();
                break;

            case MapLibreEngineEventKind.Error:
                string errMsg = string.IsNullOrWhiteSpace(ev.Message)
                    ? "MapLibre engine error."
                    : ev.Message;
                _lastError = errMsg;
                NotifyChanged();
                Error?.Invoke(errMsg);
                _viewSink?.OnControllerError(errMsg);
                break;

            case MapLibreEngineEventKind.StyleImageMissing:
                if (!string.IsNullOrEmpty(ev.Message))
                {
                    StyleImageMissing?.Invoke(ev.Message);
                    _viewSink?.OnControllerStyleImageMissing(ev.Message);
                }

                break;

            case MapLibreEngineEventKind.SourceData:
                if (!string.IsNullOrEmpty(ev.Message))
                {
                    var sourceEv = new MapSourceDataEvent(ev.Message);
                    SourceData?.Invoke(sourceEv);
                    _viewSink?.OnControllerSourceData(in sourceEv);
                }

                break;
        }
    }

    internal void DispatchMoveStarted(in MapLibreCameraEvent ev)
    {
        MoveStarted?.Invoke(ev);
        _viewSink?.OnControllerMoveStarted(in ev);
    }

    internal void DispatchMoved(in MapLibreCameraEvent ev)
    {
        Moved?.Invoke(ev);
        _viewSink?.OnControllerMoved(in ev);
    }

    internal void DispatchMoveEnded(in MapLibreCameraEvent ev)
    {
        MoveEnded?.Invoke(ev);
        _viewSink?.OnControllerMoveEnded(in ev);
    }

    internal void DispatchZoomStarted(in MapLibreCameraEvent ev)
    {
        ZoomStarted?.Invoke(ev);
        _viewSink?.OnControllerZoomStarted(in ev);
    }

    internal void DispatchZoomed(in MapLibreCameraEvent ev)
    {
        Zoomed?.Invoke(ev);
        _viewSink?.OnControllerZoomed(in ev);
    }

    internal void DispatchZoomEnded(in MapLibreCameraEvent ev)
    {
        ZoomEnded?.Invoke(ev);
        _viewSink?.OnControllerZoomEnded(in ev);
    }

    internal void DispatchRotateStarted(in MapLibreCameraEvent ev)
    {
        RotateStarted?.Invoke(ev);
        _viewSink?.OnControllerRotateStarted(in ev);
    }

    internal void DispatchRotated(in MapLibreCameraEvent ev)
    {
        Rotated?.Invoke(ev);
        _viewSink?.OnControllerRotated(in ev);
    }

    internal void DispatchRotateEnded(in MapLibreCameraEvent ev)
    {
        RotateEnded?.Invoke(ev);
        _viewSink?.OnControllerRotateEnded(in ev);
    }

    internal void DispatchPitchStarted(in MapLibreCameraEvent ev)
    {
        PitchStarted?.Invoke(ev);
        _viewSink?.OnControllerPitchStarted(in ev);
    }

    internal void DispatchPitched(in MapLibreCameraEvent ev)
    {
        Pitched?.Invoke(ev);
        _viewSink?.OnControllerPitched(in ev);
    }

    internal void DispatchPitchEnded(in MapLibreCameraEvent ev)
    {
        PitchEnded?.Invoke(ev);
        _viewSink?.OnControllerPitchEnded(in ev);
    }

    private void HandleOfflineRegionStatusChanged(MapOfflineRegionStatusEvent ev)
    {
        if (_disposed)
        {
            return;
        }

        OfflineRegionStatusChanged?.Invoke(ev);
        _viewSink?.OnControllerOfflineRegionStatusChanged(in ev);
    }

    private void HandleOfflineRegionError(MapOfflineRegionErrorEvent ev)
    {
        if (_disposed)
        {
            return;
        }

        OfflineRegionError?.Invoke(ev);
        _viewSink?.OnControllerOfflineRegionError(in ev);
    }
}
