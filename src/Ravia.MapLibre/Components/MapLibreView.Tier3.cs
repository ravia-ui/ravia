using System.Diagnostics;

namespace Ravia.MapLibre;

public sealed partial class MapLibreView
{
    private const double KeyboardPanDurationMs = 200.0;
    private const double KeyboardRotateStepDegrees = 15.0;
    private const double KeyboardPitchStepDegrees = 10.0;
    private const double MaxInertiaHoldMilliseconds = 100.0;

    internal static Func<long>? TimestampProviderForTesting;

    private readonly MapLibrePopupHost _popupHost = new();
    internal MapLibrePopupHost PopupHost => _popupHost;
    private bool _isInertiaGlideActive;
    private long _lastPrimaryPanTimestamp;

    /// <summary>Enables kinetic pan fling / inertia glide after fast primary drags (default <c>true</c>).</summary>
    [Parameter]
    public bool InertiaEnabled { get; set; } = true;

    /// <summary>Optional inertia physics tuning parameters (defaults to <see cref="MapInertiaOptions.Default"/>).</summary>
    [Parameter]
    public MapInertiaOptions? InertiaOptions { get; set; }

    /// <summary>Enables keyboard navigation when the map holds keyboard focus (default <c>true</c>).</summary>
    [Parameter]
    public bool KeyboardEnabled { get; set; } = true;

    /// <summary>Logical pixel distance panned per arrow key press (default <c>100</c>).</summary>
    [Parameter]
    public float KeyboardPanStepPt { get; set; } = 100f;

    /// <summary>Raised on the UI thread when an observed offline region's download progress updates.</summary>
    [Parameter]
    public RaviaCallback<MapOfflineRegionStatusEvent> OnOfflineRegionStatusChanged { get; set; }

    /// <summary>Raised on the UI thread when an observed offline region resource download fails.</summary>
    [Parameter]
    public RaviaCallback<MapOfflineRegionErrorEvent> OnOfflineRegionError { get; set; }

    private static long GetCurrentTimestamp() =>
        TimestampProviderForTesting is not null ? TimestampProviderForTesting() : Stopwatch.GetTimestamp();

    private void CancelActiveInertiaGlide(MapLibreController controller)
    {
        if (_isInertiaGlideActive)
        {
            _isInertiaGlideActive = false;
            controller.CancelAnimations();
        }
    }

    private bool TryComputeInertiaDelta(MapLibreController controller, in UiEvent e, out MapLibreCameraDelta delta)
    {
        delta = default;
        if (!float.IsFinite(e.VelocityX) || !float.IsFinite(e.VelocityY))
        {
            return false;
        }

        if (_lastPrimaryPanTimestamp != 0)
        {
            long elapsedTicks = GetCurrentTimestamp() - _lastPrimaryPanTimestamp;
            double elapsedMs = elapsedTicks * (1000.0 / Stopwatch.Frequency);
            if (elapsedMs > MaxInertiaHoldMilliseconds)
            {
                return false;
            }
        }

        MapInertiaOptions opts = (InertiaOptions ?? MapInertiaOptions.Default).Sanitized();
        float speed = MathF.Sqrt((e.VelocityX * e.VelocityX) + (e.VelocityY * e.VelocityY));
        if (!float.IsFinite(speed) || speed < opts.MinSpeed)
        {
            return false;
        }

        float clampedSpeed = MathF.Min(speed, opts.MaxSpeed);
        float scale = clampedSpeed / speed;
        float vx = e.VelocityX * scale;
        float vy = e.VelocityY * scale;

        double durationSec = clampedSpeed / (opts.Deceleration * opts.Linearity);
        int durationMs = Math.Clamp((int)Math.Round(durationSec * 1000.0), 120, opts.MaxDurationMs);
        double effectiveSec = durationMs / 1000.0;

        double dx = vx * effectiveSec * opts.Linearity;
        double dy = vy * effectiveSec * opts.Linearity;

        double maxDim = Math.Max(256.0, Math.Max(controller.ViewportWidth, controller.ViewportHeight));
        double maxOffset = maxDim * 2.0;
        double dist = Math.Sqrt((dx * dx) + (dy * dy));
        if (dist < 1.0)
        {
            return false;
        }

        if (dist > maxOffset)
        {
            double clampScale = maxOffset / dist;
            dx *= clampScale;
            dy *= clampScale;
        }

        delta = new MapLibreCameraDelta(
            PanX: dx,
            PanY: dy,
            DurationMs: durationMs,
            UseEaseOut: true);
        return true;
    }

