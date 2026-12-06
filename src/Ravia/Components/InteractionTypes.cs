namespace Ravia;

/// <summary>
/// Portable virtual key codes shared across <see cref="UiEvent"/>, interaction routing,
/// <c>.razor</c> <c>OnKeyDown</c> handlers, and desktop/mobile window hosts.
/// </summary>
public enum KeyCode : ushort
{
    /// <summary>Unmapped key.</summary>
    Unknown = 0,

    /// <summary>Letter T key (toggles O(1) Light/Dark theme in showcase scenes when not typing).</summary>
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

    /// <summary>Forward delete key.</summary>
    Delete = 12,

    /// <summary>Home key (jump to start).</summary>
    Home = 13,

    /// <summary>End key (jump to end).</summary>
    End = 14,

    /// <summary>Page Up key.</summary>
    PageUp = 15,

    /// <summary>Page Down key.</summary>
    PageDown = 16,

    /// <summary>Letter A key (used for Select All shortcut).</summary>
    A = 17,

    /// <summary>Letter C key (used for Copy shortcut).</summary>
    C = 18,

    /// <summary>Letter V key (used for Paste shortcut).</summary>
    V = 19,

    /// <summary>Letter X key (used for Cut shortcut).</summary>
    X = 20,

    /// <summary>Letter Z key.</summary>
    Z = 21,

    /// <summary>Platform system Back navigation action (Android Back button/gesture or desktop Back).</summary>
    NavigateBack = 22,

    /// <summary>Function key F12 (toggles <c>Ravia.Diagnostics</c> Box-Model / Tap-to-Pick overlay in Debug desktop sessions).</summary>
    F12 = 23,

