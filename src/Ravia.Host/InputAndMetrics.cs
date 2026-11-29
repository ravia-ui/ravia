namespace Ravia.Host;

/// <summary>
/// Portable virtual key codes delivered to <see cref="IRaviaScene"/> and <see cref="UiEvent"/>.
/// </summary>
public enum KeyCode : ushort
{
    /// <summary>Unmapped key.</summary>
    Unknown = 0,

    /// <summary>Letter T key (toggles O(1) Light/Dark theme in M0/M1 showcase).</summary>
    T = 1,

    /// <summary>Letter Q key.</summary>
    Q = 2,

    /// <summary>Escape key.</summary>
    Escape = 3,

    /// <summary>Space bar key.</summary>
    Space = 4,

    /// <summary>Enter / Return (including Numpad Enter) key.</summary>
    Enter = 5,

    /// <summary>Tab key (cycles keyboard focus forward; backward with <see cref="KeyModifiers.Shift"/>).</summary>
    Tab = 6,

    /// <summary>Left arrow key.</summary>
    Left = 7,

    /// <summary>Right arrow key.</summary>
    Right = 8,

    /// <summary>Up arrow key.</summary>
    Up = 9,

    /// <summary>Down arrow key.</summary>
    Down = 10,

    /// <summary>Backspace / Delete backward key.</summary>
    Backspace = 11,
}

/// <summary>Discriminant identifying the kind of host pointer input event.</summary>
public enum PointerEventKind : byte
{
    /// <summary>Pointer cursor moved (or dragged while pressed) within or across the window.</summary>
    Move = 0,

    /// <summary>Pointer button pressed.</summary>
    Down = 1,

    /// <summary>Pointer button released.</summary>
    Up = 2,

    /// <summary>Pointer cursor left the window content bounds.</summary>
    Leave = 3,

    /// <summary>Mouse wheel or trackpad scroll gesture.</summary>
    Scroll = 4,
}

/// <summary>Identifies which mouse/pointer button triggered a press or release event.</summary>
public enum PointerButton : byte
{
    /// <summary>No button (move, leave, or scroll).</summary>
    None = 0,

    /// <summary>Primary (left) pointer button.</summary>
    Primary = 1,

    /// <summary>Secondary (right) pointer button.</summary>
    Secondary = 2,

    /// <summary>Auxiliary (middle) pointer button.</summary>
    Auxiliary = 3,
}

/// <summary>
/// Zero-GC pointer and scroll input payload delivered from a native host backend into <see cref="FrameLoopController"/>.
/// </summary>
public readonly struct PointerInputEvent
{
    /// <summary>Pointer event discriminant.</summary>
    public readonly PointerEventKind Kind;

    /// <summary>Button involved in <see cref="PointerEventKind.Down"/> or <see cref="PointerEventKind.Up"/>.</summary>
    public readonly PointerButton Button;

    /// <summary>Active keyboard modifier bitflags.</summary>
    public readonly KeyModifiers Modifiers;

    /// <summary>Logical X coordinate relative to viewport top-left.</summary>
    public readonly float X;

    /// <summary>Logical Y coordinate relative to viewport top-left.</summary>
    public readonly float Y;

    /// <summary>Horizontal scroll delta in logical points.</summary>
    public readonly float ScrollDeltaX;

    /// <summary>Vertical scroll delta in logical points.</summary>
    public readonly float ScrollDeltaY;

    /// <summary>Creates a <see cref="PointerInputEvent"/>.</summary>
    public PointerInputEvent(
        PointerEventKind kind,
        float x = 0f,
        float y = 0f,
        PointerButton button = PointerButton.None,
        KeyModifiers modifiers = KeyModifiers.None,
        float scrollDeltaX = 0f,
        float scrollDeltaY = 0f)
    {
        Kind = kind;
        Button = button;
        Modifiers = modifiers;
        X = x;
        Y = y;
        ScrollDeltaX = scrollDeltaX;
        ScrollDeltaY = scrollDeltaY;
    }
}

/// <summary>
/// Per-window logical and physical viewport metrics (never stored as a static global).
/// </summary>
public readonly record struct ViewportMetrics(
    float LogicalWidth,
    float LogicalHeight,
    float DpiScale,
    uint PhysicalWidth,
    uint PhysicalHeight)
{
    /// <summary>Creates viewport metrics computing snapped physical pixel dimensions from logical size and DPI.</summary>
    public static ViewportMetrics FromLogical(float logicalWidth, float logicalHeight, float dpiScale)
    {
        float safeScale = dpiScale > 0f && float.IsFinite(dpiScale) ? dpiScale : 1f;
        float safeW = float.IsFinite(logicalWidth) ? MathF.Max(1f, logicalWidth) : 1f;
        float safeH = float.IsFinite(logicalHeight) ? MathF.Max(1f, logicalHeight) : 1f;
        uint physW = (uint)MathF.Max(1f, MathF.Round(safeW * safeScale, MidpointRounding.AwayFromZero));
        uint physH = (uint)MathF.Max(1f, MathF.Round(safeH * safeScale, MidpointRounding.AwayFromZero));
        return new ViewportMetrics(safeW, safeH, safeScale, physW, physH);
    }
}

/// <summary>
/// Zero-allocation invalidation collector passed by <c>ref</c> to scene input handlers.
/// </summary>
public struct SceneInvalidation
{
    private bool _layoutDirty;
    private bool _themeDirty;
    private ThemePalette _pendingPalette;

    /// <summary>True when scene layout/nodes must be rebuilt on the next frame.</summary>
    public readonly bool LayoutDirty => _layoutDirty;

    /// <summary>True when the GPU <see cref="ThemePalette"/> UBO must be updated.</summary>
    public readonly bool ThemeDirty => _themeDirty;

    /// <summary>Pending theme palette to upload when <see cref="ThemeDirty"/> is true.</summary>
    public readonly ThemePalette PendingPalette => _pendingPalette;

    /// <summary>Requests a full scene rebuild and Flexbox relayout on the next frame.</summary>
    public void MarkDirty()
    {
        _layoutDirty = true;
    }

    /// <summary>
    /// Requests an O(1) GPU <see cref="ThemePalette"/> uniform swap without triggering Flexbox relayout.
    /// </summary>
    public void SwapThemePalette(in ThemePalette palette)
    {
        _pendingPalette = palette;
        _themeDirty = true;
    }
}