    private void HandleKeyDown(MapLibreController controller, in UiEvent e)
    {
        KeyCode key = (KeyCode)e.KeyCode;
        KeyModifiers mods = e.ModifierFlags;

        // Ignore Ctrl/Alt/Meta shortcut combinations so app/OS shortcuts never pan or zoom the map.
        if ((mods & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) != 0)
        {
            return;
        }

        if (key == KeyCode.Escape)
        {
            if (_popupHost.NotifyEscapePressed())
            {
                return;
            }

            _isInertiaGlideActive = false;
            controller.CancelAnimations();
            return;
        }

        if (!Interactive || !KeyboardEnabled)
        {
            return;
        }

        bool shift = (mods & KeyModifiers.Shift) != 0;
        double stepPt = float.IsFinite(KeyboardPanStepPt) && KeyboardPanStepPt > 0f ? KeyboardPanStepPt : 100.0;
        const int animMs = (int)KeyboardPanDurationMs;

        switch (key)
        {
            case KeyCode.Left:
                if (shift)
                {
                    if (DragRotateEnabled)
                    {
                        _isInertiaGlideActive = false;
                        var rotDelta = new MapLibreCameraDelta(BearingDelta: -KeyboardRotateStepDegrees, DurationMs: animMs, UseEaseOut: true);
                        controller.ApplyAnimatedUserDelta(in rotDelta);
                    }
                }
                else if (DragPanEnabled)
                {
                    _isInertiaGlideActive = false;
                    var panDelta = new MapLibreCameraDelta(PanX: stepPt, DurationMs: animMs, UseEaseOut: true);
                    controller.ApplyAnimatedUserDelta(in panDelta);
                }

                break;

            case KeyCode.Right:
                if (shift)
                {
                    if (DragRotateEnabled)
                    {
                        _isInertiaGlideActive = false;
                        var rotDelta = new MapLibreCameraDelta(BearingDelta: KeyboardRotateStepDegrees, DurationMs: animMs, UseEaseOut: true);
                        controller.ApplyAnimatedUserDelta(in rotDelta);
                    }
                }
                else if (DragPanEnabled)
                {
                    _isInertiaGlideActive = false;
                    var panDelta = new MapLibreCameraDelta(PanX: -stepPt, DurationMs: animMs, UseEaseOut: true);
                    controller.ApplyAnimatedUserDelta(in panDelta);
                }

                break;

            case KeyCode.Up:
                if (shift)
                {
                    if (DragRotateEnabled)
                    {
                        _isInertiaGlideActive = false;
                        var pitchDelta = new MapLibreCameraDelta(PitchDelta: KeyboardPitchStepDegrees, DurationMs: animMs, UseEaseOut: true);
                        controller.ApplyAnimatedUserDelta(in pitchDelta);
                    }
                }
                else if (DragPanEnabled)
                {
                    _isInertiaGlideActive = false;
                    var panDelta = new MapLibreCameraDelta(PanY: stepPt, DurationMs: animMs, UseEaseOut: true);
                    controller.ApplyAnimatedUserDelta(in panDelta);
                }

                break;

            case KeyCode.Down:
                if (shift)
                {
                    if (DragRotateEnabled)
                    {
                        _isInertiaGlideActive = false;
                        var pitchDelta = new MapLibreCameraDelta(PitchDelta: -KeyboardPitchStepDegrees, DurationMs: animMs, UseEaseOut: true);
                        controller.ApplyAnimatedUserDelta(in pitchDelta);
                    }
                }
                else if (DragPanEnabled)
                {
                    _isInertiaGlideActive = false;
                    var panDelta = new MapLibreCameraDelta(PanY: -stepPt, DurationMs: animMs, UseEaseOut: true);
                    controller.ApplyAnimatedUserDelta(in panDelta);
                }

                break;

            case KeyCode.Equal:
                if (ScrollZoomEnabled)
                {
                    _isInertiaGlideActive = false;
                    var zoomDelta = new MapLibreCameraDelta(ZoomDelta: shift ? 2.0 : 1.0, DurationMs: animMs, UseEaseOut: true);
                    controller.ApplyAnimatedUserDelta(in zoomDelta);
                }

                break;

            case KeyCode.Minus:
                if (ScrollZoomEnabled)
                {
                    _isInertiaGlideActive = false;
                    var zoomDelta = new MapLibreCameraDelta(ZoomDelta: shift ? -2.0 : -1.0, DurationMs: animMs, UseEaseOut: true);
                    controller.ApplyAnimatedUserDelta(in zoomDelta);
                }

                break;
        }
    }

