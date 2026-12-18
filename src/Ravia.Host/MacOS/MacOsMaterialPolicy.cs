using Ravia.Bridge;
using Ravia.Gpu;

namespace Ravia.Host.MacOS;

/// <summary>Backing AppKit view family selected for a macOS behind-window vibrancy surface.</summary>
internal enum MacOsMaterialViewKind : byte
{
    /// <summary>No native vibrancy view active (opaque fallback).</summary>
    None = 0,

    /// <summary>AppKit <c>NSVisualEffectView</c> (<c>NSVisualEffectBlendingModeBehindWindow</c>).</summary>
    VisualEffectView = 1,

    /// <summary>macOS 26+ runtime-probed <c>NSGlassEffectView</c> (<c>NSGlassEffectViewStyleRegular</c>).</summary>
    GlassEffectView = 2,
}

/// <summary>Pure zero-GC resolution of a requested <see cref="WindowMaterial"/> on macOS.</summary>
internal readonly struct MacOsMaterialResolution : IEquatable<MacOsMaterialResolution>
{
    /// <summary>No active vibrancy view (degraded, disabled, or <see cref="WindowMaterial.None"/>).</summary>
    public static readonly MacOsMaterialResolution Inactive = new(MacOsMaterialViewKind.None, 0, 0);

    /// <summary>Selected AppKit view family.</summary>
    public readonly MacOsMaterialViewKind ViewKind;

    /// <summary><c>NSVisualEffectMaterial</c> raw <c>NSInteger</c> value when <see cref="ViewKind"/> is <see cref="MacOsMaterialViewKind.VisualEffectView"/>.</summary>
    public readonly nint NsVisualEffectMaterial;

    /// <summary><c>NSGlassEffectViewStyle</c> raw <c>NSInteger</c> value when <see cref="ViewKind"/> is <see cref="MacOsMaterialViewKind.GlassEffectView"/>.</summary>
    public readonly nint NsGlassEffectStyle;

    /// <summary>Creates a <see cref="MacOsMaterialResolution"/>.</summary>
    public MacOsMaterialResolution(
        MacOsMaterialViewKind viewKind,
        nint nsVisualEffectMaterial,
        nint nsGlassEffectStyle)
    {
        ViewKind = viewKind;
        NsVisualEffectMaterial = nsVisualEffectMaterial;
        NsGlassEffectStyle = nsGlassEffectStyle;
    }

    /// <summary>True when a behind-window vibrancy view should be mounted.</summary>
    public bool IsActive => ViewKind != MacOsMaterialViewKind.None;

    /// <inheritdoc />
    public bool Equals(MacOsMaterialResolution other) =>
        ViewKind == other.ViewKind &&
        NsVisualEffectMaterial == other.NsVisualEffectMaterial &&
        NsGlassEffectStyle == other.NsGlassEffectStyle;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is MacOsMaterialResolution other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(ViewKind, NsVisualEffectMaterial, NsGlassEffectStyle);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(MacOsMaterialResolution left, MacOsMaterialResolution right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(MacOsMaterialResolution left, MacOsMaterialResolution right) => !left.Equals(right);
}

/// <summary>
/// Pure zero-GC CoreAnimation corner-radius and <c>CACornerMask</c> projection for AppKit bottom-left layers.
/// </summary>
internal readonly struct MacOsCornerMask : IEquatable<MacOsCornerMask>
{
    /// <summary>CoreAnimation <c>kCALayerMinXMinYCorner</c> (AppKit bottom-left).</summary>
    public const ulong BottomLeftMask = 1UL << 0;

    /// <summary>CoreAnimation <c>kCALayerMaxXMinYCorner</c> (AppKit bottom-right).</summary>
    public const ulong BottomRightMask = 1UL << 1;

    /// <summary>CoreAnimation <c>kCALayerMinXMaxYCorner</c> (AppKit top-left).</summary>
    public const ulong TopLeftMask = 1UL << 2;

    /// <summary>CoreAnimation <c>kCALayerMaxXMaxYCorner</c> (AppKit top-right).</summary>
    public const ulong TopRightMask = 1UL << 3;

    /// <summary>All four CoreAnimation corners.</summary>
    public const ulong AllCornersMask = BottomLeftMask | BottomRightMask | TopLeftMask | TopRightMask;

    /// <summary>Sanitized corner radius in logical points.</summary>
    public readonly double CornerRadius;

    /// <summary><c>CACornerMask</c> bitflags in AppKit bottom-left coordinate space.</summary>
    public readonly ulong CaMaskedCorners;

    /// <summary>True when all four corners share the same radius (safe for <c>NSGlassEffectView.cornerRadius</c>).</summary>
    public readonly bool IsAllFourUniform;

    /// <summary>Creates a <see cref="MacOsCornerMask"/>.</summary>
    public MacOsCornerMask(double cornerRadius, ulong caMaskedCorners, bool isAllFourUniform)
    {
        CornerRadius = cornerRadius;
        CaMaskedCorners = caMaskedCorners;
        IsAllFourUniform = isAllFourUniform;
    }

    /// <inheritdoc />
    public bool Equals(MacOsCornerMask other) =>
        Math.Abs(CornerRadius - other.CornerRadius) <= 0.0001 &&
        CaMaskedCorners == other.CaMaskedCorners &&
        IsAllFourUniform == other.IsAllFourUniform;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is MacOsCornerMask other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(CornerRadius, CaMaskedCorners, IsAllFourUniform);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(MacOsCornerMask left, MacOsCornerMask right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(MacOsCornerMask left, MacOsCornerMask right) => !left.Equals(right);
}

/// <summary>
/// Pure, zero-GC, cross-platform unit-testable policy governing macOS behind-window system materials,
/// <c>NSGlassEffectView</c> runtime-probe fallback, corner-radius masking, Apple EDR headroom clamping,
/// and <c>M13</c>/<c>M14</c> effective <see cref="RenderCapabilities"/> resolution.
/// </summary>
internal static class MacOsMaterialPolicy
{
    /// <summary><c>NSVisualEffectMaterialPopover</c> (<c>6</c>).</summary>
    public const nint NsVisualEffectMaterialPopover = 6;

    /// <summary><c>NSVisualEffectMaterialSidebar</c> (<c>7</c>).</summary>
    public const nint NsVisualEffectMaterialSidebar = 7;

    /// <summary><c>NSVisualEffectMaterialHeaderView</c> (<c>10</c>).</summary>
    public const nint NsVisualEffectMaterialHeaderView = 10;

    /// <summary><c>NSVisualEffectMaterialHUDWindow</c> (<c>13</c>).</summary>
    public const nint NsVisualEffectMaterialHudWindow = 13;

    /// <summary><c>NSVisualEffectMaterialUnderWindowBackground</c> (<c>21</c>).</summary>
    public const nint NsVisualEffectMaterialUnderWindowBackground = 21;

    /// <summary><c>NSVisualEffectBlendingModeBehindWindow</c> (<c>0</c>).</summary>
    public const nint NsVisualEffectBlendingModeBehindWindow = 0;

    /// <summary><c>NSVisualEffectStateFollowsWindowActiveState</c> (<c>0</c>).</summary>
    public const nint NsVisualEffectStateFollowsWindowActiveState = 0;

    /// <summary><c>NSGlassEffectViewStyleRegular</c> (<c>0</c>).</summary>
    public const nint NsGlassEffectViewStyleRegular = 0;

    /// <summary>Maximum sanitized EDR headroom multiplier (<c>16.0</c>, matching <c>A6a</c> shaders).</summary>
    public const float MaxEdrHeadroom = 16.0f;

    /// <summary>
    /// Resolves <paramref name="material"/> into either a macOS 26+ <c>NSGlassEffectView</c>, an
    /// <c>NSVisualEffectView</c> semantic material, or <see cref="MacOsMaterialResolution.Inactive"/>
    /// when disabled or degraded (0 B GC).
    /// </summary>
    public static MacOsMaterialResolution Resolve(
        WindowMaterial material,
        bool glassClassAvailable,
        bool systemMaterialCapabilityEnabled,
        bool degradeGlass)
    {
        if (material == WindowMaterial.None || !systemMaterialCapabilityEnabled || degradeGlass)
        {
            return MacOsMaterialResolution.Inactive;
        }

        return material switch
        {
            WindowMaterial.Glass => glassClassAvailable
                ? new MacOsMaterialResolution(MacOsMaterialViewKind.GlassEffectView, 0, NsGlassEffectViewStyleRegular)
                : new MacOsMaterialResolution(MacOsMaterialViewKind.VisualEffectView, NsVisualEffectMaterialHudWindow, 0),
            WindowMaterial.Sidebar => new MacOsMaterialResolution(MacOsMaterialViewKind.VisualEffectView, NsVisualEffectMaterialSidebar, 0),
            WindowMaterial.Header => new MacOsMaterialResolution(MacOsMaterialViewKind.VisualEffectView, NsVisualEffectMaterialHeaderView, 0),
            WindowMaterial.Popover => new MacOsMaterialResolution(MacOsMaterialViewKind.VisualEffectView, NsVisualEffectMaterialPopover, 0),
            WindowMaterial.HudWindow => new MacOsMaterialResolution(MacOsMaterialViewKind.VisualEffectView, NsVisualEffectMaterialHudWindow, 0),
            WindowMaterial.UnderWindowBackground => new MacOsMaterialResolution(MacOsMaterialViewKind.VisualEffectView, NsVisualEffectMaterialUnderWindowBackground, 0),
            _ => MacOsMaterialResolution.Inactive,
        };
    }

    /// <summary>
    /// Returns <c>true</c> only when window-level <paramref name="material"/> should activate a transparent
    /// swapchain and behind-window backdrop, enforcing opaque-fill idle bypass (<c>alpha &gt;= 1.0</c>) and the
    /// <c>M14</c> disabled-capability no-hole guarantee (0 B GC).
    /// </summary>
    public static bool ShouldUseTransparentWindowBackdrop(
        WindowMaterial material,
        bool systemMaterialCapabilityEnabled,
        bool degradeGlass,
        bool rootBackgroundOpaque) =>
        material != WindowMaterial.None &&
        systemMaterialCapabilityEnabled &&
        !degradeGlass &&
        !rootBackgroundOpaque;

    /// <summary>
    /// Projects Ravia top-left <see cref="Corners"/> into a CoreAnimation bottom-left corner radius and
    /// <c>CACornerMask</c> without ever over-rounding square corners behind an asymmetric <c>hole_punch.wgsl</c> SDF (0 B GC).
    /// </summary>
    public static MacOsCornerMask ResolveCornerMask(in Corners radii)
    {
        float tl = SanitizeRadius(radii.TopLeft);
        float tr = SanitizeRadius(radii.TopRight);
        float br = SanitizeRadius(radii.BottomRight);
        float bl = SanitizeRadius(radii.BottomLeft);

        ulong mask = 0UL;
        float firstNonZero = 0f;
        bool nonZeroUniform = true;

        AccumulateCorner(tl, MacOsCornerMask.TopLeftMask, ref mask, ref firstNonZero, ref nonZeroUniform);
        AccumulateCorner(tr, MacOsCornerMask.TopRightMask, ref mask, ref firstNonZero, ref nonZeroUniform);
        AccumulateCorner(br, MacOsCornerMask.BottomRightMask, ref mask, ref firstNonZero, ref nonZeroUniform);
        AccumulateCorner(bl, MacOsCornerMask.BottomLeftMask, ref mask, ref firstNonZero, ref nonZeroUniform);

        if (mask == 0UL)
        {
            return new MacOsCornerMask(0.0, MacOsCornerMask.AllCornersMask, isAllFourUniform: true);
        }

        if (nonZeroUniform)
        {
            bool allFour = mask == MacOsCornerMask.AllCornersMask;
            return new MacOsCornerMask(firstNonZero, mask, isAllFourUniform: allFour);
        }

        // Mixed distinct non-zero radii: clamp to the minimum corner radius so hole_punch.wgsl owns exact
        // per-corner AA clipping without exposing unbacked gaps at smaller-radius corners.
        float minRadius = MathF.Min(MathF.Min(tl, tr), MathF.Min(br, bl));
        return new MacOsCornerMask(minRadius, MacOsCornerMask.AllCornersMask, isAllFourUniform: minRadius <= 0.05f);
    }

    /// <summary>Sanitizes an OS display EDR headroom multiplier into <c>[1.0, 16.0]</c> (0 B GC).</summary>
    public static float SanitizeEdrHeadroom(double rawHeadroom)
    {
        if (!double.IsFinite(rawHeadroom) || rawHeadroom <= 1.0)
        {
            return 1.0f;
        }

        return (float)Math.Clamp(rawHeadroom, 1.0, MaxEdrHeadroom);
    }

    /// <summary>Resolves <see cref="RaviaSurfaceFlags"/> for native swapchain creation (0 B GC).</summary>
    public static RaviaSurfaceFlags ResolveSurfaceFlags(bool enableEdr, bool edrCapabilityEnabled) =>
        enableEdr && edrCapabilityEnabled
            ? RaviaSurfaceFlags.EnableEdr
            : RaviaSurfaceFlags.None;

    /// <summary>
    /// Computes the effective per-frame <see cref="RenderCapabilities"/> mask from a requested mask and
    /// live host material / EDR support, preserving all other caller-disabled capability bits (0 B GC).
    /// </summary>
    public static RenderCapabilities ResolveEffectiveCapabilities(
        RenderCapabilities requestedCapabilities,
        bool systemMaterialSupported,
        bool edrEnabled,
        float edrHeadroom)
    {
        RenderCapabilities effective = requestedCapabilities;
        if (!systemMaterialSupported)
        {
            effective &= ~RenderCapabilities.SystemMaterial;
        }

        if (!edrEnabled || !float.IsFinite(edrHeadroom) || edrHeadroom <= 1.0f)
        {
            effective &= ~RenderCapabilities.ExtendedDynamicRange;
        }

        return effective;
    }

    private static float SanitizeRadius(float value) =>
        float.IsFinite(value) && value > 0.05f ? value : 0f;

    private static void AccumulateCorner(
        float radius,
        ulong bit,
        ref ulong mask,
        ref float firstNonZero,
        ref bool nonZeroUniform)
    {
        if (radius <= 0f)
        {
            return;
        }

        mask |= bit;
        if (firstNonZero <= 0f)
        {
            firstNonZero = radius;
        }
        else if (MathF.Abs(radius - firstNonZero) > 0.05f)
        {
            nonZeroUniform = false;
        }
    }
}
