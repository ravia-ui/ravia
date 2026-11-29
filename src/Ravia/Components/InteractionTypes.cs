namespace Ravia;

/// <summary>
/// Portable keyboard modifier bitflags shared across <see cref="UiEvent"/>, interaction routing,
/// and desktop/mobile window hosts.
/// </summary>
[Flags]
public enum KeyModifiers : byte
{
    /// <summary>No modifier keys held.</summary>
    None = 0,

    /// <summary>Shift modifier key held.</summary>
    Shift = 1 << 0,

    /// <summary>Control modifier key held.</summary>
    Control = 1 << 1,

    /// <summary>Alt / Option modifier key held.</summary>
    Alt = 1 << 2,

    /// <summary>Meta / Command / Windows modifier key held.</summary>
    Meta = 1 << 3,
}

/// <summary>
/// Discriminant identifying the kind of UI input event delivered to <see cref="IRaviaComponent.DispatchEvent"/>.
/// </summary>
public enum UiEventKind : byte
{
    /// <summary>No event.</summary>
    None = 0,

    /// <summary>Primary click or keyboard activation (<c>Enter</c>/<c>Space</c>).</summary>
    Click = 1,

    /// <summary>Pointer entered the element bounds.</summary>
    PointerEnter = 2,

    /// <summary>Pointer left the element bounds.</summary>
    PointerLeave = 3,

    /// <summary>Pointer button pressed inside the element bounds.</summary>
    PointerDown = 4,

    /// <summary>Pointer button released.</summary>
    PointerUp = 5,

    /// <summary>Element gained keyboard focus.</summary>
    Focus = 6,

    /// <summary>Element lost keyboard focus.</summary>
    Blur = 7,

    /// <summary>Key pressed while the element holds focus.</summary>
    KeyDown = 8,

    /// <summary>Scroll wheel or trackpad gesture delta.</summary>
    Scroll = 9,
}

/// <summary>
/// Zero-allocation value payload passed by <c>in</c> reference to component event dispatchers.
/// </summary>
public readonly struct UiEvent
{
    /// <summary>Event kind discriminant.</summary>
    public readonly UiEventKind Kind;

    /// <summary>Keyboard modifier bitmask (Shift/Ctrl/Alt/Meta).</summary>
    public readonly byte Modifiers;

    /// <summary>Portable virtual key code for <see cref="UiEventKind.KeyDown"/> events.</summary>
    public readonly ushort KeyCode;

    /// <summary>Logical pointer X coordinate in viewport space.</summary>
    public readonly float PointerX;

    /// <summary>Logical pointer Y coordinate in viewport space.</summary>
    public readonly float PointerY;

    /// <summary>Horizontal scroll delta in logical points.</summary>
    public readonly float ScrollDeltaX;

    /// <summary>Vertical scroll delta in logical points.</summary>
    public readonly float ScrollDeltaY;

    /// <summary>Hit <see cref="ElementNode"/> index in the active <see cref="FrameArena"/>.</summary>
    public readonly uint NodeIndex;

    /// <summary>Hit element's <see cref="ElementNode.StableKey"/> (identifies rows inside <c>@foreach</c>).</summary>
    public readonly uint StableKey;

    /// <summary>Typed view of <see cref="Modifiers"/> as <see cref="KeyModifiers"/> bitflags.</summary>
    public KeyModifiers ModifierFlags => (KeyModifiers)Modifiers;

    /// <summary>Creates a <see cref="UiEvent"/> payload.</summary>
    public UiEvent(
        UiEventKind kind,
        float pointerX = 0f,
        float pointerY = 0f,
        float scrollDeltaX = 0f,
        float scrollDeltaY = 0f,
        ushort keyCode = 0,
        byte modifiers = 0,
        uint nodeIndex = ElementNode.NoneIndex,
        uint stableKey = 0)
    {
        Kind = kind;
        Modifiers = modifiers;
        KeyCode = keyCode;
        PointerX = pointerX;
        PointerY = pointerY;
        ScrollDeltaX = scrollDeltaX;
        ScrollDeltaY = scrollDeltaY;
        NodeIndex = nodeIndex;
        StableKey = stableKey;
    }
}