    private void HandleSecondaryPanStart(MapLibreController controller, in UiEvent e)
    {
        if (!Interactive || !DragRotateEnabled)
        {
            return;
        }

        CancelActiveInertiaGlide(controller);
        _secButtonDown = true;
        _secDownX = e.PointerX;
        _secDownY = e.PointerY;

        if (OnContextMenu.HasValue)
        {
            // Defer cursor/gesture activation until 4 pt movement slop is crossed so right-clicks stay crisp.
            _secDragged = false;
            return;
        }

        _secDragged = true;
        SetPanningState(true);
        BeginViewUserGesture(controller);
    }

    private void HandleSecondaryPanUpdate(MapLibreController controller, in UiEvent e)
    {
        if (!_secButtonDown || !Interactive || !DragRotateEnabled)
        {
            return;
        }

        if (!_secDragged)
        {
            float dx = e.PointerX - _secDownX;
            float dy = e.PointerY - _secDownY;
            if ((dx * dx) + (dy * dy) < SecondaryDragSlopSq)
            {
                return;
            }

            _secDragged = true;
            SetPanningState(true);
            BeginViewUserGesture(controller);
        }

        var delta = new MapLibreCameraDelta(
            BearingDelta: e.DeltaX * BearingDegreesPerPt,
            PitchDelta: -e.DeltaY * PitchDegreesPerPt);
        controller.ApplyUserGestureDelta(in delta);
    }

    private void HandleSecondaryPanEnd(MapLibreController controller, in UiEvent e)
    {
        bool wasDown = _secButtonDown;
        bool wasDragged = _secDragged;
        _secButtonDown = false;
        _secDragged = false;

        if (!wasDown)
        {
            return;
        }

        if (wasDragged)
        {
            SetPanningState(_isPrimaryDragging || _isPrimaryTilting);
            EndViewUserGestureIfIdle(controller);
            DispatchLeaveIfOutsideViewport(controller, in e);
            return;
        }

        if (!e.IsRepeat && OnContextMenu.HasValue && TryBuildPointerEvent(controller, in e, out MapLibrePointerEvent ctxEv))
        {
            OnContextMenu.Invoke(ctxEv);
        }

        DispatchLeaveIfOutsideViewport(controller, in e);
    }

    private void HandlePinchUpdate(MapLibreController controller, in UiEvent e)
    {
        double zoomDelta = float.IsFinite(e.Scale) && e.Scale > 0f && MathF.Abs(e.Scale - 1f) > 1e-5f
            ? Math.Log2(e.Scale)
            : 0.0;
        double bearingDelta = float.IsFinite(e.RotationRadians) && MathF.Abs(e.RotationRadians) > 1e-5f
            ? e.RotationRadians * (180.0 / Math.PI)
            : 0.0;

        bool hasAnchor = TryResolveZoomAnchor(controller, e.PointerX, e.PointerY, zoomDelta, out float lx, out float ly);
        var delta = new MapLibreCameraDelta(
            PanX: e.DeltaX,
            PanY: e.DeltaY,
            ZoomDelta: zoomDelta,
            BearingDelta: bearingDelta,
            AnchorX: lx,
            AnchorY: ly,
            HasAnchor: hasAnchor);
        controller.ApplyUserGestureDelta(in delta);
    }

