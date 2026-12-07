namespace Ravia.MapLibre;

/// <summary>
/// Zero-GC post-acquire camera lifecycle state machine synthesizing balanced
/// <c>Move</c> / <c>Zoom</c> / <c>Rotate</c> / <c>Pitch</c> start/update/end events across
/// interactive gestures, discrete wheel/double-tap deltas, immediate jumps, and animated transitions.
/// </summary>
internal struct MapCameraLifecycleTracker
{
    private MapCameraState _lastEmittedCamera;
    private MapEdgeInsets _lastEmittedPadding;
    private bool _hasBaseline;
    private bool _isUserGestureHeld;
    private bool _awaitingDeltaRender;
    private bool _endingPendingRender;
    private bool _hasPendingInteractiveDelta;
    private bool _isAnimatedUserTransitionActive;
    private bool _isProgrammaticTransitionActive;
    private bool _hasPendingProgrammaticImmediate;
    private bool _latchedCameraDidChange;
    private bool _latchedMapIdle;
    private bool _shouldCloseOnFlush;
    private MapCameraChangeOrigin _activeOrigin;
    private bool _moveOpen;
    private bool _zoomOpen;
    private bool _rotateOpen;
    private bool _pitchOpen;

    internal readonly bool HasPendingFlush =>
        _shouldCloseOnFlush ||
        _latchedCameraDidChange ||
        _latchedMapIdle;

    internal void InitializeBaseline(in MapCameraState camera, in MapEdgeInsets padding = default)
    {
        _lastEmittedCamera = camera;
        _lastEmittedPadding = padding;
        _hasBaseline = true;
    }

    internal void BeginUserGesture(MapLibreController owner, in MapCameraState currentCamera)
    {
        EnsureBaseline(in currentCamera);
        if (_isProgrammaticTransitionActive || _hasPendingProgrammaticImmediate)
        {
            _isProgrammaticTransitionActive = false;
            _hasPendingProgrammaticImmediate = false;
            CloseOpenAxes(owner);
        }

        _isAnimatedUserTransitionActive = false;
        _isUserGestureHeld = true;
        _awaitingDeltaRender = false;
        _endingPendingRender = false;
        _hasPendingInteractiveDelta = false;
        _shouldCloseOnFlush = false;
        _activeOrigin = MapCameraChangeOrigin.UserGesture;

        if (!_moveOpen)
        {
            _moveOpen = true;
            owner.DispatchMoveStarted(new MapLibreCameraEvent(_lastEmittedCamera, _activeOrigin));
        }
    }

    internal void NoteUserGestureDelta(MapLibreController owner, in MapCameraState currentCamera)
    {
        EnsureBaseline(in currentCamera);
        _awaitingDeltaRender = true;
        _activeOrigin = MapCameraChangeOrigin.UserGesture;
        if (!_moveOpen)
        {
            _moveOpen = true;
            owner.DispatchMoveStarted(new MapLibreCameraEvent(_lastEmittedCamera, _activeOrigin));
        }
    }

    internal void EndUserGesture(MapLibreController owner)
    {
        if (!_isUserGestureHeld)
        {
            return;
        }

        _isUserGestureHeld = false;
        if (_awaitingDeltaRender)
        {
            _endingPendingRender = true;
        }
        else
        {
            _endingPendingRender = false;
            CloseOpenAxes(owner);
        }
    }

    internal void TransitionUserGestureToAnimated(MapLibreController owner, in MapCameraState currentCamera)
    {
        EnsureBaseline(in currentCamera);
        _isUserGestureHeld = false;
        _awaitingDeltaRender = false;
        _endingPendingRender = false;
        _hasPendingInteractiveDelta = false;
        _isProgrammaticTransitionActive = false;
        _hasPendingProgrammaticImmediate = false;
        _shouldCloseOnFlush = false;
        _latchedCameraDidChange = false;
        _latchedMapIdle = false;
        _isAnimatedUserTransitionActive = true;
        _activeOrigin = MapCameraChangeOrigin.UserGesture;

        if (!_moveOpen)
        {
            _moveOpen = true;
            owner.DispatchMoveStarted(new MapLibreCameraEvent(_lastEmittedCamera, _activeOrigin));
        }
    }

