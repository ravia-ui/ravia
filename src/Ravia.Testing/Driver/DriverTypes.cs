using System.Text.Json.Serialization;

namespace Ravia.Testing;

/// <summary>Text matching strategy used by <see cref="IRaviaDriver.FindByTextAsync"/> and <see cref="UiTarget.ByText"/>.</summary>
public enum TextMatchMode
{
    /// <summary>Exact ordinal string match.</summary>
    Exact = 0,

    /// <summary>Ordinal substring containment match.</summary>
    Contains = 1,

    /// <summary>Case-insensitive exact ordinal match.</summary>
    IgnoreCase = 2,

    /// <summary>Case-insensitive substring containment match.</summary>
    ContainsIgnoreCase = 3,
}

/// <summary>Direction in which <see cref="IRaviaDriver.ScrollUntilVisibleAsync"/> advances a scrollable container.</summary>
public enum ScrollSearchDirection
{
    /// <summary>Scroll downward toward later vertical content (increasing vertical scroll offset).</summary>
    Down = 0,

    /// <summary>Scroll upward toward earlier vertical content (decreasing vertical scroll offset).</summary>
    Up = 1,

    /// <summary>Scroll rightward toward later horizontal content (increasing horizontal scroll offset).</summary>
    Right = 2,

    /// <summary>Scroll leftward toward earlier horizontal content (decreasing horizontal scroll offset).</summary>
    Left = 3,
}

/// <summary>Built-in wire-safe theme palette presets supported by <see cref="IRaviaDriver.SetThemeAsync"/>.</summary>
public enum RaviaThemeMode
{
    /// <summary>Built-in <see cref="ThemePalettes.Dark"/> palette.</summary>
    Dark = 0,

    /// <summary>Built-in <see cref="ThemePalettes.Light"/> palette.</summary>
    Light = 1,
}

/// <summary>Discriminant identifying how a <see cref="UiTarget"/> locates its interaction point.</summary>
public enum UiTargetKind
{
    /// <summary>Match by explicit <c>TestId</c> key.</summary>
    Key = 0,

    /// <summary>Match by visible text content.</summary>
    Text = 1,

    /// <summary>Match by explicit <c>AriaLabel</c> or accessible label.</summary>
    AriaLabel = 2,

    /// <summary>Match by semantic <see cref="AccessibilityRole"/> (and optional label).</summary>
    Role = 3,

    /// <summary>Target an already-resolved <see cref="UiElementRef"/> by arena identity and bounds.</summary>
    Element = 4,

    /// <summary>Target an explicit viewport logical coordinate <c>(X, Y)</c>.</summary>
    Point = 5,
}

/// <summary>Logical 2D point in viewport coordinates.</summary>
/// <param name="X">Logical horizontal coordinate in points.</param>
/// <param name="Y">Logical vertical coordinate in points.</param>
public readonly record struct UiPoint(float X, float Y);

/// <summary>Logical 2D axis-aligned rectangle in viewport coordinates.</summary>
/// <param name="X">Left edge in logical points.</param>
/// <param name="Y">Top edge in logical points.</param>
/// <param name="Width">Width in logical points.</param>
/// <param name="Height">Height in logical points.</param>
public readonly record struct UiRect(float X, float Y, float Width, float Height)
{
    /// <summary>Empty zero-sized rectangle.</summary>
    public static UiRect Empty => default;

    /// <summary>Right edge (<c>X + Width</c>).</summary>
    [JsonIgnore]
    public float Right => X + Width;

    /// <summary>Bottom edge (<c>Y + Height</c>).</summary>
    [JsonIgnore]
    public float Bottom => Y + Height;

    /// <summary>Horizontal center (<c>X + Width * 0.5f</c>).</summary>
    [JsonIgnore]
    public float CenterX => X + (Width * 0.5f);

    /// <summary>Vertical center (<c>Y + Height * 0.5f</c>).</summary>
    [JsonIgnore]
    public float CenterY => Y + (Height * 0.5f);

    /// <summary><c>true</c> when width or height is non-positive or non-finite.</summary>
    [JsonIgnore]
    public bool IsEmpty => !float.IsFinite(X) || !float.IsFinite(Y) || !float.IsFinite(Width) || !float.IsFinite(Height) || Width <= 0f || Height <= 0f;

    /// <summary>Returns the intersection of this rectangle with <paramref name="other"/>, or <see cref="Empty"/>.</summary>
    public UiRect Intersect(UiRect other)
    {
        if (IsEmpty || other.IsEmpty)
        {
            return Empty;
        }

        float left = MathF.Max(X, other.X);
        float top = MathF.Max(Y, other.Y);
        float right = MathF.Min(Right, other.Right);
        float bottom = MathF.Min(Bottom, other.Bottom);
        return right > left && bottom > top
            ? new UiRect(left, top, right - left, bottom - top)
            : Empty;
    }

    /// <summary>Returns <c>true</c> when (<paramref name="x"/>, <paramref name="y"/>) lies within this rectangle.</summary>
    public bool Contains(float x, float y) =>
        !IsEmpty && x >= X && x <= Right && y >= Y && y <= Bottom;

    /// <summary>Returns a finite-sanitized copy replacing any non-finite coordinate with <c>0</c>.</summary>
    public UiRect Sanitize() => new(
        float.IsFinite(X) ? X : 0f,
        float.IsFinite(Y) ? Y : 0f,
        float.IsFinite(Width) && Width > 0f ? Width : 0f,
        float.IsFinite(Height) && Height > 0f ? Height : 0f);
}

