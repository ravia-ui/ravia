namespace Ravia.Web;

/// <summary>
/// Implemented by <c>.ravia</c> components compiled with <c>RaviaEmitWeb=true</c> (auto-enabled when
/// <c>Ravia.Web</c> is referenced) to emit semantic HTML/Tailwind trees directly into <see cref="WebTreeBuilder"/>
/// with zero GC allocations and zero <c>IJSRuntime</c>.
/// </summary>
public interface IRaviaWebRenderable
{
    /// <summary>Emits this component's semantic web tree into <paramref name="b"/>.</summary>
    void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId);
}

/// <summary>Static thunk delegate rendering an untyped web <see cref="RenderFragment"/> with 0 B GC.</summary>
public delegate void WebRenderFragmentDelegate(
    object owner,
    scoped ref WebTreeBuilder b,
    ComponentId ownerId,
    uint scopeKey);

/// <summary>Static thunk delegate rendering a typed web <see cref="RenderFragment{TContext}"/> with 0 B GC.</summary>
public delegate void WebRenderFragmentDelegate<TContext>(
    object owner,
    scoped ref WebTreeBuilder b,
    ComponentId ownerId,
    uint scopeKey,
    in TContext context);

/// <summary>Reflection-free typed web adapter delegate registered via <see cref="RaviaWebHost.RegisterAdapter{TComponent}"/>.</summary>
public delegate void WebComponentAdapter<in TComponent>(
    TComponent component,
    scoped ref WebTreeBuilder b,
    ComponentId selfId)
    where TComponent : RaviaComponent;

/// <summary>Semantic HTML tag discriminant stored inside <see cref="WebNode"/>.</summary>
public enum WebNodeKind : byte
{
    /// <summary>Root host container (<c>&lt;div class="ravia-root"&gt;</c>).</summary>
    Root = 0,

    /// <summary>Horizontal flex container (<c>&lt;div class="flex flex-row ..."&gt;</c>).</summary>
    Row = 1,

    /// <summary>Vertical flex container (<c>&lt;div class="flex flex-col ..."&gt;</c>).</summary>
    Col = 2,

    /// <summary>Generic box container (<c>&lt;div&gt;</c>).</summary>
    Box = 3,

    /// <summary>Inline text node (<c>&lt;span&gt;</c>).</summary>
    Text = 4,

    /// <summary>Semantic button (<c>&lt;button type="button"&gt;</c>).</summary>
    Button = 5,

    /// <summary>Single-line text input (<c>&lt;input&gt;</c>).</summary>
    TextInput = 6,

    /// <summary>Multi-line text input (<c>&lt;textarea&gt;</c>).</summary>
    TextArea = 7,

    /// <summary>Scrollable container (<c>&lt;div class="overflow-auto ..."&gt;</c>).</summary>
    ScrollView = 8,

    /// <summary>Anchored popover container (<c>&lt;div popover="manual" ...&gt;</c>).</summary>
    Popover = 9,

    /// <summary>Pure-CSS anchored tooltip (<c>&lt;div role="tooltip" ...&gt;</c>).</summary>
    Tooltip = 10,

    /// <summary>Raster/SVG image (<c>&lt;img&gt;</c>).</summary>
    Image = 11,

    /// <summary>Vector icon (<c>&lt;span data-ravia-icon="..."&gt;</c>).</summary>
    Icon = 12,

    /// <summary>HTML5 native video element (<c>&lt;video&gt;</c>).</summary>
    Video = 13,

    /// <summary>Declarative MapLibre GL JS container (<c>&lt;div data-ravia-map="..."&gt;</c>).</summary>
    MapView = 14,

    /// <summary>2D/WebGPU canvas surface (<c>&lt;canvas&gt;</c>).</summary>
    Canvas = 15,

    /// <summary>Rich text paragraph container (<c>&lt;p&gt;</c>).</summary>
    RichText = 16,

    /// <summary>GPU viewport placeholder (<c>&lt;canvas data-ravia-viewport="..."&gt;</c>).</summary>
    GpuViewport = 17,

