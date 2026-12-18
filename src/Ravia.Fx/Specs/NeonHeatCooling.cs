namespace Ravia.Fx;

/// <summary>
/// Pure zero-GC analytical exponential cooling math for <see cref="GpuFxKind.NeonHeatGlow"/>
/// (<c>H(t) = min(H0, 2.0) * exp(-CoolingRate * t)</c>) settling cleanly to <c>0</c> at
/// <see cref="FxFallbackPolicy.MinAnimatedIntensity"/> (<c>1e-3</c>) to release animation leases.
/// </summary>
public static class NeonHeatCooling
{
    /// <summary>Maximum heat intensity clamped by <c>fx_procedural.wgsl::eval_neon_heat_glow</c> (<c>2.0</c>).</summary>
    public const float MaxHeat = 2.0f;

    /// <summary>
    /// Evaluates exponential cooling heat at <paramref name="elapsedSeconds"/> (0 B GC).
    /// Returns <c>0</c> once heat drops at or below <see cref="FxFallbackPolicy.MinAnimatedIntensity"/>.
    /// </summary>
    public static float EvaluateHeat(float initialHeat, float coolingRate, float elapsedSeconds)
    {
        float h0 = ClampHeat(initialHeat);
        if (h0 <= FxFallbackPolicy.MinAnimatedIntensity)
        {
            return 0f;
        }

        if (!float.IsFinite(coolingRate) || coolingRate <= 1e-4f)
        {
            return h0;
        }

        float t = float.IsFinite(elapsedSeconds) && elapsedSeconds > 0f ? elapsedSeconds : 0f;
        float cooled = h0 * MathF.Exp(-coolingRate * t);
        return cooled <= FxFallbackPolicy.MinAnimatedIntensity ? 0f : cooled;
    }

    /// <summary>
    /// Computes the exact settle duration in seconds until <c>min(initialHeat, 2.0) * exp(-coolingRate * t)</c>
    /// reaches <see cref="FxFallbackPolicy.MinAnimatedIntensity"/> (<c>0</c> if already cold or non-cooling; 0 B GC).
    /// </summary>
    public static float ComputeSettleDurationSeconds(float initialHeat, float coolingRate)
    {
        float h0 = ClampHeat(initialHeat);
        if (h0 <= FxFallbackPolicy.MinAnimatedIntensity || !float.IsFinite(coolingRate) || coolingRate <= 1e-4f)
        {
            return 0f;
        }

        return MathF.Log(h0 / FxFallbackPolicy.MinAnimatedIntensity) / coolingRate;
    }

    internal static float ClampHeat(float value) =>
        float.IsFinite(value) ? Math.Clamp(value, 0f, MaxHeat) : 0f;
}

/// <summary>
/// Per-component zero-GC state machine driving <see cref="GpuFxKind.NeonHeatGlow"/> exponential cooling
/// via <see cref="AnimationPool.UseLoopPhase(ComponentId, uint, float, LoopMode, out bool, bool)"/> (<see cref="LoopMode.Once"/>) with monotonic pulse keys
/// and strict omission when cooled to guard against <c>fx_procedural.wgsl</c>'s <c>nz(p.x, 1.0)</c>.
/// </summary>
internal struct NeonHeatTracker
{
    private int _lastPulseNonce;
    private uint _pulseGeneration;
    private float _activePeakHeat;
    private bool _coolingActive;
    private bool _nonceInitialized;

    internal bool IsCoolingActive => _coolingActive;

    internal void CancelCooling(int pulseNonce)
    {
        _coolingActive = false;
        _activePeakHeat = 0f;
        _lastPulseNonce = pulseNonce;
        _nonceInitialized = true;
    }

    internal void TriggerManualPulse(float peakHeat)
    {
        float clamped = NeonHeatCooling.ClampHeat(peakHeat);
        if (clamped <= FxFallbackPolicy.MinAnimatedIntensity)
        {
            _coolingActive = false;
            _activePeakHeat = 0f;
            return;
        }

        unchecked
        {
            _pulseGeneration++;
        }

        _activePeakHeat = clamped;
        _coolingActive = true;
    }