/// <summary>
/// Non-boxing target selector accepted by <see cref="IRaviaDriver"/> gesture and input methods.
/// Construct via <see cref="ByKey"/>, <see cref="ByText"/>, <see cref="ByAriaLabel"/>, <see cref="ByRole"/>,
/// <see cref="ByIdentity(ComponentId, uint)"/>, <see cref="FromElement"/>, <see cref="At"/>, or implicit conversion
/// from <see cref="UiElementRef"/>.
/// </summary>
public readonly record struct UiTarget(
    UiTargetKind Kind,
    string? Query = null,
    TextMatchMode TextMatchMode = TextMatchMode.Exact,
    AccessibilityRole Role = AccessibilityRole.Group,
    uint NodeIndex = ElementNode.NoneIndex,
    uint ComponentId = 0,
    uint StableKey = 0,
    UiPoint Point = default)
{
    /// <summary>Targets an element by its explicit <c>TestId</c> key.</summary>
    public static UiTarget ByKey(string key)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        return new(UiTargetKind.Key, Query: key);
    }

    /// <summary>Targets an element by visible text content.</summary>
    public static UiTarget ByText(string text, TextMatchMode matchMode = TextMatchMode.Exact)
    {
        ArgumentException.ThrowIfNullOrEmpty(text);
        return new(UiTargetKind.Text, Query: text, TextMatchMode: matchMode);
    }

    /// <summary>Targets an element by explicit <c>AriaLabel</c>.</summary>
    public static UiTarget ByAriaLabel(string label)
    {
        ArgumentException.ThrowIfNullOrEmpty(label);
        return new(UiTargetKind.AriaLabel, Query: label);
    }

    /// <summary>Targets an element by semantic <see cref="AccessibilityRole"/> and optional label.</summary>
    public static UiTarget ByRole(AccessibilityRole role, string? label = null) =>
        new(UiTargetKind.Role, Query: label, Role: role);

    /// <summary>
    /// Targets an element by its owning <paramref name="componentId"/> and non-zero <paramref name="stableKey"/>.
    /// </summary>
    /// <param name="componentId">Owning component identifier with a non-zero <see cref="ComponentId.Value"/>.</param>
    /// <param name="stableKey">Non-zero resolved stable key.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="componentId"/> has value <c>0</c> or <paramref name="stableKey"/> is <c>0</c>.
    /// </exception>
    public static UiTarget ByIdentity(ComponentId componentId, uint stableKey) =>
        ByIdentity(componentId.Value, stableKey);

    /// <summary>
    /// Targets an element by its raw non-zero <paramref name="componentId"/> and <paramref name="stableKey"/>.
    /// </summary>
    /// <param name="componentId">Non-zero owning component identifier value.</param>
    /// <param name="stableKey">Non-zero resolved stable key.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when either <paramref name="componentId"/> or <paramref name="stableKey"/> is <c>0</c>.
    /// </exception>
    public static UiTarget ByIdentity(uint componentId, uint stableKey)
    {
        ArgumentOutOfRangeException.ThrowIfZero(componentId);
        ArgumentOutOfRangeException.ThrowIfZero(stableKey);
        return new(UiTargetKind.Element, ComponentId: componentId, StableKey: stableKey);
    }

    /// <summary>Targets an already-resolved <see cref="UiElementRef"/>.</summary>
    public static UiTarget FromElement(UiElementRef element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return new(
            UiTargetKind.Element,
            Query: element.TestId ?? element.AriaLabel ?? element.Text,
            NodeIndex: element.NodeIndex,
            ComponentId: element.ComponentId,
            StableKey: element.StableKey,
            Point: new UiPoint(element.ClippedBounds.CenterX, element.ClippedBounds.CenterY));
    }

    /// <summary>Targets a fixed logical viewport coordinate (<paramref name="x"/>, <paramref name="y"/>).</summary>
    public static UiTarget At(float x, float y) =>
        new(UiTargetKind.Point, Point: new UiPoint(x, y));

    /// <summary>Implicitly converts a <see cref="UiElementRef"/> into a <see cref="UiTarget"/>.</summary>
    public static implicit operator UiTarget(UiElementRef element) => FromElement(element);

    /// <summary>Formats a concise diagnostic label for assertion messages.</summary>
    public string Describe() => Kind switch
    {
        UiTargetKind.Key => $"TestId=\"{Query}\"",
        UiTargetKind.Text => $"Text({TextMatchMode})=\"{Query}\"",
        UiTargetKind.AriaLabel => $"AriaLabel=\"{Query}\"",
        UiTargetKind.Role => Query is null ? $"Role={Role}" : $"Role={Role}, Label=\"{Query}\"",
        UiTargetKind.Element => NodeIndex == ElementNode.NoneIndex
            ? $"Identity(comp={ComponentId}, key={StableKey})"
            : Query is not null
                ? $"Element(node={NodeIndex}, \"{Query}\")"
                : $"Element(node={NodeIndex}, comp={ComponentId}, key={StableKey})",
        UiTargetKind.Point => $"Point({Point.X:F1}, {Point.Y:F1})",
        _ => Kind.ToString(),
    };
}

