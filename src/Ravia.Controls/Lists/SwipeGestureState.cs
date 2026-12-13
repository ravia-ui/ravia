namespace Ravia.Controls;

/// <summary>Outcome of releasing a horizontal swipe on a <see cref="SwipeableRow"/> or <see cref="Dismissible"/>.</summary>
internal enum SwipeResolution : byte
{
    Close = 0,
    OpenLeading = 1,
    OpenTrailing = 2,
    DismissLeading = 3,
    DismissTrailing = 4,
}

/// <summary>Lifecycle phase of a swipe row.</summary>
internal enum SwipePhase : byte
{
    Idle = 0,
    Dragging = 1,
    Settling = 2,
    DismissSliding = 3,
    Collapsing = 4,
    Dismissed = 5,
}

/// <summary>
/// Shared zero-GC swipe engine for <see cref="SwipeableRow"/> and <see cref="Dismissible"/>: tracks a
/// <b>logical</b> offset (positive reveals the leading edge, negative the trailing edge; RTL flips the
/// physical sign), applies rubber-band resistance, resolves release thresholds/flings, and drives the
/// GPU slide-out + one-row height-collapse springs. Springs are only sampled while non-rest (D19).
/// </summary>
internal sealed class SwipeGestureState
{
    /// <summary>Maximum rubber-band travel toward a side that has no actions and cannot dismiss.</summary>
    public const float EmptySideRubberCapPt = 24f;

    /// <summary>Resistance factor applied past a tray's extent or toward an empty side.</summary>
    public const float RubberFactor = 0.35f;

    private const float SettleEpsilonPt = 0.5f;

    private static readonly SpringConfig SettleSpring = new(stiffness: 520f, damping: 46f, mass: 1f, positionEpsilon: 0.25f, velocityEpsilon: 2f);
    private static readonly SpringConfig SlideSpring = new(stiffness: 900f, damping: 60f, mass: 1f, positionEpsilon: 0.5f, velocityEpsilon: 4f);
    private static readonly SpringConfig CollapseSpring = new(stiffness: 1600f, damping: 80f, mass: 1f, positionEpsilon: 0.5f, velocityEpsilon: 4f);

    private float _dragBase;
    private float _target;
    private float _releaseOffset;
    private float _releaseVelocity;
    private bool _pendingKick;
    private bool _springActive;
    private bool _heightInitialized;
    private bool _snapRequested;

    /// <summary>Current lifecycle phase.</summary>
    public SwipePhase Phase { get; private set; }

    /// <summary>Latest sampled logical offset (positive = leading revealed).</summary>
    public float Offset { get; private set; }

    /// <summary>Settled logical offset target.</summary>
    public float Target => _target;

    /// <summary>Edge that is being (or was) dismissed.</summary>
    public SwipeEdge DismissEdge { get; private set; }

    /// <summary>Latest measured row width (logical points).</summary>
    public float RowWidth { get; set; }

    /// <summary>Latest measured natural row height (logical points).</summary>
    public float RowHeight { get; set; }

    /// <summary>Current animated clip height while collapsing (or <see cref="float.NaN"/> when auto).</summary>
    public float CollapseHeight { get; private set; } = float.NaN;

    /// <summary>True while the offset is non-zero, dragging, or animating (action trays must render).</summary>
    public bool IsRevealedOrMoving =>
        Phase is SwipePhase.Dragging or SwipePhase.DismissSliding or SwipePhase.Collapsing ||
        _springActive || MathF.Abs(Offset) > 0.01f || MathF.Abs(_target) > 0.01f;

    /// <summary>True once a dismiss is in progress or completed (gestures are ignored).</summary>
    public bool IsDismissing => Phase is SwipePhase.DismissSliding or SwipePhase.Collapsing or SwipePhase.Dismissed;

    /// <summary>Converts a physical horizontal delta into a logical delta (RTL flips sign).</summary>
    public static float ToLogical(float physical, bool rtl) => rtl ? -physical : physical;

    /// <summary>Converts a logical offset into a physical <see cref="VisualEffect.TranslateX"/>.</summary>
    public static float ToPhysical(float logical, bool rtl) => rtl ? -logical : logical;

