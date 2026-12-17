namespace Ravia;

/// <summary>Semantic accessibility role projected on demand for platform assistive technologies.</summary>
public enum AccessibilityRole : byte
{
    /// <summary>Root window container.</summary>
    Window = 0,

    /// <summary>Labeled grouping container.</summary>
    Group = 1,

    /// <summary>Interactive button supporting press activation.</summary>
    Button = 2,

    /// <summary>Single-line editable text input field.</summary>
    TextInput = 3,

    /// <summary>Password-masked text input field (<c>AXSecureTextField</c>; never exposes plaintext).</summary>
    SecureTextInput = 4,

    /// <summary>Read-only static text label.</summary>
    StaticText = 5,

    /// <summary>Raster image element with optional <c>Alt</c> description.</summary>
    Image = 6,

    /// <summary>Scrollable viewport container.</summary>
    ScrollArea = 7,

    /// <summary>Floating popover overlay.</summary>
    Popover = 8,

    /// <summary>Floating tooltip overlay.</summary>
    Tooltip = 9,

    /// <summary>Interactive checkbox supporting checked, unchecked, and mixed states.</summary>
    CheckBox = 10,

    /// <summary>Interactive binary toggle switch.</summary>
    Switch = 11,

    /// <summary>Interactive numeric range slider.</summary>
    Slider = 12,

    /// <summary>Determinate or indeterminate progress indicator.</summary>
    ProgressBar = 13,

    /// <summary>Combo box / picker trigger exposing a selectable value.</summary>
    ComboBox = 14,

    /// <summary>Container grouping tab or segmented-control items.</summary>
    TabList = 15,

    /// <summary>Selectable tab or segment item inside a <see cref="TabList"/>.</summary>
    Tab = 16,

    /// <summary>Numeric spin-button / stepper field.</summary>
    SpinButton = 17,

    /// <summary>Live status, loading indicator, or validation feedback message.</summary>
    Status = 18,

    /// <summary>Section heading with optional <see cref="AccessibilityNode.HeadingLevel"/> (1–6).</summary>
    Heading = 19,

    /// <summary>Navigational hyperlink.</summary>
    Link = 20,

    /// <summary>Structured data table container.</summary>
    Table = 21,

    /// <summary>Row inside a <see cref="Table"/>.</summary>
    TableRow = 22,

    /// <summary>Cell inside a <see cref="TableRow"/> carrying row/column indices.</summary>
    TableCell = 23,

    /// <summary>Modal or non-modal dialog container.</summary>
    Dialog = 24,
}

/// <summary>Bitmask of semantic accessibility v2 states attached to an <see cref="AccessibilityNode"/>.</summary>
[Flags]
public enum AccessibilityStates : ushort
{
    /// <summary>No additional semantic state flags.</summary>
    None = 0,

    /// <summary>Control is disabled (strips interactive actions and blocks press/focus).</summary>
    Disabled = 1 << 0,

    /// <summary>Disclosure, accordion, or combo box is expanded.</summary>
    Expanded = 1 << 1,

    /// <summary>Disclosure, accordion, or combo box is collapsed.</summary>
    Collapsed = 1 << 2,

    /// <summary>Tab, list item, or grid cell is selected.</summary>
    Selected = 1 << 3,

    /// <summary>Checkbox, switch, or radio control is checked.</summary>
    Checked = 1 << 4,

    /// <summary>Checkbox is in an indeterminate / mixed state.</summary>
    Mixed = 1 << 5,

    /// <summary>Form input requires a value before submission.</summary>
    Required = 1 << 6,

    /// <summary>Form input currently has a validation error.</summary>
    Invalid = 1 << 7,

    /// <summary>Dialog or sheet blocks interaction with background content.</summary>
    Modal = 1 << 8,

    /// <summary>Container or control is busy loading or updating.</summary>
    Busy = 1 << 9,

    /// <summary>Live region announcing updates politely.</summary>
    LivePolite = 1 << 10,

    /// <summary>Live region announcing updates assertively.</summary>
    LiveAssertive = 1 << 11,
}

