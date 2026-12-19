namespace Ravia.Fx;

/// <summary>
/// Per-component zero-GC monotonic clock helper driving time-varying FX via
/// <see cref="AnimationPool.UseLoopPhase(ComponentId, uint, float, LoopMode, out bool, bool)"/> with a <c>60.0 s</c> repeat period (preventing multi-step
/// wrap loss) and immediate lease release / reset on freeze or <see cref="FrameBuilder.IsHtmlFallback"/>.
/// </summary>
internal struct FxClockState
{
    /// <summary>Repeat period in seconds (<c>60 s</c>) preventing wrap loss across multi-step ticks.</summary>
    internal const float ClockRepeatPeriodSeconds = 60.0f;

    private float _lastPhase;
    private float _elapsedSeconds;
    private bool _hasSample;

    internal void Reset()
    {
        _hasSample = false;
        _lastPhase = 0f;
        _elapsedSeconds = 0f;
    }

    internal float Resolve(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        uint clockKey,
        bool isTimeVarying,
        bool animated,
        float? explicitTimeSeconds,
        in AccessibilityPreferences prefs,
        RenderCapabilities caps,
        RenderCapabilities requiredCapability,
        float effectiveIntensity,
        bool isHtmlFallback,
        out bool allowTimeAnimation)
    {
        if (explicitTimeSeconds.HasValue)
        {
            Reset();
            allowTimeAnimation = isTimeVarying && !prefs.PrefersReducedMotion && !prefs.LowPowerMode;
            float explicitT = explicitTimeSeconds.Value;
            return float.IsFinite(explicitT) ? explicitT : 0f;
        }

        bool shouldRun = isTimeVarying &&
                         animated &&
                         !isHtmlFallback &&
                         FxFallbackPolicy.ShouldAnimateFx(in prefs, caps, requiredCapability, effectiveIntensity);
        if (!shouldRun)
        {
            Reset();
            allowTimeAnimation = false;
            return 0f;
        }

        float phase = b.UseLoopPhase(selfId, clockKey, ClockRepeatPeriodSeconds, LoopMode.Repeat, out bool isAnimating, isDecorative: true);
        if (!isAnimating)
        {
            Reset();
            allowTimeAnimation = false;
            return 0f;
        }

        if (!_hasSample)
        {
            _hasSample = true;
            _lastPhase = phase;
            _elapsedSeconds = 0f;
        }
        else
        {
            float phaseDelta = phase >= _lastPhase
                ? (phase - _lastPhase)
                : (1f - _lastPhase + phase);
            _lastPhase = phase;
            _elapsedSeconds += phaseDelta * ClockRepeatPeriodSeconds;
        }

        allowTimeAnimation = true;
        return _elapsedSeconds;
    }
}

/// <summary>
/// Shared zero-GC environment reader and full <see cref="StyleOverride"/> box-opening helpers used by
/// <c>Ravia.Fx</c> components.
/// </summary>
internal static class FxComponentHelpers
{
    internal static bool IsHighContrast(in AccessibilityPreferences prefs) =>
        prefs.PrefersHighContrast || prefs.InvertColors;

    internal static ColorToken ResolveStaticFallbackFill(
        scoped ref FrameBuilder b,
        ColorToken explicitFallback,
        ColorToken specFallback,
        ColorToken styleBackground,
        in AccessibilityPreferences prefs)
    {
        ColorToken defaultSurface = ColorToken.FromTheme(
            IsHighContrast(in prefs) ? ThemeColorId.Surface : ThemeColorId.SurfaceElevated);
        ColorToken fromStyleOrDefault = b.ResolveFallbackFill(styleBackground, defaultSurface, defaultSurface);
        return b.ResolveFallbackFill(explicitFallback, specFallback, fromStyleOrDefault);
    }

    internal static void ApplyHighContrastBorder(
        ref Style style,
        in AccessibilityPreferences prefs,
        bool isDegradedGlass = false)
    {
        if (IsHighContrast(in prefs))
        {
            style.BorderWidth = MathF.Max(style.BorderWidth, 2f);
            style.BorderColor = ColorToken.FromTheme(ThemeColorId.BorderStrong);
            return;
        }

        if (isDegradedGlass &&
            style.BorderWidth > 0f &&
            style.BorderColor == ColorToken.FromTheme(ThemeColorId.BorderSubtle))
        {
            style.BorderColor = ColorToken.FromTheme(ThemeColorId.BorderStrong);
        }
    }

    internal static void ReadEnvironment(
        scoped ref FrameBuilder b,
        out AccessibilityPreferences preferences,
        out RenderCapabilities capabilities,
        out bool isHtmlFallback)
    {
        if (!b.TryReadCascadingValue(name: null, out preferences))
        {
            preferences = AccessibilityPreferences.Default;
        }

        capabilities = b.ActiveCapabilities;
        isHtmlFallback = b.IsHtmlFallback;
    }

    internal static uint OpenStyledBox(
        scoped ref FrameBuilder b,
        ref Style style,
        in StyleOverride styleOverride,
        uint componentId,
        uint stableKey,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot,
        bool applyEffects = true,
        bool applyFxPatch = true)
    {
        if (styleOverride.HasVisualEffect)
        {
            VisualEffect vfx = VisualEffect.Identity;
            styleOverride.ApplyVisualEffectTo(ref vfx);
            b.AttachVisualEffect(ref style, in vfx);
        }

        uint nodeIdx = b.OpenBox(in style, componentId, stableKey, interaction, eventSlotId);
        if (styleOverride.HasAny)
        {
            if (styleOverride.HasGradient && !styleOverride.GradientCleared && styleOverride.Gradient.IsActive)
            {
                _ = b.TryAttachGradient(nodeIdx, in styleOverride.Gradient);
            }

            if (applyEffects && styleOverride.HasEffects)
            {
                b.ApplyStyleOverrideEffects(nodeIdx, in styleOverride);
            }

            b.ApplyStyleOverrideLayout(nodeIdx, in styleOverride);
            if (applyFxPatch && styleOverride.HasFxPatch)
            {
                b.ApplyStyleOverrideFx(nodeIdx, in styleOverride);
            }
        }

        return nodeIdx;
    }

    internal static void ApplyMetadata(
        scoped ref FrameBuilder b,
        uint nodeIdx,
        uint componentId,
        uint stableKey,
        string? ariaLabel,
        string? testId)
    {
        if (nodeIdx == ElementNode.NoneIndex)
        {
            return;
        }

        if (!string.IsNullOrEmpty(ariaLabel))
        {
            b.SetAccessibilityLabel(nodeIdx, componentId, stableKey, ariaLabel);
        }

        if (!string.IsNullOrEmpty(testId))
        {
            b.SetTestId(nodeIdx, componentId, stableKey, testId);
        }
    }
}
