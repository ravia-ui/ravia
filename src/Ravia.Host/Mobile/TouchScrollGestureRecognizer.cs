namespace Ravia.Host;

/// <summary>
/// Zero-GC mobile touch gesture recognizer disambiguating taps from scroll drags and estimating
/// fling inertia velocity. Fires immediate <see cref="PointerEventKind.Down"/> for responsive press
/// visuals, cancels via <see cref="FrameLoopController.HandlePointerCancel"/> once touch slop is
/// exceeded, and defers mobile native <c>&lt;TextInput&gt;</c> activation until non-drag tap release.
/// </summary>
public sealed class TouchScrollGestureRecognizer
{
    /// <summary>Default logical-point touch movement threshold separating tap from scroll drag.</summary>
    public const float DefaultTouchSlopPt = 8f;

    /// <summary>Minimum logical-point/second release velocity required to launch a touch fling.</summary>
    public const float MinFlingVelocityPtPerSec = 80f;

    /// <summary>Maximum clamped fling velocity in logical points per second.</summary>
    public const float MaxFlingVelocityPtPerSec = 10_000f;

    private const float VelocitySmoothingAlpha = 0.45f;

    private readonly FrameLoopController _controller;
    private readonly NativeTextInputOverlayCoordinator? _overlayCoordinator;
    private readonly float _touchSlopSq;

    private bool _hasActivePointer;
    private int _activePointerId;
    private bool _isDragging;
    private bool _arrestedScrollMomentum;
    private float _downX;
    private float _downY;
    private float _lastX;
    private float _lastY;
    private double _lastTimestamp;
    private float _velocityX;
    private float _velocityY;

    // Inline 2-finger pinch/scale/rotate state (0 B GC).
    private bool _hasSecondPointer;
    private int _secondPointerId;
    private float _secondX;
    private float _secondY;
    private bool _isPinching, _yielded;
    private float _pinchInitialDist;
    private float _pinchInitialAngle;
    private float _pinchLastFocalX;
    private float _pinchLastFocalY;
    private float _pinchLastScale = 1f;
    private float _pinchLastRotation;

    /// <summary>Creates a <see cref="TouchScrollGestureRecognizer"/> bound to <paramref name="controller"/>.</summary>
    public TouchScrollGestureRecognizer(
        FrameLoopController controller,
        NativeTextInputOverlayCoordinator? overlayCoordinator = null,
        float touchSlopPt = DefaultTouchSlopPt)
    {
        ArgumentNullException.ThrowIfNull(controller);
        _controller = controller;
        _overlayCoordinator = overlayCoordinator;
        float safeSlop = float.IsFinite(touchSlopPt) && touchSlopPt > 0f ? touchSlopPt : DefaultTouchSlopPt;
        _touchSlopSq = safeSlop * safeSlop;
    }

    /// <summary>True while a primary touch finger is currently in contact.</summary>
    public bool HasActivePointer => _hasActivePointer;

    /// <summary>Platform pointer identifier of the active primary touch finger, or <c>-1</c> when idle.</summary>
    public int ActivePointerId => _hasActivePointer ? _activePointerId : -1;

    /// <summary>True once the active touch sequence crossed touch slop into scroll-drag mode.</summary>
    public bool IsDragging => _isDragging;

    /// <summary>True while a 2-finger multi-touch pinch/scale/rotate gesture is active.</summary>
    public bool IsPinching => _isPinching;

    /// <summary>Processes a raw <see cref="TouchInputEvent"/> with 0 B GC allocation.</summary>
    public bool ProcessTouch(in TouchInputEvent e)
    {
        if (_controller.FilterTouch(in e)) return true;
        _controller.SetActiveTouchRecognizer(this);
        if (RaviaDiagnosticsRegistry.IsSupported)
        {
            if (_controller.HandleTouchEvent(in e))
            {
                Reset();
                return true;
            }
        }

        switch (e.Kind)
        {
            case TouchEventKind.Down:
                return HandleDown(in e);
            case TouchEventKind.Move:
                return HandleMove(in e);
            case TouchEventKind.Up:
                return HandleUp(in e);
            case TouchEventKind.Cancel:
                return HandleCancel(in e);
            default:
                return false;
        }
    }