/// <summary>Table row/column metadata for <see cref="AccessibilityRole.Table"/> and <see cref="AccessibilityRole.TableCell"/> nodes.</summary>
/// <param name="RowIndex">Zero-based row index (for cells/rows) or <c>0</c> for tables.</param>
/// <param name="ColumnIndex">Zero-based column index (for cells) or <c>0</c> for tables.</param>
/// <param name="RowCount">Total row count (for tables).</param>
/// <param name="ColumnCount">Total column count (for tables).</param>
/// <param name="RowSpan">Number of rows spanned by this cell (defaults to <c>1</c>).</param>
/// <param name="ColumnSpan">Number of columns spanned by this cell (defaults to <c>1</c>).</param>
/// <param name="IsHeader"><c>true</c> when this cell is a column or row header.</param>
public readonly record struct AccessibilityTableCellInfo(
    int RowIndex = 0,
    int ColumnIndex = 0,
    int RowCount = 0,
    int ColumnCount = 0,
    int RowSpan = 1,
    int ColumnSpan = 1,
    bool IsHeader = false)
{
    /// <inheritdoc />
    public bool Equals(AccessibilityTableCellInfo other) =>
        RowIndex == other.RowIndex &&
        ColumnIndex == other.ColumnIndex &&
        RowCount == other.RowCount &&
        ColumnCount == other.ColumnCount &&
        RowSpan == other.RowSpan &&
        ColumnSpan == other.ColumnSpan &&
        IsHeader == other.IsHeader;

    /// <inheritdoc />
    public override int GetHashCode()
    {
        unchecked
        {
            int h = RowIndex;
            h = (h * 397) ^ ColumnIndex;
            h = (h * 397) ^ RowCount;
            h = (h * 397) ^ ColumnCount;
            h = (h * 397) ^ RowSpan;
            h = (h * 397) ^ ColumnSpan;
            h = (h * 397) ^ (IsHeader ? 1 : 0);
            return h;
        }
    }
}

/// <summary>Actions supported by an <see cref="AccessibilityNode"/>.</summary>
[Flags]
public enum AccessibilityActions : byte
{
    /// <summary>No interactive accessibility actions.</summary>
    None = 0,

    /// <summary>Supports press / click invocation (<c>accessibilityPerformPress</c>).</summary>
    Press = 1 << 0,

    /// <summary>Supports programmatic keyboard focus (<c>setAccessibilityFocused:</c>).</summary>
    Focus = 1 << 1,

    /// <summary>Supports setting text value (<c>setAccessibilityValue:</c>).</summary>
    SetValue = 1 << 2,

    /// <summary>Supports stepping a range value upward (<c>accessibilityIncrement</c> / <c>ACTION_SCROLL_FORWARD</c>).</summary>
    Increment = 1 << 3,

    /// <summary>Supports stepping a range value downward (<c>accessibilityDecrement</c> / <c>ACTION_SCROLL_BACKWARD</c>).</summary>
    Decrement = 1 << 4,
}

/// <summary>Notification kind raised to active assistive technologies when accessibility state changes.</summary>
public enum AccessibilityNotificationKind : byte
{
    /// <summary>Semantic tree structure or bounds changed.</summary>
    LayoutChanged = 0,

    /// <summary>Keyboard / accessibility focus moved to another element.</summary>
    FocusChanged = 1,

    /// <summary>Focused or interactive control value or selection changed.</summary>
    ValueChanged = 2,
}

