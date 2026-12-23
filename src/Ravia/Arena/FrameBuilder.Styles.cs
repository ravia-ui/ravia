using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Ravia;

/// <summary>
/// Stack-only zero-GC lexical scope pushing a visual placement <see cref="StyleScopeId"/> (or captured
/// <see cref="StyleScopeChain"/>) onto <see cref="FrameBuilder"/> and restoring the previous scope on
/// <see cref="Dispose"/> (including on exception unwind).
/// </summary>
public ref struct StyleScopeHandle
{
    private ref FrameBuilderState _state;
    private readonly FrameArena? _arena;
    private readonly uint _generation;
    private readonly uint _expectedToken;
    private readonly StyleScopeSnapshot _previous;
    private bool _active;

    internal StyleScopeHandle(
        ref FrameBuilderState state,
        FrameArena? arena,
        uint generation,
        uint expectedToken,
        StyleScopeSnapshot previous)
    {
        _state = ref state;
        _arena = arena;
        _generation = generation;
        _expectedToken = expectedToken;
        _previous = previous;
        _active = true;
    }

    /// <summary>
    /// Restores the previous visual placement scope (idempotent, safe on default values, and
    /// safely ignores stale, copied, or out-of-order handles without corrupting active scopes).
    /// </summary>
    public void Dispose()
    {
        if (_active)
        {
            _active = false;
            _state.RestoreStyleScope(_arena, _generation, _expectedToken, _previous);
        }
    }
}

public unsafe ref partial struct FrameBuilder
{
    /// <summary>Active design-system <see cref="IStyleProvider"/> on the attached host, or <c>null</c> when unstyled.</summary>
    public readonly IStyleProvider? ActiveStyleProvider => _state.ActiveStyleProvider;

    /// <summary>Active <see cref="StyleTargetId"/> of the component currently executing inside <c>RenderOwned</c>.</summary>
    public readonly StyleTargetId CurrentStyleTarget => _state.CurrentStyleTarget;

    /// <summary>
    /// Captures the active visual placement <see cref="StyleScopeChain"/> (for deferred overlays or
    /// subtree snapshots; 0 B GC).
    /// </summary>
    public readonly StyleScopeChain CaptureStyleScopeChain() => _state.CaptureStyleScopeChain();

    /// <summary>
    /// Pushes <paramref name="scopeId"/> onto the active frame's visual placement scope stack without
    /// emitting a layout node or altering <see cref="OwnerId"/> (0 B GC).
    /// </summary>
    [UnscopedRef]
    public StyleScopeHandle PushStyleScope(StyleScopeId scopeId)
    {
        StyleScopeSnapshot prev = _state.PushStyleScope(scopeId, out uint token);
        return new StyleScopeHandle(ref _state, _state.Arena, _state.Generation, token, prev);
    }

    /// <summary>
    /// Pushes a previously captured <see cref="StyleScopeChain"/> onto the active frame (e.g., when
    /// rendering a deferred overlay at its originating visual placement; 0 B GC).
    /// </summary>
    [UnscopedRef]
    public StyleScopeHandle PushStyleScopeChain(in StyleScopeChain chain)
    {
        StyleScopeSnapshot prev = _state.PushStyleScopeChain(in chain, out uint token);
        return new StyleScopeHandle(ref _state, _state.Arena, _state.Generation, token, prev);
    }

    /// <summary>
    /// Returns the <see cref="ComponentStyleContext"/> for the currently rendering component's
    /// <see cref="RaviaComponent.StyleTarget"/> supporting simultaneous <see cref="StyleConditionFlags"/>
    /// (0 B GC; zero-overhead empty fast path when no provider is active).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly ComponentStyleContext GetComponentStyle(
        StyleVariantId variant = default,
        bool unstyled = false,
        StyleConditionFlags conditions = StyleConditionFlags.None,
        StyleBreakpointBucket breakpoint = StyleBreakpointBucket.None) =>
        _state.GetComponentStyle(_state.CurrentStyleTarget, variant, unstyled, conditions, breakpoint);

    /// <summary>
    /// Returns the <see cref="ComponentStyleContext"/> for an explicit <paramref name="targetId"/>
    /// supporting simultaneous <see cref="StyleConditionFlags"/> (zero virtual dispatch; 0 B GC).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly ComponentStyleContext GetComponentStyle(
        StyleTargetId targetId,
        StyleVariantId variant = default,
        bool unstyled = false,
        StyleConditionFlags conditions = StyleConditionFlags.None,
        StyleBreakpointBucket breakpoint = StyleBreakpointBucket.None) =>
        _state.GetComponentStyle(targetId, variant, unstyled, conditions, breakpoint);

    /// <summary>
    /// Applies <paramref name="resolved"/> onto <paramref name="structuralBase"/> and attaches any
    /// <see cref="VisualEffect"/> channel (opacity, translate, scale, rotation) before opening a node (0 B GC).
    /// </summary>
    public Style BuildStyle(in Style structuralBase, in StyleOverride resolved) =>
        _state.BuildStyle(in structuralBase, in resolved);

    /// <summary>
    /// Applies all non-<see cref="Style"/> channels carried by <paramref name="resolved"/>
    /// (<see cref="NodeExt"/>, <see cref="GradientSpec"/>, <see cref="NodeEffectPatch"/>,
    /// <see cref="NodeLayoutPatch"/> including <c>border-0</c> per-side border clears, and
    /// <see cref="NodeFxPatch"/> including <c>backdrop-glass</c> / <c>shadow-inner</c>) onto
    /// <paramref name="nodeIndex"/> (0 B GC).
    /// </summary>
    public void ApplyStyleChannels(uint nodeIndex, in StyleOverride resolved) =>
        _state.ApplyStyleChannels(nodeIndex, in resolved);
}