    /// <summary>Resets any in-flight touch gesture (e.g., on background transition).</summary>
    public void Reset()
    {
        if (!_hasActivePointer && !_hasSecondPointer && !_isPinching && !_arrestedScrollMomentum)
        {
            return;
        }

        bool wasArrested = _arrestedScrollMomentum;
        if (_isPinching)
        {
            var cancelPinch = new PinchInputEvent(
                GesturePhase.Cancelled,
                _pinchLastFocalX,
                _pinchLastFocalY,
                scaleDelta: 1f,
                rotationDeltaRadians: 0f,
                modality: InputModality.Touch,
                cumulativeScale: _pinchLastScale,
                cumulativeRotationRadians: _pinchLastRotation);
            _ = _controller.HandlePinchEvent(in cancelPinch);
        }

        _hasActivePointer = false;
        _hasSecondPointer = false;
        _isPinching = false;
        _isDragging = false;
        _arrestedScrollMomentum = false;
        _velocityX = 0f;
        _velocityY = 0f;
        _pinchLastScale = 1f;
        _pinchLastRotation = 0f;
        if (wasArrested)
        {
            var cancelScroll = new PointerInputEvent(
                PointerEventKind.Scroll,
                x: _lastX,
                y: _lastY,
                scrollPhase: ScrollPhase.Cancelled,
                precise: true,
                modality: InputModality.Touch);
            _ = _controller.HandlePointerEvent(in cancelScroll);
        }

        _ = _controller.HandlePointerCancel();

        if (_overlayCoordinator is not null)
        {
            _overlayCoordinator.NotifyTouchPromotedToDragOrCancel();
            _overlayCoordinator.SuppressActivationDuringTouch = false;
        }
    }

    private bool HandleDown(in TouchInputEvent e)
    {
        if (_hasActivePointer)
        {
            if (_hasSecondPointer || e.PointerId == _activePointerId)
            {
                return false;
            }

            // Second finger touched down: promote into 2-finger pinch (highest precedence) when a
            // pinch target exists at the midpoint; otherwise ignore stray secondary touches so
            // single-finger scroll/tap on non-pinchable surfaces continues uninterrupted.
            float dx = e.X - _lastX;
            float dy = e.Y - _lastY;
            float focalX = (_lastX + e.X) * 0.5f;
            float focalY = (_lastY + e.Y) * 0.5f;
            var began = new PinchInputEvent(
                GesturePhase.Began,
                focalX,
                focalY,
                scaleDelta: 1f,
                rotationDeltaRadians: 0f,
                deltaX: 0f,
                deltaY: 0f,
                modality: InputModality.Touch,
                cumulativeScale: 1f,
                cumulativeRotationRadians: 0f);
            if (!_controller.HandlePinchEvent(in began))
            {
                return false;
            }

            _hasSecondPointer = true;
            _secondPointerId = e.PointerId;
            _secondX = e.X;
            _secondY = e.Y;

            if (_isDragging || _arrestedScrollMomentum)
            {
                _isDragging = false;
                _arrestedScrollMomentum = false;
                var cancelScroll = new PointerInputEvent(
                    PointerEventKind.Scroll,
                    x: _lastX,
                    y: _lastY,
                    scrollPhase: ScrollPhase.Cancelled,
                    precise: true,
                    modality: InputModality.Touch);
                _ = _controller.HandlePointerEvent(in cancelScroll);
            }

            _pinchInitialDist = MathF.Max(1f, MathF.Sqrt((dx * dx) + (dy * dy)));
            _pinchInitialAngle = MathF.Atan2(dy, dx);
            _pinchLastFocalX = focalX;
            _pinchLastFocalY = focalY;
            _pinchLastScale = 1f;
            _pinchLastRotation = 0f;
            _isPinching = true;
            return true;
        }

        _yielded = false;
        _hasActivePointer = true;
        _activePointerId = e.PointerId;
        _isDragging = false;
        _arrestedScrollMomentum = false;
        _downX = e.X;
        _downY = e.Y;
        _lastX = e.X;
        _lastY = e.Y;
        _lastTimestamp = e.TimestampSeconds;
        _velocityX = 0f;
        _velocityY = 0f;

        if (_overlayCoordinator is not null)
        {
            _overlayCoordinator.NotifyTouchDownBegin();
        }

        if (_controller.HandleTouchDownStopScrollMomentum(e.X, e.Y))
        {
            _arrestedScrollMomentum = true;
            return true;
        }

        var down = new PointerInputEvent(
            PointerEventKind.Down,
            x: e.X,
            y: e.Y,
            button: PointerButton.Primary,
            clickCount: 1,
            modality: InputModality.Touch);
        return _controller.HandlePointerEvent(in down) || _controller.IsDirty;
    }

