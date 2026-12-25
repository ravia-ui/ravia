using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Ravia;

/// <summary>
/// Zero-GC value-type checkpoint of the active <see cref="FrameBuilder"/> visual placement scope stack,
/// enabling deterministic exception and rollback restoration without notifying style-scope dependencies.
/// </summary>
public readonly struct StyleScopeCheckpoint
{
    internal readonly StyleScopeChain Chain;
    internal readonly uint Token;

    internal StyleScopeCheckpoint(in StyleScopeChain chain, uint token)
    {
        Chain = chain;
        Token = token;
    }

    /// <summary>Snapshot of the active visual placement <see cref="StyleScopeChain"/> at capture time.</summary>
    public StyleScopeChain ScopeChain => Chain;
}

/// <summary>
/// Stack-only zero-GC lexical scope pushing or replacing a visual placement <see cref="StyleScopeId"/>
/// (or captured <see cref="StyleScopeChain"/>) on <see cref="FrameBuilder"/> and restoring the previous
/// scope on <see cref="Dispose"/> (including on exception unwind).
/// </summary>
public ref struct StyleScopeHandle
{
    private ref FrameBuilderState _state;
    private readonly FrameArena? _arena;
    private readonly uint _generation;
    private readonly uint _expectedToken;
    private readonly StyleScopeSnapshot _previous;
    private readonly StyleScopeChain _replacedChain;
    private readonly bool _isReplace;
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
        _replacedChain = default;
        _isReplace = false;
        _active = true;
    }

    internal StyleScopeHandle(
        ref FrameBuilderState state,
        FrameArena? arena,
        uint generation,
        uint expectedToken,
        StyleScopeSnapshot previous,
        scoped in StyleScopeChain replacedChain)
    {
        _state = ref state;
        _arena = arena;
        _generation = generation;
        _expectedToken = expectedToken;
        _previous = previous;
        _replacedChain = replacedChain;
        _isReplace = true;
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
            if (_isReplace)
            {
                _state.RestoreReplacedStyleScope(_arena, _generation, _expectedToken, _previous, in _replacedChain);
            }
            else
            {
                _state.RestoreStyleScope(_arena, _generation, _expectedToken, _previous);
            }
        }
    }
}

public unsafe ref partial struct FrameBuilder
{
    /// <summary>
    /// Active design-system <see cref="IStyleProvider"/> on the attached host, or <c>null</c> when unstyled.
    /// Reading this property during component render records a style dependency on the attached <see cref="IComponentHost"/> (0 B GC).
    /// </summary>
    public readonly IStyleProvider? ActiveStyleProvider => _state.ActiveStyleProvider;

    /// <summary>Active <see cref="StyleTargetId"/> of the component currently executing inside <c>RenderOwned</c> or a fragment.</summary>
    public readonly StyleTargetId CurrentStyleTarget => _state.CurrentStyleTarget;

    /// <summary>
    /// Captures the active visual placement <see cref="StyleScopeChain"/> (for deferred overlays or
    /// subtree snapshots) and records a style-scope dependency on the attached <see cref="IComponentHost"/> (0 B GC).
    /// </summary>
    public readonly StyleScopeChain CaptureStyleScopeChain() => _state.CaptureStyleScopeChain();

    /// <summary>
    /// Captures a rollback <see cref="StyleScopeCheckpoint"/> without recording a style-scope dependency (0 B GC).
    /// </summary>
    public readonly StyleScopeCheckpoint CaptureStyleScopeCheckpoint() => _state.CaptureStyleScopeCheckpoint();

    /// <summary>
    /// Restores a previously captured <see cref="StyleScopeCheckpoint"/> unconditionally, scrubbing any
    /// unguarded scope pushes or replacements from the active <see cref="FrameArena"/> (0 B GC).
    /// </summary>
    public void RestoreStyleScopeCheckpoint(in StyleScopeCheckpoint checkpoint) =>
        _state.RestoreStyleScopeCheckpointForce(in checkpoint);

    /// <summary>
    /// Reads the active responsive <see cref="StyleBreakpointBucket"/> from the frame's viewport and
    /// records a breakpoint dependency on the attached <see cref="IComponentHost"/> (0 B GC).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly StyleBreakpointBucket GetActiveBreakpointBucket() => _state.ReadActiveBreakpointBucket();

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
    /// Appends a previously captured <see cref="StyleScopeChain"/> onto the active frame's scope stack (0 B GC).
    /// </summary>
    [UnscopedRef]
    public StyleScopeHandle PushStyleScopeChain(in StyleScopeChain chain)
    {
        StyleScopeSnapshot prev = _state.PushStyleScopeChain(in chain, out uint token);
        return new StyleScopeHandle(ref _state, _state.Arena, _state.Generation, token, prev);
    }

    /// <summary>
    /// Temporarily replaces the active visual placement scope stack with <paramref name="originatingChain"/>
    /// (isolating deferred overlays from unrelated portal host scopes without altering <see cref="OwnerId"/>)
    /// and restores the prior scope stack on <see cref="StyleScopeHandle.Dispose"/> (0 B GC).
    /// </summary>
    [UnscopedRef]
    public StyleScopeHandle EnterStyleScopeChain(in StyleScopeChain originatingChain)
    {
        StyleScopeSnapshot prev = _state.EnterStyleScopeChain(in originatingChain, out uint token, out StyleScopeChain replaced);
        return new StyleScopeHandle(ref _state, _state.Arena, _state.Generation, token, prev, in replaced);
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
    /// Records <paramref name="nodeIndex"/> as the owning component's resolved styled root node for
    /// cold diagnostics inspection, including unkeyed or non-first control roots (0 B GC).
    /// </summary>
    public void MarkStyledRootNode(uint nodeIndex) => _state.RecordStyledRootNode(nodeIndex);

    /// <summary>
    /// Records <paramref name="conditions"/> as the owning component's active root style condition flags
    /// for cold diagnostics inspection when states are sourced from inner interactive parts (0 B GC).
    /// </summary>
    public void MarkStyledRootConditions(StyleConditionFlags conditions) => _state.RecordStyledRootConditions(conditions);

    /// <summary>
    /// Applies all non-<see cref="Style"/> channels carried by <paramref name="resolved"/>
    /// (<see cref="NodeExt"/>, <see cref="GradientSpec"/>, <see cref="NodeEffectPatch"/>,
    /// <see cref="NodeLayoutPatch"/> including <c>border-0</c> per-side border clears, and
    /// optionally <see cref="NodeFxPatch"/> including <c>backdrop-glass</c> / <c>shadow-inner</c>)
    /// onto <paramref name="nodeIndex"/> (0 B GC).
    /// </summary>
    public void ApplyStyleChannels(uint nodeIndex, in StyleOverride resolved, bool applyFxPatch = true) =>
        _state.ApplyStyleChannels(nodeIndex, in resolved, applyFxPatch);

    /// <summary>
    /// Propagates typography-only <see cref="NodeExtPatch"/> channels (font-family, italic/underline,
    /// letter-spacing) from <paramref name="resolved"/> onto <paramref name="nodeIndex"/> (0 B GC).
    /// </summary>
    public void ApplyTypographyNodeExt(uint nodeIndex, in StyleOverride resolved) =>
        _state.ApplyTypographyNodeExt(nodeIndex, in resolved);
}
