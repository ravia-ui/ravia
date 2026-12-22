namespace Ravia.Fx;

/// <summary>
/// Declarative zero-GC composable visual-FX layer (defaulting to <see cref="GpuFxLayerMode.Overlay"/>,
/// configurable to <see cref="GpuFxLayerMode.Fill"/>) for compositing procedural or core effects such as
/// <see cref="FxSpec.NeonHeatGlow"/>, <see cref="FxSpec.Sparkles"/>, <see cref="FxSpec.Electric"/>,
/// <see cref="FxSpec.BorderBeam"/>, <see cref="FxSpec.RingGlow"/>, or <see cref="FxSpec.DitherGrain"/>
/// over or behind <see cref="ChildContent"/>.
/// </summary>
public sealed class FxLayer : RaviaComponent
{
    private const uint RootKey = 0x4658_4C59u;     // 'FXLY'
    private const uint ClockKey = 0x4658_4C43u;    // 'FXLC'
    private const uint CoolKeyBase = 0x4659_0000u; // monotonic cooling keyspace

    private FxClockState _clock;
    private NeonHeatTracker _neonHeat;

    /// <summary>Typed visual-FX specification to composite.</summary>
    [Parameter]
    public FxSpec Spec { get; set; }

    /// <summary>Compositing stage for this layer (defaults to <see cref="GpuFxLayerMode.Overlay"/>).</summary>
    [Parameter]
    public GpuFxLayerMode LayerMode { get; set; } = GpuFxLayerMode.Overlay;

    /// <summary>Master intensity multiplier clamped to <c>[0, 4]</c> (<c>&lt;= 1e-3</c> releases animation leases; default <c>1.0</c>).</summary>
    [Parameter]
    public float Intensity { get; set; } = 1f;

    /// <summary>Optional explicit deterministic shader timestamp in seconds (bypasses <see cref="AnimationPool"/> for <c>0.0%</c> idle CPU).</summary>
    [Parameter]
    public float? TimeSeconds { get; set; }

    /// <summary>Optional deterministic PRNG/noise seed override (preserves fractional <c>centerY</c> for <see cref="GpuFxKind.Pulses"/>).</summary>
    [Parameter]
    public float? Seed { get; set; }

    /// <summary>When <c>false</c>, freezes time-varying shaders at <c>t = 0</c> and releases animation leases (default <c>true</c>).</summary>
    [Parameter]
    public bool Animated { get; set; } = true;

    /// <summary>
    /// Monotonic trigger counter for cooling <see cref="GpuFxKind.NeonHeatGlow"/> specs (<see cref="FxSpec.CoolingRate"/> &gt; 0).
    /// Starts cold/idle when <c>0</c>; incrementing triggers a fresh exponential cooling pulse.
    /// </summary>
    [Parameter]
    public int PulseNonce { get; set; }

