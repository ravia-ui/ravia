using Ravia.Gpu;

namespace Ravia.Host;

/// <summary>
/// Pure, zero-GC Apple Metal EDR headroom sanitization, surface-flag resolution, and
/// <see cref="RenderCapabilities"/> policy shared across <c>Ravia.Host</c>,
/// <c>Ravia.Host.MacOS</c>, and <c>Ravia.Host.iOS</c> (<c>M9.1D</c> <c>D4.1</c>).
/// </summary>
internal static class AppleMaterialPolicy
{
    /// <summary>Maximum sanitized EDR headroom multiplier (<c>16.0</c>, matching <c>A6a</c> shaders).</summary>
    public const float MaxEdrHeadroom = 16.0f;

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
}