/// <summary>
/// Immutable per-frame snapshot of the active hovered, pressed, and focused element keys
/// queried zero-GC during <see cref="IRaviaComponent.Render"/> to resolve <c>hover:</c>,
/// <c>active:</c>, and <c>focus:</c> Tailwind variants.
/// </summary>
public readonly struct InteractionSnapshot : IEquatable<InteractionSnapshot>
{
    /// <summary>Owning <see cref="ComponentId.Value"/> of the currently hovered element (<c>0</c> = none).</summary>
    public readonly uint HoveredComponentId;

    /// <summary><see cref="ElementNode.StableKey"/> of the currently hovered element (<c>0</c> = none).</summary>
    public readonly uint HoveredStableKey;

    /// <summary>Owning <see cref="ComponentId.Value"/> of the currently pressed element (<c>0</c> = none).</summary>
    public readonly uint PressedComponentId;

    /// <summary><see cref="ElementNode.StableKey"/> of the currently pressed element (<c>0</c> = none).</summary>
    public readonly uint PressedStableKey;

    /// <summary>Owning <see cref="ComponentId.Value"/> of the currently focused element (<c>0</c> = none).</summary>
    public readonly uint FocusedComponentId;

    /// <summary><see cref="ElementNode.StableKey"/> of the currently focused element (<c>0</c> = none).</summary>
    public readonly uint FocusedStableKey;

    /// <summary>Creates an <see cref="InteractionSnapshot"/>.</summary>
    public InteractionSnapshot(
        uint hoveredComponentId = 0,
        uint hoveredStableKey = 0,
        uint pressedComponentId = 0,
        uint pressedStableKey = 0,
        uint focusedComponentId = 0,
        uint focusedStableKey = 0)
    {
        HoveredComponentId = hoveredComponentId;
        HoveredStableKey = hoveredStableKey;
        PressedComponentId = pressedComponentId;
        PressedStableKey = pressedStableKey;
        FocusedComponentId = focusedComponentId;
        FocusedStableKey = focusedStableKey;
    }

    /// <summary>Returns <c>true</c> if the specified element matches the hovered target.</summary>
    public bool IsHovered(uint componentId, uint stableKey) =>
        componentId != 0 && stableKey != 0 &&
        HoveredComponentId == componentId && HoveredStableKey == stableKey;

    /// <summary>Returns <c>true</c> if the specified element matches the pressed target.</summary>
    public bool IsPressed(uint componentId, uint stableKey) =>
        componentId != 0 && stableKey != 0 &&
        PressedComponentId == componentId && PressedStableKey == stableKey;

    /// <summary>Returns <c>true</c> if the specified element matches the focused target.</summary>
    public bool IsFocused(uint componentId, uint stableKey) =>
        componentId != 0 && stableKey != 0 &&
        FocusedComponentId == componentId && FocusedStableKey == stableKey;

    /// <inheritdoc />
    public bool Equals(InteractionSnapshot other) =>
        HoveredComponentId == other.HoveredComponentId &&
        HoveredStableKey == other.HoveredStableKey &&
        PressedComponentId == other.PressedComponentId &&
        PressedStableKey == other.PressedStableKey &&
        FocusedComponentId == other.FocusedComponentId &&
        FocusedStableKey == other.FocusedStableKey;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is InteractionSnapshot other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(
        HoveredComponentId,
        HoveredStableKey,
        PressedComponentId,
        PressedStableKey,
        FocusedComponentId,
        FocusedStableKey);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(InteractionSnapshot left, InteractionSnapshot right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(InteractionSnapshot left, InteractionSnapshot right) => !left.Equals(right);
}
