namespace Ravia;

/// <summary>
/// Per-frame GPU and host rendering capability bitflags (<c>M13</c> / <c>M14</c> compatibility contract)
/// matching Rust <c>abi_m13::RENDER_CAP_*</c> constants verbatim.
/// </summary>
/// <remarks>
/// When a capability bit is absent (e.g., <c>M14</c> CPU fallback or simulated capability tests),
/// visual effects skip GPU-only passes, schedule <c>0</c> extra animation ticks, and resolve a legible
/// base fill while keeping controls readable and interactive.
/// </remarks>
[Flags]
public enum RenderCapabilities : uint
{
    /// <summary>No GPU-only visual effect capabilities active (built-in CPU / minimal baseline).</summary>
    None = 0u,

    /// <summary>Dual-Kawase backdrop blur pass.</summary>
    BackdropBlur = 1u << 0,

    /// <summary>Liquid &amp; Fluted Glass SDF backdrop refraction, dispersion, and Fresnel bevel rim.</summary>
    LiquidGlass = 1u << 1,

    /// <summary>2D Coons/bilinear Mesh Gradient shader.</summary>
    MeshGradient = 1u << 2,

    /// <summary>Anti-banding IGN dither and film grain shader.</summary>
    DitherAndGrain = 1u << 3,

    /// <summary>Analytic Gaussian inner shadow pass.</summary>
    InnerShadow = 1u << 4,

    /// <summary>Instanced shimmer and SDF border-beam pass.</summary>
    ShimmerAndBeam = 1u << 5,

    /// <summary>Opt-in <c>Ravia.Fx</c> procedural WGSL shaders.</summary>
    ProceduralFx = 1u << 6,

    /// <summary>Scoped 2.5D SDF sphere-traced <c>&lt;LightScene&gt;</c> pass.</summary>
    SdfLighting = 1u << 7,

    /// <summary><c>&lt;GpuViewport&gt;</c> WGSL Compute dispatch.</summary>
    ComputeShaders = 1u << 8,

    /// <summary>Extended Dynamic Range (<c>Rgba16Float</c> / headroom &gt; <c>1.0</c>).</summary>
    ExtendedDynamicRange = 1u << 9,

    /// <summary>OS behind-window <c>&lt;SystemMaterial&gt;</c> vibrancy underlay.</summary>
    SystemMaterial = 1u << 10,

    /// <summary>All GPU visual-effect, lighting, compute, EDR, and system-material capabilities (<c>0x07FF</c>).</summary>
    AllGpu = BackdropBlur
        | LiquidGlass
        | MeshGradient
        | DitherAndGrain
        | InnerShadow
        | ShimmerAndBeam
        | ProceduralFx
        | SdfLighting
        | ComputeShaders
        | ExtendedDynamicRange
        | SystemMaterial,

    /// <summary>Standard GPU capabilities without EDR or OS behind-window system materials (<c>0x01FF</c>).</summary>
    StandardGpu = AllGpu & ~(ExtendedDynamicRange | SystemMaterial),
}

/// <summary>
/// Zero-GC shared policy helpers implementing the <c>M13</c>/<c>M14</c> capability-disabled and
/// battery/accessibility degradation contract across native, Web, <c>Ravia.Fx</c>, and <c>Ravia.Testing</c>.
/// </summary>
public static class FxFallbackPolicy
{
    /// <summary>Intensity threshold at or below which time-varying FX release animation leases (<c>0.0%</c> idle CPU).</summary>
    public const float MinAnimatedIntensity = 1e-3f;

    /// <summary>
    /// Returns <c>true</c> only when a time-varying visual effect is permitted to hold an active vsync
    /// animation tick lease (0 B GC).
    /// </summary>
    public static bool ShouldAnimateFx(
        in AccessibilityPreferences preferences,
        RenderCapabilities activeCapabilities,
        RenderCapabilities requiredCapability,
        float intensity = 1f)
    {
        if (!float.IsFinite(intensity) || intensity <= MinAnimatedIntensity)
        {
            return false;
        }

        if (preferences.PrefersReducedMotion || preferences.LowPowerMode)
        {
            return false;
        }

        return requiredCapability == RenderCapabilities.None
            || (activeCapabilities & requiredCapability) == requiredCapability;
    }