    /// <summary>Native host escape-hatch container (<c>&lt;div data-ravia-native-host="..."&gt;</c>).</summary>
    NativeHost = 18,

    /// <summary>Semantic hyperlink anchor (<c>&lt;a href="..."&gt;</c>).</summary>
    Anchor = 19,

    /// <summary>Native Top-Layer modal or non-modal dialog (<c>&lt;dialog&gt;</c>).</summary>
    Dialog = 20,

    /// <summary>Native Top-Layer bottom sheet dialog (<c>&lt;dialog class="ravia-bottom-sheet ..."&gt;</c>).</summary>
    BottomSheet = 21,

    /// <summary>Explicit inline line break (<c>&lt;br /&gt;</c>) inside <c>&lt;RichText&gt;</c>.</summary>
    LineBreak = 22,
}

/// <summary>UTF-8 byte slice offset and length inside a <see cref="WebNodeTree"/> slab.</summary>
public readonly struct WebUtf8Slice : IEquatable<WebUtf8Slice>
{
    /// <summary>Empty slice sentinel.</summary>
    public static readonly WebUtf8Slice Empty;

    /// <summary>Zero-based byte offset in the owning UTF-8 slab.</summary>
    public readonly int Offset;

    /// <summary>Byte length.</summary>
    public readonly int Length;

    /// <summary>Creates a <see cref="WebUtf8Slice"/>.</summary>
    public WebUtf8Slice(int offset, int length)
    {
        Offset = offset;
        Length = length;
    }

    /// <summary>True when <see cref="Length"/> is greater than zero.</summary>
    public bool HasValue => Length > 0;

    /// <inheritdoc />
    public bool Equals(WebUtf8Slice other) => Offset == other.Offset && Length == other.Length;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is WebUtf8Slice other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Offset, Length);
}

/// <summary>Bitflags for <see cref="WebNode"/> attributes.</summary>
[Flags]
public enum WebNodeFlags : ushort
{
    /// <summary>No flags set.</summary>
    None = 0,

    /// <summary>Password input (<c>type="password"</c>).</summary>
    IsPassword = 1 << 0,

    /// <summary>Read-only input.</summary>
    IsReadOnly = 1 << 1,

    /// <summary>Show native HTML5 video controls.</summary>
    VideoControls = 1 << 2,

    /// <summary>HTML5 video autoplay attribute.</summary>
    VideoAutoPlay = 1 << 3,

    /// <summary>HTML5 video muted attribute.</summary>
    VideoMuted = 1 << 4,

    /// <summary>HTML5 video loop attribute.</summary>
    VideoLoop = 1 << 5,

    /// <summary>Node is an anchor host referenced by an overlay (<c>anchor-name: --ravia-a-&lt;key&gt;</c>).</summary>
    HasAnchorName = 1 << 6,

    /// <summary>Overlay node is currently open.</summary>
    OverlayOpen = 1 << 7,

    /// <summary>Overlay node is a pure-CSS hover/focus tooltip.</summary>
    OverlayTooltip = 1 << 8,

    /// <summary>Anchor replaces active history entry (<c>data-ravia-replace="1"</c>).</summary>
    AnchorReplace = 1 << 9,

    /// <summary>Anchor represents the active page (<c>aria-current="page"</c>).</summary>
    AnchorActive = 1 << 10,

    /// <summary>Anchor is disabled (<c>aria-disabled="true"</c> and <c>tabindex="-1"</c>).</summary>
    AnchorDisabled = 1 << 11,

    /// <summary>Anchor participates in same-origin SPA History interception (<c>data-ravia-link="1"</c>).</summary>
    AnchorSpaLink = 1 << 12,

    /// <summary>Overlay dismisses on outside click / light-dismiss (<c>popover="auto"</c> or backdrop click).</summary>
    OverlayDismissOnOutsideClick = 1 << 13,