/// <summary>
/// Resolved snapshot reference to a single UI element returned by <see cref="IRaviaDriver"/> query methods.
/// </summary>
public sealed record UiElementRef(
    uint NodeIndex,
    uint ComponentId,
    uint StableKey,
    ElementKind Kind,
    string? TestId,
    string? AriaLabel,
    AccessibilityRole Role,
    string? Text,
    UiRect Bounds,
    UiRect ClippedBounds,
    bool IsVisible,
    bool IsInteractive,
    bool IsFocused,
    int OverlayLayer)
{
    /// <summary>
    /// Dispatched event slot identifier (<see cref="ElementNode.NoEventSlot"/>, a generated slot,
    /// or <see cref="ElementNode.SimpleEventSlot"/>).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ushort EventSlotId { get; init; }
}

/// <summary>Configuration controlling <see cref="IRaviaDriver.WaitForSettledAsync"/>.</summary>
public sealed class SettleOptions
{
    /// <summary>Default settle options (max 300 virtual frames / 5 s, throws on timeout).</summary>
    public static SettleOptions Default { get; } = new();

    /// <summary>Maximum number of virtual animation/render frames to advance before stopping (default <c>300</c>).</summary>
    public int MaxFrames { get; init; } = 300;

    /// <summary>Virtual time increment in seconds per animation step (default <c>1 / 60f</c>).</summary>
    public float FrameStepSeconds { get; init; } = 1f / 60f;

    /// <summary>Consecutive clean/idle checks required before declaring the frame settled (default <c>2</c>).</summary>
    public int StableIdleFrames { get; init; } = 2;

    /// <summary>Wall-clock timeout for awaiting background async image decodes or remote RPCs (default <c>5 s</c>).</summary>
    public TimeSpan WallClockTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>When <c>true</c> (default), throws <see cref="RaviaAssertionException"/> if animations/updates do not settle within <see cref="MaxFrames"/>.</summary>
    public bool ThrowOnTimeout { get; init; } = true;
}

/// <summary>Outcome returned by <see cref="IRaviaDriver.WaitForSettledAsync"/>.</summary>
/// <param name="Settled"><c>true</c> when the scene reached an idle, non-animating state.</param>
/// <param name="FramesAdvanced">Number of render/animation steps executed while settling.</param>
/// <param name="ElapsedVirtualSeconds">Total virtual time advanced in seconds.</param>
public readonly record struct SettleResult(
    bool Settled,
    int FramesAdvanced,
    float ElapsedVirtualSeconds);

/// <summary>Engine telemetry snapshot returned by <see cref="IRaviaDriver.GetFrameMetricsAsync"/>.</summary>
public readonly record struct FrameMetricsSnapshot(
    int FullRenderCount,
    int CachedRedrawCount,
    int TotalPresentedFrames,
    ulong LayoutSolveCount,
    uint DrawCalls,
    uint InstanceCount,
    uint GlyphCount,
    uint AtlasUsedBytes,
    int NodeCount,
    bool IsDirty,
    bool HasActiveAnimations,
    long LastFrameAllocatedBytes);