    /// <summary>
    /// Returns <c>true</c> when <paramref name="requiredCapability"/> is available and not degraded by
    /// <paramref name="preferences"/> (for translucent backdrop/material effects).
    /// </summary>
    public static bool IsBackdropEffectEnabled(
        in AccessibilityPreferences preferences,
        RenderCapabilities activeCapabilities,
        RenderCapabilities requiredCapability) =>
        !preferences.ShouldDegradeGlass
        && (activeCapabilities & requiredCapability) == requiredCapability;

    /// <summary>
    /// Resolves a readable, opaque substitute fill when an effect capability is unavailable
    /// or degraded under reduced transparency / high contrast (0 B GC).
    /// Rejects transparent and partially translucent candidates (alpha &lt; 255).
    /// </summary>
    public static ColorToken ResolveFallbackFill(
        ColorToken explicitFallback,
        ColorToken baseBackground,
        ColorToken defaultSurface)
    {
        if (IsOpaqueLiteralOrFullTheme(explicitFallback))
        {
            return explicitFallback;
        }

        if (IsOpaqueLiteralOrFullTheme(baseBackground))
        {
            return baseBackground;
        }

        return IsOpaqueLiteralOrFullTheme(defaultSurface)
            ? defaultSurface
            : ColorToken.FromTheme(ThemeColorId.Surface);
    }

    /// <summary>
    /// Resolves a readable, guaranteed-opaque substitute fill against the active <paramref name="palette"/>
    /// when an effect capability is unavailable or degraded under reduced transparency / high contrast (0 B GC).
    /// </summary>
    public static ColorToken ResolveFallbackFill(
        ColorToken explicitFallback,
        ColorToken baseBackground,
        ColorToken defaultSurface,
        in ThemePalette palette)
    {
        if (IsOpaque(explicitFallback, in palette))
        {
            return explicitFallback;
        }

        if (IsOpaque(baseBackground, in palette))
        {
            return baseBackground;
        }

        if (IsOpaque(defaultSurface, in palette))
        {
            return defaultSurface;
        }

        ColorToken surface = ColorToken.FromTheme(ThemeColorId.Surface);
        if (IsOpaque(surface, in palette))
        {
            return surface;
        }

        ThemeColorRgba resolved = palette.Resolve(surface);
        return ColorToken.FromHexRgba(resolved.ToHexRgba() | 0xFFu);
    }

    /// <summary>
    /// Returns <c>true</c> when <paramref name="color"/> resolves to a fully opaque color
    /// (<c>alpha == 255</c>) against <paramref name="palette"/> (0 B GC), accurately accounting for
    /// palette slots that themselves carry partial alpha (e.g., <see cref="ThemeColorId.Shadow"/> or
    /// <see cref="ThemeColorId.Selection"/>).
    /// </summary>
    public static bool IsOpaque(ColorToken color, in ThemePalette palette)
    {
        if (color.IsLiteral)
        {
            return (color.LiteralRgba8 & 0xFFu) == 0xFFu;
        }

        if (!color.IsVisible)
        {
            return false;
        }

        ThemeColorRgba resolved = palette.Resolve(color);
        return float.IsFinite(resolved.A) && (resolved.ToHexRgba() & 0xFFu) == 0xFFu;
    }

    /// <summary>
    /// Palette-free opacity check returning <c>true</c> when <paramref name="color"/> is an opaque
    /// literal (<c>alpha == 255</c>) or an unscaled visible theme token (use
    /// <see cref="IsOpaque(ColorToken, in ThemePalette)"/> when the active palette is available).
    /// </summary>
    public static bool IsOpaqueLiteralOrFullTheme(ColorToken color)
    {
        if (color.IsLiteral)
        {
            return (color.LiteralRgba8 & 0xFFu) == 0xFFu;
        }

        if (!color.IsVisible)
        {
            return false;
        }

        if (color.HasThemeAlphaScale)
        {
            return (color.LiteralRgba8 & ColorToken.ThemeAlphaMask) == 0xFFu;
        }

        return true;
    }
}
