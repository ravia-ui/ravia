using System.Text;

namespace Ravia.Maps;

/// <summary>
/// Zero-GC steady-state 2D slippy map component rendered over Ravia's native <c>&lt;Canvas&gt;</c>
/// draw-list with Web Mercator projection, 4-level ancestor sub-rect tile fallback, GPX polylines,
/// interactive pan/pinch/wheel/double-tap camera controls, zero-GC metric scale bar and attribution
/// overlays, cascaded <see cref="MapViewportSnapshot"/> for <see cref="MapMarker"/> overlays, and
/// identical Frame-1 <c>RaviaOffscreenRenderer</c> static PNG/JPEG export.
/// </summary>
public sealed class MapView : RaviaComponent
{
    private const uint CanvasStableKey = 0x4D56_434Eu; // 'MVCN'
    private const uint CascadeStableKey = 0x4D56_4353u; // 'MVCS'
    private const uint CascadeCallSiteId = 0x4D56_0001u;
    private const ushort CanvasEventSlot = 1;
    private const double WheelZoomSensitivity = 0.0045;
    private const double MaxWheelZoomDeltaPerEvent = 0.75;

    private readonly MapTilePipeline _pipeline = new();
    private readonly PolylineSimplifier _polylineSimplifier = new();

    private MapController? _defaultController;
    private MapController? _observedController;
    private bool _isPanning;
    private string? _cachedAttributionSource;
    private byte[]? _cachedAttributionUtf8;

    /// <summary>Optional external camera controller; an internal default controller is created when omitted.</summary>
    [Parameter]
    public MapController? Controller { get; set; }

    /// <summary>Pluggable raster tile source (e.g., <see cref="MapTileSources.CreateSpotgide"/> or <see cref="ProceduralMapTileSource"/>).</summary>
    [Parameter]
    public IMapTileSource? TileSource { get; set; }

    /// <summary>Optional GPX or custom geographic polyline layers painted over map tiles.</summary>
    [Parameter]
    public IReadOnlyList<MapPolyline>? Polylines { get; set; }

    /// <summary>Controls how mouse-wheel / trackpad scroll gestures interact with the map vs enclosing scrollables (default <see cref="WheelZoomMode.Always"/>).</summary>
    [Parameter]
    public WheelZoomMode WheelZoomMode { get; set; } = WheelZoomMode.Always;

    /// <summary>
    /// When <c>true</c> (default), enables pan, pinch, wheel zoom, double-tap zoom, grab cursor,
    /// and <see cref="OnMapClick"/>. When <c>false</c>, renders a static non-interactive map so
    /// parent containers receive clicks and scroll events.
    /// </summary>
    [Parameter]
    public bool Interactive { get; set; } = true;

    /// <summary>When <c>true</c> (default), displays a discrete 1-2-5 metric scale bar at the bottom-left.</summary>
    [Parameter]
    public bool ShowScaleBar { get; set; } = true;

    /// <summary>When <c>true</c> (default), displays the bottom-right attribution pill when attribution text is available.</summary>
    [Parameter]
    public bool ShowAttribution { get; set; } = true;

    /// <summary>Optional attribution override; falls back to <see cref="IMapTileSource.Attribution"/> when null.</summary>
    [Parameter]
    public string? Attribution { get; set; }

    /// <summary>Fallback background fill color behind unloaded tiles.</summary>
    [Parameter]
    public ColorToken BackgroundColor { get; set; }

    /// <summary>Optional <c>Class</c>/<c>Style</c> override applied to the map viewport container.</summary>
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

    /// <summary>Optional zero-GC callback invoked with the clicked WGS-84 <see cref="GeoPoint"/> on tap/click.</summary>
    [Parameter]
    public RaviaCallback<GeoPoint> OnMapClick { get; set; }

