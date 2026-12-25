namespace Ravia;

/// <summary>
/// Static thunk delegate invoked by <see cref="RenderFragment"/> to render parent-owned UI markup
/// into <paramref name="b"/> with zero per-instance delegate allocation and full Hot Reload support.
/// </summary>
/// <param name="owner">Owning parent <see cref="RaviaComponent"/> instance.</param>
/// <param name="b">Active stack-only <see cref="FrameBuilder"/>.</param>
/// <param name="ownerId">Mounted generational identifier of <paramref name="owner"/>.</param>
/// <param name="scopeKey">Combined scope salt distinguishing multiple or looped invocations.</param>
public delegate void RenderFragmentDelegate(
    object owner,
    scoped ref FrameBuilder b,
    ComponentId ownerId,
    uint scopeKey);

/// <summary>
/// Static thunk delegate invoked by <see cref="RenderFragment{TContext}"/> to render parent-owned
/// templated UI markup receiving <paramref name="context"/> by <c>in</c> reference with 0 B GC.
/// </summary>
/// <typeparam name="TContext">Template context type passed into the fragment.</typeparam>
/// <param name="owner">Owning parent <see cref="RaviaComponent"/> instance.</param>
/// <param name="b">Active stack-only <see cref="FrameBuilder"/>.</param>
/// <param name="ownerId">Mounted generational identifier of <paramref name="owner"/>.</param>
/// <param name="scopeKey">Combined scope salt distinguishing multiple or looped invocations.</param>
/// <param name="context">Context value provided by the child component.</param>
public delegate void RenderFragmentDelegate<TContext>(
    object owner,
    scoped ref FrameBuilder b,
    ComponentId ownerId,
    uint scopeKey,
    in TContext context);

/// <summary>
/// Zero-GC, Hot-Reload-safe Blazor-style render fragment handle bound to a parent component's
/// static thunk method. Declare as <c>[Parameter] public RenderFragment ChildContent { get; set; }</c>
/// or a named slot property (<c>Header</c>, <c>Footer</c>, etc.) and render via <see cref="Invoke"/>
/// or <c>@ChildContent</c> in <c>.ravia</c> templates.
/// </summary>
public readonly struct RenderFragment : IEquatable<RenderFragment>
{
    private readonly object? _owner;
    private readonly ComponentId _ownerId;
    private readonly RenderFragmentDelegate? _render;
    private readonly uint _scopeKey;

    /// <summary>Creates a <see cref="RenderFragment"/> bound to <paramref name="owner"/> and static thunk <paramref name="render"/>.</summary>
    public RenderFragment(
        object owner,
        ComponentId ownerId,
        RenderFragmentDelegate render,
        uint scopeKey = 0u)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(render);
        _owner = owner;
        _ownerId = ownerId;
        _render = render;
        _scopeKey = scopeKey;
    }

    /// <summary>True when this fragment holds a live render thunk.</summary>
    public bool HasValue => _owner is not null && _render is not null;

    /// <summary>Mounted identifier of the parent component that authored this fragment.</summary>
    public ComponentId OwnerId => _ownerId;

    /// <summary>Scope salt captured at the fragment's call site.</summary>
    public uint ScopeKey => _scopeKey;

    /// <summary>
    /// Renders this fragment's subtree into <paramref name="b"/> under its captured author
    /// (<see cref="OwnerId"/>, effective scope) and restores the caller's render owner on return or exception (0 B steady-state GC).
    /// Pass a distinct <paramref name="itemKey"/> if invoking the same fragment multiple times within one render.
    /// </summary>
    /// <remarks>
    /// An empty fragment (<see cref="HasValue"/> is <c>false</c>) is a zero-cost no-op without validating
    /// <paramref name="b"/>. A non-empty fragment requires an active <paramref name="b"/> outside any open
    /// <see cref="CanvasScope"/> and a valid <see cref="OwnerId"/> (and, when <paramref name="b"/> is attached
    /// to a <see cref="ComponentHost"/>, requires <see cref="OwnerId"/> to remain mounted on that host),
    /// failing fast before invoking the thunk.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// Thrown when <see cref="HasValue"/> is <c>true</c> and <paramref name="b"/> is default-initialized, stale,
    /// or inside an active <see cref="CanvasScope"/>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// Thrown when <see cref="HasValue"/> is <c>true</c> and <see cref="OwnerId"/> is invalid or no longer mounted on the attached <see cref="ComponentHost"/>.
    /// </exception>
    public void Invoke(scoped ref FrameBuilder b, uint itemKey = 0u)
    {
        if (_owner is not null && _render is not null)
        {
            uint effectiveScope = itemKey == 0u ? _scopeKey : RaviaKeys.Combine(_scopeKey, itemKey);
            using RenderOwnerScope scope = b.EnterFragmentOwnerScope(_ownerId, effectiveScope);
            StyleTargetId ownerTarget = _owner is RaviaComponent ownerComponent
                ? ownerComponent.StyleTarget
                : StyleTargetId.None;
            StyleTargetId previousTarget = b._state.EnterStyleTarget(ownerTarget);
            StyleScopeCheckpoint scopeCheckpoint = b._state.CaptureStyleScopeCheckpoint();
            try
            {
                _render(_owner, ref b, _ownerId, effectiveScope);
            }
            finally
            {
                b._state.RestoreStyleScopeCheckpointIfNeeded(in scopeCheckpoint);
                b._state.RestoreStyleTarget(previousTarget);
            }
        }
    }

    /// <inheritdoc />
    public bool Equals(RenderFragment other) =>
        ReferenceEquals(_owner, other._owner) &&
        _ownerId.Value == other._ownerId.Value &&
        _scopeKey == other._scopeKey &&
        (ReferenceEquals(_render, other._render) || Equals(_render, other._render));

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is RenderFragment other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(_owner, _ownerId.Value, _scopeKey, _render);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(RenderFragment left, RenderFragment right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(RenderFragment left, RenderFragment right) => !left.Equals(right);
}