/// <summary>Captured runtime error record returned by <see cref="IRaviaDriver.GetRuntimeErrorsAsync"/>.</summary>
public sealed record RuntimeErrorRecord(
    DateTimeOffset TimestampUtc,
    string Source,
    string ExceptionType,
    string Message,
    string? StackTrace);

/// <summary>
/// Complete projected node in a <see cref="UiTreeSnapshot"/> combining Flexbox geometry,
/// post-layout <see cref="VisualEffect"/> transforms, clip bounds, resolved colors, and accessibility metadata.
/// </summary>
public sealed class UiTreeNode
{
    /// <summary>Arena node index in the active <see cref="FrameArena"/>.</summary>
    public uint NodeIndex { get; init; }

    /// <summary>Parent arena node index, or <c>null</c> for roots/overlay portals.</summary>
    public uint? ParentNodeIndex { get; init; }

    /// <summary>Element kind (<c>Container</c>, <c>Text</c>, <c>Image</c>, <c>Icon</c>, etc.).</summary>
    public ElementKind Kind { get; init; }

    /// <summary>Owning component identifier.</summary>
    public uint ComponentId { get; init; }

    /// <summary>Stable reconciliation key.</summary>
    public uint StableKey { get; init; }

    /// <summary>
    /// Dispatched event slot identifier (<see cref="ElementNode.NoEventSlot"/>, a generated slot,
    /// or <see cref="ElementNode.SimpleEventSlot"/>).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ushort EventSlotId { get; init; }

    /// <summary>Explicit <c>TestId</c> lookup key, if set.</summary>
    public string? TestId { get; init; }

    /// <summary>Explicit <c>AriaLabel</c> or accessible alt text, if set.</summary>
    public string? AriaLabel { get; init; }

    /// <summary>Resolved semantic <see cref="AccessibilityRole"/>.</summary>
    public AccessibilityRole Role { get; init; }

    /// <summary>Visible text content (masked with <c>'\u2022'</c> for password inputs), if applicable.</summary>
    public string? Text { get; init; }

    /// <summary>Placeholder text for <c>&lt;TextInput&gt;</c>/<c>&lt;TextArea&gt;</c>, if set.</summary>
    public string? Placeholder { get; init; }

    /// <summary>Explicit accessibility value text, if set.</summary>
    public string? Value { get; init; }

    /// <summary>Raw pre-transform global logical layout bounds.</summary>
    public UiRect Bounds { get; init; }

    /// <summary>Global logical bounds after hierarchical <see cref="VisualEffect"/> transforms.</summary>
    public UiRect TransformedBounds { get; init; }

    /// <summary>Visible logical bounds intersected with ancestor clip rectangles and viewport.</summary>
    public UiRect ClippedBounds { get; init; }

    /// <summary>Measured logical content width reported by <c>taffy</c>.</summary>
    public float ContentWidth { get; init; }

    /// <summary>Measured logical content height reported by <c>taffy</c>.</summary>
    public float ContentHeight { get; init; }

    /// <summary><c>true</c> when not culled by <c>DisplayNone</c>, near-zero opacity, zero scale, or empty clip.</summary>
    public bool IsVisible { get; init; }

    /// <summary><c>true</c> when occluded behind an active modal <c>OverlayFocusTrap</c>.</summary>
    public bool IsOccludedByModal { get; init; }

    /// <summary><c>true</c> when the node carries interactive input flags (<c>Clickable</c>, <c>Focusable</c>, or <c>KeyInput</c>).</summary>
    public bool IsInteractive { get; init; }

    /// <summary>Raw <see cref="InteractionFlags"/> bitmask.</summary>
    public InteractionFlags InteractionFlags { get; init; }

    /// <summary><c>true</c> when this node currently owns keyboard focus.</summary>
    public bool IsFocused { get; init; }

    /// <summary><c>true</c> when this node is currently hovered.</summary>
    public bool IsHovered { get; init; }

    /// <summary><c>true</c> when this node is currently pressed.</summary>
    public bool IsPressed { get; init; }

    /// <summary><c>true</c> when this node is a <c>&lt;TextInput&gt;</c> or <c>&lt;TextArea&gt;</c> host.</summary>
    public bool IsTextInput { get; init; }

    /// <summary><c>true</c> when this node is inside an internal <c>&lt;TextInput&gt;</c>/<c>&lt;TextArea&gt;</c> subtree.</summary>
    public bool IsInsideTextInput { get; init; }

    /// <summary><c>true</c> when this node is a password text input.</summary>
    public bool IsPassword { get; init; }