    /// <summary>Explicit opaque fallback fill used when <see cref="LayerMode"/> is <see cref="GpuFxLayerMode.Fill"/> and capabilities are disabled.</summary>
    [Parameter]
    public ColorToken FallbackColor { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional accessibility label attached to the layer container.</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Optional explicit <c>TestId</c> lookup key for <c>Ravia.Testing</c>.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Child content rendered within this layer.</summary>
    [Parameter]
    public RenderFragment ChildContent { get; set; }

    /// <summary>
    /// Imperatively triggers a fresh exponential cooling heat pulse when <see cref="Spec"/> is
    /// <see cref="GpuFxKind.NeonHeatGlow"/> (<c>@ref</c> ergonomics; 0 B GC).
    /// </summary>
    public void TriggerHeatPulse(float peakHeat = -1f)
    {
        float targetHeat = peakHeat >= 0f ? peakHeat : Spec.Descriptor.Param0;
        _neonHeat.TriggerManualPulse(targetHeat);
        StateHasChanged();
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        FxComponentHelpers.ReadEnvironment(ref b, out AccessibilityPreferences prefs, out RenderCapabilities caps, out bool isHtmlFallback);

        Style style = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
        };
        StyleOverride styleOverride = Style;
        if (styleOverride.HasAny)
        {
            styleOverride.ApplyTo(ref style);
        }

        FxSpec spec = Spec;
        RenderCapabilities requiredCap = spec.RequiredCapability;
        bool hasCap = spec.IsActive &&
                      (requiredCap == RenderCapabilities.None || (caps & requiredCap) == requiredCap);
        bool highContrast = FxComponentHelpers.IsHighContrast(in prefs);
        bool effectiveHasCap = hasCap && !highContrast;
        GpuFxLayerMode effectiveLayerMode = LayerMode == GpuFxLayerMode.Fill
            ? GpuFxLayerMode.Fill
            : GpuFxLayerMode.Overlay;

        if (effectiveLayerMode == GpuFxLayerMode.Fill)
        {
            if (!effectiveHasCap)
            {
                style.Background = FxComponentHelpers.ResolveStaticFallbackFill(
                    ref b,
                    FallbackColor,
                    spec.FallbackColor,
                    style.Background,
                    in prefs);
            }
            else if (!style.Background.IsVisible)
            {
                ColorToken gpuBacking = spec.FallbackColor.IsVisible ? spec.FallbackColor : spec.Descriptor.Color0;
                style.Background = b.ResolveFallbackFill(
                    FallbackColor,
                    gpuBacking,
                    ColorToken.FromTheme(ThemeColorId.SurfaceElevated));
            }
        }

        FxComponentHelpers.ApplyHighContrastBorder(ref style, in prefs);

        uint nodeIdx = FxComponentHelpers.OpenStyledBox(
            ref b,
            ref style,
            in styleOverride,
            selfId.Value,
            RootKey,
            applyFxPatch: effectiveHasCap);
        FxComponentHelpers.ApplyMetadata(ref b, nodeIdx, selfId.Value, RootKey, AriaLabel, TestId);

        float safeIntensity = float.IsFinite(Intensity)
            ? Math.Clamp(Intensity, 0f, GpuFxDescriptor.MaxIntensity)
            : 0f;
        float effectiveIntensity = Math.Clamp(spec.Descriptor.Intensity * safeIntensity, 0f, GpuFxDescriptor.MaxIntensity);

        if (effectiveHasCap && effectiveIntensity > 1e-4f)
        {
            if (spec.Kind == GpuFxKind.NeonHeatGlow)
            {
                if (_neonHeat.TryEvaluate(
                    ref b,
                    selfId,
                    CoolKeyBase,
                    ClockKey,
                    ref _clock,
                    in spec,
                    PulseNonce,
                    TimeSeconds,
                    Animated,
                    in prefs,
                    caps,
                    effectiveIntensity,
                    isHtmlFallback,
                    out float effectiveHeat,
                    out float effectiveTime,
                    out bool allowAnim))
                {
                    GpuFxDescriptor desc = spec.ToDescriptor(effectiveTime, safeIntensity, allowAnim, Seed);
                    desc.Param0 = effectiveHeat;
                    desc.LayerMode = effectiveLayerMode;
                    b.AttachFxDescriptor(nodeIdx, in desc);
                }
            }
            else
            {
                _neonHeat.CancelCooling(PulseNonce);
                float timeSec = _clock.Resolve(
                    ref b,
                    selfId,
                    ClockKey,
                    spec.IsTimeVarying,
                    Animated,
                    TimeSeconds,
                    in prefs,
                    caps,
                    requiredCap,
                    effectiveIntensity,
                    isHtmlFallback,
                    out bool allowAnim);
                GpuFxDescriptor desc = spec.ToDescriptor(timeSec, safeIntensity, allowAnim, Seed);
                desc.LayerMode = effectiveLayerMode;
                if (desc.Kind == GpuFxKind.DitherGrain && effectiveLayerMode == GpuFxLayerMode.Overlay)
                {
                    desc.Flags &= ~GpuFxFlags.ThemeAwareFallback;
                }

                if ((caps & RenderCapabilities.DitherAndGrain) == 0 && desc.Kind != GpuFxKind.DitherGrain)
                {
                    desc.Flags &= ~(GpuFxFlags.Dither | GpuFxFlags.Grain);
                }

                b.AttachFxDescriptor(nodeIdx, in desc);
            }
        }
        else
        {
            _clock.Reset();
            _neonHeat.CancelCooling(PulseNonce);
        }

        if (ChildContent.HasValue)
        {
            ChildContent.Invoke(ref b);
        }

        b.CloseBox();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        _ = slotId;
        _ = e;
    }
}
