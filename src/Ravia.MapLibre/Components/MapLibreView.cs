using System.Text;
using Ravia.Maps;

namespace Ravia.MapLibre;

/// <summary>
/// Declarative NativeAOT vector &amp; 3D globe map component rendered via <c>maplibre-native-c</c>
/// (or <see cref="MockMapLibreEngine"/> in tests) into Ravia's single-pass <c>&lt;GpuViewport&gt;</c>.
/// Wraps a borderless, paddingless inner <c>&lt;GpuViewport&gt;</c> inside a styled outer
/// <c>&lt;Box&gt;</c> so outer borders/padding never offset <see cref="MapMarker"/> overlays,
/// heading puck coordinates, or pointer hit tests.
/// </summary>
public sealed class MapLibreView : RaviaComponent
{
    private const uint OuterBoxStableKey = 0x4D4C_4258u; // 'MLBX'
    private const uint ViewportStableKey = 0x4D4C_5650u; // 'MLVP'
    private const uint CascadeStableKey = 0x4D4C_4353u;  // 'MLCS'
    private const uint CascadeCallSiteId = 0x4D4C_0001u;
    private const ushort ViewportEventSlot = 1;
    private const ushort NavZoomInSlot = 2;
    private const ushort NavZoomOutSlot = 3;
    private const ushort NavCompassSlot = 4;
    private const ushort NavPitchSlot = 5;
    private const double WheelZoomSensitivity = 0.0045;
    private const double MaxWheelZoomDeltaPerEvent = 0.75;
    private const double BearingDegreesPerPt = 0.45;
    private const double PitchDegreesPerPt = 0.35;

    private readonly Action _onStyleLoadedAction;
    private readonly Action _onMapIdleAction;
    private readonly Action<string> _onErrorAction;

    private MapLibreController? _defaultController;
    private MapLibreController? _observedController;
    private bool _isPanning;
    private string? _cachedAttributionSource;
    private byte[]? _cachedAttributionUtf8;

    /// <summary>Creates a <see cref="MapLibreView"/> component with pre-allocated event delegates (0 B steady-state GC).</summary>
    public MapLibreView()
    {
        _onStyleLoadedAction = InvokeStyleLoaded;
        _onMapIdleAction = InvokeMapIdle;
        _onErrorAction = InvokeError;
    }

    /// <summary>Optional external camera/style controller; an internal default controller is created when omitted.</summary>
    [Parameter]
    public MapLibreController? Controller { get; set; }

    /// <summary>MapLibre style URL (e.g. <see cref="MapLibreStylePresets.SpotgideStyleUrl"/>).</summary>
    [Parameter]
    public string? StyleUrl { get; set; }

    /// <summary>Optional inline MapLibre style JSON (takes precedence over <see cref="StyleUrl"/> when non-empty).</summary>
    [Parameter]
    public string? StyleJson { get; set; }

    /// <summary>Map projection mode (<see cref="MapProjectionKind.Mercator"/> or <see cref="MapProjectionKind.Globe"/>).</summary>
    [Parameter]
    public MapProjectionKind? Projection { get; set; }

    /// <summary>Optional live GPS fix + compass heading rendered when <see cref="ShowHeadingPuck"/> is <c>true</c>.</summary>
    [Parameter]
    public MapLocationFix? UserLocation { get; set; }

    /// <summary>When <c>true</c>, renders the zero-GC projected GPS accuracy ring and directional heading puck.</summary>
    [Parameter]
    public bool ShowHeadingPuck { get; set; }

    /// <summary>When <c>true</c> (default), displays a discrete 1-2-5 metric scale bar at the bottom-left.</summary>
    [Parameter]
    public bool ShowScaleBar { get; set; } = true;

    /// <summary>
    /// When <c>true</c> (default), displays MapLibre-style floating navigation controls at the top-right
    /// (Zoom <c>+</c>/<c>−</c>, live-rotating Compass / Reset North, and 2D/3D Flat/Perspective toggle).
    /// </summary>
    [Parameter]
    public bool ShowNavigationControl { get; set; } = true;

    /// <summary>Optional attribution override; defaults to Spotgide attribution when using <see cref="MapLibreStylePresets.SpotgideStyleUrl"/>.</summary>
    [Parameter]
    public string? Attribution { get; set; }

    /// <summary>Controls mouse-wheel / trackpad zoom interaction vs enclosing scrollables (default <see cref="WheelZoomMode.Always"/>).</summary>
    [Parameter]
    public WheelZoomMode WheelZoomMode { get; set; } = WheelZoomMode.Always;

    /// <summary>Optional <c>Class</c>/<c>Style</c> override applied to the outer container <c>&lt;Box&gt;</c>.</summary>
    [Parameter]
    public StyleOverride? Style { get; set; }

