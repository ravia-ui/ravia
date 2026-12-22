namespace Ravia;

/// <summary>Lifecycle phase of an <see cref="AnimatedPresence"/> wrapper.</summary>
public enum PresencePhase : byte
{
    /// <summary>Child subtree is unmounted (emits 0 nodes and 0 animations).</summary>
    Unmounted = 0,

    /// <summary>Child subtree is animating in from its <see cref="AnimatedPresence.Enter"/> state to identity.</summary>
    Entering = 1,

    /// <summary>Child subtree is settled and fully interactive at identity.</summary>
    Mounted = 2,

    /// <summary>Child subtree is animating out toward <see cref="AnimatedPresence.Exit"/> before unmounting.</summary>
    Exiting = 3,
}

/// <summary>
/// Zero-GC cascaded presence state provided by <see cref="AnimatedPresence"/> to descendants via
/// <c>[CascadingParameter] PresenceState</c>.
/// </summary>
public readonly struct PresenceState : IEquatable<PresenceState>
{
    /// <summary>Current lifecycle phase.</summary>
    public readonly PresencePhase Phase;

    /// <summary>Normalized visibility progress in <c>[0, 1]</c> (<c>0</c> = fully hidden, <c>1</c> = fully mounted).</summary>
    public readonly float Progress;

    /// <summary>True while animating out before unmount.</summary>
    public bool IsExiting => Phase == PresencePhase.Exiting;

    /// <summary>Creates a <see cref="PresenceState"/>.</summary>
    public PresenceState(PresencePhase phase, float progress)
    {
        Phase = phase;
        Progress = progress;
    }

    /// <inheritdoc />
    public bool Equals(PresenceState other) =>
        Phase == other.Phase &&
        BitConverter.SingleToInt32Bits(Progress) == BitConverter.SingleToInt32Bits(other.Progress);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is PresenceState other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Phase, BitConverter.SingleToInt32Bits(Progress));

    /// <summary>Equality operator.</summary>
    public static bool operator ==(PresenceState left, PresenceState right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(PresenceState left, PresenceState right) => !left.Equals(right);
}

