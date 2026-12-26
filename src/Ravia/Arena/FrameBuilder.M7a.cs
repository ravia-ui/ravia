using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Ravia;

/// <summary>Zero-GC stack scope pushing an explicit <see cref="TextDirection"/> onto a <see cref="FrameBuilder"/>.</summary>
public ref struct DirectionScope
{
    private ref FrameBuilderState _state;
    private bool _active;

    internal DirectionScope(ref FrameBuilderState state, bool active)
    {
        _state = ref state;
        _active = active;
    }

    /// <summary>Pops the direction scope from the owning <see cref="FrameBuilder"/>.</summary>
    public void Dispose()
    {
        if (_active)
        {
            _active = false;
            _state.PopDirection();
        }
    }
}

public ref partial struct FrameBuilder
{
    /// <summary>
    /// True when the active reading/layout direction at this point in the frame tree is Right-to-Left (<c>RTL</c>),
    /// recording a fine-grained direction dependency on the rendering component for memoization (<c>0 B</c> GC).
    /// </summary>
    public readonly bool IsRtl
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _state.ReadIsRtl();
    }

    /// <summary>Internal direction bit read without marking the rendering component as direction-dependent.</summary>
    internal readonly bool IsRtlRaw
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _state.IsRtl;
    }

    /// <summary>
    /// Active explicit <see cref="TextDirection"/> scope pushed via <see cref="PushDirection"/>
    /// (<see cref="TextDirection.Inherit"/> when no explicit subtree scope is active).
    /// </summary>
    public readonly TextDirection ScopedDirection
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _state.ScopedDirection;
    }

    /// <summary>
    /// Pushes a zero-GC <see cref="TextDirection"/> scope affecting both <see cref="IsRtl"/> and emitted
    /// nodes' <see cref="NodeLayoutExt.TextDirection"/> metadata until disposed.
    /// </summary>
    [UnscopedRef]
    public DirectionScope PushDirection(TextDirection direction)
    {
        _state.PushDirection(direction);
        return new DirectionScope(ref _state, active: true);
    }

    internal void PushDirectionRaw(TextDirection direction) => _state.PushDirection(direction);

    internal void PopDirectionRaw() => _state.PopDirection();

    /// <summary>
    /// Updates the frame's root direction at the start of <see cref="ComponentHost.RenderRoot"/> before
    /// any component renders without clobbering persistent <see cref="FrameArena.DefaultRtl"/>.
    /// </summary>
    internal void SetRootDirection(bool isRtl) => _state.SetRootDirection(isRtl);

    /// <summary>Replaces the <see cref="NodeLayoutExt"/> metadata attached to <paramref name="nodeIndex"/> (0 B GC).</summary>
    public void AttachNodeLayoutExt(uint nodeIndex, in NodeLayoutExt layoutExt) =>
        _state.AttachNodeLayoutExt(nodeIndex, in layoutExt);

    /// <summary>Applies a <see cref="NodeLayoutPatch"/> onto <paramref name="nodeIndex"/> (0 B GC).</summary>
    public void ApplyNodeLayoutPatch(uint nodeIndex, in NodeLayoutPatch patch)
    {
        if (patch.HasAny)
        {
            _state.ApplyNodeLayoutPatch(nodeIndex, in patch);
        }
    }

    /// <summary>
    /// Applies a <see cref="StyleOverride"/>'s <see cref="StyleOverride.LayoutPatch"/> (and clears per-side
    /// borders when uniform <see cref="StyleOverrideMask.BorderWidth"/> overrides a per-side base) onto
    /// <paramref name="nodeIndex"/> (0 B GC).
    /// </summary>
    public void ApplyStyleOverrideLayout(uint nodeIndex, in StyleOverride styleOverride)
    {
        if (nodeIndex == ElementNode.NoneIndex)
        {
            return;
        }

        if ((styleOverride.Mask & StyleOverrideMask.BorderWidth) != 0 &&
            !styleOverride.LayoutPatch.HasBorderSides)
        {
            _state.ClearNodePerSideBorders(nodeIndex);
        }

        if (styleOverride.HasLayoutPatch)
        {
            _state.ApplyNodeLayoutPatch(nodeIndex, in styleOverride.LayoutPatch);
        }
    }

    /// <summary>
    /// Clears <see cref="NodeLayoutFlags.HasPerSideBorders"/> on <paramref name="nodeIndex"/> back to uniform
    /// <see cref="Style.BorderWidth"/> while preserving directionality and alignment flags (0 B GC).
    /// </summary>
    public void ClearNodePerSideBorders(uint nodeIndex) =>
        _state.ClearNodePerSideBorders(nodeIndex);
}
