namespace Ravia.Compiler.Styling;

internal sealed partial class StyleDelta
{
    // M13 Tier-1 Visual-FX fields (compiled into NodeFxPatch on primitives & StyleOverride.FxPatch on custom components).
    public string? BackdropFxKind; // "LiquidGlass" or "FlutedGlass"
    public ushort BackdropFxFlags; // GpuFxFlags bitmask (ChromaticDispersion=8, FresnelRim=16, ThemeAwareFallback=32)
    public float? GlassParam0;
    public float? GlassParam1;
    public float? GlassParam2;
    public float? GlassParam3;
    public bool BackdropGlassCleared;

    public float? InnerShadowOffsetX;
    public float? InnerShadowOffsetY;
    public float? InnerShadowBlur;
    public float? InnerShadowSpread;
    public TailwindColor? InnerShadowColor;
    public bool InnerShadowColorExplicit;
    public bool HasInnerShadowPreset;
    public bool InnerShadowCleared;

    public bool? DitherEnabled;

    public float? GrainIntensity;
    public bool GrainCleared;

    public float? ShimmerSpeed;
    public float? ShimmerAngleRad;
    public TailwindColor? ShimmerColor;
    public bool ShimmerColorExplicit;
    public bool HasShimmerPreset;
    public bool ShimmerCleared;

    public float? RingGlowRadiusPx;
    public float? RingGlowIntensity;
    public TailwindColor? RingGlowColor;
    public bool RingGlowColorExplicit;
    public bool HasRingGlowPreset;
    public bool RingGlowCleared;

    public bool HasAnyBackdropGlass =>
        BackdropFxKind is not null || BackdropGlassCleared;

    public bool HasAnyInnerShadow =>
        HasInnerShadowPreset || InnerShadowColor.HasValue || InnerShadowCleared;

    public bool HasAnyDitherOrGrain =>
        DitherEnabled.HasValue || GrainIntensity.HasValue || GrainCleared;

    public bool HasAnyShimmer =>
        HasShimmerPreset || ShimmerColor.HasValue || ShimmerCleared;

    public bool HasAnyRingGlow =>
        HasRingGlowPreset || RingGlowColor.HasValue || RingGlowCleared;

    public bool HasAnyNodeFx =>
        HasAnyBackdropGlass ||
        HasAnyInnerShadow ||
        HasAnyDitherOrGrain ||
        HasAnyShimmer ||
        HasAnyRingGlow;

    public void ClearBackdropGlassFields()
    {
        BackdropFxKind = null;
        BackdropFxFlags = 0;
        GlassParam0 = null;
        GlassParam1 = null;
        GlassParam2 = null;
        GlassParam3 = null;
        BackdropGlassCleared = true;
    }

    public void ClearInnerShadowFields()
    {
        InnerShadowOffsetX = null;
        InnerShadowOffsetY = null;
        InnerShadowBlur = null;
        InnerShadowSpread = null;
        InnerShadowColor = null;
        InnerShadowColorExplicit = false;
        HasInnerShadowPreset = false;
        InnerShadowCleared = true;
    }

    public void ClearShimmerFields()
    {
        ShimmerSpeed = null;
        ShimmerAngleRad = null;
        ShimmerColor = null;
        ShimmerColorExplicit = false;
        HasShimmerPreset = false;
        ShimmerCleared = true;
    }

    public void ClearRingGlowFields()
    {
        RingGlowRadiusPx = null;
        RingGlowIntensity = null;
        RingGlowColor = null;
        RingGlowColorExplicit = false;
        HasRingGlowPreset = false;
        RingGlowCleared = true;
    }
}

internal sealed partial class ParsedClassAttribute
{
    public bool HasAnyNodeFx => AnyDelta(static d => d.HasAnyNodeFx);
}