    private bool HandleMove(in TouchInputEvent e)
    {
        if (_isPinching)
        {
            if (e.PointerId == _activePointerId)
            {
                _lastX = e.X;
                _lastY = e.Y;
            }
            else if (_hasSecondPointer && e.PointerId == _secondPointerId)
            {
                _secondX = e.X;
                _secondY = e.Y;
            }
            else
            {
                return false;
            }

            float pdx = _secondX - _lastX;
            float pdy = _secondY - _lastY;
            float dist = MathF.Max(1f, MathF.Sqrt((pdx * pdx) + (pdy * pdy)));
            float cumulativeScale = Math.Clamp(dist / _pinchInitialDist, 0.01f, 100f);
            float scaleDelta = Math.Clamp(cumulativeScale / MathF.Max(0.01f, _pinchLastScale), 0.01f, 100f);
            float angle = MathF.Atan2(pdy, pdx);
            float cumulativeRotation = WrapAngleRadians(angle - _pinchInitialAngle);
            float rotationDelta = WrapAngleRadians(cumulativeRotation - _pinchLastRotation);
            float focalX = (_lastX + _secondX) * 0.5f;
            float focalY = (_lastY + _secondY) * 0.5f;
            float focalDx = focalX - _pinchLastFocalX;
            float focalDy = focalY - _pinchLastFocalY;

            _pinchLastFocalX = focalX;
            _pinchLastFocalY = focalY;
            _pinchLastScale = cumulativeScale;
            _pinchLastRotation = cumulativeRotation;

            var changed = new PinchInputEvent(
                GesturePhase.Changed,
                focalX,
                focalY,
                scaleDelta: scaleDelta,
                rotationDeltaRadians: rotationDelta,
                deltaX: focalDx,
                deltaY: focalDy,
                modality: InputModality.Touch,
                cumulativeScale: cumulativeScale,
                cumulativeRotationRadians: cumulativeRotation);
            return _controller.HandlePinchEvent(in changed) || _controller.IsDirty;
        }

        if (!_hasActivePointer || e.PointerId != _activePointerId)
        {
            return false;
        }

        float dx = e.X - _lastX;
        float dy = e.Y - _lastY;
        double dt = e.TimestampSeconds - _lastTimestamp;
        if (dt > 0.0005 && dt < 0.25 && double.IsFinite(dt))
        {
            float instVx = (float)(dx / dt);
            float instVy = (float)(dy / dt);
            _velocityX = _isDragging
                ? (_velocityX * (1f - VelocitySmoothingAlpha)) + (instVx * VelocitySmoothingAlpha)
                : instVx;
            _velocityY = _isDragging
                ? (_velocityY * (1f - VelocitySmoothingAlpha)) + (instVy * VelocitySmoothingAlpha)
                : instVy;
        }

        _lastX = e.X;
        _lastY = e.Y;
        _lastTimestamp = e.TimestampSeconds;

        if (!_isDragging)
        {
            if (_arrestedScrollMomentum)
            {
                float arrestDx = e.X - _downX;
                float arrestDy = e.Y - _downY;
                float resumeSlopSq = MathF.Min(_touchSlopSq, 16f);
                if ((arrestDx * arrestDx) + (arrestDy * arrestDy) < resumeSlopSq)
                {
                    return false;
                }

                _arrestedScrollMomentum = false;
                _isDragging = true;
                var resumeScroll = new PointerInputEvent(
                    PointerEventKind.Scroll,
                    x: e.X,
                    y: e.Y,
                    scrollDeltaX: arrestDx,
                    scrollDeltaY: arrestDy,
                    scrollPhase: ScrollPhase.Began,
                    precise: true,
                    modality: InputModality.Touch);
                return _controller.HandlePointerEvent(in resumeScroll) || _controller.IsDirty;
            }

            if (_controller.HasActiveEdgePan ||
                _controller.HasActiveHorizontalPan ||
                _controller.HasActivePan ||
                _controller.HasActiveDrag ||
                _controller.HasRawPointerMoveCapture)
            {
                var rawDrag = new PointerInputEvent(PointerEventKind.Move, x: e.X, y: e.Y, modality: InputModality.Touch);
                return _controller.HandlePointerEvent(in rawDrag) || _controller.IsDirty;
            }

            float totalDx = e.X - _downX;
            float totalDy = e.Y - _downY;
            float distanceSq = totalDx * totalDx + totalDy * totalDy;
            if (!_yielded && _controller.PendingView && distanceSq > 16)
            {
                var offer = new PointerInputEvent(PointerEventKind.Move, x: e.X, y: e.Y, modality: InputModality.Touch);
                bool accepted = _controller.HandlePointerEvent(in offer);
                if (_controller.HasRawPointerMoveCapture) return accepted || _controller.IsDirty;
                _yielded = true;
                _ = _controller.HandlePointerCancel();
                _overlayCoordinator?.NotifyTouchPromotedToDragOrCancel();
            }
            if (distanceSq < _touchSlopSq)
            {
                if (_yielded) return true;
                var move = new PointerInputEvent(PointerEventKind.Move, x: e.X, y: e.Y, modality: InputModality.Touch);
                return _controller.HandlePointerEvent(in move) || _controller.IsDirty;
            }

            // Disambiguator precedence before ScrollView promotion: EdgePan > PanEager / Draggable > HorizontalPan.
            if (_controller.PendingView || _controller.HasPendingEdgePan ||
                _controller.HasPendingEagerPan ||
                _controller.HasPendingDrag ||
                _controller.HasPendingHorizontalPan)
            {
                var panMove = new PointerInputEvent(PointerEventKind.Move, x: e.X, y: e.Y, modality: InputModality.Touch);
                bool panHandled = _controller.HandlePointerEvent(in panMove);
                if (_controller.HasRawPointerMoveCapture || _controller.HasActiveEdgePan ||
                    _controller.HasActivePan ||
                    _controller.HasActiveDrag ||
                    _controller.HasActiveHorizontalPan)
                {
                    return panHandled || _controller.IsDirty;
                }
            }

            // Crossed touch slop: cancel press/capture without click, revert tentative custom IME focus, then start scroll drag.
            _isDragging = true;
            if (!_yielded)
            {
                _ = _controller.HandlePointerCancel();
                _overlayCoordinator?.NotifyTouchPromotedToDragOrCancel();
            }
            var scrollStart = new PointerInputEvent(
                PointerEventKind.Scroll,
                x: e.X,
                y: e.Y,
                scrollDeltaX: totalDx,
                scrollDeltaY: totalDy,
                scrollPhase: ScrollPhase.Began,
                precise: true,
                modality: InputModality.Touch);
            return _controller.HandlePointerEvent(in scrollStart) || _controller.IsDirty;
        }

        var scrollMove = new PointerInputEvent(
            PointerEventKind.Scroll,
            x: e.X,
            y: e.Y,
            scrollDeltaX: dx,
            scrollDeltaY: dy,
            scrollPhase: ScrollPhase.Changed,
            precise: true,
            modality: InputModality.Touch);
        return _controller.HandlePointerEvent(in scrollMove) || _controller.IsDirty;
    }