    /// <summary>
    /// Applies resistance to a raw logical offset. <paramref name="leadingLimit"/> /
    /// <paramref name="trailingLimit"/> are the free-travel extents per side: <c>+∞</c> (dismissable),
    /// a tray width, or <c>0</c> (empty side, capped at <see cref="EmptySideRubberCapPt"/>).
    /// </summary>
    public static float ApplyResistance(float raw, float leadingLimit, float trailingLimit)
    {
        if (!float.IsFinite(raw))
        {
            return 0f;
        }

        float magnitude = MathF.Abs(raw);
        float limit = raw >= 0f ? leadingLimit : trailingLimit;
        float resisted;
        if (limit <= 0f)
        {
            resisted = MathF.Min(EmptySideRubberCapPt, magnitude * RubberFactor);
        }
        else if (float.IsPositiveInfinity(limit) || magnitude <= limit)
        {
            resisted = magnitude;
        }
        else
        {
            resisted = limit + ((magnitude - limit) * RubberFactor);
        }

        return raw >= 0f ? resisted : -resisted;
    }

    /// <summary>
    /// Resolves a release. <paramref name="offset"/> and <paramref name="velocity"/> are logical; trays are
    /// action extents (0 = none); thresholds are fractions (open: of the tray, full swipe: of the row width).
    /// </summary>
    public static SwipeResolution Resolve(
        float offset,
        float velocity,
        float rowWidth,
        float leadingTray,
        float trailingTray,
        float openThreshold,
        float fullSwipeThreshold,
        float flingVelocity,
        bool leadingDismiss,
        bool trailingDismiss)
    {
        float width = float.IsFinite(rowWidth) && rowWidth > 1f ? rowWidth : 320f;
        float fling = float.IsFinite(flingVelocity) && flingVelocity > 0f ? flingVelocity : 800f;
        float open = float.IsFinite(openThreshold) ? Math.Clamp(openThreshold, 0.05f, 1f) : 0.5f;
        float full = float.IsFinite(fullSwipeThreshold) ? Math.Clamp(fullSwipeThreshold, 0.1f, 1f) : 0.6f;
        float v = float.IsFinite(velocity) ? velocity : 0f;

        if (offset > 0.01f)
        {
            if (leadingDismiss && (offset >= full * width || v >= fling))
            {
                return SwipeResolution.DismissLeading;
            }

            if (leadingTray > 0f)
            {
                if (v <= -fling)
                {
                    return SwipeResolution.Close;
                }

                if (v >= fling || offset >= open * leadingTray)
                {
                    return SwipeResolution.OpenLeading;
                }
            }

            return SwipeResolution.Close;
        }

        if (offset < -0.01f)
        {
            float mag = -offset;
            if (trailingDismiss && (mag >= full * width || v <= -fling))
            {
                return SwipeResolution.DismissTrailing;
            }

            if (trailingTray > 0f)
            {
                if (v >= fling)
                {
                    return SwipeResolution.Close;
                }

                if (v <= -fling || mag >= open * trailingTray)
                {
                    return SwipeResolution.OpenTrailing;
                }
            }
        }

        return SwipeResolution.Close;
    }

    /// <summary>Updates an active drag from a physical pan delta (relative to the press position).</summary>
    public void UpdateDrag(float physicalDeltaX, bool rtl, float leadingLimit, float trailingLimit)
    {
        if (IsDismissing)
        {
            return;
        }

        if (Phase != SwipePhase.Dragging)
        {
            Phase = SwipePhase.Dragging;
            _dragBase = Offset;
            _pendingKick = false;
        }

        float raw = _dragBase + ToLogical(physicalDeltaX, rtl);
        Offset = ApplyResistance(raw, leadingLimit, trailingLimit);
        _target = Offset;
    }

    /// <summary>Ends a drag (or any programmatic move) and animates toward the resolved target.</summary>
    public void Release(SwipeResolution resolution, float logicalVelocity, float leadingTray, float trailingTray)
    {
        float width = RowWidth > 1f ? RowWidth : 320f;
        switch (resolution)
        {
            case SwipeResolution.OpenLeading:
                SetTarget(leadingTray, logicalVelocity, SwipePhase.Settling);
                break;
            case SwipeResolution.OpenTrailing:
                SetTarget(-trailingTray, logicalVelocity, SwipePhase.Settling);
                break;
            case SwipeResolution.DismissLeading:
                DismissEdge = SwipeEdge.Leading;
                SetTarget(width + 8f, logicalVelocity, SwipePhase.DismissSliding);
                break;
            case SwipeResolution.DismissTrailing:
                DismissEdge = SwipeEdge.Trailing;
                SetTarget(-(width + 8f), logicalVelocity, SwipePhase.DismissSliding);
                break;
            default:
                SetTarget(0f, logicalVelocity, SwipePhase.Settling);
                break;
        }
    }

