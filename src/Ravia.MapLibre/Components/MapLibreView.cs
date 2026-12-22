using System.Diagnostics.CodeAnalysis;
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
public sealed partial class MapLibreView : RaviaComponent, IMapLibreViewEventSink
{
    private const uint OuterBoxStableKey = 0x4D4C_4258u; // 'MLBX'
    private const uint ViewportStableKey = 0x4D4C_5650u; // 'MLVP'
    private const uint CascadeStableKey = 0x4D4C_4353u;  // 'MLCS'
    private const uint CascadeCallSiteId = 0x4D4C_0001u;
    private const uint PopupCascadeStableKey = 0x4D4C_5048u; // 'MLPH'
    private const uint PopupCascadeCallSiteId = 0x4D4C_0002u;
    private const ushort ViewportEventSlot = 1;
    private const ushort NavZoomInSlot = 2;
    private const ushort NavZoomOutSlot = 3;
    private const ushort NavCompassSlot = 4;
    private const ushort NavPitchSlot = 5;
    private const double WheelZoomSensitivity = 0.0045;
    private const double MaxWheelZoomDeltaPerEvent = 0.75;
    private const double BearingDegreesPerPt = 0.45;
    private const double PitchDegreesPerPt = 0.35;
    private const float SecondaryDragSlopSq = 16f; // 4 pt

    private MapLibreController? _defaultController;
    private MapLibreController? _observedController;
    private MapEdgeInsets? _appliedCameraPadding;
    private bool _isPanning;
    private string? _cachedAttributionSource;
    private byte[]? _cachedAttributionUtf8;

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

    /// <summary>
    /// Optional declarative camera edge padding in logical points (e.g., to shift the optical map center
    /// above a bottom sheet). Transitioning back to <c>null</c> leaves <see cref="MapLibreController.Padding"/>
    /// untouched so imperative <see cref="MapLibreController.SetPadding"/> calls can take over cleanly.
    /// </summary>
    [Parameter]
    public MapEdgeInsets? CameraPadding { get; set; }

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
    /// Controlled independently of <see cref="Interactive"/>.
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