    /// <summary>Optional deterministic <c>TestId</c> for <c>Ravia.Testing</c> and <c>Ravia.Diagnostics</c>.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional accessibility label for screen readers.</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Optional <see cref="MapMarker"/> or custom <c>.ravia</c> HUD overlay children.</summary>
    [Parameter]
    public RenderFragment ChildContent { get; set; }

    /// <summary>Raised on the UI thread when the active style completes loading.</summary>
    [Parameter]
    public RaviaCallback OnStyleLoaded { get; set; }

    /// <summary>Raised on the UI thread when the user clicks/taps the map.</summary>
    [Parameter]
    public RaviaCallback<MapLibreTapEvent> OnMapClick { get; set; }

    /// <summary>Raised on the UI thread when animations and tile loads settle into idle state.</summary>
    [Parameter]
    public RaviaCallback OnMapIdle { get; set; }

    /// <summary>Raised on the UI thread when a style or engine error occurs.</summary>
    [Parameter]
    public RaviaCallback<string> OnError { get; set; }

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        SyncControllerAndParameters();
    }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        SyncControllerAndParameters();
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        DetachControllerCallbacks(_observedController);
        _isPanning = false;
        _observedController = null;
        if (_defaultController is not null)
        {
            _defaultController.Dispose();
            _defaultController = null;
        }
    }

    /// <inheritdoc />
    public override bool AcceptsWheel(int slotId) =>
        slotId == ViewportEventSlot && WheelZoomMode == WheelZoomMode.Always;

    /// <inheritdoc />
    public override bool AcceptsWheel(int slotId, KeyModifiers modifiers)
    {
        if (slotId != ViewportEventSlot)
        {
            return false;
        }

        return WheelZoomMode switch
        {
            WheelZoomMode.Always => true,
            WheelZoomMode.CtrlOrMetaOnly => (modifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0,
            _ => false,
        };
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
    {
        MapLibreController controller = ResolveActiveController();
        SyncControllerAndParameters();

        // Styled outer <Box> absorbs border/padding/radius/clip so inner <GpuViewport> content box
        // has exact (0, 0) origin for <MapMarker> overlays, heading puck, and hit testing.
        Style outerStyle = global::Ravia.Style.Default with
        {
            Position = PositionMode.Relative,
            Width = Dimension.Percent(100f),
            Height = Dimension.Px(360f),
            Overflow = OverflowMode.Clip,
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
        };
        Style?.ApplyTo(ref outerStyle);
        outerStyle.Overflow = OverflowMode.Clip;
        outerStyle.Position = outerStyle.Position == PositionMode.Absolute
            ? PositionMode.Absolute
            : PositionMode.Relative;

        _ = b.OpenBox(in outerStyle, selfId.Value, OuterBoxStableKey);

        Style viewportStyle = global::Ravia.Style.Default with
        {
            Position = PositionMode.Relative,
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            FlexGrow = 1f,
            Overflow = OverflowMode.Clip,
        };

        InteractionFlags interaction = InteractionFlags.Hoverable | InteractionFlags.Scrollable;
        if (OnMapClick.HasValue)
        {
            interaction |= InteractionFlags.Clickable;
        }

        uint vpNodeIdx = b.OpenGpuViewport(
            in viewportStyle,
            controller.Bridge,
            selfId.Value,
            ViewportStableKey,
            interaction,
            ViewportEventSlot,
            AriaLabel);

        float settledW = 0f;
        float settledH = 0f;
        if (vpNodeIdx != ElementNode.NoneIndex)
        {
            LayoutBox settled = b.BeginLayoutBox(selfId, ViewportStableKey, vpNodeIdx);
            settledW = settled.Width;
            settledH = settled.Height;
            if (settledW > 0f && settledH > 0f)
            {
                controller.SyncViewportMetrics(settledW, settledH, b.DpiScale);
            }

            _ = b.TryAttachCursorStyle(vpNodeIdx, _isPanning ? CursorStyle.Grabbing : CursorStyle.Grab);
            b.SetAccessibilityRole(vpNodeIdx, selfId.Value, ViewportStableKey, AccessibilityRole.Group);
            if (!string.IsNullOrEmpty(AriaLabel))
            {
                b.SetAccessibilityLabel(vpNodeIdx, selfId.Value, ViewportStableKey, AriaLabel);
            }

            if (!string.IsNullOrEmpty(TestId))
            {
                b.SetTestId(vpNodeIdx, selfId.Value, ViewportStableKey, TestId);
            }

            b.RegisterGestureTarget(
                selfId.Value,
                ViewportStableKey,
                vpNodeIdx,
                ViewportEventSlot,
                GestureCapabilities.Pan | GestureCapabilities.PanEager | GestureCapabilities.SecondaryPan | GestureCapabilities.Pinch | GestureCapabilities.DoubleTap);
        }

        MapViewportSnapshot viewport = controller.CreateSnapshot(settledW, settledH, b.DpiScale);

        if (ShowHeadingPuck && UserLocation is MapLocationFix fix)
        {
            MapLibreHeadingPuck.Render(ref b, in viewport, in fix, controller.RenderedCamera.Bearing);
        }

        if (ChildContent.HasValue)
        {
            using CascadingValueScope<MapViewportSnapshot> scope = b.PushCascadingValue(
                selfId,
                CascadeCallSiteId,
                CascadeStableKey,
                in viewport);
            ChildContent.Invoke(ref b);
        }

        if (viewport.HasSettledSize)
        {
            if (ShowNavigationControl)
            {
                MapLibreNavigationControl.Render(
                    ref b,
                    selfId,
                    controller.RenderedCamera.Bearing,
                    controller.RenderedCamera.Pitch,
                    NavZoomInSlot,
                    NavZoomOutSlot,
                    NavCompassSlot,
                    NavPitchSlot);
            }

            if (ShowScaleBar)
            {
                RenderScaleBarOverlay(ref b, in viewport);
            }

            RenderAttributionOverlay(ref b);
        }

        b.CloseGpuViewport();
        b.CloseBox();
    }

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

        if (slotId != ViewportEventSlot)
        {
            return;
        }

        switch (e.Kind)
        {
            case UiEventKind.PanStart:
            case UiEventKind.SecondaryPanStart:
                if (!_isPanning)
                {
                    _isPanning = true;
                    StateHasChanged();
                }

                break;

            case UiEventKind.PanUpdate:
                HandlePanUpdate(controller, in e);
                break;

            case UiEventKind.SecondaryPanUpdate:
                HandleTiltRotateUpdate(controller, in e);
                break;

            case UiEventKind.PanEnd:
            case UiEventKind.SecondaryPanEnd:
                if (_isPanning)
                {
                    _isPanning = false;
                    StateHasChanged();
                }

                break;

            case UiEventKind.PinchUpdate:
                HandlePinchUpdate(controller, in e);
                break;

            case UiEventKind.Wheel:
                HandleWheel(controller, in e);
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

    private static void HandlePanUpdate(MapLibreController controller, in UiEvent e)
    {
        bool isTiltOrRotate = (e.ModifierFlags & (KeyModifiers.Shift | KeyModifiers.Alt)) != 0;
        if (isTiltOrRotate)
        {
            HandleTiltRotateUpdate(controller, in e);
        }
        else
        {
            var delta = new MapLibreCameraDelta(PanX: e.DeltaX, PanY: e.DeltaY);
            controller.ApplyCameraDelta(in delta);
        }
    }

    private static void HandleTiltRotateUpdate(MapLibreController controller, in UiEvent e)
    {
        var delta = new MapLibreCameraDelta(
            BearingDelta: e.DeltaX * BearingDegreesPerPt,
            PitchDelta: -e.DeltaY * PitchDegreesPerPt);
        controller.ApplyCameraDelta(in delta);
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
        controller.ApplyCameraDelta(in delta);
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
        controller.ApplyCameraDelta(in delta);
    }

    private void HandleDoubleTap(MapLibreController controller, in UiEvent e)
    {
        bool hasAnchor = TryResolveZoomAnchor(controller, e.PointerX, e.PointerY, deltaZoom: 1.0, out float lx, out float ly);
        var delta = new MapLibreCameraDelta(
            ZoomDelta: 1.0,
            AnchorX: lx,
            AnchorY: ly,
            HasAnchor: hasAnchor);
        controller.ApplyCameraDelta(in delta);
    }

    private bool TryResolveZoomAnchor(
        MapLibreController controller,
        float globalX,
        float globalY,
        double deltaZoom,
        out float localX,
        out float localY)
    {
        if (!TryGetViewportLocalPoint(globalX, globalY, out localX, out localY, out float w, out float h))
        {
            return false;
        }

        if (controller.Projection == MapProjectionKind.Globe)
        {
            // Keep the 3D globe centered when zooming out at global zoom or when the pointer lies
            // over empty space outside the visible globe sphere.
            if (deltaZoom < 0.0 && controller.RenderedCamera.Zoom < 3.5)
            {
                return false;
            }

            MapViewportSnapshot snap = controller.CreateSnapshot(w, h, 1f);
            GeoPoint geo = snap.Unproject(localX, localY);
            if (!geo.IsFinite || !snap.TryProject(geo.Latitude, geo.Longitude, out float rx, out float ry))
            {
                return false;
            }

            float dx = rx - localX;
            float dy = ry - localY;
            if ((dx * dx) + (dy * dy) > 16f)
            {
                return false;
            }
        }

        return true;
    }

    private bool TryGetViewportLocalPoint(float globalX, float globalY, out float localX, out float localY, out float width, out float height)
    {
        if (TryGetSettledLayoutBox(out LayoutBox vpBox, ViewportStableKey) &&
            vpBox.Width > 0f &&
            vpBox.Height > 0f)
        {
            localX = globalX - vpBox.X;
            localY = globalY - vpBox.Y;
            width = vpBox.Width;
            height = vpBox.Height;
            return true;
        }

        localX = 0f;
        localY = 0f;
        width = 0f;
        height = 0f;
        return false;
    }

    private static void RenderScaleBarOverlay(ref FrameBuilder b, in MapViewportSnapshot viewport)
    {
        float maxBar = Math.Clamp(viewport.Width * 0.28f, 44f, 110f);
        ScaleBarStep step = WebMercatorProjection.SelectScaleBarStep(
            viewport.CenterLatitude,
            viewport.Zoom,
            maxBar,
            viewport.TileSize);

        Style pillStyle = global::Ravia.Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(float.NaN, float.NaN, 8f, 8f),
            Direction = FlexDirection.Column,
            AlignItems = AlignItems.FlexStart,
            Padding = new Edges(4f, 8f, 4f, 8f),
            GapRow = 3f,
            BorderRadius = Corners.All(6f),
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            BorderWidth = 1f,
        };
        _ = b.OpenBox(in pillStyle);

        Style labelStyle = global::Ravia.Style.Default with
        {
            FontSize = 11f,
            FontWeight = 600,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            Flags = StyleFlags.TextNoWrap,
        };
        _ = b.Text(in labelStyle, step.LabelUtf8);

        Style barStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(step.WidthPt),
            Height = Dimension.Px(2.5f),
            BorderRadius = Corners.All(1f),
            Background = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        };
        _ = b.OpenBox(in barStyle);
        b.CloseBox();
        b.CloseBox();
    }

    private void RenderAttributionOverlay(ref FrameBuilder b)
    {
        string? text = !string.IsNullOrWhiteSpace(Attribution)
            ? Attribution
            : (string.Equals(StyleUrl, MapLibreStylePresets.SpotgideStyleUrl, StringComparison.OrdinalIgnoreCase)
                ? MapLibreStylePresets.SpotgideAttribution
                : null);

        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        if (!string.Equals(_cachedAttributionSource, text, StringComparison.Ordinal))
        {
            _cachedAttributionSource = text;
            _cachedAttributionUtf8 = Encoding.UTF8.GetBytes(text);
        }

        byte[]? utf8 = _cachedAttributionUtf8;
        if (utf8 is null || utf8.Length == 0)
        {
            return;
        }

        Style pillStyle = global::Ravia.Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(float.NaN, 8f, 8f, float.NaN),
            Padding = new Edges(3f, 7f, 3f, 7f),
            BorderRadius = Corners.All(5f),
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            BorderWidth = 1f,
        };
        _ = b.OpenBox(in pillStyle);

        Style textStyle = global::Ravia.Style.Default with
        {
            FontSize = 10f,
            FontWeight = 400,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
            Flags = StyleFlags.TextNoWrap,
        };
        _ = b.Text(in textStyle, utf8);
        b.CloseBox();
    }

    private MapLibreController ResolveActiveController()
    {
        if (Controller is not null)
        {
            return Controller;
        }

        return _defaultController ??= new MapLibreController();
    }

    private void SyncControllerAndParameters()
    {
        MapLibreController active = ResolveActiveController();
        if (!ReferenceEquals(_observedController, active))
        {
            DetachControllerCallbacks(_observedController);
        }

        Observe(ref _observedController, active);
        active.ViewStyleLoadedHandler = _onStyleLoadedAction;
        active.ViewMapIdleHandler = _onMapIdleAction;
        active.ViewErrorHandler = _onErrorAction;

        if (!string.IsNullOrWhiteSpace(StyleJson))
        {
            active.SetStyleJson(StyleJson);
        }
        else if (!string.IsNullOrWhiteSpace(StyleUrl))
        {
            active.SetStyleUrl(StyleUrl);
        }

        if (Projection.HasValue)
        {
            active.SetProjection(Projection.Value);
        }
    }

    private static void DetachControllerCallbacks(MapLibreController? controller)
    {
        if (controller is null)
        {
            return;
        }

        controller.ViewStyleLoadedHandler = null;
        controller.ViewMapIdleHandler = null;
        controller.ViewErrorHandler = null;
    }

    private void InvokeStyleLoaded()
    {
        if (OnStyleLoaded.HasValue)
        {
            OnStyleLoaded.Invoke();
        }
    }

    private void InvokeMapIdle()
    {
        if (OnMapIdle.HasValue)
        {
            OnMapIdle.Invoke();
        }
    }

    private void InvokeError(string message)
    {
        if (OnError.HasValue)
        {
            OnError.Invoke(message);
        }
    }
}