/// <summary>
/// Zero-GC, Hot-Reload-safe templated render fragment handle receiving a strongly typed
/// <typeparamref name="TContext"/> by <c>in</c> reference (e.g., <c>&lt;Controls Context="v"&gt;</c>).
/// </summary>
/// <typeparam name="TContext">Template context type passed into the fragment.</typeparam>
public readonly struct RenderFragment<TContext> : IEquatable<RenderFragment<TContext>>
{
    private readonly object? _owner;
    private readonly ComponentId _ownerId;
    private readonly RenderFragmentDelegate<TContext>? _render;
    private readonly uint _scopeKey;

    /// <summary>Creates a <see cref="RenderFragment{TContext}"/> bound to <paramref name="owner"/> and static thunk <paramref name="render"/>.</summary>
    public RenderFragment(
        object owner,
        ComponentId ownerId,
        RenderFragmentDelegate<TContext> render,
        uint scopeKey = 0u)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(render);
        _owner = owner;
        _ownerId = ownerId;
        _render = render;
        _scopeKey = scopeKey;
    }

    /// <summary>True when this fragment holds a live render thunk.</summary>
    public bool HasValue => _owner is not null && _render is not null;

    /// <summary>Mounted identifier of the parent component that authored this fragment.</summary>
    public ComponentId OwnerId => _ownerId;

    /// <summary>Scope salt captured at the fragment's call site.</summary>
    public uint ScopeKey => _scopeKey;

    /// <summary>
    /// Renders this templated fragment's subtree into <paramref name="b"/> passing <paramref name="context"/>
    /// by <c>in</c> reference under its captured author (<see cref="OwnerId"/>, effective scope) and restoring
    /// the caller's render owner on return or exception (0 B steady-state GC).
    /// Pass a distinct <paramref name="itemKey"/> if invoking the same fragment multiple times within one render.
    /// </summary>
    /// <remarks>
    /// An empty fragment (<see cref="HasValue"/> is <c>false</c>) is a zero-cost no-op without validating
    /// <paramref name="b"/>. A non-empty fragment requires an active <paramref name="b"/> outside any open
    /// <see cref="CanvasScope"/> and a valid <see cref="OwnerId"/> (and, when <paramref name="b"/> is attached
    /// to a <see cref="ComponentHost"/>, requires <see cref="OwnerId"/> to remain mounted on that host),
    /// failing fast before invoking the thunk.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// Thrown when <see cref="HasValue"/> is <c>true</c> and <paramref name="b"/> is default-initialized, stale,
    /// or inside an active <see cref="CanvasScope"/>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// Thrown when <see cref="HasValue"/> is <c>true</c> and <see cref="OwnerId"/> is invalid or no longer mounted on the attached <see cref="ComponentHost"/>.
    /// </exception>
    public void Invoke(scoped ref FrameBuilder b, in TContext context, uint itemKey = 0u)
    {
        if (_owner is not null && _render is not null)
        {
            uint effectiveScope = itemKey == 0u ? _scopeKey : RaviaKeys.Combine(_scopeKey, itemKey);
            using RenderOwnerScope scope = b.EnterFragmentOwnerScope(_ownerId, effectiveScope);
            StyleTargetId ownerTarget = _owner is RaviaComponent ownerComponent
                ? ownerComponent.StyleTarget
                : StyleTargetId.None;
            StyleTargetId previousTarget = b._state.EnterStyleTarget(ownerTarget);
            StyleScopeCheckpoint scopeCheckpoint = b._state.CaptureStyleScopeCheckpoint();
            try
            {
                _render(_owner, ref b, _ownerId, effectiveScope, in context);
            }
            finally
            {
                b._state.RestoreStyleScopeCheckpointIfNeeded(in scopeCheckpoint);
                b._state.RestoreStyleTarget(previousTarget);
            }
        }
    }

    /// <inheritdoc />
    public bool Equals(RenderFragment<TContext> other) =>
        ReferenceEquals(_owner, other._owner) &&
        _ownerId.Value == other._ownerId.Value &&
        _scopeKey == other._scopeKey &&
        (ReferenceEquals(_render, other._render) || Equals(_render, other._render));

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is RenderFragment<TContext> other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(_owner, _ownerId.Value, _scopeKey, _render);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(RenderFragment<TContext> left, RenderFragment<TContext> right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(RenderFragment<TContext> left, RenderFragment<TContext> right) => !left.Equals(right);
}

