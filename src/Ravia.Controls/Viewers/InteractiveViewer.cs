namespace Ravia.Controls;

/// <summary>
/// Pan / pinch-zoom viewport (Flutter <c>InteractiveViewer</c> parity): the content is laid out once and moved with a
/// GPU <see cref="VisualEffect"/> transform, so pinch, pan, wheel zoom and inertia never re-solve layout
/// (<c>LayoutSolveCount</c> stays constant) and allocate <c>0 B</c>. Children stay fully interactive (hit-testing is
/// transform-aware) and single taps on child buttons are delivered without delay.
/// </summary>
/// <remarks>
/// <para><b>Model:</b> a content point <c>p</c> is drawn at viewport-local <c>T + S·p</c>. Pinch keeps the focal point
/// fixed; panning is clamped (centered when the content fits, otherwise <c>T ∈ [v − S·c − m, m]</c>) with a 0.5 rubber band
/// while a finger is down. Release inertia is a critically damped spring toward <c>clamp(T + v·0.325)</c> that is
/// hard-clamped every frame, so it never overshoots a bound.</para>
/// <para><b>Arbitration:</b> registers <c>Pan</c> (non-eager while the content fits, so a parent <c>&lt;ScrollView&gt;</c>
/// or <c>&lt;TabView&gt;</c> keeps its gestures) and adds <c>PanEager</c> once zoomed/pannable or mid-gesture.
/// Double-tap uses <see cref="GestureCapabilities.DoubleTapBackgroundOnly"/>, so double-tapping a child button never zooms.
/// A plain wheel pans only while the content can pan (otherwise it bubbles); <c>Ctrl/Cmd</c>+wheel zooms.</para>
/// <para><b>Keys:</b> <c>=</c>/<c>-</c> zoom ×1.25, <c>0</c> resets, arrows pan 40 pt. Springs settle (0% idle CPU).</para>
/// </remarks>
[RaviaStyleTarget("InteractiveViewer")]
public sealed partial class InteractiveViewer : RaviaComponent
{
    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.InteractiveViewer;

    private const uint ViewportKey = 0x4956_5650u; // 'IVVP'
    private const uint ContentKey = 0x4956_434Fu; // 'IVCO'
    private const uint ContentMeasureKey = 0x4956_434Du; // 'IVCM'
    private const uint SpringXKey = 0x4956_5358u; // 'IVSX'
    private const uint SpringYKey = 0x4956_5359u; // 'IVSY'
    private const uint SpringPKey = 0x4956_5350u; // 'IVSP'
    private const ushort ViewerSlotId = 1;
    private const float DefaultHeightPt = 240f;

    /// <summary>Critically damped inertia spring (<c>ω = 12</c>, <c>ζ = 1</c>; <c>ωτ = 3.9 ≥ 1</c> so the projected target is never overshot).</summary>
    internal static readonly SpringConfig InertiaSpring = new(stiffness: 144f, damping: 24f, mass: 1f, positionEpsilon: 0.25f, velocityEpsilon: 2f);

    private static readonly SpringConfig ZoomSpring = new(stiffness: 300f, damping: 35f, mass: 1f, positionEpsilon: 0.001f, velocityEpsilon: 0.01f);

    private ViewportInfo _viewport = ViewportInfo.Create(1024f, 768f, 1f, SafeAreaInsets.Zero);
    private bool _reducedMotion;
    private InteractiveViewerController? _attachedController;
    private ViewerTransform _t = ViewerTransform.Identity;
    private float _vpW;
    private float _vpH;
    private float _contentW;
    private float _contentH;
    private bool _contentMeasured;

    /// <summary>Content rendered inside the transformed layer.</summary>
    [Parameter]
    public RenderFragment ChildContent { get; set; }

    /// <summary>Minimum zoom factor (default <c>1</c>).</summary>
    [Parameter]
    public float MinScale { get; set; } = 1f;

    /// <summary>Maximum zoom factor (default <c>4</c>).</summary>
    [Parameter]
    public float MaxScale { get; set; } = 4f;

    /// <summary>Zoom factor a double-tap toggles to (default <c>2</c>; <c>≤ MinScale</c> disables double-tap zoom).</summary>
    [Parameter]
    public float DoubleTapScale { get; set; } = 2f;

