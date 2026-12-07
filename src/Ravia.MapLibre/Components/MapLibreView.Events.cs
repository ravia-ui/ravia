using Ravia.Maps;

namespace Ravia.MapLibre;

public sealed partial class MapLibreView
{
    private bool _isPrimaryDragging;
    private bool _isPrimaryTilting;
    private bool _isPinching;
    private bool _hasActiveUserGesture;
    private bool _secButtonDown;
    private bool _secDragged;
    private float _secDownX;
    private float _secDownY;
    private bool _isPointerInsideMap;
    private float _lastLocalX;
    private float _lastLocalY;
    private bool _hasLastLocalPoint;

    /// <summary>Master switch enabling/disabling viewport pan, zoom, rotate, double-click zoom, and touch gestures (default <c>true</c>).</summary>
    [Parameter]
    public bool Interactive { get; set; } = true;

    /// <summary>Enables primary pointer/touch drag panning (default <c>true</c>).</summary>
    [Parameter]
    public bool DragPanEnabled { get; set; } = true;

    /// <summary>Enables mouse-wheel / trackpad zooming (default <c>true</c>).</summary>
    [Parameter]
    public bool ScrollZoomEnabled { get; set; } = true;

    /// <summary>Enables 3D bearing &amp; pitch drag rotation via right-drag or <c>Shift</c>/<c>Alt</c>+drag (default <c>true</c>).</summary>
    [Parameter]
    public bool DragRotateEnabled { get; set; } = true;

    /// <summary>Enables zoom-in on double-click / double-tap (default <c>true</c>).</summary>
    [Parameter]
    public bool DoubleClickZoomEnabled { get; set; } = true;

    /// <summary>Enables two-finger pinch zoom &amp; rotation gestures (default <c>true</c>).</summary>
    [Parameter]
    public bool TouchZoomRotateEnabled { get; set; } = true;

    /// <summary>Raised once on the UI thread when the map finishes its initial full load.</summary>
    [Parameter]
    public RaviaCallback OnLoad { get; set; }

    /// <summary>Raised post-prune on the UI thread when the settled viewport size or DPI changes after initial layout.</summary>
    [Parameter]
    public RaviaCallback<MapLibreResizeEvent> OnResize { get; set; }

    /// <summary>Raised on the UI thread when the camera begins moving.</summary>
    [Parameter]
    public RaviaCallback<MapLibreCameraEvent> OnMoveStart { get; set; }

    /// <summary>Raised on the UI thread as the camera moves.</summary>
    [Parameter]
    public RaviaCallback<MapLibreCameraEvent> OnMove { get; set; }

    /// <summary>Raised on the UI thread when camera movement settles.</summary>
    [Parameter]
    public RaviaCallback<MapLibreCameraEvent> OnMoveEnd { get; set; }

    /// <summary>Raised on the UI thread when the camera zoom level begins changing.</summary>
    [Parameter]
    public RaviaCallback<MapLibreCameraEvent> OnZoomStart { get; set; }

    /// <summary>Raised on the UI thread as the camera zoom level updates.</summary>
    [Parameter]
    public RaviaCallback<MapLibreCameraEvent> OnZoom { get; set; }

    /// <summary>Raised on the UI thread when camera zooming settles.</summary>
    [Parameter]
    public RaviaCallback<MapLibreCameraEvent> OnZoomEnd { get; set; }

    /// <summary>Raised on the UI thread when camera bearing rotation begins.</summary>
    [Parameter]
    public RaviaCallback<MapLibreCameraEvent> OnRotateStart { get; set; }

    /// <summary>Raised on the UI thread as the camera bearing rotates.</summary>
    [Parameter]
    public RaviaCallback<MapLibreCameraEvent> OnRotate { get; set; }

    /// <summary>Raised on the UI thread when camera rotation settles.</summary>
    [Parameter]
    public RaviaCallback<MapLibreCameraEvent> OnRotateEnd { get; set; }

    /// <summary>Raised on the UI thread when 3D pitch adjustment begins.</summary>
    [Parameter]
    public RaviaCallback<MapLibreCameraEvent> OnPitchStart { get; set; }

    /// <summary>Raised on the UI thread as the 3D pitch angle updates.</summary>
    [Parameter]
    public RaviaCallback<MapLibreCameraEvent> OnPitch { get; set; }

