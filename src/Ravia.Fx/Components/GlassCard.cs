namespace Ravia.Fx;

/// <summary>Optical glass refraction style rendered by <see cref="GlassCard"/>.</summary>
public enum GlassCardVariant : byte
{
    /// <summary>Analytical rounded-box SDF bezel refraction, optional R/G/B dispersion, and Fresnel specular rim.</summary>
    Liquid = 0,

    /// <summary>1D sinusoidal fluted-glass displacement with Fresnel rim highlights.</summary>
    Fluted = 1,
}

/// <summary>
/// Declarative zero-GC Liquid or Fluted Glass card with Dual-Kawase backdrop blur, optional analytic
/// Gaussian <see cref="InnerShadow"/>s, and automatic opaque fallback under
/// <see cref="AccessibilityPreferences.ShouldDegradeGlass"/> or disabled <see cref="RenderCapabilities"/>
/// (<c>0</c> animation leases, <c>0.0%</c> idle CPU, <c>0 B</c> steady-state GC).
/// </summary>
public sealed class GlassCard : RaviaComponent
{
    private const uint RootKey = 0x474C_5343u; // 'GLSC'

    /// <summary>Glass optical mode (<see cref="GlassCardVariant.Liquid"/> or <see cref="GlassCardVariant.Fluted"/>).</summary>
    [Parameter]
    public GlassCardVariant Variant { get; set; } = GlassCardVariant.Liquid;

    /// <summary>Liquid Glass SDF bezel width in logical points (default <c>14 pt</c>).</summary>
    [Parameter]
    public float BevelWidthPx { get; set; } = 14f;

    /// <summary>Liquid Glass lens UV refraction strength (<c>[0, 2]</c>, default <c>0.35</c>).</summary>
    [Parameter]
    public float RefractionStrength { get; set; } = 0.35f;

    /// <summary>Liquid Glass 3-tap R/G/B chromatic dispersion intensity (<c>[0, 1]</c>, default <c>0.12</c>).</summary>
    [Parameter]
    public float Dispersion { get; set; } = 0.12f;

    /// <summary>Fresnel bezel specular rim intensity (<c>[0, 2]</c>, default <c>0.45</c>).</summary>
    [Parameter]
    public float FresnelIntensity { get; set; } = 0.45f;

    /// <summary>Optional rim highlight tint token for Liquid Glass.</summary>
    [Parameter]
    public ColorToken RimTint { get; set; }

    /// <summary>Optional film grain overlay intensity on Liquid Glass (<c>[0, 1]</c>, gated by <see cref="RenderCapabilities.DitherAndGrain"/>).</summary>
    [Parameter]
    public float GrainIntensity { get; set; }

    /// <summary>Dual-Kawase backdrop blur radius in logical points (<c>0</c> for sharp glass refraction; default <c>12 pt</c>).</summary>
    [Parameter]
    public float BackdropBlurPx { get; set; } = 12f;

    /// <summary>Backdrop Rec. 709 color saturation multiplier (<c>[0, 4]</c>, default <c>1.35</c>).</summary>
    [Parameter]
    public float BackdropSaturation { get; set; } = 1.35f;

    /// <summary>Fluted Glass stripe frequency (default <c>24</c>).</summary>
    [Parameter]
    public float FlutedFrequency { get; set; } = 24f;

    /// <summary>Fluted Glass sinusoidal displacement amplitude (<c>[0, 2]</c>, default <c>0.25</c>).</summary>
    [Parameter]
    public float FlutedAmplitude { get; set; } = 0.25f;

    /// <summary>Fluted Glass stripe orientation angle in radians (default <c>0</c>).</summary>
    [Parameter]
    public float FlutedAngleRadians { get; set; }

    /// <summary>Optional primary analytic Gaussian inner shadow (gated by <see cref="RenderCapabilities.InnerShadow"/>).</summary>
    [Parameter]
    public InnerShadow? InnerShadow { get; set; }

    /// <summary>Optional secondary analytic Gaussian inner shadow (gated by <see cref="RenderCapabilities.InnerShadow"/>).</summary>
    [Parameter]
    public InnerShadow? InnerShadow2 { get; set; }

