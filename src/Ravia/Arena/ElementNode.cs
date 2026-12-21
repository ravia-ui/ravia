using System.Runtime.InteropServices;

namespace Ravia;

/// <summary>Discriminant identifying an <see cref="ElementNode"/> kind.</summary>
public enum ElementKind : byte
{
    /// <summary>Container or visual box element.</summary>
    Container = 0,

    /// <summary>Leaf UTF-8 text element.</summary>
    Text = 1,

    /// <summary>Leaf raster image element referencing a native <see cref="ImageHandle"/>.</summary>
    Image = 2,

    /// <summary>Offscreen GPU viewport container referencing a native <see cref="GpuViewportHandle"/>.</summary>
    GpuViewport = 3,

    /// <summary>Single-pass GPU YUV video container referencing a native <see cref="VideoHandle"/>.</summary>
    Video = 4,

    /// <summary>Transparent hole-punched container synchronized to an OS-managed underlay surface.</summary>
    NativeHost = 5,

    /// <summary>Leaf monochrome vector icon rasterized into the GPU <c>R8Unorm</c> glyph atlas.</summary>
    Icon = 6,

    /// <summary>Leaf multi-span rich text paragraph referencing contiguous <see cref="RichTextSpan"/> entries.</summary>
    RichText = 7,

    /// <summary>2D vector canvas container referencing contiguous <see cref="CanvasCommand"/> entries with optional overlay children.</summary>
    Canvas = 8,
}

/// <summary>
/// Generation-tagged handle referencing a native staged/resident raster image (<c>8</c> bytes, align <c>4</c>).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct ImageHandle : IEquatable<ImageHandle>
{
    /// <summary>Empty handle denoting no ready image (render placeholder only).</summary>
    public static readonly ImageHandle None;

    /// <summary>Non-zero native slot identifier (<c>0</c> = none).</summary>
    public readonly uint Id;

    /// <summary>Monotonic generation preventing stale-handle aliasing across cache evictions.</summary>
    public readonly uint Generation;

    /// <summary>Creates a generation-tagged <see cref="ImageHandle"/>.</summary>
    public ImageHandle(uint id, uint generation)
    {
        Id = id;
        Generation = generation;
    }

    /// <summary>True when both <see cref="Id"/> and <see cref="Generation"/> are non-zero.</summary>
    public bool IsValid => Id != 0 && Generation != 0;

    /// <inheritdoc />
    public bool Equals(ImageHandle other) => Id == other.Id && Generation == other.Generation;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is ImageHandle other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Id, Generation);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(ImageHandle left, ImageHandle right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(ImageHandle left, ImageHandle right) => !left.Equals(right);
}

/// <summary>
/// Hit-testing, focus, and input capability flags packed into <see cref="ElementNode.InteractionFlags"/>.
/// </summary>
[Flags]
public enum InteractionFlags : byte
{
    /// <summary>Non-interactive element.</summary>
    None = 0,

    /// <summary>Accepts click and pointer press/release events.</summary>
    Clickable = 1 << 0,

    /// <summary>Participates in hover enter/leave tracking or hover/active visual states.</summary>
    Hoverable = 1 << 1,

    /// <summary>Participates in keyboard focus traversal and focus/blur events.</summary>
    Focusable = 1 << 2,

    /// <summary>Accepts scroll-wheel input.</summary>
    Scrollable = 1 << 3,

    /// <summary>Receives keyboard input when focused.</summary>
    KeyInput = 1 << 4,

    /// <summary>Captures pointer movement while pressed.</summary>
    PointerCapture = 1 << 5,

    /// <summary>Explicitly subscribed to unpressed/pressed <see cref="UiEventKind.PointerMove"/> notifications.</summary>
    PointerMove = 1 << 6,

    /// <summary>Triggers a single-pass SDF Material tap-ripple on pointer press or keyboard activation.</summary>
    Ripple = 1 << 7,
}