    /// <summary>
    /// Optional fallback fragment rendered inside the map viewport when GPU rendering is unavailable
    /// (e.g., <c>M14</c> <see cref="RenderCapabilities.None"/> CPU mode). Receives the current
    /// <see cref="MapViewportSnapshot"/> so apps can mount a 2D <c>&lt;MapView&gt;</c> or custom card.
    /// </summary>
    [Parameter]
    public RenderFragment<MapViewportSnapshot> Fallback { get; set; }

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
        if (TryGetActiveController(out MapLibreController? active))
        {
            SyncControllerAndParameters(active);
        }
    }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        if (TryGetActiveController(out MapLibreController? active))
        {
            SyncControllerAndParameters(active);
        }
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        EndViewUserGesture(_observedController);
        _observedController?.DetachViewSink(this);
        _popupHost.Clear();
        ResetInteractionTrackingState();
        _appliedCameraPadding = null;
        _observedController = null;
        if (_defaultController is not null)
        {
            _defaultController.Dispose();
            _defaultController = null;
        }
    }

    /// <inheritdoc />
    public override bool AcceptsWheel(int slotId) =>
        slotId == ViewportEventSlot &&
        Interactive &&
        ScrollZoomEnabled &&
        WheelZoomMode == WheelZoomMode.Always;

    /// <inheritdoc />
    public override bool AcceptsWheel(int slotId, KeyModifiers modifiers)
    {
        if (slotId != ViewportEventSlot || !Interactive || !ScrollZoomEnabled)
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
    public override bool AcceptsContextMenu(int slotId) =>
        slotId == ViewportEventSlot &&
        OnContextMenu.HasValue &&
        (!Interactive || !DragRotateEnabled);

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        bool gpuMapSupported = b.ActiveCapabilities != RenderCapabilities.None;
        MapLibreController controller = ResolveOrCreateControllerForRender(gpuMapSupported);
        SyncControllerAndParameters(controller);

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

        if (!gpuMapSupported)
        {
            RenderCpuFallbackViewport(ref b, selfId, controller, in viewportStyle);
            b.CloseBox();
            return;
        }

        InteractionFlags interaction = InteractionFlags.Hoverable;
        if (Interactive && ScrollZoomEnabled && WheelZoomMode != WheelZoomMode.Disabled)
        {
            interaction |= InteractionFlags.Scrollable;
        }

        if (OnMapClick.HasValue || ChildContent.HasValue || (Interactive && InertiaEnabled))
        {
            interaction |= InteractionFlags.Clickable;
        }

        if (Interactive && KeyboardEnabled)
        {
            interaction |= InteractionFlags.Focusable | InteractionFlags.KeyInput;
        }

        if (OnMouseMove.HasValue)
        {
            interaction |= InteractionFlags.PointerMove;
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
                if (controller.HasPendingResizeEvent)
                {
                    b.EnqueuePostPruneCallback(controller.FlushPendingResizeCallback);
                }
            }

            CursorStyle cursor = Interactive && DragPanEnabled
                ? (_isPanning ? CursorStyle.Grabbing : CursorStyle.Grab)
                : CursorStyle.Default;
            _ = b.TryAttachCursorStyle(vpNodeIdx, cursor);
            b.SetAccessibilityRole(vpNodeIdx, selfId.Value, ViewportStableKey, AccessibilityRole.Group);
            if (!string.IsNullOrEmpty(AriaLabel))
            {
                b.SetAccessibilityLabel(vpNodeIdx, selfId.Value, ViewportStableKey, AriaLabel);
            }

            if (!string.IsNullOrEmpty(TestId))
            {
                b.SetTestId(vpNodeIdx, selfId.Value, ViewportStableKey, TestId);
            }

            GestureCapabilities caps = ComposeGestureCapabilities();
            if (caps != GestureCapabilities.None)
            {
                b.RegisterGestureTarget(
                    selfId.Value,
                    ViewportStableKey,
                    vpNodeIdx,
                    ViewportEventSlot,
                    caps);
            }
        }

        MapViewportSnapshot viewport = controller.CreateSnapshot(settledW, settledH, b.DpiScale);

        if (ShowHeadingPuck && UserLocation is MapLocationFix fix)
        {
            MapLibreHeadingPuck.Render(ref b, in viewport, in fix, controller.RenderedCamera.Bearing);
        }

        if (ChildContent.HasValue)
        {
            MapLibrePopupHost popupHost = _popupHost;
            using CascadingValueScope<MapLibrePopupHost> popupScope = b.PushCascadingValue(
                selfId,
                PopupCascadeCallSiteId,
                PopupCascadeStableKey,
                in popupHost,
                isFixed: true);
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

    private void RenderCpuFallbackViewport(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        MapLibreController controller,
        in Style viewportStyle)
    {
        uint fallbackNodeIdx = b.OpenBox(
            in viewportStyle,
            selfId.Value,
            ViewportStableKey,
            InteractionFlags.None,
            eventSlotId: 0);

        float settledW = 0f;
        float settledH = 0f;
        if (fallbackNodeIdx != ElementNode.NoneIndex)
        {
            LayoutBox settled = b.BeginLayoutBox(selfId, ViewportStableKey, fallbackNodeIdx);
            settledW = settled.Width;
            settledH = settled.Height;
            if (settledW > 0f && settledH > 0f)
            {
                controller.SyncViewportMetrics(settledW, settledH, b.DpiScale);
                if (controller.HasPendingResizeEvent)
                {
                    b.EnqueuePostPruneCallback(controller.FlushPendingResizeCallback);
                }
            }

            b.SetAccessibilityRole(fallbackNodeIdx, selfId.Value, ViewportStableKey, AccessibilityRole.Group);
            b.SetAccessibilityLabel(
                fallbackNodeIdx,
                selfId.Value,
                ViewportStableKey,
                !string.IsNullOrEmpty(AriaLabel) ? AriaLabel : "Map unavailable in CPU software mode");

            if (!string.IsNullOrEmpty(TestId))
            {
                b.SetTestId(fallbackNodeIdx, selfId.Value, ViewportStableKey, TestId);
            }
        }

        MapViewportSnapshot viewport = controller.CreateSnapshot(settledW, settledH, b.DpiScale);

        if (Fallback.HasValue)
        {
            Fallback.Invoke(ref b, in viewport);
        }
        else
        {
            RenderCpuFallbackCard(ref b, in viewport);
        }

        if (ChildContent.HasValue)
        {
            MapLibrePopupHost popupHost = _popupHost;
            using CascadingValueScope<MapLibrePopupHost> popupScope = b.PushCascadingValue(
                selfId,
                PopupCascadeCallSiteId,
                PopupCascadeStableKey,
                in popupHost,
                isFixed: true);
            using CascadingValueScope<MapViewportSnapshot> scope = b.PushCascadingValue(
                selfId,
                CascadeCallSiteId,
                CascadeStableKey,
                in viewport);
            ChildContent.Invoke(ref b);
        }

        if (!Fallback.HasValue && viewport.HasSettledSize)
        {
            if (ShowScaleBar)
            {
                RenderScaleBarOverlay(ref b, in viewport);
            }

            RenderAttributionOverlay(ref b);
        }

        b.CloseBox();
    }

    private static void RenderCpuFallbackCard(scoped ref FrameBuilder b, in MapViewportSnapshot viewport)
    {
        Style cardStyle = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.Center,
            Padding = new Edges(16f, 16f, 16f, 16f),
            GapRow = 6f,
            Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
            Overflow = OverflowMode.Clip,
        };

        Style titleStyle = global::Ravia.Style.Default with
        {
            FontSize = 13f,
            FontWeight = 600,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        };

        Style detailStyle = global::Ravia.Style.Default with
        {
            FontSize = 11f,
            FontWeight = 400,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
        };

        _ = b.OpenBox(in cardStyle);
        _ = b.Text(in titleStyle, "3D Vector Map Unavailable in CPU Mode"u8);
        _ = b.Text(in detailStyle, "Hardware GPU acceleration is required for MapLibre rendering. Supply <Fallback> with <MapView> for 2D tiles."u8);
        _ = b.Text(in detailStyle, $"Center {viewport.CenterLatitude:F2}, {viewport.CenterLongitude:F2} · Zoom {viewport.Zoom:F1}");
        b.CloseBox();
    }

    private bool TryGetActiveController([MaybeNullWhen(false)] out MapLibreController controller)
    {
        controller = Controller ?? _defaultController;
        return controller is not null;
    }

    private MapLibreController ResolveOrCreateControllerForRender(bool gpuMapSupported)
    {
        if (Controller is not null)
        {
            return Controller;
        }

        if (_defaultController is not null)
        {
            return _defaultController;
        }

        _defaultController = gpuMapSupported
            ? new MapLibreController()
            : MapLibreController.CreateUnavailable(
                "GPU 3D/vector map rendering requires hardware GPU acceleration.");
        return _defaultController;
    }

    private void SyncControllerAndParameters(MapLibreController active)
    {
        if (!ReferenceEquals(_observedController, active))
        {
            EndViewUserGesture(_observedController);
            _observedController?.DetachViewSink(this);
            ResetInteractionTrackingState();
            _appliedCameraPadding = null;
        }

        Observe(ref _observedController, active);
        active.AttachViewSink(this);

        ReconcileActiveGesturesWithToggles(active);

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

        if (CameraPadding is MapEdgeInsets pad)
        {
            if (pad.IsValid && (!_appliedCameraPadding.HasValue || _appliedCameraPadding.Value.DiffersFrom(in pad)))
            {
                _appliedCameraPadding = pad;
                active.SetPadding(pad);
            }
        }
        else
        {
            _appliedCameraPadding = null;
        }
    }
}
