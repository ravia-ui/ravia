using Ravia.Bridge;

namespace Ravia.Samples.M7d.Web.Showcases;

/// <summary>
/// Self-contained Lane B (<c>B7a</c> / <c>M13b</c>) showcase demonstrating compile-time visual-FX Tailwind
/// utilities (<c>backdrop-glass*</c>, <c>backdrop-fluted*</c>, <c>shadow-inner*</c>, <c>bg-dither</c>,
/// <c>bg-grain*</c>, <c>animate-shimmer*</c>, <c>ring-glow*</c>), <c>&lt;SystemMaterial&gt;</c> lowering,
/// and zero-Node progressive-enhancement CSS fallbacks on <c>Ravia.Web</c>.
/// </summary>
public partial class WebVisualFxShowcase
{
    private bool _shimmerActive = true;
    private WindowMaterial _activeMaterial = WindowMaterial.Sidebar;

    /// <summary>Current shimmer toggle state.</summary>
    public bool ShimmerActive => _shimmerActive;

    /// <summary>Current requested <see cref="WindowMaterial"/>.</summary>
    public WindowMaterial ActiveMaterial => _activeMaterial;

    private string ActiveMaterialLabel => _activeMaterial switch
    {
        WindowMaterial.Sidebar => "Sidebar",
        WindowMaterial.Glass => "Glass",
        WindowMaterial.Header => "Header",
        WindowMaterial.Popover => "Popover",
        WindowMaterial.HudWindow => "HudWindow",
        WindowMaterial.UnderWindowBackground => "UnderWindowBackground",
        _ => "None",
    };

    private void ToggleShimmer()
    {
        _shimmerActive = !_shimmerActive;
        StateHasChanged();
    }

    private void CycleMaterial()
    {
        _activeMaterial = _activeMaterial switch
        {
            WindowMaterial.Sidebar => WindowMaterial.Glass,
            WindowMaterial.Glass => WindowMaterial.Header,
            WindowMaterial.Header => WindowMaterial.Popover,
            WindowMaterial.Popover => WindowMaterial.HudWindow,
            WindowMaterial.HudWindow => WindowMaterial.None,
            _ => WindowMaterial.Sidebar,
        };
        StateHasChanged();
    }
}
