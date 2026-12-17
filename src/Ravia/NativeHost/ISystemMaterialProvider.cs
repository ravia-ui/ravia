using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;

namespace Ravia;

/// <summary>
/// Optional platform host seam supplying OS behind-window vibrancy underlay surfaces for
/// region-scoped <c>&lt;SystemMaterial&gt;</c> elements (e.g., macOS <c>NSGlassEffectView</c> /
/// <c>NSVisualEffectView</c> in <c>D6a</c>, or Windows Mica/Wayland blur in <c>M9</c>).
/// </summary>
public interface ISystemMaterialProvider
{
    /// <summary>
    /// True when behind-window system materials are supported by the active platform host and display.
    /// </summary>
    bool IsSupported { get; }

    /// <summary>
    /// Monotonic epoch incremented by the provider whenever runtime material availability or support
    /// changes on the same provider instance so memoized <c>&lt;SystemMaterial&gt;</c> subtrees
    /// invalidate automatically (defaults to <c>0</c>; 0 B GC).
    /// </summary>
    uint AvailabilityEpoch => 0u;

    /// <summary>
    /// Acquires or reuses a stable <see cref="INativeHostSurface"/> backed by <paramref name="material"/>
    /// for <paramref name="componentId"/> and <paramref name="stableKey"/> (0 B steady-state GC).
    /// Returns <c>false</c> when <paramref name="material"/> is unsupported or unavailable so
    /// <see cref="FrameBuilder.OpenSystemMaterial"/> degrades cleanly to an opaque fallback container
    /// without punching a transparent hole.
    /// </summary>
    bool TryAcquireMaterialSurface(
        ComponentId componentId,
        uint stableKey,
        WindowMaterial material,
        [MaybeNullWhen(false)] out INativeHostSurface surface);
}