    /// <summary><c>true</c> when this node is a read-only text input.</summary>
    public bool IsReadOnly { get; init; }

    /// <summary><c>true</c> when this node renders placeholder text inside a text input.</summary>
    public bool IsPlaceholderText { get; init; }

    /// <summary><c>true</c> when this node has an active post-layout <see cref="VisualEffect"/> translate/scale/rotation.</summary>
    public bool HasActiveTransform { get; init; }

    /// <summary><c>true</c> when this node is an <see cref="StyleFlags.OverlayPortal"/> root.</summary>
    public bool IsOverlay { get; init; }

    /// <summary>Overlay stacking layer (<c>0</c> = main scene, <c>1..N</c> = overlay portals in paint order).</summary>
    public int OverlayLayer { get; init; }

    /// <summary>Accumulated hierarchical opacity in <c>[0, 1]</c>.</summary>
    public float EffectiveOpacity { get; init; }

    /// <summary>Font size in logical points for text nodes.</summary>
    public float FontSize { get; init; }

    /// <summary>Font weight (e.g., <c>400</c>, <c>700</c>) for text nodes.</summary>
    public ushort FontWeight { get; init; }

    /// <summary>Overflow clipping mode on this node.</summary>
    public OverflowMode Overflow { get; init; }

    /// <summary>Raw <see cref="StyleFlags"/> bitmask.</summary>
    public StyleFlags StyleFlags { get; init; }

    /// <summary>Resolved text foreground color in <c>#RRGGBBAA</c> format, if applicable.</summary>
    public string? TextColorHex { get; init; }

    /// <summary>Resolved own background fill color in <c>#RRGGBBAA</c> format, if non-transparent.</summary>
    public string? BackgroundColorHex { get; init; }

    /// <summary>Alpha-composited effective background color behind this node in <c>#RRGGBBAA</c> format.</summary>
    public string? EffectiveBackgroundHex { get; init; }

    /// <summary>Current horizontal scroll offset in logical points (for scrollable containers).</summary>
    public float ScrollOffsetX { get; init; }

    /// <summary>Current vertical scroll offset in logical points (for scrollable containers).</summary>
    public float ScrollOffsetY { get; init; }

    /// <summary>Direct child nodes in visual tree order.</summary>
    public IReadOnlyList<UiTreeNode> Children { get; init; } = Array.Empty<UiTreeNode>();

    /// <summary>Creates a lightweight <see cref="UiElementRef"/> pointing to this node.</summary>
    public UiElementRef ToElementRef() => new(
        NodeIndex,
        ComponentId,
        StableKey,
        Kind,
        TestId,
        AriaLabel,
        Role,
        Text,
        Bounds,
        ClippedBounds,
        IsVisible && !IsOccludedByModal,
        IsInteractive,
        IsFocused,
        OverlayLayer)
    {
        EventSlotId = EventSlotId,
    };
}

/// <summary>
/// Deterministic snapshot of the complete projected UI visual tree, viewport state, and frame telemetry,
/// serializable via NativeAOT source-generated JSON (<see cref="LayoutGeometryJson"/>).
/// </summary>
public sealed class UiTreeSnapshot
{
    /// <summary>Logical viewport width in points.</summary>
    public float LogicalWidth { get; init; }

    /// <summary>Logical viewport height in points.</summary>
    public float LogicalHeight { get; init; }

    /// <summary>Physical backing width in pixels.</summary>
    public uint PhysicalWidth { get; init; }

    /// <summary>Physical backing height in pixels.</summary>
    public uint PhysicalHeight { get; init; }

    /// <summary>Window DPI scale factor.</summary>
    public float DpiScale { get; init; }

    /// <summary>Active input modality (<see cref="InputModality.Pointer"/> or <see cref="InputModality.Touch"/>).</summary>
    public InputModality InputModality { get; init; }

    /// <summary>Resolved window <c>AppBackground</c> color in <c>#RRGGBBAA</c> format.</summary>
    public string AppBackgroundHex { get; init; } = "#000000FF";

    /// <summary>Total number of projected nodes in this snapshot.</summary>
    public int TotalNodeCount { get; init; }

    /// <summary>Frame telemetry captured alongside this tree snapshot.</summary>
    public FrameMetricsSnapshot Metrics { get; init; }

    /// <summary>Root scene tree nodes (index 0 = base scene root; subsequent entries = active overlay portals in paint order).</summary>
    public IReadOnlyList<UiTreeNode> Roots { get; init; } = Array.Empty<UiTreeNode>();
}
