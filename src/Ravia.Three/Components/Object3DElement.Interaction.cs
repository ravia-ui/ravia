namespace Ravia.Three.Components;

public abstract partial class Object3DElement
{
    private int _inputSlot = -1;
    private int _proxySlot = -1;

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

    /// <summary>
    /// Names this object for the keyboard and for screen readers. A <c>&lt;Mesh&gt;</c>, a <c>&lt;Primitive&gt;</c>,
    /// a <c>&lt;Gltf&gt;</c> or a 3D text with this label and an <see cref="OnClick"/> handler becomes a button over its projected bounds: Tab focuses it, and Enter,
    /// Space or a screen-reader press calls <see cref="OnClick"/> with <see cref="ThreePointerEvent.IsKeyboard"/> set.
    /// </summary>
    [Parameter] public string? AccessibilityLabel { get; set; }

    /// <summary>Whether <see cref="AccessibilityLabel"/> makes this element a button (<c>&lt;Mesh&gt;</c>, <c>&lt;Primitive&gt;</c>, <c>&lt;Gltf&gt;</c> and 3D text).</summary>
    private protected virtual bool IsAccessible => false;

    private void SyncInput()
    {
        if (_state is not { IsDisposed: false } state || _attached == null) return;
        var handlers = new PointerHandlers(OnClick, OnDoubleClick, OnContextMenu, OnPointerDown, OnPointerUp, OnPointerMove, OnPointerOver, OnPointerOut, OnPointerEnter, OnPointerLeave, OnPointerCancel, OnWheel);
        if (!handlers.Any) { UnregisterInput(); return; }
        var registry = state.EnsureInput().Registry;
        if (_inputSlot < 0) _inputSlot = registry.Add(_attached, Id, handlers);
        else registry.Slots[_inputSlot].Handlers = handlers;
        if (IsAccessible && OnClick.HasValue && !string.IsNullOrEmpty(AccessibilityLabel))
        {
            _proxySlot = state.EnsureOverlay().SetProxy(_proxySlot, _attached, AccessibilityLabel);
        }
        else
        {
            RemoveProxy();
        }
    }

    void IViewLifetime.BeforeDetach() => UnregisterInput();

    private void UnregisterInput()
    {
        int slot = _inputSlot;
        _inputSlot = -1;
        RemoveProxy();
        if (slot >= 0) _state?.Input?.Remove(slot);
    }

    private void RemoveProxy()
    {
        int slot = _proxySlot;
        _proxySlot = -1;
        if (slot >= 0) _state?.Overlay?.RemoveProxy(slot);
    }
}