    /// <summary>Opaque fallback surface color painted when glass is degraded or capabilities are unavailable.</summary>
    [Parameter]
    public ColorToken FallbackColor { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional accessibility label attached to the glass card.</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Optional explicit <c>TestId</c> lookup key for <c>Ravia.Testing</c>.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Child content rendered inside the glass card.</summary>
    [Parameter]
    public RenderFragment ChildContent { get; set; }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        FxComponentHelpers.ReadEnvironment(ref b, out AccessibilityPreferences prefs, out RenderCapabilities caps, out _);

        Style style = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            Padding = Edges.All(16f),
            BorderRadius = Corners.All(16f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
        };
        StyleOverride styleOverride = Style;
        if (styleOverride.HasAny)
        {
            styleOverride.ApplyTo(ref style);
        }

        float safeBlurPx = float.IsFinite(BackdropBlurPx) && BackdropBlurPx > 0f
            ? MathF.Min(BackdropBlurPx, NodeEffectExt.MaxBlurRadiusPx)
            : 0f;
        float safeSat = float.IsFinite(BackdropSaturation)
            ? Math.Clamp(BackdropSaturation, 0f, NodeEffectExt.MaxBackdropSaturation)
            : 1f;

        bool highContrast = FxComponentHelpers.IsHighContrast(in prefs);
        bool glassActive = !highContrast && FxFallbackPolicy.IsBackdropEffectEnabled(in prefs, caps, RenderCapabilities.LiquidGlass);
        bool blurCap = !highContrast && FxFallbackPolicy.IsBackdropEffectEnabled(in prefs, caps, RenderCapabilities.BackdropBlur);
        bool effectiveBlur = blurCap && (safeBlurPx > 0f || MathF.Abs(safeSat - 1f) > 1e-3f);

        ColorToken defaultGlassFallback = ColorToken.FromTheme(
            highContrast ? ThemeColorId.Surface : ThemeColorId.SurfaceElevated);
        ColorToken resolvedFallback = b.ResolveFallbackFill(
            FallbackColor,
            style.Background,
            defaultGlassFallback);

        bool degradedToSolid = !glassActive && !effectiveBlur;
        if (degradedToSolid)
        {
            style.Background = resolvedFallback;
        }
        else if (!style.Background.IsVisible)
        {
            style.Background = ColorToken.FromThemeOpacity(ThemeColorId.SurfaceElevated, 72);
        }

        FxComponentHelpers.ApplyHighContrastBorder(ref style, in prefs, isDegradedGlass: degradedToSolid);

        // Open box forwarding VisualEffect, Gradient, caller Effects (outer shadows/rings), and Layout.
        // applyFxPatch is false so GlassCard exclusively owns backdrop glass & capability-gated InnerShadow.
        uint nodeIdx = FxComponentHelpers.OpenStyledBox(
            ref b,
            ref style,
            in styleOverride,
            selfId.Value,
            RootKey,
            applyFxPatch: false);
        if (nodeIdx != ElementNode.NoneIndex && !string.IsNullOrEmpty(AriaLabel))
        {
            b.SetAccessibilityRole(nodeIdx, selfId.Value, RootKey, AccessibilityRole.Group);
        }

        FxComponentHelpers.ApplyMetadata(ref b, nodeIdx, selfId.Value, RootKey, AriaLabel, TestId);

        // Merge GlassCard's backdrop & fallback channels AFTER caller Style.Effects so outer shadows/rings survive.
        if (degradedToSolid)
        {
            StyleOverride solidFallbackOverride = StyleOverride.Empty.WithBackdropFallbackColor(resolvedFallback, forceSolid: true);
            b.ApplyStyleOverrideEffects(nodeIdx, in solidFallbackOverride);
        }
        else
        {
            StyleOverride backdropOverride = StyleOverride.Empty.WithBackdropFallbackColor(resolvedFallback, forceSolid: false);
            if (effectiveBlur)
            {
                if (safeBlurPx > 0f)
                {
                    backdropOverride = backdropOverride.WithBackdropBlur(safeBlurPx);
                }

                if (MathF.Abs(safeSat - 1f) > 1e-3f)
                {
                    backdropOverride = backdropOverride.WithBackdropSaturation(safeSat);
                }
            }

            b.ApplyStyleOverrideEffects(nodeIdx, in backdropOverride);

            if (glassActive)
            {
                float safeGrain = (caps & RenderCapabilities.DitherAndGrain) != 0 ? GrainIntensity : 0f;
                GpuFxDescriptor glassFx = Variant == GlassCardVariant.Fluted
                    ? GpuFxDescriptor.FlutedGlass(FlutedFrequency, FlutedAmplitude, FlutedAngleRadians, FresnelIntensity)
                    : GpuFxDescriptor.LiquidGlass(BevelWidthPx, RefractionStrength, Dispersion, FresnelIntensity, RimTint, safeGrain);
                b.AttachFxDescriptor(nodeIdx, in glassFx);
            }
        }

        if (!highContrast && (caps & RenderCapabilities.InnerShadow) != 0)
        {
            Span<InnerShadow> innerBuf = stackalloc InnerShadow[2];
            int innerCount = 0;
            if (InnerShadow.HasValue)
            {
                innerBuf[innerCount++] = InnerShadow.Value;
            }
            else if (styleOverride.HasFxPatch &&
                     (styleOverride.FxPatch.Mask & NodeFxPatchMask.InnerShadow) != 0 &&
                     (styleOverride.FxPatch.Mask & NodeFxPatchMask.ClearInnerShadow) == 0)
            {
                innerBuf[innerCount++] = styleOverride.FxPatch.InnerShadow;
            }

            if (InnerShadow2.HasValue)
            {
                innerBuf[innerCount++] = InnerShadow2.Value;
            }

            if (innerCount > 0)
            {
                b.AttachInnerShadows(nodeIdx, innerBuf[..innerCount]);
            }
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
