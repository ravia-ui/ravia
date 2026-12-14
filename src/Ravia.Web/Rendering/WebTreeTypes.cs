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
}

/// <summary>Flat value-type node stored in <see cref="WebNodeTree"/> (zero managed references).</summary>
public struct WebNode
{
    /// <summary>Sentinel index denoting no parent, child, or sibling.</summary>
    public const int NoneIndex = -1;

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

    /// <summary>Creates a <see cref="WebInputEvent"/>.</summary>
    public WebInputEvent(
        uint componentId,
        uint stableKey,
        ushort eventSlotId,
        UiEventKind kind,
        float pointerX = 0f,
        float pointerY = 0f,
        ushort keyCode = 0,
        byte modifiers = 0)
    {
        ComponentId = componentId;
        StableKey = stableKey;
        EventSlotId = eventSlotId;
        Kind = kind;
        PointerX = pointerX;
        PointerY = pointerY;
        KeyCode = keyCode;
        Modifiers = modifiers;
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