    /// <summary>Raised on the UI thread when 3D pitch adjustment settles.</summary>
    [Parameter]
    public RaviaCallback<MapLibreCameraEvent> OnPitchEnd { get; set; }

    /// <summary>Raised on the UI thread when a primary pan drag begins on the map.</summary>
    [Parameter]
    public RaviaCallback<MapLibrePointerEvent> OnDragStart { get; set; }

    /// <summary>Raised on the UI thread during a primary pan drag on the map.</summary>
    [Parameter]
    public RaviaCallback<MapLibrePointerEvent> OnDrag { get; set; }

    /// <summary>Raised on the UI thread when a primary pan drag ends on the map.</summary>
    [Parameter]
    public RaviaCallback<MapLibrePointerEvent> OnDragEnd { get; set; }

    /// <summary>Raised on the UI thread when the pointer moves over the map viewport.</summary>
    [Parameter]
    public RaviaCallback<MapLibrePointerEvent> OnMouseMove { get; set; }

    /// <summary>Raised on the UI thread when the pointer enters the map viewport.</summary>
    [Parameter]
    public RaviaCallback<MapLibrePointerEvent> OnMouseEnter { get; set; }

    /// <summary>Raised on the UI thread when the pointer leaves the map viewport.</summary>
    [Parameter]
    public RaviaCallback<MapLibrePointerEvent> OnMouseLeave { get; set; }

    /// <summary>Raised on the UI thread when the user double-clicks or double-taps the map.</summary>
    [Parameter]
    public RaviaCallback<MapLibrePointerEvent> OnDoubleClick { get; set; }

    /// <summary>
    /// Raised on the UI thread on secondary-button right-click (<c>&lt; 4 pt</c> movement when
    /// <see cref="DragRotateEnabled"/> is <c>true</c>, or immediately on press when disabled).
    /// Attach directly on <see cref="MapLibreView"/> rather than an ancestor <c>&lt;Box&gt;</c>.
    /// </summary>
    [Parameter]
    public RaviaCallback<MapLibrePointerEvent> OnContextMenu { get; set; }

    /// <summary>Raised on the UI thread when the active style requests a sprite image ID that is not yet registered.</summary>
    [Parameter]
    public RaviaCallback<string> OnStyleImageMissing { get; set; }

    /// <summary>Raised on the UI thread when a style source loads or updates its data.</summary>
    [Parameter]
    public RaviaCallback<MapSourceDataEvent> OnSourceData { get; set; }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        MapLibreController controller = ResolveActiveController();

        if (e.Kind == UiEventKind.Click)
        {
            switch (slotId)
            {
                case NavZoomInSlot:
                    controller.ZoomBy(1.0);
                    return;
                case NavZoomOutSlot:
                    controller.ZoomBy(-1.0);
                    return;
                case NavCompassSlot:
                    controller.ResetNorth();
                    return;
                case NavPitchSlot:
                    controller.TogglePitch();
                    return;
            }
        }

        if (e.Kind == UiEventKind.PointerLeave &&
            (slotId == NavZoomInSlot || slotId == NavZoomOutSlot || slotId == NavCompassSlot || slotId == NavPitchSlot))
        {
            HandlePointerLeave(controller, in e);
            return;
        }

        if (slotId != ViewportEventSlot)
        {
            return;
        }

