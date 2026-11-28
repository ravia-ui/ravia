namespace Ravia;

/// <summary>
/// Zero-GC contract implemented by all Ravia UI components (including <c>Ravia.Compiler</c>
/// generated <c>.razor</c> classes).
/// </summary>
public interface IRaviaComponent
{
    /// <summary>
    /// Emits this component's visual subtree into <paramref name="b"/> with zero steady-state
    /// managed GC allocations.
    /// </summary>
    /// <param name="b">Stack-only frame builder writing into the active <see cref="FrameArena"/>.</param>
    /// <param name="selfId">Mounted generational identifier for this component instance.</param>
    void Render(scoped ref FrameBuilder b, ComponentId selfId);

    /// <summary>
    /// Dispatches a UI input event bound to component-local <paramref name="slotId"/> without
    /// closure or delegate allocations.
    /// </summary>
    /// <param name="slotId">1-based component-local handler slot emitted on <see cref="ElementNode.EventSlotId"/>.</param>
    /// <param name="e">Immutable UI event payload passed by <c>in</c> reference.</param>
    void DispatchEvent(int slotId, in UiEvent e);
}

/// <summary>
/// Base class for stateful Ravia UI components generated from <c>.razor</c> files or authored in C#.
/// </summary>
public abstract class RaviaComponent : IRaviaComponent
{
    private ComponentId _id;
    private IComponentHost? _host;

    /// <summary>Mounted generational component identifier assigned by the active <see cref="IComponentHost"/>.</summary>
    public ComponentId Id => _id;

    /// <summary>
    /// Marks this component dirty so the active host schedules a re-render on the next frame.
    /// </summary>
    protected void StateHasChanged()
    {
        if (_id.IsValid)
        {
            _host?.MarkComponentDirty(_id);
        }
    }

    /// <inheritdoc />
    public abstract void Render(scoped ref FrameBuilder b, ComponentId selfId);

    /// <inheritdoc />
    public virtual void DispatchEvent(int slotId, in UiEvent e)
    {
        _ = slotId;
        _ = e;
    }

    /// <summary>
    /// Invoked once when this component is unmounted and pruned from its <see cref="IComponentHost"/>.
    /// </summary>
    public virtual void OnUnmount()
    {
    }

    /// <summary>Binds this instance to its mounted <see cref="ComponentId"/> and owning host.</summary>
    internal void Attach(ComponentId id, IComponentHost host)
    {
        _id = id;
        _host = host;
    }

    /// <summary>Detaches this instance when unmounted from its host.</summary>
    internal void Detach()
    {
        _id = ComponentId.None;
        _host = null;
    }
}
