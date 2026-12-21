using System.Runtime.CompilerServices;

namespace Ravia;

/// <summary>
/// Internal value-type author identity carried by <see cref="FrameBuilderState"/> for the
/// currently rendering component or <see cref="RenderFragment"/> thunk (0 B GC).
/// </summary>
internal readonly struct RenderOwner : IEquatable<RenderOwner>
{
    /// <summary>Mounted generational component identifier of the active author, or <see cref="ComponentId.None"/> when unowned.</summary>
    public readonly ComponentId Component;

    /// <summary>Active fragment key-mixing scope salt (<c>0</c> for direct component renders).</summary>
    public readonly uint KeyScope;

    /// <summary>Creates a <see cref="RenderOwner"/> pairing <paramref name="component"/> with <paramref name="keyScope"/>.</summary>
    public RenderOwner(ComponentId component, uint keyScope)
    {
        Component = component;
        KeyScope = keyScope;
    }

    /// <summary>True when <see cref="Component"/> is a valid mounted component identifier.</summary>
    public bool IsOwned => Component.IsValid;

    /// <inheritdoc />
    public bool Equals(RenderOwner other) =>
        Component.Value == other.Component.Value && KeyScope == other.KeyScope;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is RenderOwner other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Component.Value, KeyScope);

    /// <summary>Value equality.</summary>
    public static bool operator ==(RenderOwner left, RenderOwner right) => left.Equals(right);

    /// <summary>Value inequality.</summary>
    public static bool operator !=(RenderOwner left, RenderOwner right) => !left.Equals(right);
}

internal unsafe partial struct FrameBuilderState
{
    internal readonly RenderOwner Owner => _owner;
    internal readonly ComponentId OwnerId => _owner.Component;
    internal readonly uint OwnerKeyScope => _owner.KeyScope;
    internal readonly bool HasActiveCanvasScope => _activeCanvasScopeSeq != 0u;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal readonly void EnsureArenaActive()
    {
        if (_arena is null)
        {
            throw new InvalidOperationException("FrameBuilder was not initialized by FrameArena.BeginFrame.");
        }

        _arena.ValidateBuilder(_generation);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal readonly void EnsureNotInCanvasScope()
    {
        if (_activeCanvasScopeSeq != 0u || (_arena is not null && _arena.ActiveCanvasScopeSeq != 0u))
        {
            throw new InvalidOperationException(
                "Cannot mutate FrameBuilder or switch render ownership while an active CanvasScope is open; dispose the CanvasScope first.");
        }
    }

    internal RenderOwner EnterOwner(ComponentId componentId, uint keyScope)
    {
        EnsureActive();
        if (!componentId.IsValid)
        {
            throw new ArgumentException("ComponentId must be a valid mounted identifier.", nameof(componentId));
        }

        RenderOwner previous = _owner;
        _owner = new RenderOwner(componentId, keyScope);
        return previous;
    }

    internal RenderOwner EnterFragmentOwner(ComponentId componentId, uint keyScope)
    {
        EnsureActive();
        if (!componentId.IsValid)
        {
            throw new ArgumentException("ComponentId must be a valid mounted identifier.", nameof(componentId));
        }

        if (_componentHost is ComponentHost host && !host.IsMounted(componentId))
        {
            throw new ArgumentException(
                "ComponentId does not refer to a currently mounted component on the attached ComponentHost.",
                nameof(componentId));
        }

        RenderOwner previous = _owner;
        _owner = new RenderOwner(componentId, keyScope);
        return previous;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void RestoreOwner(RenderOwner previous) => _owner = previous;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal readonly ComponentId RequireOwner(out uint keyScope)
    {
        if (!_owner.IsOwned)
        {
            throw new InvalidOperationException(
                "This owner-aware FrameBuilder operation requires an active mounted component owner.");
        }

        keyScope = _owner.KeyScope;
        return _owner.Component;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal readonly uint ResolveKey(uint localKey)
    {
        if (localKey == 0u)
        {
            throw new ArgumentOutOfRangeException(nameof(localKey), "Local element key must be non-zero.");
        }

        return _owner.KeyScope == 0u ? localKey : RaviaKeys.Combine(_owner.KeyScope, localKey);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal readonly uint RequireOwnerAndResolveKey(uint localKey, out ComponentId owner)
    {
        owner = RequireOwner(out uint keyScope);
        if (localKey == 0u)
        {
            throw new ArgumentOutOfRangeException(nameof(localKey), "Local element key must be non-zero.");
        }

        return keyScope == 0u ? localKey : RaviaKeys.Combine(keyScope, localKey);
    }

    internal void MarkTruncated() => _truncated = true;

    internal void AcquireCanvasScopeToken(out uint scopeSeq, out uint revision)
    {
        uint nextSeq = _arena.NextCanvasScopeSeq();
        uint nextRev = unchecked(_activeCanvasScopeRevision + 1u);
        if (nextRev == 0u)
        {
            nextRev = 1u;
        }

        _activeCanvasScopeSeq = nextSeq;
        _activeCanvasScopeRevision = nextRev;
        _arena.SyncCanvasScopeToken(nextSeq, nextRev);
        scopeSeq = nextSeq;
        revision = nextRev;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal readonly bool IsCanvasScopeCurrent(FrameArena? expectedArena, uint generation, uint scopeSeq, uint revision) =>
        _arena is not null &&
        ReferenceEquals(_arena, expectedArena) &&
        _arena.IsCanvasScopeCurrent(generation, scopeSeq, revision) &&
        generation == _generation &&
        _activeCanvasScopeSeq == scopeSeq &&
        _activeCanvasScopeRevision == revision;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal readonly void ValidateCanvasScopeToken(FrameArena? expectedArena, uint generation, uint scopeSeq, uint revision)
    {
        EnsureArenaActive();
        if (!ReferenceEquals(_arena, expectedArena) ||
            generation != _generation ||
            scopeSeq == 0u ||
            _activeCanvasScopeSeq != scopeSeq ||
            _activeCanvasScopeRevision != revision ||
            !_arena.IsCanvasScopeCurrent(generation, scopeSeq, revision))
        {
            throw new InvalidOperationException(
                "CanvasScope handle is stale, copied, or no longer the active drawing scope.");
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal uint ValidateAndAdvanceCanvasScope(FrameArena? expectedArena, uint generation, uint scopeSeq, uint revision)
    {
        ValidateCanvasScopeToken(expectedArena, generation, scopeSeq, revision);
        uint nextRev = unchecked(_activeCanvasScopeRevision + 1u);
        if (nextRev == 0u)
        {
            nextRev = 1u;
        }

        _activeCanvasScopeRevision = nextRev;
        _arena.SyncCanvasScopeToken(_activeCanvasScopeSeq, nextRev);
        return nextRev;
    }

    internal void EndCanvasScopeState(
        FrameArena? expectedArena,
        uint generation,
        uint scopeSeq,
        uint revision,
        uint nodeIndex,
        scoped CanvasDrawContext ctx,
        bool commit,
        bool closeContainer)
    {
        ValidateCanvasScopeToken(expectedArena, generation, scopeSeq, revision);
        _activeCanvasScopeSeq = 0u;
        _arena.SyncCanvasScopeToken(0u, _activeCanvasScopeRevision);
        if (commit)
        {
            CommitCanvasCommandsCore(nodeIndex, ctx);
        }

        if (closeContainer)
        {
            EndCanvasCore();
        }
    }
}