/// <summary>
/// Flat-array scene graph node stored in <see cref="FrameArena"/> (<c>256</c> bytes, align <c>4</c> —
/// exact <c>4 × 64B</c> cache-line multiple).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct ElementNode
{
    /// <summary>Sentinel index denoting no child or no next sibling.</summary>
    public const uint NoneIndex = uint.MaxValue;

    /// <summary>Sentinel event slot denoting no bound event handlers.</summary>
    public const ushort NoEventSlot = 0;

    /// <summary>Highest component-local event slot available for <c>Ravia.Compiler</c> generated switch cases (<c>1..65534</c>).</summary>
    public const ushort MaxGeneratedEventSlot = ushort.MaxValue - 1;

    /// <summary>
    /// Reserved component-local event slot (<c>65535</c>) routing simple authoring helpers directly
    /// to <see cref="RaviaComponent.OnEvent(in UiEvent)"/> via <see cref="RaviaComponent.DispatchEvent(int, in UiEvent)"/>.
    /// </summary>
    public const ushort SimpleEventSlot = ushort.MaxValue;

    /// <summary>Element kind (container or text).</summary>
    public ElementKind Kind;

    /// <summary>Hit-testing and focus capability flags (offset <c>1</c>).</summary>
    public InteractionFlags InteractionFlags;

    /// <summary>Component-local 1-based event handler slot, or <see cref="NoEventSlot"/> (offset <c>2</c>).</summary>
    public ushort EventSlotId;

    /// <summary>Index of first child node or <see cref="NoneIndex"/>.</summary>
    public uint FirstChildIndex;

    /// <summary>Index of next sibling node or <see cref="NoneIndex"/>.</summary>
    public uint NextSiblingIndex;

    /// <summary>Direct child count.</summary>
    public uint ChildCount;

    /// <summary>Byte offset into the arena UTF-8 slab for text nodes.</summary>
    public uint TextUtf8Offset;

    /// <summary>UTF-8 byte length for text nodes.</summary>
    public uint TextUtf8Length;

    /// <summary>Owning component identifier.</summary>
    public uint ComponentId;

    /// <summary>Stable diff/reconciliation key.</summary>
    public uint StableKey;

    /// <summary>Horizontal scroll translation subtracted from descendant coordinates (logical points, offset <c>32</c>).</summary>
    public float ScrollOffsetX;

    /// <summary>Vertical scroll translation subtracted from descendant coordinates (logical points, offset <c>36</c>).</summary>
    public float ScrollOffsetY;

    /// <summary>Anchor node index for <see cref="StyleFlags.OverlayPortal"/> nodes, or <see cref="NoneIndex"/> (offset <c>40</c>).</summary>
    public uint OverlayAnchorIndex;

    /// <summary>Inline Flexbox and visual style (<c>212</c> bytes, offset <c>44</c>).</summary>
    public Style Style;

    /// <summary>Gets or sets the packed <see cref="Ravia.ImageHandle"/> for <see cref="ElementKind.Image"/> nodes.</summary>
    public ImageHandle ImageHandle
    {
        readonly get => new(TextUtf8Offset, TextUtf8Length);
        set
        {
            TextUtf8Offset = value.Id;
            TextUtf8Length = value.Generation;
        }
    }

    /// <summary>Gets or sets the packed <see cref="Ravia.GpuViewportHandle"/> for <see cref="ElementKind.GpuViewport"/> nodes.</summary>
    public GpuViewportHandle ViewportHandle
    {
        readonly get => new(TextUtf8Offset, TextUtf8Length);
        set
        {
            TextUtf8Offset = value.Id;
            TextUtf8Length = value.Generation;
        }
    }

    /// <summary>Gets or sets the packed <see cref="Ravia.VideoHandle"/> for <see cref="ElementKind.Video"/> nodes.</summary>
    public VideoHandle VideoHandle
    {
        readonly get => new(TextUtf8Offset, TextUtf8Length);
        set
        {
            TextUtf8Offset = value.Id;
            TextUtf8Length = value.Generation;
        }
    }

    /// <summary>Gets or sets the packed native underlay host ID for <see cref="ElementKind.NativeHost"/> nodes.</summary>
    public uint NativeHostId
    {
        readonly get => TextUtf8Offset;
        set
        {
            TextUtf8Offset = value;
            TextUtf8Length = 0;
        }
    }

    /// <summary>Gets or sets the packed built-in <see cref="RaviaIcon"/> identifier for <see cref="ElementKind.Icon"/> nodes (<see cref="TextUtf8Length"/> == 0).</summary>
    public RaviaIcon IconId
    {
        readonly get => TextUtf8Length == 0 && TextUtf8Offset <= ushort.MaxValue ? (RaviaIcon)TextUtf8Offset : RaviaIcon.None;
        set
        {
            TextUtf8Offset = (uint)value;
            TextUtf8Length = 0;
        }
    }
}

/// <summary>
/// Computed global logical bounding box written back by <c>ravia_native</c> (<c>24</c> bytes, align <c>4</c>).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct LayoutBox : IEquatable<LayoutBox>
{
    /// <summary>Global logical X coordinate relative to the viewport origin.</summary>
    public readonly float X;

    /// <summary>Global logical Y coordinate relative to the viewport origin.</summary>
    public readonly float Y;

    /// <summary>Computed logical width.</summary>
    public readonly float Width;

    /// <summary>Computed logical height.</summary>
    public readonly float Height;

    /// <summary>Measured logical content width.</summary>
    public readonly float ContentWidth;

    /// <summary>Measured logical content height.</summary>
    public readonly float ContentHeight;

    /// <summary>Creates a <see cref="LayoutBox"/>.</summary>
    public LayoutBox(float x, float y, float width, float height, float contentWidth, float contentHeight)
    {
        X = x;
        Y = y;
        Width = width;
        Height = height;
        ContentWidth = contentWidth;
        ContentHeight = contentHeight;
    }

    /// <summary>True once layout has measured a non-zero width or height for this box.</summary>
    public bool IsValid => Width > 0f || Height > 0f;

    /// <summary>Computed adaptive width size class for this box's measured <see cref="Width"/> (0 B GC).</summary>
    public WindowSizeClass SizeClass => ViewportInfo.ComputeSizeClass(Width);

    /// <summary>Computed adaptive height size class for this box's measured <see cref="Height"/> (0 B GC).</summary>
    public WindowHeightClass HeightClass => ViewportInfo.ComputeHeightClass(Height);

    /// <inheritdoc />
    public bool Equals(LayoutBox other) =>
        BitConverter.SingleToInt32Bits(X) == BitConverter.SingleToInt32Bits(other.X) &&
        BitConverter.SingleToInt32Bits(Y) == BitConverter.SingleToInt32Bits(other.Y) &&
        BitConverter.SingleToInt32Bits(Width) == BitConverter.SingleToInt32Bits(other.Width) &&
        BitConverter.SingleToInt32Bits(Height) == BitConverter.SingleToInt32Bits(other.Height) &&
        BitConverter.SingleToInt32Bits(ContentWidth) == BitConverter.SingleToInt32Bits(other.ContentWidth) &&
        BitConverter.SingleToInt32Bits(ContentHeight) == BitConverter.SingleToInt32Bits(other.ContentHeight);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is LayoutBox other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(X, Y, Width, Height, ContentWidth, ContentHeight);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(LayoutBox left, LayoutBox right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(LayoutBox left, LayoutBox right) => !left.Equals(right);
}
