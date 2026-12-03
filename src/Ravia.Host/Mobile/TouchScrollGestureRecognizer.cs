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
    private float _downX;
    private float _downY;
    private float _lastX;
    private float _lastY;
    private double _lastTimestamp;
    private float _velocityX;
    private float _velocityY;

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

    /// <summary>Processes a raw <see cref="TouchInputEvent"/> with 0 B GC allocation.</summary>
    public bool ProcessTouch(in TouchInputEvent e)
    {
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
        if (!_hasActivePointer)
        {
            return;
        }

        _hasActivePointer = false;
        _isDragging = false;
        _velocityX = 0f;
        _velocityY = 0f;
        if (_overlayCoordinator is not null)
        {
            _overlayCoordinator.SuppressActivationDuringTouch = false;
        }

        _ = _controller.HandlePointerCancel();
    }

    private bool HandleDown(in TouchInputEvent e)
    {
        // Track a single primary touch pointer cleanly; ignore secondary contacts.
        if (_hasActivePointer)
        {
            return false;
        }

        _hasActivePointer = true;
        _activePointerId = e.PointerId;
        _isDragging = false;
        _downX = e.X;
        _downY = e.Y;
        _lastX = e.X;
        _lastY = e.Y;
        _lastTimestamp = e.TimestampSeconds;
        _velocityX = 0f;
        _velocityY = 0f;

        if (_overlayCoordinator is not null)
        {
            _overlayCoordinator.SuppressActivationDuringTouch = true;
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
            if (_controller.HasActiveEdgePan || _controller.HasActiveHorizontalPan || _controller.HasRawPointerMoveCapture)
            {
                var rawDrag = new PointerInputEvent(PointerEventKind.Move, x: e.X, y: e.Y, modality: InputModality.Touch);
                return _controller.HandlePointerEvent(in rawDrag) || _controller.IsDirty;
            }

            float totalDx = e.X - _downX;
            float totalDy = e.Y - _downY;
            if ((totalDx * totalDx) + (totalDy * totalDy) < _touchSlopSq)
            {
                var move = new PointerInputEvent(PointerEventKind.Move, x: e.X, y: e.Y, modality: InputModality.Touch);
                return _controller.HandlePointerEvent(in move) || _controller.IsDirty;
            }

            // If a directional edge-pan or bidirectional horizontal-pan handler was armed on Down,
            // give it first opportunity to promote on the slop-crossing move before falling through to scroll promotion.
            if (_controller.HasPendingEdgePan || _controller.HasPendingHorizontalPan)
            {
                var panMove = new PointerInputEvent(PointerEventKind.Move, x: e.X, y: e.Y, modality: InputModality.Touch);
                bool panHandled = _controller.HandlePointerEvent(in panMove);
                if (_controller.HasActiveEdgePan || _controller.HasActiveHorizontalPan)
                {
                    return panHandled || _controller.IsDirty;
                }
            }

            // Crossed touch slop: cancel press/capture without click or focus loss, then start scroll drag.
            _isDragging = true;
            _ = _controller.HandlePointerCancel();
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
        if (!_hasActivePointer || e.PointerId != _activePointerId)
        {
            return false;
        }

        bool wasDragging = _isDragging;
        float releaseVx = _velocityX;
        float releaseVy = _velocityY;
        _hasActivePointer = false;
        _isDragging = false;
        _velocityX = 0f;
        _velocityY = 0f;

        if (_overlayCoordinator is not null)
        {
            _overlayCoordinator.SuppressActivationDuringTouch = false;
        }

        if (wasDragging)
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

            float speedSq = (releaseVx * releaseVx) + (releaseVy * releaseVy);
            if (speedSq >= MinFlingVelocityPtPerSec * MinFlingVelocityPtPerSec)
            {
                // Finger moving upward (negative Y velocity) increases positive vertical scroll offset.
                float scrollVx = Math.Clamp(-releaseVx, -MaxFlingVelocityPtPerSec, MaxFlingVelocityPtPerSec);
                float scrollVy = Math.Clamp(-releaseVy, -MaxFlingVelocityPtPerSec, MaxFlingVelocityPtPerSec);
                handled |= _controller.HandleTouchFling(e.X, e.Y, scrollVx, scrollVy);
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
        if (!_hasActivePointer || e.PointerId != _activePointerId)
        {
            return false;
        }

        bool wasDragging = _isDragging;
        _hasActivePointer = false;
        _isDragging = false;
        _velocityX = 0f;
        _velocityY = 0f;

        if (_overlayCoordinator is not null)
        {
            _overlayCoordinator.SuppressActivationDuringTouch = false;
        }

        if (wasDragging)
        {
            var cancelScroll = new PointerInputEvent(
                PointerEventKind.Scroll,
                x: e.X,
                y: e.Y,
                scrollPhase: ScrollPhase.Cancelled,
                precise: true,
                modality: InputModality.Touch);
            return _controller.HandlePointerEvent(in cancelScroll) || _controller.IsDirty;
        }

        return _controller.HandlePointerCancel() || _controller.IsDirty;
    }
}