    /// <summary>Letter B key.</summary>
    B = 24,
    /// <summary>Letter D key.</summary>
    D = 25,
    /// <summary>Letter E key.</summary>
    E = 26,
    /// <summary>Letter F key.</summary>
    F = 27,
    /// <summary>Letter G key.</summary>
    G = 28,
    /// <summary>Letter H key.</summary>
    H = 29,
    /// <summary>Letter I key.</summary>
    I = 30,
    /// <summary>Letter J key.</summary>
    J = 31,
    /// <summary>Letter K key.</summary>
    K = 32,
    /// <summary>Letter L key.</summary>
    L = 33,
    /// <summary>Letter M key.</summary>
    M = 34,
    /// <summary>Letter N key.</summary>
    N = 35,
    /// <summary>Letter O key.</summary>
    O = 36,
    /// <summary>Letter P key.</summary>
    P = 37,
    /// <summary>Letter R key.</summary>
    R = 38,
    /// <summary>Letter S key.</summary>
    S = 39,
    /// <summary>Letter U key.</summary>
    U = 40,
    /// <summary>Letter W key.</summary>
    W = 41,
    /// <summary>Letter Y key.</summary>
    Y = 42,
    /// <summary>Digit 0 key.</summary>
    Digit0 = 43,
    /// <summary>Digit 1 key.</summary>
    Digit1 = 44,
    /// <summary>Digit 2 key.</summary>
    Digit2 = 45,
    /// <summary>Digit 3 key.</summary>
    Digit3 = 46,
    /// <summary>Digit 4 key.</summary>
    Digit4 = 47,
    /// <summary>Digit 5 key.</summary>
    Digit5 = 48,
    /// <summary>Digit 6 key.</summary>
    Digit6 = 49,
    /// <summary>Digit 7 key.</summary>
    Digit7 = 50,
    /// <summary>Digit 8 key.</summary>
    Digit8 = 51,
    /// <summary>Digit 9 key.</summary>
    Digit9 = 52,
    /// <summary>Function key F1.</summary>
    F1 = 53,
    /// <summary>Function key F2.</summary>
    F2 = 54,
    /// <summary>Function key F3.</summary>
    F3 = 55,
    /// <summary>Function key F4.</summary>
    F4 = 56,
    /// <summary>Function key F5.</summary>
    F5 = 57,
    /// <summary>Function key F6.</summary>
    F6 = 58,
    /// <summary>Function key F7.</summary>
    F7 = 59,
    /// <summary>Function key F8.</summary>
    F8 = 60,
    /// <summary>Function key F9.</summary>
    F9 = 61,
    /// <summary>Function key F10.</summary>
    F10 = 62,
    /// <summary>Function key F11.</summary>
    F11 = 63,
    /// <summary>Minus / hyphen key (<c>-</c>).</summary>
    Minus = 64,
    /// <summary>Equal / plus key (<c>=</c>).</summary>
    Equal = 65,
    /// <summary>Left square bracket key (<c>[</c>).</summary>
    BracketLeft = 66,
    /// <summary>Right square bracket key (<c>]</c>).</summary>
    BracketRight = 67,
    /// <summary>Semicolon key (<c>;</c>).</summary>
    Semicolon = 68,
    /// <summary>Apostrophe / quote key (<c>'</c>).</summary>
    Quote = 69,
    /// <summary>Comma key (<c>,</c>).</summary>
    Comma = 70,
    /// <summary>Period / dot key (<c>.</c>).</summary>
    Period = 71,
    /// <summary>Forward slash key (<c>/</c>).</summary>
    Slash = 72,
    /// <summary>Backslash key (<c>\</c>).</summary>
    Backslash = 73,
    /// <summary>Backquote / grave accent key (<c>`</c>).</summary>
    Backquote = 74,
    /// <summary>Caps Lock key.</summary>
    CapsLock = 75,
}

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

    /// <summary>Interactive text buffer edited (fires on every <c>&lt;TextInput&gt;</c> mutation).</summary>
    Input = 10,

    /// <summary>Committed text change (fires on <c>&lt;TextInput&gt;</c> blur or submit when edited).</summary>
    Change = 11,

    /// <summary>Primary submission (fires on <c>Enter</c> inside a focused <c>&lt;TextInput&gt;</c>).</summary>
    Submit = 12,

    /// <summary>Overlay dismissal request (fires on outside click or <c>Escape</c> for <c>&lt;Popover&gt;</c>).</summary>
    Close = 13,

    /// <summary>Asynchronous <c>&lt;Image&gt;</c> finished decoding and staged for GPU upload (UI thread).</summary>
    ImageLoad = 14,

    /// <summary>Asynchronous <c>&lt;Image&gt;</c> fetch or decode failed (UI thread).</summary>
    ImageError = 15,

    /// <summary>Pointer moved over an element bound to <c>OnPointerMove</c> or while captured.</summary>
    PointerMove = 16,

    /// <summary>A <c>&lt;Video&gt;</c> transitioned between playback states (<see cref="UiEvent.MediaState"/>).</summary>
    VideoStateChanged = 17,

    /// <summary>Throttled (<c>4 Hz</c>) <c>&lt;Video&gt;</c> playback timestamp update (<see cref="UiEvent.MediaPositionSeconds"/>).</summary>
    VideoTimeUpdated = 18,

    /// <summary>A non-looping <c>&lt;Video&gt;</c> reached the end of its media stream.</summary>
    VideoEnded = 19,

    /// <summary>A <c>&lt;Video&gt;</c> decoder or media pipeline reported an error (<see cref="UiEvent.MediaErrorCode"/>).</summary>
    VideoError = 20,

    /// <summary>A <c>&lt;ScrollView&gt;</c> pull-to-refresh gesture crossed its threshold and released.</summary>
    ScrollRefresh = 21,

    /// <summary>A <c>&lt;ScrollView&gt;</c> scrolled within its <c>EndReachedThreshold</c> of the end of content.</summary>
    ScrollEndReached = 22,

    /// <summary>A captured pointer gesture was cancelled by OS touch cancel, window blur, or gesture takeover.</summary>
    PointerCancel = 23,

    /// <summary>Secondary pointer button context-menu invocation (right-click or macOS Control+Click).</summary>
    ContextMenu = 24,

    /// <summary>Key released while the element holds focus.</summary>
    KeyUp = 25,

    /// <summary>Rapid double-tap / double-click gesture on an element.</summary>
    DoubleTap = 26,

    /// <summary>Demand-driven sustained press gesture (~500 ms without moving past slop).</summary>
    LongPress = 27,

    /// <summary>2D pan gesture started after crossing touch/pointer slop.</summary>
    PanStart = 28,

    /// <summary>2D pan gesture incremental update (<see cref="UiEvent.DeltaX"/>, <see cref="UiEvent.DeltaY"/>).</summary>
    PanUpdate = 29,

    /// <summary>2D pan gesture completed or cancelled.</summary>
    PanEnd = 30,

    /// <summary>Multi-touch or trackpad pinch-scale/rotation gesture started at focal point (<see cref="UiEvent.PointerX"/>, <see cref="UiEvent.PointerY"/>).</summary>
    PinchStart = 31,

    /// <summary>Multi-touch or trackpad pinch-scale/rotation update (<see cref="UiEvent.Scale"/>, <see cref="UiEvent.RotationRadians"/>, focal pan <see cref="UiEvent.DeltaX"/>/<see cref="UiEvent.DeltaY"/>).</summary>
    PinchUpdate = 32,

    /// <summary>Multi-touch or trackpad pinch-scale/rotation gesture ended or cancelled.</summary>
    PinchEnd = 33,

    /// <summary>Internal zero-GC <c>&lt;DropTarget&gt;</c> acceptance query lowered via <c>DispatchEvent</c>.</summary>
    DragCanAccept = 34,

    /// <summary>In-app <c>&lt;Draggable&gt;</c> drag session started.</summary>
    DragStart = 35,

    /// <summary>In-app <c>&lt;Draggable&gt;</c> drag session completed or cancelled.</summary>
    DragEnd = 36,

    /// <summary>Active drag entered a compatible <c>&lt;DropTarget&gt;</c>.</summary>
    DragEnter = 37,

    /// <summary>Active drag moved over a compatible <c>&lt;DropTarget&gt;</c>.</summary>
    DragOver = 38,

    /// <summary>Active drag left a <c>&lt;DropTarget&gt;</c>.</summary>
    DragLeave = 39,

    /// <summary>Active drag dropped onto an accepting <c>&lt;DropTarget&gt;</c>.</summary>
    Drop = 40,

    /// <summary>Mouse wheel or trackpad scroll gesture targeting an explicit <c>OnWheel</c> handler.</summary>
    Wheel = 41,

    /// <summary>Secondary-button (right-click / Control+drag) pan gesture started.</summary>
    SecondaryPanStart = 42,

    /// <summary>Secondary-button pan incremental update (<see cref="UiEvent.DeltaX"/>, <see cref="UiEvent.DeltaY"/>).</summary>
    SecondaryPanUpdate = 43,

    /// <summary>Secondary-button pan gesture ended or cancelled.</summary>
    SecondaryPanEnd = 44,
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

    /// <summary>Current media playback position in seconds for <c>Video*</c> events.</summary>
    public readonly double MediaPositionSeconds;

    /// <summary>Total media duration in seconds for <c>Video*</c> events (<c>0</c> for live/unknown).</summary>
    public readonly double MediaDurationSeconds;

    /// <summary>Current playback state for <see cref="UiEventKind.VideoStateChanged"/> and <see cref="UiEventKind.VideoTimeUpdated"/>.</summary>
    public readonly VideoPlaybackState MediaState;

    /// <summary>Structured error code for <see cref="UiEventKind.VideoError"/> (<c>0</c> = none).</summary>
    public readonly int MediaErrorCode;

    /// <summary>Multiplicative incremental scale delta for <c>Pinch*</c> events (<c>1.0</c> = neutral).</summary>
    public readonly float Scale;

    /// <summary>Incremental rotation delta in radians for <c>Pinch*</c> events.</summary>
    public readonly float RotationRadians;

    /// <summary>Horizontal incremental delta in logical points (pan delta or pinch focal translation).</summary>
    public readonly float DeltaX;

    /// <summary>Vertical incremental delta in logical points (pan delta or pinch focal translation).</summary>
    public readonly float DeltaY;

    /// <summary>Horizontal gesture velocity in logical points per second.</summary>
    public readonly float VelocityX;

    /// <summary>Vertical gesture velocity in logical points per second.</summary>
    public readonly float VelocityY;

    /// <summary>True when a <see cref="UiEventKind.KeyDown"/> originated from OS key-repeat, or a gesture/drag ended cancelled.</summary>
    public readonly bool IsRepeat;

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
        uint stableKey = 0,
        double mediaPositionSeconds = 0.0,
        double mediaDurationSeconds = 0.0,
        VideoPlaybackState mediaState = VideoPlaybackState.Idle,
        int mediaErrorCode = 0,
        float scale = 1f,
        float rotationRadians = 0f,
        float deltaX = 0f,
        float deltaY = 0f,
        float velocityX = 0f,
        float velocityY = 0f,
        bool isRepeat = false)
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
        MediaPositionSeconds = mediaPositionSeconds;
        MediaDurationSeconds = mediaDurationSeconds;
        MediaState = mediaState;
        MediaErrorCode = mediaErrorCode;
        Scale = scale;
        RotationRadians = rotationRadians;
        DeltaX = deltaX;
        DeltaY = deltaY;
        VelocityX = velocityX;
        VelocityY = velocityY;
        IsRepeat = isRepeat;
    }
}

