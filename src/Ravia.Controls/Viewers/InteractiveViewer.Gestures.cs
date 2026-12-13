namespace Ravia.Controls;

/// <summary>Motion phase of an <see cref="InteractiveViewer"/>.</summary>
internal enum ViewerMotion : byte
{
    Idle = 0,
    Gesture = 1,
    Inertia = 2,
    Zoom = 3,
}

/// <summary>Pinch / pan / wheel / double-tap / keyboard handling and spring-driven motion of <see cref="InteractiveViewer"/>.</summary>
public sealed partial class InteractiveViewer
{
    private const float KeyPanStepPt = 40f;
    private const float KeyZoomFactor = 1.25f;

    private ViewerMotion _mode;
    private bool _gestureActive;
    private bool _pinching;
    private bool _panning;
    private bool _stopSprings;
    private bool _kickPending;
    private float _kickFromX;
    private float _kickFromY;
    private float _kickTargetX;
    private float _kickTargetY;
    private float _kickVelX;
    private float _kickVelY;
    private bool _zoomPending;
    private bool _rendering;
    private ViewerTransform _zoomFrom;
    private ViewerTransform _zoomTo;

    /// <inheritdoc />
    public override bool AcceptsWheel(int slotId) => AcceptsWheel(slotId, KeyModifiers.None);