/// <summary>
/// Immutable node inside an on-demand <see cref="AccessibilityTree"/> snapshot projected from a laid-out <see cref="FrameArena"/>.
/// </summary>
public readonly struct AccessibilityNode
{
    /// <summary>Sentinel index denoting no parent, child, or sibling.</summary>
    public const int NoneIndex = -1;

    /// <summary>Collision-free deterministic identifier keeping OS proxy identity stable across frames.</summary>
    public readonly ulong StableId;

    /// <summary>Zero-based index of this node inside <see cref="AccessibilityTree.Nodes"/>.</summary>
    public readonly int Index;

    /// <summary>Parent node index, or <see cref="NoneIndex"/> for the root window node.</summary>
    public readonly int ParentIndex;

    /// <summary>Backing <see cref="FrameArena"/> node index, or <see cref="ElementNode.NoneIndex"/> for the synthetic window root.</summary>
    public readonly uint ArenaNodeIndex;

    /// <summary>Owning component identifier (<c>0</c> for anonymous nodes).</summary>
    public readonly uint ComponentId;

    /// <summary>Component-local stable reconciliation key (<c>0</c> for anonymous nodes).</summary>
    public readonly uint StableKey;

    /// <summary>Bound component-local event slot identifier.</summary>
    public readonly ushort EventSlotId;

    /// <summary>Semantic accessibility role.</summary>
    public readonly AccessibilityRole Role;

    /// <summary>Supported accessibility actions.</summary>
    public readonly AccessibilityActions Actions;

    /// <summary>Visible logical viewport bounds (clipped to enclosing <c>&lt;ScrollView&gt;</c>/clipping ancestors).</summary>
    public readonly LayoutBox Bounds;

    /// <summary>True when this node currently holds keyboard focus.</summary>
    public readonly bool IsFocused;

    /// <summary>True when a text input is read-only.</summary>
    public readonly bool IsReadOnly;

    /// <summary>True when a text input masks its content as a password.</summary>
    public readonly bool IsPassword;

    /// <summary>True when this node belongs to a Pass-2 <see cref="StyleFlags.OverlayPortal"/> subtree.</summary>
    public readonly bool IsOverlay;

    /// <summary>Primary accessible name / label (explicit <c>AriaLabel</c>, <c>Alt</c>, button text, or static text).</summary>
    public readonly string Label;

    /// <summary>Current control value (e.g., <c>&lt;TextInput&gt;</c> text, redacted for passwords).</summary>
    public readonly string? Value;

    /// <summary>Placeholder hint for empty <c>&lt;TextInput&gt;</c> controls.</summary>
    public readonly string? Placeholder;

    /// <summary>UTF-16 selection start offset for <c>&lt;TextInput&gt;</c> controls.</summary>
    public readonly int SelectedLocationUtf16;

    /// <summary>UTF-16 selection length for <c>&lt;TextInput&gt;</c> controls.</summary>
    public readonly int SelectedLengthUtf16;

    /// <summary>Indices of direct semantic children in visual order.</summary>
    public readonly int[] ChildIndices;

    /// <summary>Semantic accessibility v2 state flags (Disabled, Expanded, Selected, Modal, etc.).</summary>
    public readonly AccessibilityStates States;

    /// <summary>Heading level (<c>1..6</c>) when <see cref="Role"/> is <see cref="AccessibilityRole.Heading"/>, else <c>0</c>.</summary>
    public readonly byte HeadingLevel;

    /// <summary>Optional table/cell coordinate and dimension metadata for <see cref="AccessibilityRole.Table"/> / <see cref="AccessibilityRole.TableCell"/>.</summary>
    public readonly AccessibilityTableCellInfo TableCellInfo;

    /// <summary>Creates an <see cref="AccessibilityNode"/> (v1 backward-compatible overload).</summary>
    public AccessibilityNode(
        ulong stableId,
        int index,
        int parentIndex,
        uint arenaNodeIndex,
        uint componentId,
        uint stableKey,
        ushort eventSlotId,
        AccessibilityRole role,
        AccessibilityActions actions,
        LayoutBox bounds,
        bool isFocused,
        bool isReadOnly,
        bool isPassword,
        bool isOverlay,
        string label,
        string? value,
        string? placeholder,
        int selectedLocationUtf16,
        int selectedLengthUtf16,
        int[] childIndices)
        : this(
            stableId,
            index,
            parentIndex,
            arenaNodeIndex,
            componentId,
            stableKey,
            eventSlotId,
            role,
            actions,
            bounds,
            isFocused,
            isReadOnly,
            isPassword,
            isOverlay,
            label,
            value,
            placeholder,
            selectedLocationUtf16,
            selectedLengthUtf16,
            childIndices,
            states: AccessibilityStates.None,
            headingLevel: 0,
            tableCellInfo: default)
    {
    }

    /// <summary>Creates an <see cref="AccessibilityNode"/> with full Accessibility v2 states, heading level, and table metadata.</summary>
    public AccessibilityNode(
        ulong stableId,
        int index,
        int parentIndex,
        uint arenaNodeIndex,
        uint componentId,
        uint stableKey,
        ushort eventSlotId,
        AccessibilityRole role,
        AccessibilityActions actions,
        LayoutBox bounds,
        bool isFocused,
        bool isReadOnly,
        bool isPassword,
        bool isOverlay,
        string label,
        string? value,
        string? placeholder,
        int selectedLocationUtf16,
        int selectedLengthUtf16,
        int[] childIndices,
        AccessibilityStates states,
        byte headingLevel,
        AccessibilityTableCellInfo tableCellInfo)
    {
        StableId = stableId;
        Index = index;
        ParentIndex = parentIndex;
        ArenaNodeIndex = arenaNodeIndex;
        ComponentId = componentId;
        StableKey = stableKey;
        EventSlotId = eventSlotId;
        Role = role;
        Actions = actions;
        Bounds = bounds;
        IsFocused = isFocused;
        IsReadOnly = isReadOnly;
        IsPassword = isPassword;
        IsOverlay = isOverlay;
        Label = label;
        Value = value;
        Placeholder = placeholder;
        SelectedLocationUtf16 = selectedLocationUtf16;
        SelectedLengthUtf16 = selectedLengthUtf16;
        ChildIndices = childIndices;
        States = states;
        HeadingLevel = headingLevel;
        TableCellInfo = tableCellInfo;
    }
}

