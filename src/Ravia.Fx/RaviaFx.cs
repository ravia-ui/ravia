using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Ravia.Fx;

/// <summary>
/// Assembly marker, capability helpers, and zero-boxing parameter equality registration for
/// <c>Ravia.Fx</c>, the opt-in procedural GPU visual FX, Liquid Glass, mesh gradient, and
/// 2.5D SDF lighting component library for Ravia UI.
/// </summary>
public static class RaviaFx
{
    /// <summary>
    /// Full set of <see cref="RenderCapabilities"/> leveraged by <c>Ravia.Fx</c> procedural FX,
    /// Liquid Glass, inner shadows, and 2.5D SDF lighting components.
    /// </summary>
    public static RenderCapabilities RequiredCapabilities =>
        RenderCapabilities.BackdropBlur |
        RenderCapabilities.LiquidGlass |
        RenderCapabilities.MeshGradient |
        RenderCapabilities.DitherAndGrain |
        RenderCapabilities.InnerShadow |
        RenderCapabilities.ShimmerAndBeam |
        RenderCapabilities.ProceduralFx |
        RenderCapabilities.SdfLighting;

    /// <summary>
    /// Registers zero-boxing by-ref parameter equality comparers for <c>Ravia.Fx</c> struct parameters
    /// so Mono WASM interpreter parameter diffing never boxes value types when values change.
    /// </summary>
    [SuppressMessage(
        "Usage",
        "CA2255:The 'ModuleInitializer' attribute should not be used in libraries",
        Justification = "Registers zero-boxing Mono WASM parameter equality comparers once on Ravia.Fx assembly load without adding per-frame .cctor checks.")]
    [ModuleInitializer]
    internal static void InitializeFastParameterEquality()
    {
        RaviaParameterComparer.RegisterFastEquality<FxSpec>(static (in left, in right) => left.Equals(right));
        RaviaParameterComparer.RegisterFastEquality<InnerShadow?>(static (in left, in right) =>
            left.HasValue == right.HasValue && (!left.HasValue || left.GetValueOrDefault().Equals(right.GetValueOrDefault())));
        RaviaParameterComparer.RegisterFastEquality<GlassCardVariant>(static (in left, in right) => left == right);
    }
}