    internal void NoteAnimatedUserDelta(MapLibreController owner, in MapCameraState currentCamera)
    {
        EnsureBaseline(in currentCamera);
        if (_isProgrammaticTransitionActive || _hasPendingProgrammaticImmediate)
        {
            _isProgrammaticTransitionActive = false;
            _hasPendingProgrammaticImmediate = false;
            CloseOpenAxes(owner);
        }

        _endingPendingRender = false;
        _hasPendingInteractiveDelta = false;
        _awaitingDeltaRender = false;
        _shouldCloseOnFlush = false;
        _latchedCameraDidChange = false;
        _latchedMapIdle = false;
        _isAnimatedUserTransitionActive = true;
        _activeOrigin = MapCameraChangeOrigin.UserGesture;

        if (!_moveOpen)
        {
            _moveOpen = true;
            owner.DispatchMoveStarted(new MapLibreCameraEvent(_lastEmittedCamera, _activeOrigin));
        }
    }

    internal void NoteDiscreteUserDelta(in MapCameraState currentCamera)
    {
        EnsureBaseline(in currentCamera);
        _hasPendingInteractiveDelta = true;
        _awaitingDeltaRender = true;
        _activeOrigin = MapCameraChangeOrigin.UserGesture;
    }

    internal void NoteProgrammaticUpdate(MapLibreController owner, in MapCameraState currentCamera, bool animated)
    {
        EnsureBaseline(in currentCamera);
        if (_isUserGestureHeld)
        {
            return;
        }

        _endingPendingRender = false;
        _hasPendingInteractiveDelta = false;
        _awaitingDeltaRender = false;
        if (_isAnimatedUserTransitionActive)
        {
            _isAnimatedUserTransitionActive = false;
            CloseOpenAxes(owner);
        }

        _activeOrigin = MapCameraChangeOrigin.Programmatic;

        if (animated)
        {
            _isProgrammaticTransitionActive = true;
            _hasPendingProgrammaticImmediate = false;
            _shouldCloseOnFlush = false;
            if (!_moveOpen)
            {
                _moveOpen = true;
                owner.DispatchMoveStarted(new MapLibreCameraEvent(_lastEmittedCamera, _activeOrigin));
            }
        }
        else
        {
            _hasPendingProgrammaticImmediate = true;
            _isProgrammaticTransitionActive = false;
        }
    }

    internal void CancelProgrammaticTransition(MapLibreController owner)
    {
        _isProgrammaticTransitionActive = false;
        _isAnimatedUserTransitionActive = false;
        _hasPendingProgrammaticImmediate = false;
        _latchedCameraDidChange = false;
        if (!_isUserGestureHeld && !_endingPendingRender && _moveOpen)
        {
            CloseOpenAxes(owner);
        }
    }

    internal void OnNativeCameraWillChange(MapLibreController owner, in MapCameraState currentCamera, bool animated)
    {
        EnsureBaseline(in currentCamera);
        if (_isUserGestureHeld || _endingPendingRender || _hasPendingInteractiveDelta || _isAnimatedUserTransitionActive)
        {
            return;
        }

        if (animated)
        {
            _isProgrammaticTransitionActive = true;
            _activeOrigin = MapCameraChangeOrigin.Programmatic;
            if (!_moveOpen)
            {
                _moveOpen = true;
                owner.DispatchMoveStarted(new MapLibreCameraEvent(_lastEmittedCamera, _activeOrigin));
            }
        }
    }

    internal void OnNativeCameraDidChange() => _latchedCameraDidChange = true;

    internal void OnNativeMapIdle() => _latchedMapIdle = true;