/// <summary>
/// On-demand semantic accessibility tree snapshot projected from a laid-out <see cref="FrameArena"/>.
/// Never allocated during normal rendering when assistive technology is inactive.
/// </summary>
public sealed class AccessibilityTree
{
    private readonly AccessibilityNode[] _nodes;
    private readonly Dictionary<ulong, int> _byStableId;

    /// <summary>Creates an <see cref="AccessibilityTree"/>.</summary>
    public AccessibilityTree(
        uint generation,
        AccessibilityNode[] nodes,
        int focusedNodeIndex,
        Dictionary<ulong, int> byStableId)
    {
        Generation = generation;
        _nodes = nodes;
        FocusedNodeIndex = focusedNodeIndex;
        _byStableId = byStableId;
    }

    /// <summary>Shared empty accessibility tree containing only an empty root window node.</summary>
    public static AccessibilityTree Empty { get; } = CreateEmpty();

    /// <summary>Monotonic tree version matching the host/arena state at build time.</summary>
    public uint Generation { get; }

    /// <summary>All semantic nodes in flat array order (index <c>0</c> is always <see cref="AccessibilityRole.Window"/>).</summary>
    public ReadOnlySpan<AccessibilityNode> Nodes => _nodes;

    /// <summary>Total number of semantic nodes including the root window node.</summary>
    public int Count => _nodes.Length;

    /// <summary>Index of the currently focused semantic node, or <see cref="AccessibilityNode.NoneIndex"/>.</summary>
    public int FocusedNodeIndex { get; }

    /// <summary>Looks up a semantic node index by its <see cref="AccessibilityNode.StableId"/>.</summary>
    public bool TryFindByStableId(ulong stableId, out int nodeIndex) =>
        _byStableId.TryGetValue(stableId, out nodeIndex);

    /// <summary>
    /// Hit-tests a logical viewport point (<paramref name="logicalX"/>, <paramref name="logicalY"/>),
    /// preferring Pass-2 overlay nodes in reverse paint order before Pass-1 nodes.
    /// Returns the deepest matching semantic node index, or <c>0</c> (root window) if inside root.
    /// </summary>
    public int HitTest(float logicalX, float logicalY)
    {
        if (_nodes.Length == 0 || !float.IsFinite(logicalX) || !float.IsFinite(logicalY))
        {
            return AccessibilityNode.NoneIndex;
        }

        // Reverse-order pass over overlay subtrees first (topmost rendered overlay wins).
        for (int i = _nodes.Length - 1; i >= 1; i--)
        {
            ref readonly AccessibilityNode n = ref _nodes[i];
            if (n.IsOverlay && ContainsPoint(in n.Bounds, logicalX, logicalY))
            {
                return i;
            }
        }

        // Reverse-order pass over non-overlay nodes (deepest child / topmost sibling wins).
        for (int i = _nodes.Length - 1; i >= 1; i--)
        {
            ref readonly AccessibilityNode n = ref _nodes[i];
            if (!n.IsOverlay && ContainsPoint(in n.Bounds, logicalX, logicalY))
            {
                return i;
            }
        }

        return ContainsPoint(in _nodes[0].Bounds, logicalX, logicalY) ? 0 : AccessibilityNode.NoneIndex;
    }

    private static bool ContainsPoint(in LayoutBox b, float x, float y) =>
        b.Width > 0f && b.Height > 0f &&
        x >= b.X && x <= b.X + b.Width &&
        y >= b.Y && y <= b.Y + b.Height;

    private static AccessibilityTree CreateEmpty()
    {
        var root = new AccessibilityNode(
            stableId: 1UL,
            index: 0,
            parentIndex: AccessibilityNode.NoneIndex,
            arenaNodeIndex: ElementNode.NoneIndex,
            componentId: 0,
            stableKey: 0,
            eventSlotId: ElementNode.NoEventSlot,
            role: AccessibilityRole.Window,
            actions: AccessibilityActions.None,
            bounds: default,
            isFocused: false,
            isReadOnly: false,
            isPassword: false,
            isOverlay: false,
            label: string.Empty,
            value: null,
            placeholder: null,
            selectedLocationUtf16: 0,
            selectedLengthUtf16: 0,
            childIndices: Array.Empty<int>());
        return new AccessibilityTree(
            generation: 0,
            nodes: [root],
            focusedNodeIndex: AccessibilityNode.NoneIndex,
            byStableId: new Dictionary<ulong, int> { [1UL] = 0 });
    }
}