        switch (e.Kind)
        {
            case UiEventKind.PointerEnter:
                HandlePointerEnter(controller, in e);
                break;

            case UiEventKind.PointerMove:
                HandlePointerMove(controller, in e);
                break;

            case UiEventKind.PointerLeave:
                HandlePointerLeave(controller, in e);
                break;

            case UiEventKind.ContextMenu:
                if (OnContextMenu.HasValue && TryBuildPointerEvent(controller, in e, out MapLibrePointerEvent ctxEv))
                {
                    OnContextMenu.Invoke(ctxEv);
                }

                break;

            case UiEventKind.PanStart:
                HandlePrimaryPanStart(controller, in e);
                break;

            case UiEventKind.PanUpdate:
                HandlePrimaryPanUpdate(controller, in e);
                break;

            case UiEventKind.PanEnd:
                HandlePrimaryPanEnd(controller, in e);
                break;

            case UiEventKind.SecondaryPanStart:
                HandleSecondaryPanStart(controller, in e);
                break;

            case UiEventKind.SecondaryPanUpdate:
                HandleSecondaryPanUpdate(controller, in e);
                break;

            case UiEventKind.SecondaryPanEnd:
                HandleSecondaryPanEnd(controller, in e);
                break;

            case UiEventKind.PinchStart:
                if (Interactive && TouchZoomRotateEnabled)
                {
                    _isPinching = true;
                    BeginViewUserGesture(controller);
                }

                break;

            case UiEventKind.PinchUpdate:
                if (Interactive && TouchZoomRotateEnabled)
                {
                    HandlePinchUpdate(controller, in e);
                }

                break;

            case UiEventKind.PinchEnd:
                if (_isPinching)
                {
                    _isPinching = false;
                    EndViewUserGestureIfIdle(controller);
                }

                break;

            case UiEventKind.Wheel:
                if (Interactive && ScrollZoomEnabled)
                {
                    HandleWheel(controller, in e);
                }

                break;

            case UiEventKind.DoubleTap:
                HandleDoubleTap(controller, in e);
                break;

            case UiEventKind.Click:
                if (OnMapClick.HasValue && TryGetViewportLocalPoint(e.PointerX, e.PointerY, out float lx, out float ly, out float w, out float h))
                {
                    GeoPoint geo = controller.CreateSnapshot(w, h, 1f).Unproject(lx, ly);
                    OnMapClick.Invoke(new MapLibreTapEvent(geo, lx, ly));
                }

                break;
        }
    }

    private GestureCapabilities ComposeGestureCapabilities()
    {
        GestureCapabilities caps = GestureCapabilities.None;
        if (Interactive)
        {
            if (DragPanEnabled || DragRotateEnabled)
            {
                caps |= GestureCapabilities.Pan | GestureCapabilities.PanEager;
            }

            if (DragRotateEnabled)
            {
                caps |= GestureCapabilities.SecondaryPan;
            }

            if (TouchZoomRotateEnabled)
            {
                caps |= GestureCapabilities.Pinch;
            }

            if (DoubleClickZoomEnabled)
            {
                caps |= GestureCapabilities.DoubleTap;
            }
        }

        if (OnDoubleClick.HasValue)
        {
            caps |= GestureCapabilities.DoubleTap;
        }

        return caps;
    }

    private void HandlePointerEnter(MapLibreController controller, in UiEvent e)
    {
        bool hasPoint = TryBuildPointerEvent(controller, in e, out MapLibrePointerEvent ev);
        if (hasPoint)
        {
            _lastLocalX = ev.ScreenX;
            _lastLocalY = ev.ScreenY;
            _hasLastLocalPoint = true;
        }

        if (!_isPointerInsideMap)
        {
            _isPointerInsideMap = true;
            if (OnMouseEnter.HasValue)
            {
                OnMouseEnter.Invoke(hasPoint ? ev : BuildFallbackPointerEvent(controller, e.ModifierFlags));
            }
        }
    }

    private void HandlePointerMove(MapLibreController controller, in UiEvent e)
    {
        if (!TryBuildPointerEvent(controller, in e, out MapLibrePointerEvent ev))
        {
            return;
        }

        _lastLocalX = ev.ScreenX;
        _lastLocalY = ev.ScreenY;
        _hasLastLocalPoint = true;

        if (!_isPointerInsideMap)
        {
            _isPointerInsideMap = true;
            if (OnMouseEnter.HasValue)
            {
                OnMouseEnter.Invoke(ev);
            }
        }

        if (OnMouseMove.HasValue)
        {
            OnMouseMove.Invoke(ev);
        }
    }

    private void HandlePointerLeave(MapLibreController controller, in UiEvent e)
    {
        if (!_isPointerInsideMap)
        {
            return;
        }

        // Ignore synthetic gesture-takeover hover clears (ActivatePan / Pinch) and active drag sessions.
        if (e.IsRepeat || _isPanning || _secButtonDown)
        {
            return;
        }

        bool hasCoords = e.PointerX != 0f || e.PointerY != 0f;
        if (hasCoords &&
            TryGetSettledLayoutBox(out LayoutBox vpBox, ViewportStableKey) &&
            vpBox.Width > 0f &&
            vpBox.Height > 0f &&
            e.PointerX >= vpBox.X &&
            e.PointerX <= vpBox.X + vpBox.Width &&
            e.PointerY >= vpBox.Y &&
            e.PointerY <= vpBox.Y + vpBox.Height)
        {
            // Pointer moved onto a child overlay (<MapMarker> or MapLibreNavigationControl) inside the map.
            return;
        }

        _isPointerInsideMap = false;
        if (OnMouseLeave.HasValue)
        {
            MapLibrePointerEvent leaveEv = hasCoords && TryBuildPointerEvent(controller, in e, out MapLibrePointerEvent directEv)
                ? directEv
                : BuildFallbackPointerEvent(controller, e.ModifierFlags);
            OnMouseLeave.Invoke(leaveEv);
        }
    }

    private void HandlePrimaryPanStart(MapLibreController controller, in UiEvent e)
    {
        if (!Interactive)
        {
            return;
        }

        bool isTiltModifier = (e.ModifierFlags & (KeyModifiers.Shift | KeyModifiers.Alt)) != 0;
        if (isTiltModifier)
        {
            if (!DragRotateEnabled)
            {
                return;
            }

            _isPrimaryTilting = true;
            _isPrimaryDragging = false;
            SetPanningState(true);
            BeginViewUserGesture(controller);
            return;
        }

        if (!DragPanEnabled)
        {
            return;
        }

        _isPrimaryDragging = true;
        _isPrimaryTilting = false;
        SetPanningState(true);
        BeginViewUserGesture(controller);
        if (OnDragStart.HasValue && TryBuildPointerEvent(controller, in e, out MapLibrePointerEvent dragEv))
        {
            OnDragStart.Invoke(dragEv);
        }
    }

    private void HandlePrimaryPanUpdate(MapLibreController controller, in UiEvent e)
    {
        if (!Interactive)
        {
            return;
        }

        bool isTiltModifier = _isPrimaryTilting || (e.ModifierFlags & (KeyModifiers.Shift | KeyModifiers.Alt)) != 0;
        if (isTiltModifier)
        {
            if (!DragRotateEnabled)
            {
                return;
            }

            if (!_isPrimaryTilting)
            {
                if (_isPrimaryDragging)
                {
                    _isPrimaryDragging = false;
                    if (OnDragEnd.HasValue && TryBuildPointerEvent(controller, in e, out MapLibrePointerEvent dragEndEv))
                    {
                        OnDragEnd.Invoke(dragEndEv);
                    }
                }

                _isPrimaryTilting = true;
                SetPanningState(true);
                BeginViewUserGesture(controller);
            }

            var tiltDelta = new MapLibreCameraDelta(
                BearingDelta: e.DeltaX * BearingDegreesPerPt,
                PitchDelta: -e.DeltaY * PitchDegreesPerPt);
            controller.ApplyUserGestureDelta(in tiltDelta);
            return;
        }

        if (!DragPanEnabled)
        {
            return;
        }

        var panDelta = new MapLibreCameraDelta(PanX: e.DeltaX, PanY: e.DeltaY);
        controller.ApplyUserGestureDelta(in panDelta);
        if (_isPrimaryDragging && OnDrag.HasValue && TryBuildPointerEvent(controller, in e, out MapLibrePointerEvent dragEv))
        {
            OnDrag.Invoke(dragEv);
        }
    }

    private void HandlePrimaryPanEnd(MapLibreController controller, in UiEvent e)
    {
        bool wasDragging = _isPrimaryDragging;
        bool wasTilting = _isPrimaryTilting;
        _isPrimaryDragging = false;
        _isPrimaryTilting = false;

        if (wasDragging || wasTilting)
        {
            SetPanningState(_secDragged);
            EndViewUserGestureIfIdle(controller);
        }

        if (wasDragging && OnDragEnd.HasValue && TryBuildPointerEvent(controller, in e, out MapLibrePointerEvent dragEndEv))
        {
            OnDragEnd.Invoke(dragEndEv);
        }

        DispatchLeaveIfOutsideViewport(controller, in e);
    }

    private void HandleSecondaryPanStart(MapLibreController controller, in UiEvent e)
    {
        if (!Interactive || !DragRotateEnabled)
        {
            return;
        }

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

        bool hasAnchor = TryResolveZoomAnchor(controller, e.PointerX, e.PointerY, deltaZoom: 1.0, out float lx, out float ly);
        var delta = new MapLibreCameraDelta(
            ZoomDelta: 1.0,
            AnchorX: lx,
            AnchorY: ly,
            HasAnchor: hasAnchor);
        controller.ApplyDiscreteInteractiveDelta(in delta);
    }

    private bool TryBuildPointerEvent(MapLibreController controller, in UiEvent e, out MapLibrePointerEvent ev)
    {
        if (TryGetViewportLocalPoint(e.PointerX, e.PointerY, out float lx, out float ly, out float w, out float h))
        {
            GeoPoint geo = controller.CreateSnapshot(w, h, 1f).Unproject(lx, ly);
            ev = new MapLibrePointerEvent(geo, lx, ly, e.ModifierFlags);
            return true;
        }

        ev = default;
        return false;
    }

    private MapLibrePointerEvent BuildFallbackPointerEvent(MapLibreController controller, KeyModifiers modifiers)
    {
        float lx = _hasLastLocalPoint ? _lastLocalX : 0f;
        float ly = _hasLastLocalPoint ? _lastLocalY : 0f;
        float w = controller.ViewportWidth > 0f ? controller.ViewportWidth : 1f;
        float h = controller.ViewportHeight > 0f ? controller.ViewportHeight : 1f;
        GeoPoint geo = _hasLastLocalPoint
            ? controller.CreateSnapshot(w, h, 1f).Unproject(lx, ly)
            : controller.Center;
        return new MapLibrePointerEvent(geo, lx, ly, modifiers);
    }

    private void SetPanningState(bool panning)
    {
        if (_isPanning != panning)
        {
            _isPanning = panning;
            StateHasChanged();
        }
    }

    private void BeginViewUserGesture(MapLibreController controller)
    {
        if (!_hasActiveUserGesture)
        {
            _hasActiveUserGesture = true;
            controller.BeginUserGesture();
        }
    }

    private void EndViewUserGesture(MapLibreController? controller)
    {
        if (_hasActiveUserGesture)
        {
            _hasActiveUserGesture = false;
            controller?.EndUserGesture();
        }
    }

    private void EndViewUserGestureIfIdle(MapLibreController controller)
    {
        if (!_isPrimaryDragging && !_isPrimaryTilting && !_secDragged && !_isPinching)
        {
            EndViewUserGesture(controller);
        }
    }

    private void ReconcileActiveGesturesWithToggles(MapLibreController active)
    {
        if (!Interactive || !DragRotateEnabled)
        {
            _secButtonDown = false;
            _secDragged = false;
            _isPrimaryTilting = false;
        }

        if (!Interactive || !DragPanEnabled)
        {
            _isPrimaryDragging = false;
        }

        if (!Interactive || !TouchZoomRotateEnabled)
        {
            _isPinching = false;
        }

        if (!_isPrimaryDragging && !_isPrimaryTilting && !_secDragged)
        {
            _isPanning = false;
        }

        EndViewUserGestureIfIdle(active);
    }

    private void DispatchLeaveIfOutsideViewport(MapLibreController controller, in UiEvent e)
    {
        if (!_isPointerInsideMap || _isPanning || _secButtonDown)
        {
            return;
        }

        bool hasCoords = e.PointerX != 0f || e.PointerY != 0f;
        if (!hasCoords ||
            !TryGetSettledLayoutBox(out LayoutBox vpBox, ViewportStableKey) ||
            vpBox.Width <= 0f ||
            vpBox.Height <= 0f)
        {
            return;
        }

        if (e.PointerX >= vpBox.X &&
            e.PointerX <= vpBox.X + vpBox.Width &&
            e.PointerY >= vpBox.Y &&
            e.PointerY <= vpBox.Y + vpBox.Height)
        {
            return;
        }

        _isPointerInsideMap = false;
        if (OnMouseLeave.HasValue)
        {
            MapLibrePointerEvent leaveEv = TryBuildPointerEvent(controller, in e, out MapLibrePointerEvent directEv)
                ? directEv
                : BuildFallbackPointerEvent(controller, e.ModifierFlags);
            OnMouseLeave.Invoke(leaveEv);
        }
    }

    private void ResetInteractionTrackingState()
    {
        _isPanning = false;
        _isPrimaryDragging = false;
        _isPrimaryTilting = false;
        _isPinching = false;
        _hasActiveUserGesture = false;
        _secButtonDown = false;
        _secDragged = false;
        _isPointerInsideMap = false;
        _hasLastLocalPoint = false;
    }

    void IMapLibreViewEventSink.OnControllerLoaded()
    {
        if (OnLoad.HasValue)
        {
            OnLoad.Invoke();
        }
    }

    void IMapLibreViewEventSink.OnControllerStyleLoaded()
    {
        if (OnStyleLoaded.HasValue)
        {
            OnStyleLoaded.Invoke();
        }
    }

    void IMapLibreViewEventSink.OnControllerMapIdle()
    {
        if (OnMapIdle.HasValue)
        {
            OnMapIdle.Invoke();
        }
    }

    void IMapLibreViewEventSink.OnControllerError(string message)
    {
        if (OnError.HasValue)
        {
            OnError.Invoke(message);
        }
    }

    void IMapLibreViewEventSink.OnControllerResized(in MapLibreResizeEvent ev)
    {
        if (OnResize.HasValue)
        {
            OnResize.Invoke(ev);
        }
    }

    void IMapLibreViewEventSink.OnControllerMoveStarted(in MapLibreCameraEvent ev)
    {
        if (OnMoveStart.HasValue)
        {
            OnMoveStart.Invoke(ev);
        }
    }

    void IMapLibreViewEventSink.OnControllerMoved(in MapLibreCameraEvent ev)
    {
        if (OnMove.HasValue)
        {
            OnMove.Invoke(ev);
        }
    }

    void IMapLibreViewEventSink.OnControllerMoveEnded(in MapLibreCameraEvent ev)
    {
        if (OnMoveEnd.HasValue)
        {
            OnMoveEnd.Invoke(ev);
        }
    }

    void IMapLibreViewEventSink.OnControllerZoomStarted(in MapLibreCameraEvent ev)
    {
        if (OnZoomStart.HasValue)
        {
            OnZoomStart.Invoke(ev);
        }
    }

    void IMapLibreViewEventSink.OnControllerZoomed(in MapLibreCameraEvent ev)
    {
        if (OnZoom.HasValue)
        {
            OnZoom.Invoke(ev);
        }
    }

    void IMapLibreViewEventSink.OnControllerZoomEnded(in MapLibreCameraEvent ev)
    {
        if (OnZoomEnd.HasValue)
        {
            OnZoomEnd.Invoke(ev);
        }
    }

    void IMapLibreViewEventSink.OnControllerRotateStarted(in MapLibreCameraEvent ev)
    {
        if (OnRotateStart.HasValue)
        {
            OnRotateStart.Invoke(ev);
        }
    }

    void IMapLibreViewEventSink.OnControllerRotated(in MapLibreCameraEvent ev)
    {
        if (OnRotate.HasValue)
        {
            OnRotate.Invoke(ev);
        }
    }

    void IMapLibreViewEventSink.OnControllerRotateEnded(in MapLibreCameraEvent ev)
    {
        if (OnRotateEnd.HasValue)
        {
            OnRotateEnd.Invoke(ev);
        }
    }

    void IMapLibreViewEventSink.OnControllerPitchStarted(in MapLibreCameraEvent ev)
    {
        if (OnPitchStart.HasValue)
        {
            OnPitchStart.Invoke(ev);
        }
    }

    void IMapLibreViewEventSink.OnControllerPitched(in MapLibreCameraEvent ev)
    {
        if (OnPitch.HasValue)
        {
            OnPitch.Invoke(ev);
        }
    }

    void IMapLibreViewEventSink.OnControllerPitchEnded(in MapLibreCameraEvent ev)
    {
        if (OnPitchEnd.HasValue)
        {
            OnPitchEnd.Invoke(ev);
        }
    }

    void IMapLibreViewEventSink.OnControllerStyleImageMissing(string imageId)
    {
        if (OnStyleImageMissing.HasValue)
        {
            OnStyleImageMissing.Invoke(imageId);
        }
    }

    void IMapLibreViewEventSink.OnControllerSourceData(in MapSourceDataEvent ev)
    {
        if (OnSourceData.HasValue)
        {
            OnSourceData.Invoke(ev);
        }
    }
}
