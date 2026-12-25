using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Ravia;

/// <summary>
/// Stack-only zero-GC lexical scope entering a <see cref="RenderOwner"/> on <see cref="FrameBuilder"/>
/// and restoring the previous owner on <see cref="Dispose"/>.
/// </summary>
internal ref struct RenderOwnerScope
{
    private ref FrameBuilderState _state;
    private readonly RenderOwner _previous;
    private bool _active;

    internal RenderOwnerScope(ref FrameBuilderState state, ComponentId componentId, uint keyScope, bool validateMountedOnHost = false)
    {
        _previous = validateMountedOnHost
            ? state.EnterFragmentOwner(componentId, keyScope)
            : state.EnterOwner(componentId, keyScope);
        _state = ref state;
        _active = true;
    }

    /// <summary>Restores the previous render owner (idempotent and safe on default-initialized values).</summary>
    public void Dispose()
    {
        if (_active)
        {
            _active = false;
            _state.RestoreOwner(_previous);
        }
    }
}

public unsafe ref partial struct FrameBuilder
{
    /// <summary>
    /// Mounted generational identifier of the component currently authoring elements into this builder,
    /// or <see cref="ComponentId.None"/> when rendering outside an owned component scope.
    /// </summary>
    public readonly ComponentId OwnerId => _state.OwnerId;

    /// <summary>Active fragment key-mixing scope salt (<c>0</c> for direct component renders).</summary>
    internal readonly uint OwnerKeyScope => _state.OwnerKeyScope;

    /// <summary>Enters a lexical owner scope for (<paramref name="componentId"/>, <paramref name="keyScope"/>) and restores the previous owner on dispose (0 B GC).</summary>
    [UnscopedRef]
    internal RenderOwnerScope EnterOwnerScope(ComponentId componentId, uint keyScope = 0u) =>
        new(ref _state, componentId, keyScope);

    /// <summary>
    /// Enters a lexical fragment owner scope for (<paramref name="componentId"/>, <paramref name="keyScope"/>),
    /// validating live mount membership when attached to a <see cref="ComponentHost"/>, and restores the previous owner on dispose (0 B GC).
    /// </summary>
    [UnscopedRef]
    internal RenderOwnerScope EnterFragmentOwnerScope(ComponentId componentId, uint keyScope = 0u) =>
        new(ref _state, componentId, keyScope, validateMountedOnHost: true);

    /// <summary>
    /// Enters (<paramref name="id"/>, scope <c>0</c>) on this builder, invokes <paramref name="component"/>'s
    /// <see cref="RaviaComponent.Render(ref FrameBuilder)"/> override, and restores the
    /// previous owner in <c>finally</c> (0 B GC).
    /// </summary>
    internal void RenderOwned(RaviaComponent component, ComponentId id)
    {
        ArgumentNullException.ThrowIfNull(component);
        StyleTargetId target = component.StyleTarget;
        RenderOwner previous = _state.EnterOwner(id, 0u);
        StyleTargetId previousTarget = _state.EnterStyleTarget(target);
        StyleScopeCheckpoint scopeCheckpoint = _state.CaptureStyleScopeCheckpoint();
        try
        {
            component.Render(ref this);
        }
        finally
        {
            _state.RestoreStyleScopeCheckpointIfNeeded(in scopeCheckpoint);
            _state.RestoreStyleTarget(previousTarget);
            _state.RestoreOwner(previous);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal readonly ComponentId RequireOwner(out uint keyScope) => _state.RequireOwner(out keyScope);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal readonly uint ResolveKey(uint localKey) => _state.ResolveKey(localKey);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal readonly uint RequireOwnerAndResolveKey(uint localKey, out ComponentId owner) =>
        _state.RequireOwnerAndResolveKey(localKey, out owner);
}