/// <summary>
/// Controls when automatic default focus rings (<see cref="ThemeColorId.FocusRing"/>) are rendered on
/// built-in primitives (<c>&lt;Button&gt;</c>, <c>&lt;TextInput&gt;</c>, <c>&lt;TextArea&gt;</c>) and
/// <c>Ravia.Controls</c> components.
/// </summary>
public enum FocusRingMode : byte
{
    /// <summary>
    /// Renders automatic default focus rings on all focused controls unless overridden by an explicit
    /// <c>focus:*</c> Tailwind class (default).
    /// </summary>
    Always = 0,

    /// <summary>
    /// Renders automatic default focus rings only when focus was acquired via keyboard navigation
    /// (such as <c>Tab</c>/<c>Shift+Tab</c>) or accessibility focus (<c>:focus-visible</c> behavior),
    /// hiding default rings on mouse/touch clicks while still honoring explicit <c>ring-*</c> / <c>focus:ring-*</c> classes.
    /// </summary>
    KeyboardOnly = 1,

    /// <summary>
    /// Disables automatic default focus rings globally across primitives and built-in controls;
    /// focus rings render only when explicitly requested via style classes such as <c>ring-1</c>,
    /// <c>ring-2</c>, <c>focus:ring-1</c>, or <c>focus:ring-2</c>.
    /// </summary>
    ExplicitOnly = 2,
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