/// <summary>
/// Blittable, ABA-safe UI command handle (<c>8</c> bytes, zero managed references) routing a context
/// event (such as <c>OnClick="@v.TogglePlay"</c> inside <c>&lt;Controls Context="v"&gt;</c>) directly
/// to <see cref="Target"/>'s <see cref="RaviaComponent.DispatchEvent(int, in UiEvent)"/> with 0 B GC.
/// </summary>
public readonly struct UiCommand : IEquatable<UiCommand>
{
    /// <summary>Empty command pointing to no target.</summary>
    public static readonly UiCommand None;

    /// <summary>Generational identifier of the component handling this command.</summary>
    public readonly ComponentId Target;

    /// <summary>1-based component-local event slot identifier dispatched on <see cref="Target"/>.</summary>
    public readonly ushort SlotId;

    /// <summary>Creates a blittable <see cref="UiCommand"/> targeting <paramref name="target"/> and <paramref name="slotId"/>.</summary>
    public UiCommand(ComponentId target, ushort slotId)
    {
        Target = target;
        SlotId = slotId;
    }

    /// <summary>True when <see cref="Target"/> is valid and <see cref="SlotId"/> is non-zero.</summary>
    public bool IsValid => Target.IsValid && SlotId != 0;

    /// <inheritdoc />
    public bool Equals(UiCommand other) => Target.Value == other.Target.Value && SlotId == other.SlotId;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is UiCommand other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Target.Value, SlotId);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(UiCommand left, UiCommand right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(UiCommand left, UiCommand right) => !left.Equals(right);
}