    /// <summary>Exposes the active <see cref="MapTilePipeline"/> for internal diagnostics and unit tests.</summary>
    internal MapTilePipeline Pipeline => _pipeline;

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        SyncControllerObservation();
    }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        SyncControllerObservation();
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        _pipeline.Unmount();
        _isPanning = false;
        _observedController = null;
    }

    /// <inheritdoc />
    public override bool AcceptsWheel(int slotId) =>
        Interactive && slotId == CanvasEventSlot && WheelZoomMode == WheelZoomMode.Always;

    /// <inheritdoc />
    public override bool AcceptsWheel(int slotId, KeyModifiers modifiers)
    {
        if (!Interactive || slotId != CanvasEventSlot)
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
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        MapController controller = ResolveActiveController();
        SyncControllerObservation();

        IMapTileSource? source = TileSource;
        _pipeline.SyncSource(source, controller.RetryEpoch, b.Images);

        Style canvasStyle = global::Ravia.Style.Default with
        {
            Position = PositionMode.Relative,
            Width = Dimension.Percent(100f),
            Height = Dimension.Px(360f),
            Overflow = OverflowMode.Clip,
            Background = BackgroundColor.IsVisible
                ? BackgroundColor
                : ColorToken.FromTheme(ThemeColorId.Surface),
        };
        Style?.ApplyTo(ref canvasStyle);
        // Always enforce OverflowMode.Clip so translated markers and seam-inflated tiles clip cleanly.
        canvasStyle.Overflow = OverflowMode.Clip;

        bool interactive = Interactive;
        if (!interactive)
        {
            _isPanning = false;
        }

        InteractionFlags interaction = InteractionFlags.None;
        if (interactive)
        {
            interaction = InteractionFlags.Hoverable | InteractionFlags.Scrollable;
            if (OnMapClick.HasValue)
            {
                interaction |= InteractionFlags.Clickable;
            }
        }

        CanvasDrawContext ctx = b.BeginCanvas(
            in canvasStyle,
            out uint canvasNodeIdx,
            out float settledW,
            out float settledH,
            selfId.Value,
            CanvasStableKey,
            interaction,
            CanvasEventSlot);

        if (canvasNodeIdx != ElementNode.NoneIndex)
        {
            if (interactive)
            {
                _ = b.TryAttachCursorStyle(canvasNodeIdx, _isPanning ? CursorStyle.Grabbing : CursorStyle.Grab);
            }

            b.SetAccessibilityRole(canvasNodeIdx, selfId.Value, CanvasStableKey, AccessibilityRole.Group);
            if (!string.IsNullOrEmpty(AriaLabel))
            {
                b.SetAccessibilityLabel(canvasNodeIdx, selfId.Value, CanvasStableKey, AriaLabel);
            }

            if (!string.IsNullOrEmpty(TestId))
            {
                b.SetTestId(canvasNodeIdx, selfId.Value, CanvasStableKey, TestId);
            }

            if (interactive)
            {
                b.RegisterGestureTarget(
                    selfId.Value,
                    CanvasStableKey,
                    canvasNodeIdx,
                    CanvasEventSlot,
                    GestureCapabilities.Pan | GestureCapabilities.PanEager | GestureCapabilities.Pinch | GestureCapabilities.DoubleTap);
            }
        }

        MapViewportSnapshot viewport = controller.CreateSnapshot(settledW, settledH, b.DpiScale);

        if (canvasNodeIdx != ElementNode.NoneIndex)
        {
            if (viewport.HasSettledSize)
            {
                _ = _pipeline.PaintTiles(
                    ref ctx,
                    in viewport,
                    b.Images,
                    selfId,
                    b.CurrentFrame,
                    cpuMode: b.ActiveCapabilities == RenderCapabilities.None);
                PaintPolylines(ref ctx, in viewport);
            }

            b.CommitCanvasCommands(canvasNodeIdx, ctx);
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
            if (ShowScaleBar)
            {
                RenderScaleBarOverlay(ref b, in viewport);
            }

            if (ShowAttribution)
            {
                RenderAttributionOverlay(ref b, source);
            }
        }

        b.EndCanvas();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (!Interactive || slotId != CanvasEventSlot)
        {
            return;
        }

        MapController controller = ResolveActiveController();
        switch (e.Kind)
        {
            case UiEventKind.PanStart:
                if (!_isPanning)
                {
                    _isPanning = true;
                    StateHasChanged();
                }

                break;

            case UiEventKind.PanUpdate:
                controller.PanByPixels(e.DeltaX, e.DeltaY);
                break;

            case UiEventKind.PanEnd:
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
                if (OnMapClick.HasValue && TryGetCanvasLocalPoint(e.PointerX, e.PointerY, out float lx, out float ly, out float w, out float h))
                {
                    GeoPoint geo = controller.CreateSnapshot(w, h, 1f).Unproject(lx, ly);
                    OnMapClick.Invoke(geo);
                }

                break;
        }
    }

    private void HandlePinchUpdate(MapController controller, in UiEvent e)
    {
        if (TryGetCanvasLocalPoint(e.PointerX, e.PointerY, out float lx, out float ly, out float w, out float h))
        {
            if (float.IsFinite(e.Scale) && e.Scale > 0f && MathF.Abs(e.Scale - 1f) > 1e-5f)
            {
                double deltaZoom = Math.Log2(e.Scale);
                controller.ZoomAt(deltaZoom, lx, ly, w, h);
            }
        }
        else if (float.IsFinite(e.Scale) && e.Scale > 0f && MathF.Abs(e.Scale - 1f) > 1e-5f)
        {
            controller.ZoomAt(Math.Log2(e.Scale), 0f, 0f, 0f, 0f);
        }

        if (e.DeltaX != 0f || e.DeltaY != 0f)
        {
            controller.PanByPixels(e.DeltaX, e.DeltaY);
        }
    }

    private void HandleWheel(MapController controller, in UiEvent e)
    {
        if (!float.IsFinite(e.ScrollDeltaY) || MathF.Abs(e.ScrollDeltaY) <= 1e-5f)
        {
            return;
        }

        double deltaZoom = Math.Clamp(e.ScrollDeltaY * WheelZoomSensitivity, -MaxWheelZoomDeltaPerEvent, MaxWheelZoomDeltaPerEvent);
        if (TryGetCanvasLocalPoint(e.PointerX, e.PointerY, out float lx, out float ly, out float w, out float h))
        {
            controller.ZoomAt(deltaZoom, lx, ly, w, h);
        }
        else
        {
            controller.ZoomAt(deltaZoom, 0f, 0f, 0f, 0f);
        }
    }

    private void HandleDoubleTap(MapController controller, in UiEvent e)
    {
        if (TryGetCanvasLocalPoint(e.PointerX, e.PointerY, out float lx, out float ly, out float w, out float h))
        {
            controller.ZoomAt(1.0, lx, ly, w, h);
        }
        else
        {
            controller.ZoomIn(1.0);
        }
    }

    private bool TryGetCanvasLocalPoint(float globalX, float globalY, out float localX, out float localY, out float width, out float height)
    {
        if (TryGetSettledLayoutBox(out LayoutBox canvasBox, CanvasStableKey) &&
            canvasBox.Width > 0f &&
            canvasBox.Height > 0f)
        {
            localX = globalX - canvasBox.X;
            localY = globalY - canvasBox.Y;
            width = canvasBox.Width;
            height = canvasBox.Height;
            return true;
        }

        localX = 0f;
        localY = 0f;
        width = 0f;
        height = 0f;
        return false;
    }

    private void PaintPolylines(ref CanvasDrawContext ctx, in MapViewportSnapshot viewport)
    {
        IReadOnlyList<MapPolyline>? polylines = Polylines;
        if (polylines is null || polylines.Count == 0)
        {
            return;
        }

        int totalBudget = FrameArena.MaxCanvasPoints - 64;
        int perTrackBudget = Math.Max(64, totalBudget / Math.Max(1, polylines.Count));
        for (int i = 0; i < polylines.Count && totalBudget >= 4; i++)
        {
            MapPolyline? line = polylines[i];
            if (line is null || line.Points.Length < 2)
            {
                continue;
            }

            int used = _polylineSimplifier.DrawPolyline(
                ref ctx,
                line,
                in viewport,
                PolylineSimplifier.DefaultEpsilonPt,
                Math.Min(perTrackBudget, totalBudget));
            totalBudget -= used;
        }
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

    private void RenderAttributionOverlay(ref FrameBuilder b, IMapTileSource? source)
    {
        string? text = !string.IsNullOrWhiteSpace(Attribution) ? Attribution : source?.Attribution;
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

    private MapController ResolveActiveController()
    {
        if (Controller is not null)
        {
            return Controller;
        }

        return _defaultController ??= new MapController();
    }

    private void SyncControllerObservation()
    {
        MapController active = ResolveActiveController();
        Observe(ref _observedController, active);
    }
}