    private bool HandleUp(in TouchInputEvent e)
    {
        if (_isPinching)
        {
            if (e.PointerId != _activePointerId && (!_hasSecondPointer || e.PointerId != _secondPointerId))
            {
                return false;
            }

            _isPinching = false;
            _hasActivePointer = false;
            _hasSecondPointer = false;
            _isDragging = false;
            _velocityX = 0f;
            _velocityY = 0f;
            if (_overlayCoordinator is not null)
            {
                _overlayCoordinator.NotifyTouchPromotedToDragOrCancel();
                _overlayCoordinator.SuppressActivationDuringTouch = false;
            }

            var ended = new PinchInputEvent(
                GesturePhase.Ended,
                _pinchLastFocalX,
                _pinchLastFocalY,
                scaleDelta: 1f,
                rotationDeltaRadians: 0f,
                modality: InputModality.Touch,
                cumulativeScale: _pinchLastScale,
                cumulativeRotationRadians: _pinchLastRotation);
            _pinchLastScale = 1f;
            _pinchLastRotation = 0f;
            return _controller.HandlePinchEvent(in ended) || _controller.IsDirty;
        }

        if (!_hasActivePointer || e.PointerId != _activePointerId)
        {
            return false;
        }

        if (_yielded && !_isDragging)
        {
            _hasActivePointer = _yielded = false;
            if (_overlayCoordinator != null) _overlayCoordinator.SuppressActivationDuringTouch = false;
            return true;
        }
        bool wasDragging = _isDragging;
        bool wasArrested = _arrestedScrollMomentum;
        float releaseVx = _velocityX;
        float releaseVy = _velocityY;
        _hasActivePointer = false;
        _isDragging = false;
        _arrestedScrollMomentum = false;
        _velocityX = 0f;
        _velocityY = 0f;

        if (_overlayCoordinator is not null)
        {
            if (wasDragging || wasArrested)
            {
                _overlayCoordinator.NotifyTouchPromotedToDragOrCancel();
                _overlayCoordinator.SuppressActivationDuringTouch = false;
            }
            else
            {
                _overlayCoordinator.NotifyTouchTapCompleted();
            }
        }

        if (wasDragging || wasArrested)
        {
            var scrollEnd = new PointerInputEvent(
                PointerEventKind.Scroll,
                x: e.X,
                y: e.Y,
                scrollDeltaX: 0f,
                scrollDeltaY: 0f,
                scrollPhase: ScrollPhase.Ended,
                precise: true,
                modality: InputModality.Touch);
            bool handled = _controller.HandlePointerEvent(in scrollEnd);

            if (wasDragging)
            {
                float speedSq = (releaseVx * releaseVx) + (releaseVy * releaseVy);
                if (speedSq >= MinFlingVelocityPtPerSec * MinFlingVelocityPtPerSec)
                {
                    // Finger moving upward (negative Y velocity) increases positive vertical scroll offset.
                    float scrollVx = Math.Clamp(-releaseVx, -MaxFlingVelocityPtPerSec, MaxFlingVelocityPtPerSec);
                    float scrollVy = Math.Clamp(-releaseVy, -MaxFlingVelocityPtPerSec, MaxFlingVelocityPtPerSec);
                    handled |= _controller.HandleTouchFling(e.X, e.Y, scrollVx, scrollVy);
                }
            }

            return handled || _controller.IsDirty;
        }

        var up = new PointerInputEvent(
            PointerEventKind.Up,
            x: e.X,
            y: e.Y,
            button: PointerButton.Primary,
            clickCount: 1,
            modality: InputModality.Touch);
        bool upHandled = _controller.HandlePointerEvent(in up);
        _overlayCoordinator?.Sync();
        return upHandled || _controller.IsDirty;
    }

