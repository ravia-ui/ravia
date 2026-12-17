namespace Ravia.Bridge;

/// <summary>
/// Cross-platform behind-window vibrancy / system backdrop material requested on desktop host windows
/// (<see cref="WindowCreateOptions.Material"/>) or region-scoped <c>&lt;SystemMaterial&gt;</c> containers.
/// </summary>
/// <remarks>
/// On macOS, maps to runtime-probed <c>NSGlassEffectView</c> (macOS 26+) falling back to
/// <c>NSVisualEffectView</c> (<c>behindWindow</c>); on Windows (<c>M9a</c>) maps to Mica/Acrylic;
/// on Linux Wayland (<c>M9b</c>) maps to <c>ext-background-effect-v1</c> blur. Degrades cleanly
/// to a solid opaque theme fill when system materials are unavailable or reduced transparency is active.
/// </remarks>
public enum WindowMaterial : byte
{
    /// <summary>No behind-window system material (standard opaque window surface).</summary>
    None = 0,

    /// <summary>Adaptive liquid/translucent glass material (<c>NSGlassEffectView</c> / translucent window backdrop).</summary>
    Glass = 1,

    /// <summary>Desktop sidebar material (<c>NSVisualEffectMaterialSidebar</c> / Mica Alt).</summary>
    Sidebar = 2,

    /// <summary>Header / toolbar material (<c>NSVisualEffectMaterialHeaderView</c>).</summary>
    Header = 3,

    /// <summary>Transient popover / menu material (<c>NSVisualEffectMaterialPopover</c> / Acrylic).</summary>
    Popover = 4,

    /// <summary>Floating HUD / inspector panel material (<c>NSVisualEffectMaterialHUDWindow</c>).</summary>
    HudWindow = 5,

    /// <summary>Full behind-window desktop wallpaper vibrancy (<c>NSVisualEffectMaterialUnderWindowBackground</c> / Mica).</summary>
    UnderWindowBackground = 6,
}
