using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;

namespace Ravia;

/// <summary>
/// Zero-GC component lifecycle, reconciliation, and dirty-invalidation host seam shared between
/// <see cref="FrameBuilder"/>, <c>Ravia.Compiler</c> generated code, and <c>M1b</c> subtree memoization.
/// </summary>
public interface IComponentHost
{
    /// <summary>Fixed-size zero-GC spring animation pool owned by this host.</summary>
    AnimationPool Animations { get; }

    /// <summary>Zero-GC scroll state table owned by this host.</summary>
    ScrollStateTable ScrollStates { get; }

    /// <summary>Zero-GC variable-height virtualization prefix table owned by this host.</summary>
    VirtualizeStateTable VirtualizeStates { get; }

    /// <summary>Zero-GC single-line text input buffer table owned by this host.</summary>
    TextInputStateTable TextInputStates { get; }

    /// <summary>Zero-GC per-node <c>&lt;Image&gt;</c> slot table for post-layout bucket sizing.</summary>
    ImageSlotTable ImageSlots { get; }

    /// <summary>Zero-GC per-node <c>&lt;GpuViewport&gt;</c> slot table for offscreen GPU viewports.</summary>
    GpuViewportSlotTable ViewportSlots { get; }

    /// <summary>Zero-GC per-node <c>&lt;Video&gt;</c> slot table for single-pass YUV video playback.</summary>
    VideoSlotTable VideoSlots { get; }

    /// <summary>Zero-GC per-node <c>&lt;NativeHost&gt;</c> slot table for OS underlay surfaces.</summary>
    NativeHostSlotTable NativeHostSlots { get; }

    /// <summary>Zero-GC per-node accessibility metadata table (<c>AriaLabel</c>, <c>&lt;Image Alt&gt;</c>, placeholders).</summary>
    AccessibilityMetadataTable AccessibilityMetadata { get; }

    /// <summary>Optional bounded zero-LOH image cache manager attached by the active host.</summary>
    ImageCacheManager? Images { get; }

    /// <summary>Optional proportional-font caret measurement and hit-testing provider (attached by host).</summary>
    ITextMetricsProvider? TextMetrics { get; }

    /// <summary>Optional platform clipboard provider (delegates to <see cref="Bridge"/>).</summary>
    IClipboard? Clipboard { get; }

    /// <summary>Zero-reflection platform capability bridge attached by the active host.</summary>
    IRaviaBridge Bridge { get; }

    /// <summary>Requests GPU image cache trimming (<paramref name="aggressive"/> drops all resident textures and resets the shelf atlas).</summary>
    void TrimImageCache(bool aggressive = false);

    /// <summary>Current monotonic render frame counter.</summary>
    uint CurrentFrame { get; }

    /// <summary>
    /// Looks up an already mounted child component matching
    /// (<paramref name="parentId"/>, <paramref name="callSiteId"/>, <paramref name="stableKey"/>)
    /// that has not yet been visited in the current render frame.
    /// </summary>
    /// <typeparam name="TChild">Expected concrete child component type.</typeparam>
    /// <param name="parentId">Parent component identifier.</param>
    /// <param name="callSiteId">Compile-time call-site identifier within the parent's <c>Render</c> method.</param>
    /// <param name="stableKey">Reconciliation key (or <c>0</c> for unkeyed static call sites).</param>
    /// <param name="child">Existing mounted child instance when found.</param>
    /// <param name="childId">Mounted generational identifier when found.</param>
    /// <returns><c>true</c> if a matching live child was reused with zero allocation; otherwise <c>false</c>.</returns>
    bool TryGetChild<TChild>(
        ComponentId parentId,
        uint callSiteId,
        uint stableKey,
        [NotNullWhen(true)] out TChild? child,
        out ComponentId childId)
        where TChild : RaviaComponent;

    /// <summary>
    /// Mounts a newly constructed child component under <paramref name="parentId"/>, assigns a fresh
    /// generational <see cref="ComponentId"/>, and marks it dirty for initial rendering.
    /// </summary>
    ComponentId MountChild(
        ComponentId parentId,
        uint callSiteId,
        uint stableKey,
        RaviaComponent instance);

    /// <summary>
    /// Renders <paramref name="child"/> into <paramref name="builder"/> (or reuses a cached
    /// subtree slice when clean in <c>M1b</c>).
    /// </summary>
    void RenderChild(
        scoped ref FrameBuilder builder,
        RaviaComponent child,
        ComponentId childId,
        bool paramsChanged);

    /// <summary>Marks <paramref name="id"/> dirty for invalidation on the next demand-driven frame.</summary>
    void MarkComponentDirty(ComponentId id);
}