    /// <summary>Overlay renders as a modal Top-Layer dialog (<c>&lt;dialog&gt;.showModal()</c>, <c>aria-modal="true"</c>).</summary>
    OverlayModal = 1 << 14,

    /// <summary>Overlay or focus-scope traps keyboard <c>Tab</c> traversal inside its subtree.</summary>
    OverlayTrapFocus = 1 << 15,
}

/// <summary>
/// Explicit browser event-listener opt-in bitmask encoded onto <c>data-ravia-ev</c> so idle pages
/// maintain 0.0% idle CPU and 120 Hz passive compositor scrolling until a handler is mounted.
/// </summary>
[Flags]
public enum WebEventMask : ushort
{
    /// <summary>No explicit event listeners requested.</summary>
    None = 0,

    /// <summary>Click activation listener.</summary>
    Click = 1 << 0,

    /// <summary>Pointer press listener (<c>pointerdown</c>).</summary>
    PointerDown = 1 << 1,

    /// <summary>Pointer move listener (<c>pointermove</c>, ref-counted on root).</summary>
    PointerMove = 1 << 2,

    /// <summary>Pointer release listener (<c>pointerup</c>).</summary>
    PointerUp = 1 << 3,

    /// <summary>Pointer cancellation listener (<c>pointercancel</c>).</summary>
    PointerCancel = 1 << 4,

    /// <summary>Focus-in listener (<c>focusin</c>).</summary>
    Focus = 1 << 5,

    /// <summary>Focus-out / blur listener (<c>focusout</c>).</summary>
    Blur = 1 << 6,

    /// <summary>Key-down listener (<c>keydown</c>).</summary>
    KeyDown = 1 << 7,

    /// <summary>Key-up listener (<c>keyup</c>).</summary>
    KeyUp = 1 << 8,

    /// <summary>Wheel listener (<c>wheel</c>, ref-counted non-passive on root).</summary>
    Wheel = 1 << 9,

    /// <summary>Context-menu listener (<c>contextmenu</c>).</summary>
    ContextMenu = 1 << 10,

    /// <summary>Overlay dismissal listener (<see cref="UiEventKind.Close"/>).</summary>
    Close = 1 << 11,

    /// <summary>HTML5 draggable source (<c>draggable="true"</c>, <c>data-ravia-draggable="1"</c>).</summary>
    Draggable = 1 << 12,

    /// <summary>HTML5 drop target (<c>data-ravia-droptarget="1"</c>).</summary>
    DropTarget = 1 << 13,

    /// <summary>DOM scroll container synchronized with <see cref="ScrollStateTable"/> (<c>data-ravia-scroll="1"</c>).</summary>
    ScrollSync = 1 << 14,

    /// <summary>DOM element whose measured bounding box feeds a <see cref="ComponentHost"/> layout settle waiter (<c>data-ravia-measure="1"</c>).</summary>
    LayoutMeasure = 1 << 15,
}