    /// <summary>
    /// Evaluates effective heat and clock for <see cref="GpuFxKind.NeonHeatGlow"/>.
    /// Returns <c>false</c> when the descriptor must be omitted (cold/settled), preventing
    /// <c>fx_procedural.wgsl</c>'s <c>nz(p.x, 1.0)</c> from flashing back to full heat.
    /// </summary>
    internal bool TryEvaluate(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        uint coolKeyBase,
        uint steadyClockKey,
        ref FxClockState steadyClock,
        in FxSpec spec,
        int pulseNonce,
        float? explicitTimeSeconds,
        bool animated,
        in AccessibilityPreferences prefs,
        RenderCapabilities caps,
        float effectiveIntensity,
        bool isHtmlFallback,
        out float effectiveHeat,
        out float effectiveTime,
        out bool allowTimeAnimation)
    {
        float specHeat = NeonHeatCooling.ClampHeat(spec.Descriptor.Param0);
        bool canAnimate = animated &&
                          !isHtmlFallback &&
                          FxFallbackPolicy.ShouldAnimateFx(in prefs, caps, RenderCapabilities.ProceduralFx, effectiveIntensity);

        // 1. Steady non-cooling NeonHeatGlow (`CoolingRate <= 0`): freezes statically at full heat on ReducedMotion/LowPower.
        if (spec.CoolingRate <= 1e-4f)
        {
            _coolingActive = false;
            if (specHeat <= FxFallbackPolicy.MinAnimatedIntensity)
            {
                steadyClock.Reset();
                effectiveHeat = 0f;
                effectiveTime = 0f;
                allowTimeAnimation = false;
                return false;
            }

            effectiveHeat = specHeat;
            effectiveTime = steadyClock.Resolve(
                ref b,
                selfId,
                steadyClockKey,
                isTimeVarying: true,
                animated: animated,
                explicitTimeSeconds: explicitTimeSeconds,
                in prefs,
                caps: caps,
                requiredCapability: RenderCapabilities.ProceduralFx,
                effectiveIntensity: effectiveIntensity,
                isHtmlFallback: isHtmlFallback,
                out allowTimeAnimation);
            return true;
        }

        // 2. Cooling NeonHeatGlow (`CoolingRate > 0`):
        steadyClock.Reset();
        if (explicitTimeSeconds.HasValue)
        {
            _coolingActive = false;
            float t = float.IsFinite(explicitTimeSeconds.Value) ? MathF.Max(0f, explicitTimeSeconds.Value) : 0f;
            effectiveHeat = NeonHeatCooling.EvaluateHeat(specHeat, spec.CoolingRate, t);
            effectiveTime = t;
            allowTimeAnimation = !prefs.PrefersReducedMotion && !prefs.LowPowerMode;
            return effectiveHeat > FxFallbackPolicy.MinAnimatedIntensity;
        }

        if (!_nonceInitialized)
        {
            _nonceInitialized = true;
            _lastPulseNonce = pulseNonce;
            if (pulseNonce > 0)
            {
                TriggerManualPulse(specHeat);
            }
        }
        else if (pulseNonce != _lastPulseNonce)
        {
            _lastPulseNonce = pulseNonce;
            if (pulseNonce > 0)
            {
                TriggerManualPulse(specHeat);
            }
            else
            {
                _coolingActive = false;
                _activePeakHeat = 0f;
            }
        }

        if (!_coolingActive)
        {
            effectiveHeat = 0f;
            effectiveTime = 0f;
            allowTimeAnimation = false;
            return false;
        }

        if (!canAnimate)
        {
            _coolingActive = false;
            _activePeakHeat = 0f;
            effectiveHeat = 0f;
            effectiveTime = 0f;
            allowTimeAnimation = false;
            return false;
        }

        float settleDuration = NeonHeatCooling.ComputeSettleDurationSeconds(_activePeakHeat, spec.CoolingRate);
        if (settleDuration <= 1e-4f)
        {
            _coolingActive = false;
            _activePeakHeat = 0f;
            effectiveHeat = 0f;
            effectiveTime = 0f;
            allowTimeAnimation = false;
            return false;
        }

        uint slotKey = coolKeyBase + (_pulseGeneration & 0xFFFFu);
        float phase = b.UseLoopPhase(selfId, slotKey, settleDuration, LoopMode.Once, out bool isAnimating, isDecorative: true);
        float elapsed = Math.Clamp(phase, 0f, 1f) * settleDuration;
        float cooled = NeonHeatCooling.EvaluateHeat(_activePeakHeat, spec.CoolingRate, elapsed);
        if (phase >= 1f || !isAnimating || cooled <= FxFallbackPolicy.MinAnimatedIntensity)
        {
            _coolingActive = false;
            _activePeakHeat = 0f;
            effectiveHeat = 0f;
            effectiveTime = 0f;
            allowTimeAnimation = false;
            return false;
        }

        effectiveHeat = cooled;
        effectiveTime = elapsed;
        allowTimeAnimation = true;
        return true;
    }
}
