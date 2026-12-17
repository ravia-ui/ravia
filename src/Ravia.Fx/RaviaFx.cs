namespace Ravia.Fx;

/// <summary>
/// Assembly marker and capability helpers for <c>Ravia.Fx</c>, the opt-in procedural GPU visual FX,
/// Liquid Glass, mesh gradient, and 2.5D SDF lighting component library for Ravia UI.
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
}
