namespace Ravia.Fx;

/// <summary>
/// Declarative zero-GC sweeping specular shimmer / skeleton loading surface backed by
/// <see cref="GpuFxKind.Shimmer"/> (<c>0 B</c> steady-state GC, demand-driven animation lease
/// released immediately when <see cref="Active"/> is <c>false</c>, <see cref="Intensity"/> &lt;= <c>1e-3</c>,
/// <see cref="FrameBuilder.IsHtmlFallback"/> is <c>true</c>, or under reduced motion / low power / disabled capabilities).
/// </summary>
public sealed class Shimmer : RaviaComponent
{
    private const uint RootKey = 0x5348_4D52u;  // 'SHMR'
    private const uint ClockKey = 0x5348_4D43u; // 'SHMC'

    private FxClockState _clock;

    /// <summary>When <c>true</c> (default), displays and animates the shimmer sweep; when <c>false</c>, renders statically at <c>0.0%</c> idle CPU.</summary>
    [Parameter]
    public bool Active { get; set; } = true;

    /// <summary>Sweep direction angle in radians (default <c>0.45</c>).</summary>
    [Parameter]
    public float AngleRadians { get; set; } = 0.45f;

    /// <summary>Normalized shimmer highlight band width (<c>[0.05, 1.0]</c>, default <c>0.25</c>).</summary>
    [Parameter]
    public float BandWidth { get; set; } = 0.25f;

    /// <summary>Sweep speed multiplier (default <c>1.0</c>; <c>&lt;= 1e-4</c> renders statically with <c>0</c> animation leases).</summary>
    [Parameter]
    public float Speed { get; set; } = 1f;

    /// <summary>Highlight edge softness (<c>[0.1, 2.0]</c>, default <c>1.0</c>).</summary>
    [Parameter]
    public float Softness { get; set; } = 1f;

    /// <summary>Master shimmer intensity (<c>[0, 4]</c>, default <c>1.0</c>).</summary>
    [Parameter]
    public float Intensity { get; set; } = 1f;

    /// <summary>Optional specular highlight color token (defaults to translucent white).</summary>
    [Parameter]
    public ColorToken HighlightColor { get; set; }

    /// <summary>Optional overlay base tint blended outside the shimmer band.</summary>
    [Parameter]
    public ColorToken BaseTint { get; set; }

    /// <summary>Explicit opaque resting/fallback fill color when capabilities are disabled or background is unset.</summary>
    [Parameter]
    public ColorToken FallbackColor { get; set; }

    /// <summary>Optional explicit deterministic timestamp in seconds (bypasses <see cref="AnimationPool"/> for <c>0.0%</c> idle CPU).</summary>
    [Parameter]
    public float? TimeSeconds { get; set; }

    /// <summary>Optional deterministic phase offset seed (default <c>0</c>).</summary>
    [Parameter]
    public float Seed { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional accessibility label attached to the shimmer container.</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Optional explicit <c>TestId</c> lookup key for <c>Ravia.Testing</c>.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional child content overlaid by the shimmer highlight.</summary>
    [Parameter]
    public RenderFragment ChildContent { get; set; }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        FxComponentHelpers.ReadEnvironment(ref b, out AccessibilityPreferences prefs, out RenderCapabilities caps, out bool isHtmlFallback);

        Style style = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            BorderRadius = Corners.All(8f),
            Overflow = OverflowMode.Clip,
        };
        StyleOverride styleOverride = Style;
        if (styleOverride.HasAny)
        {
            styleOverride.ApplyTo(ref style);
        }

        bool hasCap = (caps & RenderCapabilities.ShimmerAndBeam) != 0;
        bool highContrast = FxComponentHelpers.IsHighContrast(in prefs);
        bool effectiveHasCap = hasCap && !highContrast;
        if (!effectiveHasCap)
        {
            style.Background = FxComponentHelpers.ResolveStaticFallbackFill(
                ref b,
                FallbackColor,
                BaseTint,
                style.Background,
                in prefs);
            FxComponentHelpers.ApplyHighContrastBorder(ref style, in prefs);
        }
        else if (!style.Background.IsVisible)
        {
            style.Background = b.ResolveFallbackFill(
                FallbackColor,
                BaseTint,
                ColorToken.FromTheme(ThemeColorId.SurfaceElevated));
        }

        uint nodeIdx = FxComponentHelpers.OpenStyledBox(
            ref b,
            ref style,
            in styleOverride,
            selfId.Value,
            RootKey,
            applyFxPatch: effectiveHasCap);

        if (Active && !ChildContent.HasValue && nodeIdx != ElementNode.NoneIndex)
        {
            b.SetAccessibilityRole(nodeIdx, selfId.Value, RootKey, AccessibilityRole.Status);
            b.SetAccessibilityState(
                nodeIdx,
                selfId.Value,
                RootKey,
                AccessibilityStates.Busy | AccessibilityStates.LivePolite);
        }

        FxComponentHelpers.ApplyMetadata(ref b, nodeIdx, selfId.Value, RootKey, AriaLabel, TestId);

        float safeIntensity = float.IsFinite(Intensity)
            ? Math.Clamp(Intensity, 0f, GpuFxDescriptor.MaxIntensity)
            : 0f;

        if (Active && effectiveHasCap && safeIntensity > 1e-4f)
        {
            FxSpec spec = FxSpec.Shimmer(HighlightColor, BaseTint, AngleRadians, BandWidth, Speed, Softness, Seed);
            float timeSec = _clock.Resolve(
                ref b,
                selfId,
                ClockKey,
                spec.IsTimeVarying,
                animated: true,
                explicitTimeSeconds: TimeSeconds,
                in prefs,
                caps: caps,
                requiredCapability: RenderCapabilities.ShimmerAndBeam,
                effectiveIntensity: safeIntensity,
                isHtmlFallback: isHtmlFallback,
                out bool allowAnim);
            GpuFxDescriptor desc = spec.ToDescriptor(timeSec, safeIntensity, allowAnim);
            desc.LayerMode = GpuFxLayerMode.Overlay;
            b.AttachFxDescriptor(nodeIdx, in desc);
        }
        else
        {
            _clock.Reset();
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
