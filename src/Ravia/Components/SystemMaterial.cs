using Ravia.Bridge;

namespace Ravia;

/// <summary>
/// Declarative container rendering an OS behind-window vibrancy material (e.g., macOS
/// <c>NSGlassEffectView</c> / <c>NSVisualEffectView</c>) via Ravia's underlay hole-punch pipeline,
/// automatically degrading to a readable solid theme surface when <see cref="RenderCapabilities.SystemMaterial"/>
/// is disabled, reduced transparency is active, or no host material provider is attached (0 B steady-state GC).
/// </summary>
public sealed class SystemMaterial : RaviaComponent
{
    private const uint RootKey = 0x534D_0001u;

    /// <summary>Requested OS behind-window vibrancy material (defaults to <see cref="WindowMaterial.Sidebar"/>).</summary>
    [Parameter]
    public WindowMaterial Material { get; set; } = WindowMaterial.Sidebar;

    /// <summary>Opaque fallback surface color painted when behind-window materials are unavailable or degraded.</summary>
    [Parameter]
    public ColorToken FallbackColor { get; set; } = ColorToken.FromTheme(ThemeColorId.Surface);

    /// <summary>Optional layout and visual style overrides applied to the material container.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Child content composited above the behind-window material surface.</summary>
    [Parameter]
    public RenderFragment ChildContent { get; set; }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        Style resolvedStyle = Ravia.Style.Default;
        StyleOverride styleOverride = Style;
        if (styleOverride.HasAny)
        {
            styleOverride.ApplyTo(ref resolvedStyle);
        }

        uint nodeIdx = b.OpenSystemMaterial(
            in resolvedStyle,
            Material,
            FallbackColor,
            selfId.Value,
            RootKey);
        if (styleOverride.HasAny)
        {
            if (styleOverride.HasEffects)
            {
                b.ApplyStyleOverrideEffects(nodeIdx, in styleOverride);
            }

            b.ApplyStyleOverrideLayout(nodeIdx, in styleOverride);
            if (styleOverride.HasFxPatch)
            {
                b.ApplyStyleOverrideFx(nodeIdx, in styleOverride);
            }
        }

        if (ChildContent.HasValue)
        {
            ChildContent.Invoke(ref b);
        }

        b.CloseSystemMaterial();
    }
}