    /// <summary>Extra pannable margin around the content in logical points (default <c>0</c>).</summary>
    [Parameter]
    public float BoundaryMargin { get; set; }

    /// <summary>When <c>true</c> (default), one-finger / mouse drags pan the content.</summary>
    [Parameter]
    public bool PanEnabled { get; set; } = true;

    /// <summary>When <c>true</c> (default), pinch, double-tap, <c>Ctrl/Cmd</c>+wheel and <c>=</c>/<c>-</c> zoom.</summary>
    [Parameter]
    public bool ScaleEnabled { get; set; } = true;

    /// <summary>When <c>true</c> (default), releasing a pan continues with clamped inertia.</summary>
    [Parameter]
    public bool InertiaEnabled { get; set; } = true;

    /// <summary>
    /// When <c>true</c> (default), the content is laid out at the viewport size. When <c>false</c>, it is laid out at
    /// <see cref="ContentWidth"/> × <see cref="ContentHeight"/> (or measured at its natural size when those are <c>0</c>).
    /// </summary>
    [Parameter]
    public bool Constrained { get; set; } = true;

    /// <summary>Unconstrained content width in logical points (<c>0</c> = measure the natural width).</summary>
    [Parameter]
    public float ContentWidth { get; set; }

    /// <summary>Unconstrained content height in logical points (<c>0</c> = measure the natural height).</summary>
    [Parameter]
    public float ContentHeight { get; set; }

    /// <summary>Wheel zoom sensitivity: one wheel unit scales by <c>exp(Δy·sensitivity)</c> (default <c>0.002</c>).</summary>
    [Parameter]
    public float WheelZoomSensitivity { get; set; } = 0.002f;

    /// <summary>Optional imperative controller (<see cref="InteractiveViewerController.ZoomTo"/>, <c>Reset</c>, <c>PanBy</c>).</summary>
    [Parameter]
    public InteractiveViewerController? Controller { get; set; }

    /// <summary>Zero-GC callback invoked with the resting target transform when a gesture or zoom command ends.</summary>
    [Parameter]
    public RaviaCallback<ViewerTransform> OnInteractionEnd { get; set; }

    /// <summary>Optional accessibility label (default <c>"Zoomable content"</c>).</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Optional explicit <c>TestId</c> lookup key for <c>Ravia.Testing</c> and E2E drivers.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride? Style { get; set; }

    /// <summary>Optional named style variant selector matched against stylesheet <c>InteractiveViewer.variant</c> rules.</summary>
    [Parameter]
    public StyleVariantId StyleVariant { get; set; }

    /// <summary>Optional public stylesheet class identifier bound from <c>Class="..."</c> by <c>Ravia.Compiler</c>.</summary>
    [Parameter]
    public StyleClassId PublicClass { get; set; }

    /// <summary>When <c>true</c>, strips visual defaults and application stylesheet rules while preserving structure, focus, semantics, and local <see cref="Style"/> overrides.</summary>
    [Parameter]
    public bool Unstyled { get; set; }

    /// <summary>Transform drawn in the latest frame.</summary>
    public ViewerTransform Transform => _t;

    /// <summary>True when the scaled content overflows the viewport on at least one axis.</summary>
    public bool CanPan =>
        ViewerTransformMath.CanPanAxis(_vpW, _contentW, _t.Scale, BoundaryMargin) ||
        ViewerTransformMath.CanPanAxis(_vpH, _contentH, _t.Scale, BoundaryMargin);

    /// <summary>True while a pinch or pan gesture is in progress.</summary>
    public bool IsInteracting => _gestureActive;

    /// <summary>True while inertia or an animated zoom/pan is running.</summary>
    public bool IsAnimating => _mode is ViewerMotion.Inertia or ViewerMotion.Zoom;

    private float SafeMinScale => float.IsFinite(MinScale) && MinScale > 0.01f ? MinScale : 1f;

    private float SafeMaxScale => float.IsFinite(MaxScale) && MaxScale >= SafeMinScale ? MaxScale : MathF.Max(SafeMinScale, 4f);