    /// <inheritdoc />
    public override bool AcceptsWheel(int slotId, KeyModifiers modifiers)
    {
        if (slotId != ViewerSlotId)
        {
            return false;
        }

        return (modifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0
            ? ScaleEnabled
            : PanEnabled && CanPan;
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (slotId != ViewerSlotId)
        {
            return;
        }

        switch (e.Kind)
        {
            case UiEventKind.PinchStart:
                if (ScaleEnabled)
                {
                    BeginGesture();
                    _pinching = true;
                }

                break;

            case UiEventKind.PinchUpdate:
                if (_pinching)
                {
                    HandlePinchUpdate(in e);
                }

                break;

            case UiEventKind.PinchEnd:
                if (_pinching)
                {
                    _pinching = false;
                    if (!_panning)
                    {
                        Release(0f, 0f, withInertia: false);
                    }
                }

                break;

            case UiEventKind.PanStart:
                if (PanEnabled)
                {
                    BeginGesture();
                    _panning = true;
                }

                break;

            case UiEventKind.PanUpdate:
                if (_panning && !_pinching)
                {
                    ApplyPanDelta(e.DeltaX, e.DeltaY);
                }

                break;

            case UiEventKind.PanEnd:
                if (_panning)
                {
                    _panning = false;
                    if (!_pinching)
                    {
                        bool cancelled = e.IsRepeat;
                        Release(cancelled ? 0f : e.VelocityX, cancelled ? 0f : e.VelocityY, withInertia: InertiaEnabled && !cancelled);
                    }
                }

                break;

            case UiEventKind.DoubleTap:
                HandleDoubleTap(e.PointerX, e.PointerY);
                break;

            case UiEventKind.Wheel:
                HandleWheel(in e);
                break;

            case UiEventKind.KeyDown:
                HandleKey((KeyCode)e.KeyCode);
                break;
        }
    }

    private void BeginGesture()
    {
        _gestureActive = true;
        if (_mode is ViewerMotion.Inertia or ViewerMotion.Zoom)
        {
            _stopSprings = true;
        }

        _kickPending = false;
        _zoomPending = false;
        _mode = ViewerMotion.Gesture;
        Invalidate();
    }

    private void HandlePinchUpdate(in UiEvent e)
    {
        GetLocal(e.PointerX, e.PointerY, out float fx, out float fy);
        float k = float.IsFinite(e.Scale) && e.Scale > 0f ? e.Scale : 1f;
        ViewerTransform next = ViewerTransformMath.ZoomAbout(in _t, _t.Scale * k, fx, fy, SafeMinScale, SafeMaxScale);
        _t = next;
        if (PanEnabled && (e.DeltaX != 0f || e.DeltaY != 0f))
        {
            ApplyPanDelta(e.DeltaX, e.DeltaY);
        }
        else
        {
            Invalidate();
        }
    }

    private void ApplyPanDelta(float dx, float dy)
    {
        GetBounds(_t.Scale, out float minX, out float maxX, out float minY, out float maxY);
        float tx = minX == maxX ? minX : ViewerTransformMath.RubberBand(_t.TranslateX, float.IsFinite(dx) ? dx : 0f, minX, maxX);
        float ty = minY == maxY ? minY : ViewerTransformMath.RubberBand(_t.TranslateY, float.IsFinite(dy) ? dy : 0f, minY, maxY);
        _t = new ViewerTransform(_t.Scale, tx, ty);
        Invalidate();
    }

    private void Release(float vx, float vy, bool withInertia)
    {
        _gestureActive = false;
        withInertia &= !_reducedMotion;
        GetBounds(_t.Scale, out float minX, out float maxX, out float minY, out float maxY);
        float tx = ViewerTransformMath.ProjectInertia(_t.TranslateX, withInertia ? vx : 0f, minX, maxX, out float evx);
        float ty = ViewerTransformMath.ProjectInertia(_t.TranslateY, withInertia ? vy : 0f, minY, maxY, out float evy);
        bool moveX = MathF.Abs(tx - _t.TranslateX) > 0.25f || MathF.Abs(evx) > 2f;
        bool moveY = MathF.Abs(ty - _t.TranslateY) > 0.25f || MathF.Abs(evy) > 2f;
        if ((!moveX && !moveY) || _reducedMotion)
        {
            _t = new ViewerTransform(_t.Scale, tx, ty);
            _mode = ViewerMotion.Idle;
            OnInteractionEnd.Invoke(_t);
            Invalidate();
            return;
        }

        _kickPending = true;
        _kickFromX = _t.TranslateX;
        _kickFromY = _t.TranslateY;
        _kickTargetX = tx;
        _kickTargetY = ty;
        _kickVelX = evx;
        _kickVelY = evy;
        _mode = ViewerMotion.Inertia;
        OnInteractionEnd.Invoke(new ViewerTransform(_t.Scale, tx, ty));
        Invalidate();
    }

    private void HandleDoubleTap(float pointerX, float pointerY)
    {
        if (!ScaleEnabled || DoubleTapScale <= SafeMinScale + 0.01f || _gestureActive)
        {
            return;
        }

        GetLocal(pointerX, pointerY, out float fx, out float fy);
        bool zoomedIn = _t.Scale > ResetScale + 0.01f;
        float target = zoomedIn ? ResetScale : DoubleTapScale;
        StartZoom(ViewerTransformMath.ZoomAbout(in _t, target, fx, fy, SafeMinScale, SafeMaxScale), animated: true);
    }

    private void HandleWheel(in UiEvent e)
    {
        bool zoom = ((KeyModifiers)e.Modifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0;
        if (zoom)
        {
            if (!ScaleEnabled || !float.IsFinite(e.ScrollDeltaY) || MathF.Abs(e.ScrollDeltaY) < 1e-4f)
            {
                return;
            }

            float sensitivity = float.IsFinite(WheelZoomSensitivity) && WheelZoomSensitivity > 0f ? WheelZoomSensitivity : 0.002f;
            float k = MathF.Exp(Math.Clamp(e.ScrollDeltaY * sensitivity, -1f, 1f));
            GetLocal(e.PointerX, e.PointerY, out float fx, out float fy);
            StopMotion();
            _t = ClampTransform(ViewerTransformMath.ZoomAbout(in _t, _t.Scale * k, fx, fy, SafeMinScale, SafeMaxScale));
            OnInteractionEnd.Invoke(_t);
            Invalidate();
            return;
        }

        if (!PanEnabled || !CanPan)
        {
            return;
        }

        StopMotion();
        float dx = float.IsFinite(e.ScrollDeltaX) ? e.ScrollDeltaX : 0f;
        float dy = float.IsFinite(e.ScrollDeltaY) ? e.ScrollDeltaY : 0f;
        _t = ClampTransform(new ViewerTransform(_t.Scale, _t.TranslateX + dx, _t.TranslateY + dy));
        Invalidate();
    }

    private void HandleKey(KeyCode key)
    {
        switch (key)
        {
            case KeyCode.Equal when ScaleEnabled:
                ZoomAboutCenter(_t.Scale * KeyZoomFactor);
                break;
            case KeyCode.Minus when ScaleEnabled:
                ZoomAboutCenter(_t.Scale / KeyZoomFactor);
                break;
            case KeyCode.Digit0:
                StartZoom(ResetTarget(), animated: true);
                break;
            case KeyCode.Left when PanEnabled:
                PanTo(KeyPanStepPt, 0f, animated: false);
                break;
            case KeyCode.Right when PanEnabled:
                PanTo(-KeyPanStepPt, 0f, animated: false);
                break;
            case KeyCode.Up when PanEnabled:
                PanTo(0f, KeyPanStepPt, animated: false);
                break;
            case KeyCode.Down when PanEnabled:
                PanTo(0f, -KeyPanStepPt, animated: false);
                break;
        }
    }

    private void ZoomAboutCenter(float scale) =>
        StartZoom(ViewerTransformMath.ZoomAbout(in _t, scale, _vpW * 0.5f, _vpH * 0.5f, SafeMinScale, SafeMaxScale), animated: true);

    private ViewerTransform ResetTarget() => new(ResetScale, 0f, 0f);

    private void PanTo(float dx, float dy, bool animated) =>
        StartZoom(new ViewerTransform(_t.Scale, _t.TranslateX + dx, _t.TranslateY + dy), animated);

    private void StartZoom(in ViewerTransform requested, bool animated)
    {
        if (_gestureActive)
        {
            return;
        }

        ViewerTransform end = ClampTransform(requested);
        if (_mode is ViewerMotion.Inertia or ViewerMotion.Zoom)
        {
            _stopSprings = true;
        }

        _kickPending = false;
        if (!animated || _reducedMotion)
        {
            _zoomPending = false;
            _t = end;
            _mode = ViewerMotion.Idle;
            OnInteractionEnd.Invoke(_t);
            Invalidate();
            return;
        }

        _zoomFrom = _t;
        _zoomTo = end;
        _zoomPending = true;
        _mode = ViewerMotion.Zoom;
        OnInteractionEnd.Invoke(end);
        Invalidate();
    }

    private void StopMotion()
    {
        if (_mode is ViewerMotion.Inertia or ViewerMotion.Zoom)
        {
            _stopSprings = true;
            _mode = ViewerMotion.Idle;
        }

        _kickPending = false;
        _zoomPending = false;
    }

    private void ConsumeControllerCommands()
    {
        if (_attachedController is not { PendingCommandCount: > 0 } controller)
        {
            return;
        }

        while (controller.TryDequeue(out ViewerCommand cmd))
        {
            switch (cmd.Kind)
            {
                case ViewerCommandKind.Reset:
                    StartZoom(ResetTarget(), cmd.Animated);
                    break;
                case ViewerCommandKind.ZoomTo:
                    float fx = float.IsFinite(cmd.A) ? cmd.A : _vpW * 0.5f;
                    float fy = float.IsFinite(cmd.B) ? cmd.B : _vpH * 0.5f;
                    ViewerTransform basis = _mode == ViewerMotion.Zoom ? _zoomTo : _t;
                    StartZoom(ViewerTransformMath.ZoomAbout(in basis, cmd.Scale, fx, fy, SafeMinScale, SafeMaxScale), cmd.Animated);
                    break;
                case ViewerCommandKind.PanBy:
                    ViewerTransform from = _mode == ViewerMotion.Zoom ? _zoomTo : _t;
                    StartZoom(new ViewerTransform(from.Scale, from.TranslateX + cmd.A, from.TranslateY + cmd.B), cmd.Animated);
                    break;
            }
        }
    }

    private void AdvanceMotion(scoped ref FrameBuilder b, ComponentId selfId)
    {
        if (_stopSprings)
        {
            _stopSprings = false;
            b.SetSpringValue(selfId, SpringXKey, _t.TranslateX, in InertiaSpring);
            b.SetSpringValue(selfId, SpringYKey, _t.TranslateY, in InertiaSpring);
            b.SetSpringValue(selfId, SpringPKey, 1f, in ZoomSpring);
        }

        switch (_mode)
        {
            case ViewerMotion.Inertia:
                AdvanceInertia(ref b, selfId);
                break;
            case ViewerMotion.Zoom:
                AdvanceZoom(ref b, selfId);
                break;
            case ViewerMotion.Idle:
                _t = ClampTransform(_t);
                break;
        }
    }

    private void AdvanceInertia(scoped ref FrameBuilder b, ComponentId selfId)
    {
        if (_kickPending)
        {
            _kickPending = false;
            b.KickSpring(selfId, SpringXKey, _kickFromX, _kickTargetX, _kickVelX, in InertiaSpring);
            b.KickSpring(selfId, SpringYKey, _kickFromY, _kickTargetY, _kickVelY, in InertiaSpring);
        }

        GetBounds(_t.Scale, out float minX, out float maxX, out float minY, out float maxY);
        float x = SampleClamped(ref b, selfId, SpringXKey, _kickTargetX, minX, maxX, out bool animX);
        float y = SampleClamped(ref b, selfId, SpringYKey, _kickTargetY, minY, maxY, out bool animY);
        _t = new ViewerTransform(_t.Scale, x, y);
        if (!animX && !animY)
        {
            _t = new ViewerTransform(_t.Scale, _kickTargetX, _kickTargetY);
            _mode = ViewerMotion.Idle;
        }
    }

    /// <summary>Samples an inertia spring and hard-clamps it: on contact with a bound the spring is pinned there with 0 velocity.</summary>
    private static float SampleClamped(scoped ref FrameBuilder b, ComponentId selfId, uint key, float target, float min, float max, out bool animating)
    {
        float v = b.UseSpring(selfId, key, target, in InertiaSpring, out animating);
        if (v < min || v > max)
        {
            float bound = v < min ? min : max;
            b.SetSpringValue(selfId, key, bound, in InertiaSpring);
            animating = false;
            return bound;
        }

        return v;
    }

    private void AdvanceZoom(scoped ref FrameBuilder b, ComponentId selfId)
    {
        if (_zoomPending)
        {
            _zoomPending = false;
            b.SetSpringValue(selfId, SpringPKey, 0f, in ZoomSpring);
        }

        float p = b.UseSpring(selfId, SpringPKey, 1f, in ZoomSpring, out bool animating);
        _t = ViewerTransformMath.InterpolateZoom(in _zoomFrom, in _zoomTo, p);
        if (!animating)
        {
            _t = _zoomTo;
            _mode = ViewerMotion.Idle;
        }
    }

    private void Invalidate()
    {
        if (!_rendering)
        {
            StateHasChanged();
        }
    }

    private void GetLocal(float pointerX, float pointerY, out float x, out float y)
    {
        if (TryGetSettledLayoutBox(out LayoutBox box, ViewportKey))
        {
            x = pointerX - box.X;
            y = pointerY - box.Y;
        }
        else
        {
            x = pointerX;
            y = pointerY;
        }
    }
}
