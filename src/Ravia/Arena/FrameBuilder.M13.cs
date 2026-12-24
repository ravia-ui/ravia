using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;

namespace Ravia;

public ref partial struct FrameBuilder
{
    /// <summary>
    /// Active GPU/host <see cref="RenderCapabilities"/> configured on the underlying <see cref="FrameArena"/>
    /// (defaults to <see cref="RenderCapabilities.AllGpu"/> when unbound; 0 B GC).
    /// </summary>
    public readonly RenderCapabilities ActiveCapabilities => _state.ActiveCapabilities;

    /// <summary>
    /// True when this builder is projecting a scratch <see cref="FrameArena"/> strictly for
    /// <c>Ravia.Web</c> semantic HTML/CSS rendering (where CSS handles shimmer/gradient fallbacks and
    /// procedural GPU clocks and pointer-driven 2.5D SDF light tracking should sleep at <c>0.0%</c> CPU).
    /// </summary>
    public readonly bool IsHtmlFallback => _state.IsHtmlFallback;

    /// <summary>
    /// Marks whether this builder is projecting into <c>Ravia.Web</c> HTML/CSS fallback mode (0 B GC).
    /// </summary>
    internal void SetHtmlFallback(bool isHtmlFallback) => _state.SetHtmlFallback(isHtmlFallback);

    /// <summary>
    /// Resolves a guaranteed-opaque substitute fill against the active <see cref="FrameArena.ActivePalette"/>
    /// when a visual-FX capability is disabled or degraded under reduced transparency / high contrast (0 B GC).
    /// </summary>
    public readonly ColorToken ResolveFallbackFill(
        ColorToken explicitFallback,
        ColorToken baseBackground,
        ColorToken defaultSurface) =>
        _state.ResolveFallbackFill(explicitFallback, baseBackground, defaultSurface);

    /// <summary>
    /// Appends a <see cref="GpuFxDescriptor"/> layer (up to <see cref="NodeEffectExt.MaxFxDescriptorsPerNode"/> = <c>4</c>)
    /// onto an already-emitted <paramref name="nodeIndex"/> in the active frame (0 B GC).
    /// </summary>
    public void AttachFxDescriptor(uint nodeIndex, in GpuFxDescriptor descriptor) =>
        _state.AttachFxDescriptor(nodeIndex, in descriptor);

    /// <summary>
    /// Attaches up to <see cref="NodeEffectExt.MaxInnerShadowsPerNode"/> (<c>3</c>) analytic Gaussian
    /// <see cref="InnerShadow"/> layers onto <paramref name="nodeIndex"/> (0 B GC).
    /// </summary>
    public void AttachInnerShadows(uint nodeIndex, scoped ReadOnlySpan<InnerShadow> innerShadows) =>
        _state.AttachInnerShadows(nodeIndex, innerShadows);

    /// <summary>
    /// Attaches a scoped 2.5D SDF <see cref="LightSceneDesc"/> with its <paramref name="lights"/>
    /// (up to <c>8</c>) and optional explicit/node-bound <paramref name="occluders"/> (up to <c>128</c>)
    /// onto <paramref name="nodeIndex"/> (0 B GC).
    /// </summary>
    public void AttachLightScene(
        uint nodeIndex,
        in LightSceneDesc scene,
        scoped ReadOnlySpan<LightSource> lights,
        scoped ReadOnlySpan<LightOccluder> occluders = default) =>
        _state.AttachLightScene(nodeIndex, in scene, lights, occluders);

    /// <summary>
    /// Applies a materialized Tier-1 M13 <see cref="NodeFxPatch"/> directly to <paramref name="nodeIndex"/>
    /// in the active GPU <see cref="FrameArena"/> (0 B GC). Active FX channels honor tint-only and fallback
    /// updates in place without reactivating cleared effects; inactive effects do not retain pending colors
    /// across separate calls—compose multi-step patches (such as tint-before-geometry or
    /// reset-then-tint-then-geometry) via <see cref="NodeFxPatch.Merge"/> or <see cref="StyleOverride.Merge"/>
    /// before calling this method.
    /// </summary>
    public void ApplyNodeFxPatch(uint nodeIndex, in NodeFxPatch patch)
    {
        if (patch.HasAny)
        {
            _state.ApplyNodeFxPatch(nodeIndex, in patch);
        }
    }

    /// <summary>
    /// Applies a <see cref="StyleOverride"/>'s Tier-1 M13 <see cref="StyleOverride.FxPatch"/> onto
    /// <paramref name="nodeIndex"/> (0 B GC).
    /// </summary>
    public void ApplyStyleOverrideFx(uint nodeIndex, in StyleOverride styleOverride)
    {
        if (styleOverride.HasFxPatch)
        {
            _state.ApplyNodeFxPatch(nodeIndex, in styleOverride.FxPatch);
        }
    }

    /// <summary>
    /// Opens a region-scoped OS behind-window <c>&lt;SystemMaterial&gt;</c> container, returning the
    /// emitted node index (matching <see cref="OpenNativeHost"/>; close with <see cref="CloseSystemMaterial"/>).
    /// Emits <see cref="ElementKind.NativeHost"/> only when <see cref="RenderCapabilities.SystemMaterial"/>
    /// is enabled, reduced transparency is inactive, <paramref name="componentId"/>/<paramref name="stableKey"/>
    /// are non-zero, <paramref name="style"/>'s fill is non-opaque, and an <see cref="ISystemMaterialProvider"/>
    /// supplies an active underlay surface; otherwise emits an opaque <see cref="ElementKind.Container"/> with
    /// <paramref name="fallbackColor"/> (zero unbacked transparent holes, 0 B GC).
    /// </summary>
    public uint OpenSystemMaterial(
        in Style style,
        WindowMaterial material,
        ColorToken fallbackColor = default,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot,
        string? ariaLabel = null) =>
        _state.OpenSystemMaterial(
            in style,
            material,
            fallbackColor,
            componentId,
            stableKey,
            interaction,
            eventSlotId,
            ariaLabel);

    /// <summary>Closes the active <see cref="OpenSystemMaterial"/> container.</summary>
    public void CloseSystemMaterial() => _state.CloseSystemMaterial();

    /// <summary>
    /// Opens a <c>using</c>-scoped <c>&lt;SystemMaterial&gt;</c> container returning a stack-only
    /// <see cref="FrameContainerScope"/> that closes automatically on disposal (0 B GC).
    /// </summary>
    [UnscopedRef]
    public FrameContainerScope ScopeSystemMaterial(
        in Style style,
        WindowMaterial material,
        ColorToken fallbackColor = default,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot,
        string? ariaLabel = null)
    {
        _ = _state.OpenSystemMaterial(
            in style,
            material,
            fallbackColor,
            componentId,
            stableKey,
            interaction,
            eventSlotId,
            ariaLabel);
        return new FrameContainerScope(ref _state);
    }
}