/// <summary>
/// Zero-GC live browser viewport snapshot pushed from <c>ResizeObserver</c>, DPR <c>matchMedia</c>,
/// pointer modality queries, and CSS safe-area probes into <see cref="RaviaWebHost.UpdateViewport(in WebViewportSnapshot)"/>.
/// </summary>
public readonly struct WebViewportSnapshot : IEquatable<WebViewportSnapshot>
{
    /// <summary>Default desktop logical viewport (<c>1280×720 @ 1.0x</c>, pointer modality, zero safe area).</summary>
    public static readonly WebViewportSnapshot Default = new(1280f, 720f, 1f, InputModality.Pointer, SafeAreaInsets.Zero);

    /// <summary>Logical viewport width in CSS pixels (&gt;= 1).</summary>
    public readonly float LogicalWidth;

    /// <summary>Logical viewport height in CSS pixels (&gt;= 1).</summary>
    public readonly float LogicalHeight;

    /// <summary>Browser <c>window.devicePixelRatio</c> backing scale factor (&gt; 0).</summary>
    public readonly float DpiScale;

    /// <summary>Active primary input modality (<see cref="InputModality.Pointer"/> or <see cref="InputModality.Touch"/>).</summary>
    public readonly InputModality InputModality;

    /// <summary>Resolved logical CSS <c>env(safe-area-inset-*)</c> insets.</summary>
    public readonly SafeAreaInsets SafeArea;

    /// <summary>Creates a sanitized <see cref="WebViewportSnapshot"/> (0 B GC).</summary>
    public WebViewportSnapshot(
        float logicalWidth,
        float logicalHeight,
        float dpiScale = 1f,
        InputModality inputModality = InputModality.Pointer,
        SafeAreaInsets safeArea = default)
    {
        LogicalWidth = float.IsFinite(logicalWidth) && logicalWidth >= 1f ? logicalWidth : 1f;
        LogicalHeight = float.IsFinite(logicalHeight) && logicalHeight >= 1f ? logicalHeight : 1f;
        DpiScale = float.IsFinite(dpiScale) && dpiScale > 0f ? dpiScale : 1f;
        InputModality = inputModality;
        SafeArea = SafeAreaInsets.Sanitize(safeArea.Top, safeArea.Right, safeArea.Bottom, safeArea.Left, safeArea.KeyboardBottom);
    }

    /// <summary>Converts this snapshot's logical dimensions into a root <see cref="LayoutBox"/>.</summary>
    public LayoutBox ToLayoutBox() => new(0f, 0f, LogicalWidth, LogicalHeight, LogicalWidth, LogicalHeight);

    /// <summary>Computes the cascaded <see cref="ViewportInfo"/> for this snapshot (0 B GC).</summary>
    public ViewportInfo ToViewportInfo() =>
        ViewportInfo.Create(LogicalWidth, LogicalHeight, DpiScale, in SafeArea, InputModality);

    /// <inheritdoc />
    public bool Equals(WebViewportSnapshot other) =>
        MathF.Abs(LogicalWidth - other.LogicalWidth) <= 0.01f &&
        MathF.Abs(LogicalHeight - other.LogicalHeight) <= 0.01f &&
        MathF.Round(DpiScale * 1000f).Equals(MathF.Round(other.DpiScale * 1000f)) &&
        InputModality == other.InputModality &&
        SafeArea.ApproximatelyEquals(in other.SafeArea);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is WebViewportSnapshot other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(
        MathF.Round(LogicalWidth * 100f),
        MathF.Round(LogicalHeight * 100f),
        MathF.Round(DpiScale * 1000f),
        InputModality,
        SafeArea);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(WebViewportSnapshot left, WebViewportSnapshot right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(WebViewportSnapshot left, WebViewportSnapshot right) => !left.Equals(right);
}

/// <summary>HTML5 drag-and-drop lifecycle event kind routed into <see cref="RaviaWebHost.DispatchDragEvent"/>.</summary>
public enum WebDragEventKind : byte
{
    /// <summary>HTML5 <c>dragstart</c> fired on a <c>&lt;Draggable&gt;</c> element.</summary>
    DragStart = 0,

    /// <summary>HTML5 <c>dragover</c> fired over a <c>&lt;DropTarget&gt;</c> element.</summary>
    DragOver = 1,

    /// <summary>HTML5 <c>dragleave</c> fired leaving a <c>&lt;DropTarget&gt;</c> element.</summary>
    DragLeave = 2,

    /// <summary>HTML5 <c>drop</c> fired onto an accepting <c>&lt;DropTarget&gt;</c> element.</summary>
    Drop = 3,

    /// <summary>HTML5 <c>dragend</c> fired on the <c>&lt;Draggable&gt;</c> source element.</summary>
    DragEnd = 4,

    /// <summary>Cancelled drag session (e.g., <c>Escape</c> or lost window focus).</summary>
    DragCancel = 5,
}

/// <summary>Flat value-type node stored in <see cref="WebNodeTree"/> (zero managed references).</summary>
public struct WebNode
{
    /// <summary>Sentinel index denoting no parent, child, or sibling.</summary>
    public const int NoneIndex = -1;

    /// <summary>Sentinel <see cref="TabIndex"/> value indicating the <c>tabindex</c> attribute should be omitted.</summary>
    public const short DefaultTabIndex = -2;

    /// <summary>Semantic HTML node kind.</summary>
    public WebNodeKind Kind;

    /// <summary>Interaction capabilities.</summary>
    public InteractionFlags InteractionFlags;

    /// <summary>Auxiliary HTML attribute flags.</summary>
    public WebNodeFlags NodeFlags;

    /// <summary>Component-local event slot identifier.</summary>
    public ushort EventSlotId;

    /// <summary>Owning <see cref="ComponentId.Value"/>.</summary>
    public uint ComponentId;

    /// <summary>Stable key identifying this node within its owning component.</summary>
    public uint StableKey;

    /// <summary>Assigned DOM node identifier populated during diffing.</summary>
    public uint DomNodeId;

    /// <summary>Parent index in <see cref="WebNodeTree"/>, or <see cref="NoneIndex"/>.</summary>
    public int ParentIndex;

    /// <summary>First child index in <see cref="WebNodeTree"/>, or <see cref="NoneIndex"/>.</summary>
    public int FirstChildIndex;

    /// <summary>Last child index in <see cref="WebNodeTree"/>, or <see cref="NoneIndex"/>.</summary>
    public int LastChildIndex;

    /// <summary>Next sibling index in <see cref="WebNodeTree"/>, or <see cref="NoneIndex"/>.</summary>
    public int NextSiblingIndex;

    /// <summary>UTF-8 slice of CSS class tokens.</summary>
    public WebUtf8Slice ClassUtf8;

    /// <summary>UTF-8 slice of inline CSS properties (e.g., bracket dimensions or CSS anchor rules).</summary>
    public WebUtf8Slice InlineStyleUtf8;

    /// <summary>UTF-8 slice of text content, input value, or video/image source.</summary>
    public WebUtf8Slice PrimaryPayloadUtf8;

    /// <summary>UTF-8 slice of secondary metadata (placeholder, alt text, or serialized map sync payload).</summary>
    public WebUtf8Slice SecondaryPayloadUtf8;

    /// <summary>UTF-8 slice of <c>aria-label</c>.</summary>
    public WebUtf8Slice AriaLabelUtf8;

    /// <summary>UTF-8 slice of <c>data-testid</c>.</summary>
    public WebUtf8Slice TestIdUtf8;

    /// <summary>Stable key of the anchor element when this node is a Popover/Tooltip, or self key when <see cref="WebNodeFlags.HasAnchorName"/>.</summary>
    public uint AnchorKey;

    /// <summary>Overlay placement for <see cref="WebNodeKind.Popover"/> and <see cref="WebNodeKind.Tooltip"/>.</summary>
    public OverlayPlacement OverlayPlacement;

    /// <summary>Overlay pixel offset.</summary>
    public short OverlayOffsetPx;

    /// <summary>Icon identifier for <see cref="WebNodeKind.Icon"/>.</summary>
    public RaviaIcon IconId;

    /// <summary>64-bit content hash for declarative media/map change detection (e.g. <c>SyncMap</c>).</summary>
    public ulong DeclarativeHash;

    /// <summary>Explicit browser event delegation mask encoded on <c>data-ravia-ev</c>.</summary>
    public WebEventMask EventMask;

    /// <summary>True when <see cref="SemanticRole"/> was explicitly assigned on this node.</summary>
    public bool HasSemanticRole;

    /// <summary>Explicit Accessibility v2 role override projected to WAI-ARIA <c>role</c>.</summary>
    public AccessibilityRole SemanticRole;

    /// <summary>Explicit Accessibility v2 state flags projected to WAI-ARIA <c>aria-*</c> attributes.</summary>
    public AccessibilityStates SemanticStates;

    /// <summary>Explicit heading level (<c>1..6</c>) for <see cref="AccessibilityRole.Heading"/> (<c>0</c> = none).</summary>
    public byte HeadingLevel;

    /// <summary>True when <see cref="TabIndex"/> should be emitted as an explicit HTML <c>tabindex</c> attribute.</summary>
    public bool HasTabIndex;

    /// <summary>Explicit HTML <c>tabindex</c> value when <see cref="HasTabIndex"/> is <c>true</c>.</summary>
    public short TabIndex;

    /// <summary>Optional custom WAI-ARIA <c>role</c> UTF-8 slice overriding <see cref="SemanticRole"/>.</summary>
    public WebUtf8Slice CustomRoleUtf8;

    /// <summary>Optional WAI-ARIA <c>aria-valuetext</c> / numeric fallback UTF-8 slice.</summary>
    public WebUtf8Slice AriaValueUtf8;

    /// <summary>True when numeric ARIA range attributes (<c>aria-valuemin</c>/<c>max</c>/<c>now</c>) are attached.</summary>
    public bool HasAriaRange;

    /// <summary>Minimum value for <c>aria-valuemin</c> when <see cref="HasAriaRange"/> is <c>true</c>.</summary>
    public float AriaValueMin;

    /// <summary>Maximum value for <c>aria-valuemax</c> when <see cref="HasAriaRange"/> is <c>true</c>.</summary>
    public float AriaValueMax;

    /// <summary>Current value for <c>aria-valuenow</c> (<see cref="float.NaN"/> = indeterminate / omit attribute).</summary>
    public float AriaValueNow;

    /// <summary>Explicit <c>aria-orientation</c> (<c>0</c>=none, <c>1</c>=horizontal, <c>2</c>=vertical).</summary>
    public byte AriaOrientation;

    /// <summary>Optional <c>aria-haspopup</c> UTF-8 token (e.g., <c>"menu"</c>, <c>"listbox"</c>, <c>"dialog"</c>).</summary>
    public WebUtf8Slice AriaHasPopupUtf8;

    /// <summary>Optional <c>aria-controls</c> UTF-8 element identifier.</summary>
    public WebUtf8Slice AriaControlsUtf8;

    /// <summary>True when <see cref="TableInfo"/> carries table/cell WAI-ARIA metadata.</summary>
    public bool HasTableInfo;

    /// <summary>Table/cell metadata projected to 1-based <c>aria-rowindex</c>/<c>colindex</c>/<c>rowcount</c>/<c>colcount</c>/<c>rowspan</c>/<c>colspan</c>.</summary>
    public AccessibilityTableCellInfo TableInfo;

    /// <summary>True when a programmatic scroll offset should be pushed to the browser via <see cref="WebDomPatchOp.SetScrollOffset"/>.</summary>
    public bool HasProgrammaticScroll;

    /// <summary>Target programmatic horizontal scroll offset in logical pixels.</summary>
    public float ProgrammaticScrollX;

    /// <summary>Target programmatic vertical scroll offset in logical pixels.</summary>
    public float ProgrammaticScrollY;

    /// <summary>True when the element should carry <c>aria-hidden="true"</c> (e.g., virtualization spacers).</summary>
    public bool AriaHidden;

    /// <summary>True when <see cref="EventMask"/> was explicitly assigned (including <see cref="WebEventMask.None"/> -> <c>data-ravia-ev="0"</c>).</summary>
    public bool HasEventMask;

    /// <summary>Optional M16 canonical style target key (e.g., <c>"ravia/Button"</c>) projected to <c>data-ravia-target</c>.</summary>
    public WebUtf8Slice StyleTargetUtf8;

    /// <summary>Optional M16 owning target key for named sub-parts projected to <c>data-ravia-part-owner</c>.</summary>
    public WebUtf8Slice StylePartOwnerUtf8;

    /// <summary>Optional M16 named sub-part identifier projected to <c>data-ravia-part</c>.</summary>
    public WebUtf8Slice StylePartUtf8;

    /// <summary>Optional M16 style variant identifier projected to <c>data-ravia-variant</c>.</summary>
    public WebUtf8Slice StyleVariantUtf8;

    /// <summary>Optional NUL-delimited active <c>@scope</c> names (depth 0..7) projected to <c>data-ravia-s0</c>..<c>data-ravia-s7</c>.</summary>
    public WebUtf8Slice StyleScopesUtf8;

    /// <summary>True when <c>Unstyled="true"</c> suppresses stylesheet target/part/default visual rules (<c>data-ravia-unstyled="1"</c>).</summary>
    public bool IsUnstyled;

    /// <summary>Optional explicit HTML <c>dir</c> attribute (<c>rtl</c>, <c>ltr</c>, <c>auto</c>) so CSS <c>:dir()</c> matches Ravia RTL/LTR subtrees.</summary>
    public TextDirection TextDirection;
}

/// <summary>Binary DOM patch opcode transmitted across the zero-GC <c>MemoryView</c> boundary.</summary>
public enum WebDomPatchOp : byte
{
    /// <summary>Creates a new DOM node and appends it under <c>ParentDomId</c>.</summary>
    CreateElement = 1,

    /// <summary>Removes an existing DOM node.</summary>
    RemoveNode = 2,

    /// <summary>Updates text content of a text/span node.</summary>
    SetText = 3,

    /// <summary>Updates the <c>class</c> attribute of an element.</summary>
    SetClass = 4,

    /// <summary>Updates inline CSS style properties (including <c>anchor-name</c>, <c>position-anchor</c>, <c>position-area</c>, bracket dimensions).</summary>
    SetStyle = 5,

    /// <summary>Updates a named DOM attribute (e.g., <c>aria-label</c>, <c>data-testid</c>, <c>placeholder</c>, <c>src</c>).</summary>
    SetAttr = 6,

    /// <summary>Updates the controlled value of an <c>&lt;input&gt;</c> or <c>&lt;textarea&gt;</c>.</summary>
    SetInputValue = 7,

    /// <summary>Synchronizes declarative MapLibre GL JS camera/markers (emitted only when changed).</summary>
    SyncMap = 8,

    /// <summary>Synchronizes HTML5 <c>&lt;video&gt;</c> source and playback flags.</summary>
    SyncVideo = 9,

    /// <summary>Switches root <c>data-ravia-theme</c> (<c>light</c> / <c>dark</c>) in O(1).</summary>
    SetTheme = 10,

    /// <summary>Moves an existing child DOM node before <c>BeforeDomId</c> (or appends when <c>0</c>).</summary>
    MoveNode = 11,

    /// <summary>Updates <c>data-ravia-slot</c> when a matched node's <see cref="WebNode.EventSlotId"/> changes.</summary>
    SetEventSlot = 12,

    /// <summary>Removes a named DOM attribute (e.g., <c>aria-current</c>, <c>aria-disabled</c>, <c>tabindex</c>).</summary>
    RemoveAttr = 13,

    /// <summary>
    /// Updates root <c>data-ravia-theme</c>, <c>data-ravia-reduced-motion</c>, <c>data-ravia-reduced-transparency</c>,
    /// <c>data-ravia-high-contrast</c>, and <c>data-ravia-invert-colors</c> in O(1) via 5-bit <c>flags</c>.
    /// </summary>
    SetEnvironmentPrefs = 14,

    /// <summary>
    /// Synchronizes Top-Layer overlay open/modal/dismissible/trap-focus state and anchor metadata
    /// (<c>p1</c> = anchor CSS variable or empty, <c>p2</c> = <c>placement|offsetPx</c> ASCII bytes).
    /// </summary>
    SyncOverlay = 15,

    /// <summary>
    /// Synchronizes a programmatic scroll offset on a DOM scroll container (<c>p1</c> = ASCII <c>"scrollLeft|scrollTop"</c>).
    /// </summary>
    SetScrollOffset = 16,

    /// <summary>
    /// Synchronizes a binary v1 2D <c>&lt;Canvas&gt;</c> draw-list command stream onto a native HTML <c>&lt;canvas&gt;</c>
    /// (<c>p1</c> = raw binary bytes, emitted strictly when content hash changes).
    /// </summary>
    SyncCanvas = 17,
}

/// <summary>Decoded view of a single DOM patch emitted by <see cref="WebTreeDiffer"/>.</summary>
public readonly record struct WebDomPatch(
    WebDomPatchOp Op,
    uint DomNodeId,
    uint ParentDomId,
    WebNodeKind Kind,
    uint ComponentId,
    uint StableKey,
    ushort EventSlotId,
    string Payload1,
    string Payload2);

/// <summary>Incoming browser DOM event delivered to <see cref="RaviaWebHost"/>.</summary>
public readonly struct WebInputEvent
{
    /// <summary>Target owning component identifier.</summary>
    public readonly uint ComponentId;

    /// <summary>Target element stable key.</summary>
    public readonly uint StableKey;

    /// <summary>Target event slot identifier.</summary>
    public readonly ushort EventSlotId;

    /// <summary>Ravia event kind.</summary>
    public readonly UiEventKind Kind;

    /// <summary>Optional logical pointer X coordinate.</summary>
    public readonly float PointerX;

    /// <summary>Optional logical pointer Y coordinate.</summary>
    public readonly float PointerY;

    /// <summary>Optional virtual key code.</summary>
    public readonly ushort KeyCode;

    /// <summary>Optional modifier flags.</summary>
    public readonly byte Modifiers;

    /// <summary>Optional horizontal wheel/scroll delta in logical pixels.</summary>
    public readonly float ScrollDeltaX;

    /// <summary>Optional vertical wheel/scroll delta in logical pixels.</summary>
    public readonly float ScrollDeltaY;

    /// <summary>Optional horizontal incremental movement delta in logical pixels.</summary>
    public readonly float DeltaX;

    /// <summary>Optional vertical incremental movement delta in logical pixels.</summary>
    public readonly float DeltaY;

    /// <summary>True when a key-down originated from OS key repeat (or a drag/gesture ended cancelled).</summary>
    public readonly bool IsRepeat;

    /// <summary>Creates a <see cref="WebInputEvent"/>.</summary>
    public WebInputEvent(
        uint componentId,
        uint stableKey,
        ushort eventSlotId,
        UiEventKind kind,
        float pointerX = 0f,
        float pointerY = 0f,
        ushort keyCode = 0,
        byte modifiers = 0,
        float scrollDeltaX = 0f,
        float scrollDeltaY = 0f,
        float deltaX = 0f,
        float deltaY = 0f,
        bool isRepeat = false)
    {
        ComponentId = componentId;
        StableKey = stableKey;
        EventSlotId = eventSlotId;
        Kind = kind;
        PointerX = pointerX;
        PointerY = pointerY;
        KeyCode = keyCode;
        Modifiers = modifiers;
        ScrollDeltaX = scrollDeltaX;
        ScrollDeltaY = scrollDeltaY;
        DeltaX = deltaX;
        DeltaY = deltaY;
        IsRepeat = isRepeat;
    }
}

/// <summary>Declarative map marker descriptor passed to MapLibre GL JS once when markers change.</summary>
public readonly record struct WebMapMarkerSpec(
    double Latitude,
    double Longitude,
    string Label);

/// <summary>Declarative map viewport and marker sync payload for <c>SyncMap</c>.</summary>
public readonly record struct WebMapSyncPayload(
    double CenterLatitude,
    double CenterLongitude,
    double Zoom,
    double Bearing,
    double Pitch,
    string? StyleUrl,
    WebMapMarkerSpec[] Markers);

/// <summary>Declarative HTML5 <c>&lt;video&gt;</c> synchronization payload.</summary>
public readonly record struct WebVideoSyncPayload(
    string Source,
    bool ShowControls,
    bool AutoPlay,
    bool Muted,
    bool Loop);
