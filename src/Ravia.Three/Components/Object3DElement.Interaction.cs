namespace Ravia.Three.Components;

public abstract partial class Object3DElement
{
    private int _inputSlot = -1;
    /// <summary>Handles Click for this object or a hit descendant.</summary>
    [Parameter] public RaviaCallback<ThreePointerEvent> OnClick { get; set; }
    /// <summary>Handles DoubleClick for this object or a hit descendant.</summary>
    [Parameter] public RaviaCallback<ThreePointerEvent> OnDoubleClick { get; set; }
    /// <summary>Handles ContextMenu for this object or a hit descendant.</summary>
    [Parameter] public RaviaCallback<ThreePointerEvent> OnContextMenu { get; set; }
    /// <summary>Handles PointerDown for this object or a hit descendant.</summary>
    [Parameter] public RaviaCallback<ThreePointerEvent> OnPointerDown { get; set; }
    /// <summary>Handles PointerUp for this object or a hit descendant.</summary>
    [Parameter] public RaviaCallback<ThreePointerEvent> OnPointerUp { get; set; }
    /// <summary>Handles PointerMove for this object or a hit descendant.</summary>
    [Parameter] public RaviaCallback<ThreePointerEvent> OnPointerMove { get; set; }
    /// <summary>Handles PointerOver for this object or a hit descendant.</summary>
    [Parameter] public RaviaCallback<ThreePointerEvent> OnPointerOver { get; set; }
    /// <summary>Handles PointerOut for this object or a hit descendant.</summary>
    [Parameter] public RaviaCallback<ThreePointerEvent> OnPointerOut { get; set; }
    /// <summary>Handles PointerEnter for this object or a hit descendant.</summary>
    [Parameter] public RaviaCallback<ThreePointerEvent> OnPointerEnter { get; set; }
    /// <summary>Handles PointerLeave for this object or a hit descendant.</summary>
    [Parameter] public RaviaCallback<ThreePointerEvent> OnPointerLeave { get; set; }
    /// <summary>Handles PointerCancel for this object or a hit descendant.</summary>
    [Parameter] public RaviaCallback<ThreePointerEvent> OnPointerCancel { get; set; }
    /// <summary>Handles Wheel for this object or a hit descendant.</summary>
    [Parameter] public RaviaCallback<ThreePointerEvent> OnWheel { get; set; }

    private void SyncInput()
    {
        if (_state is not { IsDisposed: false } state || _attached == null) return;
        var handlers = new PointerHandlers(OnClick, OnDoubleClick, OnContextMenu, OnPointerDown, OnPointerUp, OnPointerMove, OnPointerOver, OnPointerOut, OnPointerEnter, OnPointerLeave, OnPointerCancel, OnWheel);
        if (!handlers.Any) { UnregisterInput(); return; }
        var registry = state.EnsureInput().Registry;
        if (_inputSlot < 0) _inputSlot = registry.Add(_attached, Id, handlers);
        else registry.Slots[_inputSlot].Handlers = handlers;
    }

    void IViewLifetime.BeforeDetach() => UnregisterInput();

    private void UnregisterInput()
    {
        int slot = _inputSlot;
        _inputSlot = -1;
        if (slot >= 0) _state?.Input?.Remove(slot);
    }
}
