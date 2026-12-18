using Ravia.Bridge;
using Ravia.Web;

namespace Ravia.Learn.Snippets;

/// <summary>
/// Compile-checked Learn snippets for Lane B (<c>B7a</c> / <c>M13b</c>): Tier-1 visual-FX
/// <see cref="StyleOverride"/> / <see cref="NodeFxPatch"/> builders, <see cref="SystemMaterial"/>,
/// and capability-aware <see cref="WebTreeBuilder"/> progressive fallback hooks.
/// </summary>
public static class LaneBW7aSnippets
{
    /// <summary>Builds a zero-GC Tier-1 visual-FX <see cref="StyleOverride"/> matching compiled Tailwind tokens.</summary>
    public static StyleOverride CreateGlassCardOverride()
    {
        var inner = new InnerShadow(0f, 2f, 6f, 0f, ColorToken.FromHexRgba(0x00000066u));
        return StyleOverride.Empty
            .WithLiquidGlass(bevelWidthPx: 14f, refractionStrength: 0.35f, dispersion: 0.12f, fresnelIntensity: 0.45f)
            .WithInnerShadow(in inner)
            .WithDither(true)
            .WithGrain(0.06f)
            .WithShimmer(speed: 1f, angleRadians: 0.45f, highlightColor: ColorToken.FromHexRgba(0xFFFFFF44u))
            .WithRingGlow(radiusPx: 8f, intensity: 1f, color: ColorToken.FromTheme(ThemeColorId.Accent));
    }

    /// <summary>Builds a fluted glass and clear-override patch sequence.</summary>
    public static StyleOverride CreateFlutedGlassOverride() =>
        StyleOverride.Empty
            .WithFlutedGlass(frequency: 24f, amplitude: 0.25f, angleRadians: MathF.PI * 0.5f, fresnelRim: true)
            .ClearShimmer();

    /// <summary>Renders a behind-window <see cref="SystemMaterial"/> container into a <see cref="FrameBuilder"/>.</summary>
    public static void RenderSystemMaterial(scoped ref FrameBuilder b, ComponentId selfId)
    {
        Style style = Style.Default with
        {
            Padding = Edges.All(16f),
            BorderRadius = Corners.All(12f),
        };
        uint nodeIdx = b.OpenSystemMaterial(
            in style,
            WindowMaterial.Sidebar,
            ColorToken.FromTheme(ThemeColorId.Surface),
            selfId.Value,
            stableKey: 1u);
        StyleOverride fx = CreateGlassCardOverride();
        b.ApplyStyleOverrideFx(nodeIdx, in fx);
        b.CloseSystemMaterial();
    }

    /// <summary>Demonstrates capability-aware <see cref="WebTreeBuilder.OpenSystemMaterial(WindowMaterial, ReadOnlySpan{byte}, uint, uint, ReadOnlySpan{byte}, ushort, InteractionFlags, string?, string?)"/>.</summary>
    public static void RenderWebSystemMaterial(scoped ref WebTreeBuilder b, ComponentId selfId, bool disableSystemMaterial)
    {
        if (disableSystemMaterial)
        {
            b.SetRenderCapabilities(b.ActiveRenderCapabilities & ~RenderCapabilities.SystemMaterial);
        }

        _ = b.OpenSystemMaterial(
            WindowMaterial.Sidebar,
            "var(--ravia-surface)"u8,
            selfId.Value,
            1u,
            "p-4 gap-3 rounded-xl"u8);
        b.Text(selfId.Value, 2u, "text-primary font-semibold"u8, "Vibrancy Sidebar"u8);
        b.CloseSystemMaterial();
    }
}