    /// <summary>True when the current focus target was activated via keyboard navigation or accessibility focus.</summary>
    public readonly bool IsKeyboardFocus;

    /// <summary>Creates an <see cref="InteractionSnapshot"/>.</summary>
    public InteractionSnapshot(
        uint hoveredComponentId = 0,
        uint hoveredStableKey = 0,
        uint pressedComponentId = 0,
        uint pressedStableKey = 0,
        uint focusedComponentId = 0,
        uint focusedStableKey = 0,
        bool isKeyboardFocus = false)
    {
        HoveredComponentId = hoveredComponentId;
        HoveredStableKey = hoveredStableKey;
        PressedComponentId = pressedComponentId;
        PressedStableKey = pressedStableKey;
        FocusedComponentId = focusedComponentId;
        FocusedStableKey = focusedStableKey;
        IsKeyboardFocus = focusedComponentId != 0 && focusedStableKey != 0 && isKeyboardFocus;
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
        FocusedStableKey == other.FocusedStableKey &&
        IsKeyboardFocus == other.IsKeyboardFocus;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is InteractionSnapshot other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(
        HoveredComponentId,
        HoveredStableKey,
        PressedComponentId,
        PressedStableKey,
        FocusedComponentId,
        FocusedStableKey,
        IsKeyboardFocus);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(InteractionSnapshot left, InteractionSnapshot right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(InteractionSnapshot left, InteractionSnapshot right) => !left.Equals(right);
}