/// <summary>
/// Endpoint <see cref="VisualEffect"/> offsets interpolated between <c>Progress = 0</c> (hidden) and
/// <c>Progress = 1</c> (identity) by <see cref="AnimatedPresence"/> (0 B GC).
/// </summary>
public readonly struct PresenceTransition : IEquatable<PresenceTransition>
{
    /// <summary>No visual motion (instant identity).</summary>
    public static PresenceTransition None => new(0f, 0f, 1f, 1f, 1f);

    /// <summary>Pure opacity fade (<c>0 ↔ 1</c>).</summary>
    public static PresenceTransition Fade => new(0f, 0f, 1f, 1f, 0f);

    /// <summary>Slide up <c>16 pt</c> with opacity fade.</summary>
    public static PresenceTransition SlideUpFade => new(0f, 16f, 1f, 1f, 0f);

    /// <summary>Slide down <c>16 pt</c> with opacity fade.</summary>
    public static PresenceTransition SlideDownFade => new(0f, -16f, 1f, 1f, 0f);

    /// <summary>Slide left <c>24 pt</c> with opacity fade.</summary>
    public static PresenceTransition SlideLeftFade => new(24f, 0f, 1f, 1f, 0f);

    /// <summary>Slide right <c>24 pt</c> with opacity fade.</summary>
    public static PresenceTransition SlideRightFade => new(-24f, 0f, 1f, 1f, 0f);

    /// <summary>Subtle scale (<c>0.94 ↔ 1.0</c>) with opacity fade.</summary>
    public static PresenceTransition ScaleFade => new(0f, 0f, 0.94f, 0.94f, 0f);

    /// <summary>Hidden-state horizontal translation in logical points.</summary>
    public readonly float TranslateX;

    /// <summary>Hidden-state vertical translation in logical points.</summary>
    public readonly float TranslateY;

    /// <summary>Hidden-state horizontal scale factor.</summary>
    public readonly float ScaleX;

    /// <summary>Hidden-state vertical scale factor.</summary>
    public readonly float ScaleY;

    /// <summary>Hidden-state opacity in <c>[0, 1]</c>.</summary>
    public readonly float Opacity;

    /// <summary>Normalized horizontal transform pivot in <c>[0, 1]</c>.</summary>
    public readonly float OriginX;

    /// <summary>Normalized vertical transform pivot in <c>[0, 1]</c>.</summary>
    public readonly float OriginY;

    /// <summary>Creates a custom <see cref="PresenceTransition"/>.</summary>
    public PresenceTransition(
        float translateX,
        float translateY,
        float scaleX,
        float scaleY,
        float opacity,
        float originX = 0.5f,
        float originY = 0.5f)
    {
        TranslateX = translateX;
        TranslateY = translateY;
        ScaleX = scaleX;
        ScaleY = scaleY;
        Opacity = opacity;
        OriginX = originX;
        OriginY = originY;
    }

    /// <summary>Evaluates the interpolated <see cref="VisualEffect"/> at normalized <paramref name="progress"/> in <c>[0, 1]</c>.</summary>
    public VisualEffect Evaluate(float progress)
    {
        float p = float.IsFinite(progress) ? Math.Clamp(progress, 0f, 1f) : 1f;
        float inv = 1f - p;
        return new VisualEffect(
            TranslateX * inv,
            TranslateY * inv,
            ScaleX + ((1f - ScaleX) * p),
            ScaleY + ((1f - ScaleY) * p),
            Opacity + ((1f - Opacity) * p),
            rotationRadians: 0f,
            OriginX,
            OriginY);
    }

    /// <inheritdoc />
    public bool Equals(PresenceTransition other) =>
        BitConverter.SingleToInt32Bits(TranslateX) == BitConverter.SingleToInt32Bits(other.TranslateX) &&
        BitConverter.SingleToInt32Bits(TranslateY) == BitConverter.SingleToInt32Bits(other.TranslateY) &&
        BitConverter.SingleToInt32Bits(ScaleX) == BitConverter.SingleToInt32Bits(other.ScaleX) &&
        BitConverter.SingleToInt32Bits(ScaleY) == BitConverter.SingleToInt32Bits(other.ScaleY) &&
        BitConverter.SingleToInt32Bits(Opacity) == BitConverter.SingleToInt32Bits(other.Opacity) &&
        BitConverter.SingleToInt32Bits(OriginX) == BitConverter.SingleToInt32Bits(other.OriginX) &&
        BitConverter.SingleToInt32Bits(OriginY) == BitConverter.SingleToInt32Bits(other.OriginY);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is PresenceTransition other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(
        BitConverter.SingleToInt32Bits(TranslateX),
        BitConverter.SingleToInt32Bits(TranslateY),
        BitConverter.SingleToInt32Bits(ScaleX),
        BitConverter.SingleToInt32Bits(ScaleY),
        BitConverter.SingleToInt32Bits(Opacity),
        BitConverter.SingleToInt32Bits(OriginX),
        BitConverter.SingleToInt32Bits(OriginY));

    /// <summary>Equality operator.</summary>
    public static bool operator ==(PresenceTransition left, PresenceTransition right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(PresenceTransition left, PresenceTransition right) => !left.Equals(right);
}

/// <summary>
/// Zero-GC exit/unmount lifecycle coordinator keeping outgoing subtrees mounted until their
/// post-layout GPU exit animation settles before <see cref="ComponentHost.PruneUnvisitedChildren"/>
/// invokes <see cref="RaviaComponent.OnUnmount"/>, followed by post-prune <see cref="OnExitComplete"/>.
/// </summary>
/// <remarks>
/// Because <see cref="StyleFlags.OverlayPortal"/> roots reset GPU parent transforms in Pass 2,
/// place <c>&lt;AnimatedPresence&gt;</c> <em>inside</em> an overlay portal container rather than
/// wrapping a portal from outside.
/// </remarks>
public sealed class AnimatedPresence : RaviaComponent
{
    private const uint ProgressAnimKey = 0x5052_4553u; // 'PRES'
    private const uint WrapperNodeKey = 0x5052_5752u; // 'PRWR'
    private const uint CascadingCallSiteId = 1u;

    private PresencePhase _phase = PresencePhase.Unmounted;
    private float _progress;
    private bool _hasInitializedVisibility;
    private bool _lastVisible;
    private bool _wasManual;
    private bool _needsSnapToZero;
    private bool _needsSnapToOne;
    private bool _needsKickFromManual;
    private bool _activeSpringRelease;
    private float _manualReleaseFrom;
    private float _manualReleaseVelocity;

    /// <summary>Controls whether <see cref="ChildContent"/> is visible; flipping <c>true -&gt; false</c> plays <see cref="Exit"/> before unmounting.</summary>
    [Parameter]
    public bool Visible { get; set; }

    /// <summary>Enter transition endpoint applied while animating <c>0 -&gt; 1</c> (defaults to <see cref="PresenceTransition.Fade"/>).</summary>
    [Parameter]
    public PresenceTransition Enter { get; set; } = PresenceTransition.Fade;

    /// <summary>Exit transition endpoint applied while animating <c>1 -&gt; 0</c> (defaults to <see cref="PresenceTransition.Fade"/>).</summary>
    [Parameter]
    public PresenceTransition Exit { get; set; } = PresenceTransition.Fade;

    /// <summary>Timed transition duration in milliseconds when <see cref="UseSpring"/> is <c>false</c> (defaults to <c>200</c>).</summary>
    [Parameter]
    public int DurationMs { get; set; } = 200;

    /// <summary>Cubic-Bézier timing curve for timed transitions (defaults to <see cref="EasingCurve.EaseInOut"/>).</summary>
    [Parameter]
    public EasingCurve Curve { get; set; } = EasingCurve.EaseInOut;

    /// <summary>When <c>true</c>, drives enter/exit progress with a damped harmonic spring instead of a timed tween.</summary>
    [Parameter]
    public new bool UseSpring { get; set; }

    /// <summary>Spring parameters used when <see cref="UseSpring"/> is <c>true</c> or on <see cref="ManualProgress"/> release.</summary>
    [Parameter]
    public SpringConfig Spring { get; set; } = SpringConfig.Default;

    /// <summary>When <c>true</c>, plays <see cref="Enter"/> when initially mounted with <see cref="Visible"/> == <c>true</c> (defaults to <c>false</c>).</summary>
    [Parameter]
    public bool AnimateOnInitialMount { get; set; }

    /// <summary>Optional gesture-driven progress override in <c>[0, 1]</c> (e.g., iOS swipe-back or draggable bottom sheet).</summary>
    [Parameter]
    public float? ManualProgress { get; set; }

    /// <summary>Normalized release velocity (units/sec) handed off to <see cref="AnimationPool.KickSpring"/> when <see cref="ManualProgress"/> clears to <c>null</c>.</summary>
    [Parameter]
    public float ManualVelocity { get; set; }

    /// <summary>When <c>true</c> (default), suppresses all pointer/focus interaction across direct and memoized children while exiting.</summary>
    [Parameter]
    public bool DisableInteractionWhileExiting { get; set; } = true;

    /// <summary>Zero-GC callback drained strictly after <see cref="ComponentHost.PruneUnvisitedChildren"/> unmounts exiting children.</summary>
    [Parameter]
    public RaviaCallback OnExitComplete { get; set; }

    /// <summary>Optional compile-time Tailwind <c>Class="..."</c> override applied to the presence wrapper container.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Child subtree kept mounted across enter/exit transitions.</summary>
    [Parameter]
    public RenderFragment ChildContent { get; set; }

    /// <summary>Current presence lifecycle phase.</summary>
    public PresencePhase Phase => _phase;

    /// <summary>Current normalized progress in <c>[0, 1]</c>.</summary>
    public float Progress => _progress;

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        if (!_hasInitializedVisibility)
        {
            _hasInitializedVisibility = true;
            _lastVisible = Visible;
            if (Visible)
            {
                if (AnimateOnInitialMount)
                {
                    _phase = PresencePhase.Entering;
                    _progress = 0f;
                    _needsSnapToZero = true;
                }
                else
                {
                    _phase = PresencePhase.Mounted;
                    _progress = 1f;
                    _needsSnapToOne = true;
                }
            }
            else
            {
                _phase = PresencePhase.Unmounted;
                _progress = 0f;
            }
        }
        else if (Visible != _lastVisible)
        {
            _lastVisible = Visible;
            _activeSpringRelease = false;
            if (Visible)
            {
                if (_phase == PresencePhase.Unmounted)
                {
                    _progress = 0f;
                    _needsSnapToZero = true;
                }

                _phase = PresencePhase.Entering;
            }
            else if (_phase is PresencePhase.Entering or PresencePhase.Mounted)
            {
                _phase = PresencePhase.Exiting;
            }
        }

        if (ManualProgress.HasValue)
        {
            _wasManual = true;
            _needsSnapToZero = false;
            _needsSnapToOne = false;
            _needsKickFromManual = false;
            _activeSpringRelease = false;
            float manual = Math.Clamp(ManualProgress.Value, 0f, 1f);
            _progress = manual;
            if (_phase == PresencePhase.Unmounted && (Visible || manual > 0.001f))
            {
                _phase = Visible ? PresencePhase.Entering : PresencePhase.Exiting;
            }
        }
        else if (_wasManual)
        {
            _wasManual = false;
            _manualReleaseFrom = _progress;
            _manualReleaseVelocity = float.IsFinite(ManualVelocity) ? ManualVelocity : 0f;
            _needsKickFromManual = true;
            _phase = Visible ? PresencePhase.Entering : PresencePhase.Exiting;
        }
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        if (_phase == PresencePhase.Unmounted)
        {
            return;
        }

        float target = _phase == PresencePhase.Exiting ? 0f : 1f;
        bool isAnimating = false;
        float progress;

        if (ManualProgress.HasValue)
        {
            progress = Math.Clamp(ManualProgress.Value, 0f, 1f);
            _progress = progress;
        }
        else
        {
            float durationSec = Math.Max(0, DurationMs) * 0.001f;
            AnimationPool? pool = b.ComponentHost?.Animations;
            if (_needsKickFromManual && pool is not null)
            {
                _needsKickFromManual = false;
                if (UseSpring || MathF.Abs(_manualReleaseVelocity) > 0.01f)
                {
                    SpringConfig cfg = Spring.Stiffness > 0f ? Spring : SpringConfig.Default;
                    pool.KickSpring(selfId, ProgressAnimKey, _manualReleaseFrom, target, _manualReleaseVelocity, in cfg);
                    _activeSpringRelease = true;
                    progress = pool.UseSpring(selfId, ProgressAnimKey, target, in cfg, out isAnimating);
                }
                else
                {
                    _activeSpringRelease = false;
                    EasingCurve curve = Curve.Equals(default) ? EasingCurve.EaseInOut : Curve;
                    pool.SetTweenValue(selfId, ProgressAnimKey, _manualReleaseFrom);
                    progress = pool.UseTween(selfId, ProgressAnimKey, target, durationSec, in curve, out isAnimating);
                }
            }
            else if (UseSpring || _activeSpringRelease)
            {
                SpringConfig cfg = Spring.Stiffness > 0f ? Spring : SpringConfig.Default;
                if (_needsSnapToZero)
                {
                    _needsSnapToZero = false;
                    pool?.SetSpringValue(selfId, ProgressAnimKey, 0f, in cfg);
                }
                else if (_needsSnapToOne)
                {
                    _needsSnapToOne = false;
                    pool?.SetSpringValue(selfId, ProgressAnimKey, 1f, in cfg);
                }

                progress = b.UseSpring(selfId, ProgressAnimKey, target, in cfg, out isAnimating);
                if (!isAnimating)
                {
                    _activeSpringRelease = false;
                }
            }
            else
            {
                EasingCurve curve = Curve.Equals(default) ? EasingCurve.EaseInOut : Curve;
                if (_needsSnapToZero)
                {
                    _needsSnapToZero = false;
                    _ = b.UseTween(selfId, ProgressAnimKey, 0f, 0f, in curve, out _);
                }
                else if (_needsSnapToOne)
                {
                    _needsSnapToOne = false;
                    _ = b.UseTween(selfId, ProgressAnimKey, 1f, 0f, in curve, out _);
                }

                progress = b.UseTween(selfId, ProgressAnimKey, target, durationSec, in curve, out isAnimating);
            }

            _progress = Math.Clamp(progress, 0f, 1f);

            if (!isAnimating)
            {
                if (_phase == PresencePhase.Entering && _progress >= 0.999f)
                {
                    _phase = PresencePhase.Mounted;
                    _progress = 1f;
                }
                else if (_phase == PresencePhase.Exiting && _progress <= 0.001f)
                {
                    // Omit ChildContent on the settling frame so PruneUnvisitedChildren() invokes
                    // OnUnmount() immediately and drains OnExitComplete strictly post-prune.
                    _phase = PresencePhase.Unmounted;
                    _progress = 0f;
                    if (OnExitComplete.HasValue)
                    {
                        b.ComponentHost?.EnqueuePostPruneCallback(OnExitComplete);
                    }

                    return;
                }
            }
        }

        PresenceTransition activeTransition = _phase == PresencePhase.Exiting ? Exit : Enter;
        VisualEffect effect = _phase == PresencePhase.Mounted
            ? VisualEffect.Identity
            : activeTransition.Evaluate(_progress);

        Style wrapperStyle = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            AlignItems = AlignItems.Stretch,
        };
        if (Style.HasAny)
        {
            Style.ApplyTo(ref wrapperStyle);
            if (Style.HasVisualEffect)
            {
                VisualEffect overrideFx = VisualEffect.Identity;
                Style.ApplyVisualEffectTo(ref overrideFx);
                effect = new VisualEffect(
                    effect.TranslateX + overrideFx.TranslateX,
                    effect.TranslateY + overrideFx.TranslateY,
                    effect.ScaleX * overrideFx.ScaleX,
                    effect.ScaleY * overrideFx.ScaleY,
                    effect.Opacity * overrideFx.Opacity,
                    effect.RotationRadians + overrideFx.RotationRadians,
                    effect.OriginX,
                    effect.OriginY);
            }
        }

        if (!effect.IsIdentity)
        {
            b.AttachVisualEffect(ref wrapperStyle, in effect);
            if (isAnimating || ManualProgress.HasValue)
            {
                wrapperStyle.Flags |= StyleFlags.ActiveMotionNoSnap;
            }
        }

        PresenceState cascaded = new(_phase, _progress);
        using CascadingValueScope<PresenceState> stateScope = b.PushCascadingValue(
            selfId,
            CascadingCallSiteId,
            WrapperNodeKey,
            in cascaded,
            name: null,
            isFixed: false);

        bool suppress = _phase == PresencePhase.Exiting && DisableInteractionWhileExiting;
        InteractionSuppressionScope suppressScope = suppress ? b.PushSuppressInteraction() : default;
        try
        {
            uint wrapperNodeIdx = b.OpenBox(in wrapperStyle, selfId.Value, WrapperNodeKey);
            if (Style.HasAny)
            {
                StyleOverride styleOverride = Style;
                if (styleOverride.HasEffects)
                {
                    b.ApplyStyleOverrideEffects(wrapperNodeIdx, in styleOverride);
                }

                if (styleOverride.HasFxPatch)
                {
                    b.ApplyStyleOverrideFx(wrapperNodeIdx, in styleOverride);
                }

                b.ApplyStyleOverrideLayout(wrapperNodeIdx, in styleOverride);
            }
            ChildContent.Invoke(ref b);
            b.CloseBox();
        }
        finally
        {
            suppressScope.Dispose();
        }
    }
}
