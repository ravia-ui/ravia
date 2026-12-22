namespace Ravia.Lottie;

/// <summary>
/// Zero-GC, NativeAOT declarative Bodymovin v5.x vector animation component rendering directly
/// into a Ravia <c>&lt;Canvas&gt;</c> via <see cref="LottieEvaluator"/>.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Set <see cref="Progress"/> to <c>null</c> for automatic demand-driven playback when <see cref="IsPlaying"/> is <c>true</c>, or to a value in <c>[0, 1]</c> for explicit scrubbing.</item>
/// <item>Consumes <c>0 B</c> steady-state GC per frame and drops to <c>0.0%</c> idle CPU when paused, completed, or scrubbed.</item>
/// <item>Dispatches <see cref="OnCompleted"/> post-prune via <see cref="FrameBuilder.EnqueuePostPruneCallback"/> so callbacks may safely call <see cref="RaviaComponent.StateHasChanged"/>.</item>
/// </list>
/// </remarks>
public sealed class LottieView : RaviaComponent
{
    private const uint CanvasStableKey = 0x4C4F_5454u; // 'LOTT'
    private const uint PlaybackLoopKey = 0x4C4F_5450u; // 'LOTP'

    private readonly LottieEvaluator _evaluator = new();
    private LottieAnimation? _lastAnimation;
    private float _lastProgress;
    private bool _completedFired;
    private bool _wasPlaying;

    /// <summary>Parsed immutable Bodymovin v5.x animation model.</summary>
    [Parameter]
    public LottieAnimation? Animation { get; set; }

    /// <summary>When <c>true</c> (default) and <see cref="Progress"/> is <c>null</c>, plays automatically.</summary>
    [Parameter]
    public bool IsPlaying { get; set; } = true;

    /// <summary>When <c>true</c> (default), repeats continuously; when <c>false</c>, stops at the final frame and fires <see cref="OnCompleted"/>.</summary>
    [Parameter]
    public bool Loop { get; set; } = true;

    /// <summary>Playback speed multiplier (default <c>1.0</c>; negative values play in reverse).</summary>
    [Parameter]
    public float Speed { get; set; } = 1f;

    /// <summary>
    /// Optional explicit normalized scrub progress in <c>[0, 1]</c>.
    /// When <c>null</c>, automatic playback runs while <see cref="IsPlaying"/> is <c>true</c>.
    /// </summary>
    [Parameter]
    public float? Progress { get; set; }

    /// <summary>
    /// When <c>true</c> (default), honors OS <see cref="AccessibilityPreferences.PrefersReducedMotion"/>
    /// by holding the static poster frame (<see cref="ReducedMotionPosterProgress"/>) at <c>0.0%</c> idle CPU.
    /// </summary>
    [Parameter]
    public bool RespectReducedMotion { get; set; } = true;

    /// <summary>Normalized poster frame (<c>[0, 1]</c>) shown when reduced motion is active.</summary>
    [Parameter]
    public float ReducedMotionPosterProgress { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional explicit <c>TestId</c> for UI automation.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional callback invoked post-prune when a non-looping playback reaches completion.</summary>
    [Parameter]
    public Action? OnCompleted { get; set; }

    /// <summary>Most recently rendered normalized progress in <c>[0, 1]</c>.</summary>
    public float CurrentProgress => _lastProgress;

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        LottieAnimation? anim = Animation;
        if (!ReferenceEquals(_lastAnimation, anim))
        {
            _lastAnimation = anim;
            _lastProgress = 0f;
            _completedFired = false;
        }

        if (IsPlaying && !_wasPlaying)
        {
            _completedFired = false;
        }

        _wasPlaying = IsPlaying;

        Style canvasStyle = global::Ravia.Style.Default;
        if (anim is not null)
        {
            canvasStyle = canvasStyle with
            {
                Width = Dimension.Px(anim.Width),
                Height = Dimension.Px(anim.Height),
            };
        }

        Style.ApplyTo(ref canvasStyle);

        float evalProgress = _lastProgress;
        if (anim is not null)
        {
            if (Progress.HasValue)
            {
                evalProgress = float.IsFinite(Progress.Value) ? Math.Clamp(Progress.Value, 0f, 1f) : 0f;
                _lastProgress = evalProgress;
            }
            else if (IsPlaying && anim.DurationSeconds > 1e-4f)
            {
                float absSpeed = float.IsFinite(Speed) && MathF.Abs(Speed) > 1e-4f ? MathF.Abs(Speed) : 1f;
                float effectiveDuration = anim.DurationSeconds / absSpeed;
                LoopMode mode = Loop ? LoopMode.Repeat : LoopMode.Once;
                float phase = b.UseLoopPhase(
                    selfId,
                    PlaybackLoopKey,
                    effectiveDuration,
                    mode,
                    out bool isAnimating,
                    isDecorative: RespectReducedMotion);

                if (RespectReducedMotion && !isAnimating && !Loop && phase < 1e-4f)
                {
                    evalProgress = Math.Clamp(ReducedMotionPosterProgress, 0f, 1f);
                }
                else if (RespectReducedMotion && !isAnimating && Loop)
                {
                    evalProgress = Math.Clamp(ReducedMotionPosterProgress, 0f, 1f);
                }
                else
                {
                    evalProgress = Speed < 0f ? (1f - phase) : phase;
                }

                _lastProgress = evalProgress;

                if (!Loop && !isAnimating && phase >= 0.999f && !_completedFired)
                {
                    _completedFired = true;
                    if (OnCompleted is not null)
                    {
                        b.EnqueuePostPruneCallback(new RaviaCallback(this, static owner => ((LottieView)owner).InvokeCompleted()));
                    }
                }
            }
        }

        CanvasDrawContext ctx = b.BeginCanvas(
            in canvasStyle,
            out uint nodeIdx,
            out float w,
            out float h,
            selfId.Value,
            CanvasStableKey);

        if (anim is not null && w > 0f && h > 0f)
        {
            _evaluator.Render(anim, evalProgress, w, h, ref ctx);
        }

        b.CommitCanvasCommands(nodeIdx, ctx);
        b.EndCanvas();

        if (!string.IsNullOrEmpty(TestId) && nodeIdx != ElementNode.NoneIndex)
        {
            b.SetTestId(nodeIdx, selfId.Value, CanvasStableKey, TestId);
        }
    }

    private void InvokeCompleted() => OnCompleted?.Invoke();

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        _ = slotId;
        _ = e;
    }
}