    private void HandleWheel(MapLibreController controller, in UiEvent e)
    {
        if (!float.IsFinite(e.ScrollDeltaY) || MathF.Abs(e.ScrollDeltaY) <= 1e-5f)
        {
            return;
        }

        CancelActiveInertiaGlide(controller);
        double deltaZoom = Math.Clamp(e.ScrollDeltaY * WheelZoomSensitivity, -MaxWheelZoomDeltaPerEvent, MaxWheelZoomDeltaPerEvent);
        bool hasAnchor = TryResolveZoomAnchor(controller, e.PointerX, e.PointerY, deltaZoom, out float lx, out float ly);
        var delta = new MapLibreCameraDelta(
            ZoomDelta: deltaZoom,
            AnchorX: lx,
            AnchorY: ly,
            HasAnchor: hasAnchor);
        controller.ApplyDiscreteInteractiveDelta(in delta);
    }

    private void HandleDoubleTap(MapLibreController controller, in UiEvent e)
    {
        if (OnDoubleClick.HasValue && TryBuildPointerEvent(controller, in e, out MapLibrePointerEvent dblEv))
        {
            OnDoubleClick.Invoke(dblEv);
        }

        if (!Interactive || !DoubleClickZoomEnabled)
        {
            return;
        }

        CancelActiveInertiaGlide(controller);
        bool hasAnchor = TryResolveZoomAnchor(controller, e.PointerX, e.PointerY, deltaZoom: 1.0, out float lx, out float ly);
        var delta = new MapLibreCameraDelta(
            ZoomDelta: 1.0,
            AnchorX: lx,
            AnchorY: ly,
            HasAnchor: hasAnchor);
        controller.ApplyDiscreteInteractiveDelta(in delta);
    }

    void IMapLibreViewEventSink.OnControllerOfflineRegionStatusChanged(in MapOfflineRegionStatusEvent ev)
    {
        if (OnOfflineRegionStatusChanged.HasValue)
        {
            OnOfflineRegionStatusChanged.Invoke(ev);
        }
    }

    void IMapLibreViewEventSink.OnControllerOfflineRegionError(in MapOfflineRegionErrorEvent ev)
    {
        if (OnOfflineRegionError.HasValue)
        {
            OnOfflineRegionError.Invoke(ev);
        }
    }
}

/// <summary>
/// Per-<see cref="MapLibreView"/> coordinator cascaded with <c>isFixed: true</c> so nested
/// <see cref="MapPopup"/> overlays receive <c>CloseOnMapClick</c> and <c>CloseOnEscape</c> signals
/// inside <see cref="RaviaComponent.DispatchEvent"/> with 0 B steady-state GC.
/// </summary>
internal sealed class MapLibrePopupHost
{
    private List<MapPopup>? _popups;

    public void Register(MapPopup popup)
    {
        _popups ??= new List<MapPopup>(2);
        if (!_popups.Contains(popup))
        {
            _popups.Add(popup);
        }
    }

    public void Unregister(MapPopup popup) => _popups?.Remove(popup);

    public void Clear() => _popups?.Clear();

    public void NotifyMapClicked()
    {
        if (_popups is null || _popups.Count == 0)
        {
            return;
        }

        // Reverse-index iteration tolerates re-entrant Unregister() during OnClose without allocation.
        for (int i = _popups.Count - 1; i >= 0; i--)
        {
            if (i < _popups.Count)
            {
                _popups[i].HandleHostMapClick();
            }
        }
    }

    public bool NotifyEscapePressed()
    {
        if (_popups is null || _popups.Count == 0)
        {
            return false;
        }

        bool closedAny = false;
        for (int i = _popups.Count - 1; i >= 0; i--)
        {
            if (i < _popups.Count && _popups[i].HandleHostEscape())
            {
                closedAny = true;
            }
        }

        return closedAny;
    }
}