    private float SafeMargin => float.IsFinite(BoundaryMargin) && BoundaryMargin > 0f ? BoundaryMargin : 0f;

    private float ResetScale => Math.Clamp(1f, SafeMinScale, SafeMaxScale);

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        bool changed = false;
        if (b.TryReadCascadingValue(name: null, out ViewportInfo next) && !_viewport.Equals(next))
        {
            _viewport = next;
            changed = true;
        }

        if (b.TryReadCascadingValue(name: null, out AccessibilityPreferences a11y) && a11y.PrefersReducedMotion != _reducedMotion)
        {
            // Reduced motion: animated zooms / pans and release inertia snap to their end state.
            _reducedMotion = a11y.PrefersReducedMotion;
            changed = true;
        }

        return changed;
    }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        if (!ReferenceEquals(_attachedController, Controller))
        {
            _attachedController?.Detach(this);
            _attachedController = Controller;
            _attachedController?.Attach(this);
        }
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        _attachedController?.Detach(this);
        _attachedController = null;
        base.OnUnmount();
    }

    internal void RequestRender() => StateHasChanged();

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        if (TryGetSettledLayoutBox(out LayoutBox vp, ViewportKey) && vp.Width > 0.5f && vp.Height > 0.5f)
        {
            _vpW = vp.Width;
            _vpH = vp.Height;
        }

        _rendering = true;
        ResolveContentSize(out bool explicitW, out bool explicitH);
        ConsumeControllerCommands();
        AdvanceMotion(ref b, selfId);
        _rendering = false;

        bool canPan = CanPan;
        InteractionState vpInteraction = b.GetInteraction(ViewportKey);
        bool focusRing = vpInteraction.ShowFocusRing;
        StyleConditionFlags conditions = StyleConditionFlagsHelper.FromInteraction(in vpInteraction);

        Style structuralRoot = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Height = Dimension.Px(DefaultHeightPt),
            MinWidth = Dimension.Px(0f),
            MinHeight = Dimension.Px(0f),
            Position = PositionMode.Relative,
            Overflow = OverflowMode.Clip,
            FlexShrink = 0f,
        };
        StyleOverride localStyle = Style ?? StyleOverride.None;
        Style root = ControlRootStyleHelper.ResolveRoot(
            ref b,
            in structuralRoot,
            StyleOverride.None,
            in localStyle,
            StyleVariant,
            PublicClass,
            Unstyled,
            conditions,
            suppressGlobalRules: false,
            attachVisualEffect: true,
            out StyleOverride resolved);
        root.Overflow = OverflowMode.Clip;

        InteractionFlags flags = InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable |
            InteractionFlags.KeyInput | InteractionFlags.Scrollable;
        uint rootIdx = b.OpenBox(in root, selfId.Value, ViewportKey, flags, ViewerSlotId);
        ControlRootStyleHelper.ApplyChannels(ref b, rootIdx, in resolved);
        b.RegisterLayoutSettleWaiter(selfId, rootIdx, _vpW, _vpH, ViewportKey);
        b.RegisterGestureTarget(selfId.Value, ViewportKey, rootIdx, ViewerSlotId, ResolveGestureCapabilities(canPan));
        if (canPan && PanEnabled && _viewport.InputModality == InputModality.Pointer)
        {
            _ = b.TryAttachCursorStyle(rootIdx, _panning ? CursorStyle.Grabbing : CursorStyle.Grab);
        }

        b.SetAccessibilityRole(rootIdx, selfId.Value, ViewportKey, AccessibilityRole.Group);
        b.SetAccessibilityLabel(rootIdx, selfId.Value, ViewportKey, string.IsNullOrEmpty(AriaLabel) ? "Zoomable content" : AriaLabel);
        EmitZoomValue(ref b, rootIdx, selfId.Value);
        b.SetTestId(rootIdx, selfId.Value, ViewportKey, TestId);

        Style content = global::Ravia.Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(0f, float.NaN, float.NaN, 0f),
            Width = Constrained ? Dimension.Percent(100f) : explicitW ? Dimension.Px(ContentWidth) : Dimension.Auto,
            Height = Constrained ? Dimension.Percent(100f) : explicitH ? Dimension.Px(ContentHeight) : Dimension.Auto,
            FlexShrink = 0f,
            Direction = FlexDirection.Column,
        };
        var fx = new VisualEffect(_t.TranslateX, _t.TranslateY, _t.Scale, _t.Scale, 1f, 0f, 0f, 0f);
        b.AttachVisualEffect(ref content, in fx);
        uint contentIdx = b.OpenBox(in content, selfId.Value, ContentKey);
        if (!Constrained && (!explicitW || !explicitH))
        {
            b.RegisterLayoutSettleWaiter(selfId, contentIdx, _contentMeasured ? _contentW : 0f, _contentMeasured ? _contentH : 0f, ContentMeasureKey);
        }

        if (ChildContent.HasValue)
        {
            ChildContent.Invoke(ref b);
        }

        b.CloseBox();

        if (focusRing)
        {
            ListFocusRing.Render(ref b);
        }

        b.CloseBox();

        if (_attachedController is { } controller)
        {
            controller.Current = _t;
            controller.IsAnimating = IsAnimating;
        }
    }

    private GestureCapabilities ResolveGestureCapabilities(bool canPan)
    {
        GestureCapabilities caps = GestureCapabilities.None;
        if (ScaleEnabled)
        {
            caps |= GestureCapabilities.Pinch;
            if (DoubleTapScale > SafeMinScale + 0.01f)
            {
                caps |= GestureCapabilities.DoubleTap | GestureCapabilities.DoubleTapBackgroundOnly;
            }
        }

        if (PanEnabled)
        {
            caps |= GestureCapabilities.Pan;
            if (canPan || _gestureActive)
            {
                caps |= GestureCapabilities.PanEager;
            }
        }

        return caps;
    }

    private void ResolveContentSize(out bool explicitW, out bool explicitH)
    {
        explicitW = !Constrained && float.IsFinite(ContentWidth) && ContentWidth > 0f;
        explicitH = !Constrained && float.IsFinite(ContentHeight) && ContentHeight > 0f;
        float measuredW = 0f;
        float measuredH = 0f;
        bool measured = false;
        if (!Constrained && (!explicitW || !explicitH) &&
            TryGetSettledLayoutBox(out LayoutBox box, ContentMeasureKey) &&
            box.Width > 0.5f &&
            box.Height > 0.5f)
        {
            measuredW = box.Width;
            measuredH = box.Height;
            measured = true;
        }

        // First frame (unknown viewport / unmeasured content): fall back to the viewport size (identity transform).
        float fallbackW = _vpW;
        float fallbackH = _vpH;
        _contentW = Constrained ? _vpW : explicitW ? ContentWidth : measured ? measuredW : fallbackW;
        _contentH = Constrained ? _vpH : explicitH ? ContentHeight : measured ? measuredH : fallbackH;
        if (measured && !_contentMeasured)
        {
            // First settle: re-clamp without animation.
            _contentMeasured = true;
            if (!_gestureActive)
            {
                StopMotion();
                _t = ClampTransform(_t);
            }
        }
    }

    private void EmitZoomValue(scoped ref FrameBuilder b, uint idx, uint compId)
    {
        Span<byte> buf = stackalloc byte[16];
        int percent = (int)MathF.Round(_t.Scale * 100f);
        if (percent.TryFormat(buf, out int written, default, System.Globalization.CultureInfo.InvariantCulture))
        {
            buf[written++] = (byte)'%';
            b.SetAccessibilityValue(idx, compId, ViewportKey, buf[..written]);
        }
    }

    private ViewerTransform ClampTransform(in ViewerTransform t)
    {
        float s = Math.Clamp(t.Scale, SafeMinScale, SafeMaxScale);
        return ViewerTransformMath.Clamp(new ViewerTransform(s, t.TranslateX, t.TranslateY), _vpW, _vpH, _contentW, _contentH, SafeMargin);
    }

    private void GetBounds(float scale, out float minX, out float maxX, out float minY, out float maxY)
    {
        ViewerTransformMath.GetBounds(_vpW, _contentW, scale, SafeMargin, out minX, out maxX);
        ViewerTransformMath.GetBounds(_vpH, _contentH, scale, SafeMargin, out minY, out maxY);
    }
}
