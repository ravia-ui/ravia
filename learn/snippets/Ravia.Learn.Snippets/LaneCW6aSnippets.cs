using Ravia.Fx;

namespace Ravia.Learn.Snippets;

/// <summary>
/// Compile-checked snippets for Wave 6B Slice C6a (<c>M13c</c>): opt-in <c>Ravia.Fx</c> typed
/// procedural shaders, Liquid/Fluted <see cref="GlassCard"/>, <see cref="Shimmer"/>, and scoped
/// 2.5D SDF <see cref="LightScene"/> + <see cref="SceneLight"/> + <see cref="SceneOccluder"/>.
/// </summary>
public static class LaneCW6aSnippets
{
    public static FxSpec CreateAuroraBackdrop() =>
        FxSpec.Aurora(
            curtainScale: 1.6f,
            speed: 0.65f,
            bandHeight: 0.52f,
            turbulence: 0.5f,
            skyColor: ColorToken.FromHexRgba(0x090F22FFu));

    public static FxSpec CreateCoolingNeonHeatPulse() =>
        FxSpec.NeonHeatGlow(
            heat: 1.4f,
            radiusPx: 24f,
            hotspotX: 0.5f,
            hotspotY: 0.5f,
            coolingRate: 2.2f);

    public static FxFill CreateProceduralFillCard() =>
        new()
        {
            Spec = CreateAuroraBackdrop(),
            FallbackColor = ColorToken.FromHexRgba(0x090F22FFu),
            AriaLabel = "Aurora procedural fill",
        };

    public static FxLayer CreateCoolingHeatLayer(int pulseCount) =>
        new()
        {
            Spec = CreateCoolingNeonHeatPulse(),
            LayerMode = GpuFxLayerMode.Overlay,
            PulseNonce = pulseCount,
            AriaLabel = "Neon heat cooling overlay",
        };

    public static GlassCard CreateLiquidGlassCard() =>
        new()
        {
            Variant = GlassCardVariant.Liquid,
            BevelWidthPx = 18f,
            RefractionStrength = 0.6f,
            Dispersion = 0.35f,
            FresnelIntensity = 0.85f,
            InnerShadow = new InnerShadow(0f, 3f, 10f, 0f, ColorToken.FromHexRgba(0x00000066u)),
            FallbackColor = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
            AriaLabel = "Liquid Glass telemetry card",
        };

    public static Shimmer CreateLoadingShimmer(bool isLoading) =>
        new()
        {
            Active = isLoading,
            Speed = 1.1f,
            FallbackColor = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
            AriaLabel = "Loading placeholder",
        };

    public static LightScene CreateScopedLightScene() =>
        new()
        {
            MaxOccluders = 64,
            FollowPointer = true,
            AmbientColor = ColorToken.FromHexRgba(0x94A3B8FFu),
            AmbientIntensity = 0.14f,
            ShadowSoftness = 10f,
            PointerLightColor = ColorToken.FromHexRgba(0x38BDF8FFu),
            PointerLightRadius = 520f,
            AriaLabel = "Scoped 2.5D SDF light scene",
        };

    public static SceneLight CreateKeyLight() =>
        new()
        {
            Kind = LightKind.Point,
            X = 120f,
            Y = 84f,
            Z = 96f,
            Radius = 520f,
            Intensity = 0.88f,
            Color = ColorToken.FromHexRgba(0x38BDF8FFu),
        };

    public static SceneOccluder CreateExplicitOccluder() =>
        new()
        {
            X = 32f,
            Y = 32f,
            Width = 180f,
            Height = 110f,
            CornerRadius = 16f,
            Elevation = 12f,
            Opacity = 0.95f,
        };
}