    private bool HandleCancel(in TouchInputEvent e)
    {
        if (_isPinching)
        {
            if (e.PointerId != _activePointerId && (!_hasSecondPointer || e.PointerId != _secondPointerId))
            {
                return false;
            }

            _isPinching = false;
            _hasActivePointer = false;
            _hasSecondPointer = false;
            _isDragging = false;
            _velocityX = 0f;
            _velocityY = 0f;
            if (_overlayCoordinator is not null)
            {
                _overlayCoordinator.NotifyTouchPromotedToDragOrCancel();
                _overlayCoordinator.SuppressActivationDuringTouch = false;
            }

            var cancelled = new PinchInputEvent(
                GesturePhase.Cancelled,
                _pinchLastFocalX,
                _pinchLastFocalY,
                scaleDelta: 1f,
                rotationDeltaRadians: 0f,
                modality: InputModality.Touch,
                cumulativeScale: _pinchLastScale,
                cumulativeRotationRadians: _pinchLastRotation);
            _pinchLastScale = 1f;
            _pinchLastRotation = 0f;
            return _controller.HandlePinchEvent(in cancelled) || _controller.IsDirty;
        }

        if (!_hasActivePointer || e.PointerId != _activePointerId)
        {
            return false;
        }

        bool wasDragging = _isDragging;
        bool wasArrested = _arrestedScrollMomentum;
        _hasActivePointer = false;
        _isDragging = false;
        _arrestedScrollMomentum = false;
        _velocityX = 0f;
        _velocityY = 0f;

        bool handled;
        if (wasDragging || wasArrested)
        {
            var cancelScroll = new PointerInputEvent(
                PointerEventKind.Scroll,
                x: e.X,
                y: e.Y,
                scrollPhase: ScrollPhase.Cancelled,
                precise: true,
                modality: InputModality.Touch);
            handled = _controller.HandlePointerEvent(in cancelScroll);
        }
        else
        {
            handled = _controller.HandlePointerCancel();
        }

        if (_overlayCoordinator is not null)
        {
            _overlayCoordinator.NotifyTouchPromotedToDragOrCancel();
            _overlayCoordinator.SuppressActivationDuringTouch = false;
        }

        return handled || _controller.IsDirty;
    }

    private static float WrapAngleRadians(float radians)
    {
        while (radians > MathF.PI)
        {
            radians -= MathF.Tau;
        }

        while (radians < -MathF.PI)
        {
            radians += MathF.Tau;
        }

        return radians;
    }
}