    internal void OnRenderedCamera(MapLibreController owner, in MapCameraState rendered, in MapEdgeInsets renderedPadding = default)
    {
        if (!_hasBaseline)
        {
            _lastEmittedCamera = rendered;
            _lastEmittedPadding = renderedPadding;
            _hasBaseline = true;
            return;
        }

        bool centerChanged =
            Math.Abs(rendered.Center.Latitude - _lastEmittedCamera.Center.Latitude) > 1e-7 ||
            Math.Abs(rendered.Center.Longitude - _lastEmittedCamera.Center.Longitude) > 1e-7;
        bool zoomChanged = Math.Abs(rendered.Zoom - _lastEmittedCamera.Zoom) > 1e-5;
        bool bearingChanged = Math.Abs(rendered.Bearing - _lastEmittedCamera.Bearing) > 1e-4;
        bool pitchChanged = Math.Abs(rendered.Pitch - _lastEmittedCamera.Pitch) > 1e-4;
        bool paddingChanged = renderedPadding.DiffersFrom(in _lastEmittedPadding);

        if (!centerChanged && !zoomChanged && !bearingChanged && !pitchChanged && !paddingChanged)
        {
            _lastEmittedCamera = rendered;
            _lastEmittedPadding = renderedPadding;
            return;
        }

        MapCameraChangeOrigin origin = (_isUserGestureHeld || _endingPendingRender || _hasPendingInteractiveDelta || _isAnimatedUserTransitionActive)
            ? MapCameraChangeOrigin.UserGesture
            : MapCameraChangeOrigin.Programmatic;

        _lastEmittedCamera = rendered;
        _lastEmittedPadding = renderedPadding;
        _awaitingDeltaRender = false;

        if (!_moveOpen)
        {
            _moveOpen = true;
            _activeOrigin = origin;
            owner.DispatchMoveStarted(new MapLibreCameraEvent(rendered, _activeOrigin));
        }

        var ev = new MapLibreCameraEvent(rendered, _activeOrigin);
        if (zoomChanged && !_zoomOpen)
        {
            _zoomOpen = true;
            owner.DispatchZoomStarted(ev);
        }

        if (bearingChanged && !_rotateOpen)
        {
            _rotateOpen = true;
            owner.DispatchRotateStarted(ev);
        }

        if (pitchChanged && !_pitchOpen)
        {
            _pitchOpen = true;
            owner.DispatchPitchStarted(ev);
        }

        owner.DispatchMoved(ev);
        if (zoomChanged)
        {
            owner.DispatchZoomed(ev);
        }

        if (bearingChanged)
        {
            owner.DispatchRotated(ev);
        }

        if (pitchChanged)
        {
            owner.DispatchPitched(ev);
        }

        if (_hasPendingInteractiveDelta)
        {
            _hasPendingInteractiveDelta = false;
            if (!_isUserGestureHeld && !_isProgrammaticTransitionActive && !_isAnimatedUserTransitionActive)
            {
                _shouldCloseOnFlush = true;
            }
        }

        if (_hasPendingProgrammaticImmediate)
        {
            _hasPendingProgrammaticImmediate = false;
            if (!_isUserGestureHeld && !_isProgrammaticTransitionActive && !_isAnimatedUserTransitionActive)
            {
                _shouldCloseOnFlush = true;
            }
        }
    }

    internal void FlushPostAcquire(MapLibreController owner, bool frameAcquired)
    {
        if (frameAcquired)
        {
            _awaitingDeltaRender = false;
            _hasPendingInteractiveDelta = false;
            _hasPendingProgrammaticImmediate = false;
        }

        bool closeEndingGesture = _endingPendingRender && (frameAcquired || _latchedMapIdle || _latchedCameraDidChange);
        bool closeAnimatedUser = _isAnimatedUserTransitionActive && (_latchedCameraDidChange || _latchedMapIdle) && !_isUserGestureHeld;
        bool closeProgrammatic = _isProgrammaticTransitionActive && (_latchedCameraDidChange || _latchedMapIdle) && !_isUserGestureHeld;
        bool closeIdle = _latchedMapIdle && !_isUserGestureHeld && _moveOpen;
        bool closeDiscrete = _shouldCloseOnFlush && !_isUserGestureHeld && !_isProgrammaticTransitionActive && !_isAnimatedUserTransitionActive;

        _latchedCameraDidChange = false;
        _latchedMapIdle = false;
        _shouldCloseOnFlush = false;

        if (closeEndingGesture || closeAnimatedUser || closeProgrammatic || closeIdle || closeDiscrete)
        {
            _endingPendingRender = false;
            _isAnimatedUserTransitionActive = false;
            _isProgrammaticTransitionActive = false;
            CloseOpenAxes(owner);
        }
    }

    private void CloseOpenAxes(MapLibreController owner)
    {
        if (!_moveOpen && !_zoomOpen && !_rotateOpen && !_pitchOpen)
        {
            return;
        }

        var ev = new MapLibreCameraEvent(_lastEmittedCamera, _activeOrigin);
        bool zoomWasOpen = _zoomOpen;
        bool rotateWasOpen = _rotateOpen;
        bool pitchWasOpen = _pitchOpen;
        bool moveWasOpen = _moveOpen;

        _zoomOpen = false;
        _rotateOpen = false;
        _pitchOpen = false;
        _moveOpen = false;

        if (zoomWasOpen)
        {
            owner.DispatchZoomEnded(ev);
        }

        if (rotateWasOpen)
        {
            owner.DispatchRotateEnded(ev);
        }

        if (pitchWasOpen)
        {
            owner.DispatchPitchEnded(ev);
        }

        if (moveWasOpen)
        {
            owner.DispatchMoveEnded(ev);
        }
    }

    private void EnsureBaseline(in MapCameraState camera)
    {
        if (!_hasBaseline)
        {
            _lastEmittedCamera = camera;
            _hasBaseline = true;
        }
    }
}
