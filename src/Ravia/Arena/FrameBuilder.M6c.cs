using System.Diagnostics.CodeAnalysis;

namespace Ravia;

/// <summary>Zero-GC stack scope marking the active <c>NavHost</c> route layer for cross-route <see cref="HeroKey"/> flights.</summary>
public ref struct HeroRouteScope
{
    private ref FrameBuilderState _state;
    private bool _active;

    internal HeroRouteScope(ref FrameBuilderState state, bool active)
    {
        _state = ref state;
        _active = active;
    }

    /// <summary>Pops the active Hero route layer scope.</summary>
    public void Dispose()
    {
        if (_active)
        {
            _active = false;
            _state.PopHeroRouteLayer();
        }
    }
}

public ref partial struct FrameBuilder
{
    internal readonly HeroRouteContext ActiveHeroRoute => _state.ActiveHeroRoute;

    /// <summary>
    /// Attaches a <see cref="NodeEffectExt"/> (and up to 3 optional <see cref="ExtraShadow"/> layers)
    /// to an already-emitted <paramref name="nodeIndex"/> in the active frame (0 B GC).
    /// </summary>
    public void AttachNodeEffect(
        uint nodeIndex,
        in NodeEffectExt effect,
        scoped ReadOnlySpan<ExtraShadow> extraShadows = default) =>
        _state.AttachNodeEffect(nodeIndex, in effect, extraShadows);

    /// <summary>
    /// Applies a <see cref="StyleOverride"/>'s <see cref="NodeEffectPatch"/> (backdrop blur/saturation,
    /// foreground blur, extra shadows, and non-clobbering <c>ring-*</c>) to <paramref name="nodeIndex"/> (0 B GC).
    /// </summary>
    public void ApplyStyleOverrideEffects(uint nodeIndex, in StyleOverride styleOverride)
    {
        if (styleOverride.HasEffects)
        {
            _state.ApplyNodeEffectPatch(nodeIndex, in styleOverride.Effects);
        }
    }

    /// <summary>
    /// Applies a materialized <see cref="NodeEffectPatch"/> directly to <paramref name="nodeIndex"/> in the
    /// active GPU <see cref="FrameArena"/> (0 B GC). Active rings honor explicit and fallback ring colors;
    /// inactive effects do not retain pending colors across separate calls—compose multi-step patches
    /// (such as tint-before-geometry or reset-then-tint-then-geometry) via <see cref="NodeEffectPatch.Merge"/>
    /// or <see cref="StyleOverride.Merge"/> before calling this method.
    /// </summary>
    public void ApplyNodeEffectPatch(uint nodeIndex, in NodeEffectPatch patch)
    {
        if (patch.HasAny)
        {
            _state.ApplyNodeEffectPatch(nodeIndex, in patch);
        }
    }

    /// <summary>
    /// Pushes a <c>NavHost</c> route layer scope so emitted and memoized <see cref="HeroKey"/> targets
    /// record their route ownership and transition progress (<c>0..1</c>, 0 B GC).
    /// </summary>
    [UnscopedRef]
    public HeroRouteScope PushHeroRouteLayer(
        uint transitionGeneration,
        uint routeLayerKey,
        bool isOutgoing,
        float progress,
        bool transitionActive)
    {
        _state.PushHeroRouteLayer(transitionGeneration, routeLayerKey, isOutgoing, progress, transitionActive);
        return new HeroRouteScope(ref _state, active: true);
    }

    /// <summary>
    /// Registers a cross-route <see cref="HeroKey"/> shared-element target for <paramref name="nodeIndex"/> (0 B GC).
    /// </summary>
    public void RegisterHeroTarget(ComponentId ownerId, HeroKey heroKey, uint nodeIndex) =>
        _state.RegisterHeroTarget(ownerId, heroKey, nodeIndex);
}