    /// <summary>Cancels an in-flight drag, animating back to the pre-drag offset.</summary>
    public void CancelDrag()
    {
        if (Phase == SwipePhase.Dragging)
        {
            SetTarget(_dragBase, 0f, SwipePhase.Settling);
        }
    }

    /// <summary>Snaps closed without animation (or animates when <paramref name="animated"/>).</summary>
    public void Close(bool animated)
    {
        if (IsDismissing)
        {
            return;
        }

        if (animated)
        {
            SetTarget(0f, 0f, SwipePhase.Settling);
            return;
        }

        Offset = 0f;
        _target = 0f;
        _pendingKick = false;
        _springActive = false;
        _snapRequested = true;
        Phase = SwipePhase.Idle;
    }

    /// <summary>
    /// Samples springs for this frame (call once per render) and sets <paramref name="dismissCompleted"/>
    /// when the whole dismiss (slide + optional collapse) finished during this frame.
    /// </summary>
    public void Step(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        uint offsetKey,
        uint heightKey,
        bool collapseOnDismiss,
        bool reducedMotion,
        out bool dismissCompleted)
    {
        dismissCompleted = false;

        if (_snapRequested)
        {
            _snapRequested = false;
            b.SetSpringValue(selfId, offsetKey, 0f, in SettleSpring);
        }

        switch (Phase)
        {
            case SwipePhase.Dragging:
                return;

            case SwipePhase.Dismissed:
                CollapseHeight = collapseOnDismiss ? 0f : float.NaN;
                return;

            case SwipePhase.Collapsing:
                StepCollapse(ref b, selfId, heightKey, reducedMotion, ref dismissCompleted);
                return;
        }

        if (!_springActive && !_pendingKick)
        {
            return;
        }

        SpringConfig cfg = Phase == SwipePhase.DismissSliding ? SlideSpring : SettleSpring;
        if (_pendingKick)
        {
            _pendingKick = false;
            if (reducedMotion)
            {
                b.SetSpringValue(selfId, offsetKey, _target, in cfg);
            }
            else
            {
                b.KickSpring(selfId, offsetKey, _releaseOffset, _target, _releaseVelocity, in cfg);
            }

            _springActive = true;
        }

        float value = b.UseSpring(selfId, offsetKey, _target, in cfg, out bool animating);
        Offset = value;
        if (animating && MathF.Abs(value - _target) > SettleEpsilonPt)
        {
            return;
        }

        Offset = _target;
        _springActive = false;
        if (Phase == SwipePhase.DismissSliding)
        {
            if (collapseOnDismiss)
            {
                Phase = SwipePhase.Collapsing;
                _heightInitialized = false;
                StepCollapse(ref b, selfId, heightKey, reducedMotion, ref dismissCompleted);
            }
            else
            {
                Phase = SwipePhase.Dismissed;
                dismissCompleted = true;
            }

            return;
        }

        Phase = SwipePhase.Idle;
    }

    /// <summary>Resets to a closed idle state (used when a dismissed row is reused).</summary>
    public void Reset()
    {
        Phase = SwipePhase.Idle;
        Offset = 0f;
        _target = 0f;
        _pendingKick = false;
        _springActive = false;
        _heightInitialized = false;
        CollapseHeight = float.NaN;
        _snapRequested = true;
    }

    private void StepCollapse(scoped ref FrameBuilder b, ComponentId selfId, uint heightKey, bool reducedMotion, ref bool dismissCompleted)
    {
        float natural = RowHeight > 0.5f ? RowHeight : 44f;
        if (!_heightInitialized)
        {
            _heightInitialized = true;
            b.SetSpringValue(selfId, heightKey, reducedMotion ? 0f : natural, in CollapseSpring);
        }

        float h = b.UseSpring(selfId, heightKey, 0f, in CollapseSpring, out bool animating);
        if (!animating || h <= SettleEpsilonPt)
        {
            CollapseHeight = 0f;
            Phase = SwipePhase.Dismissed;
            dismissCompleted = true;
            return;
        }

        CollapseHeight = MathF.Max(0f, h);
    }

    private void SetTarget(float target, float velocity, SwipePhase phase)
    {
        _releaseOffset = Offset;
        _releaseVelocity = float.IsFinite(velocity) ? velocity : 0f;
        _target = target;
        _pendingKick = true;
        Phase = phase;
    }
}
