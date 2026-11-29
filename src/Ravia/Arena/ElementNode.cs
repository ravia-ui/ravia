using System.Runtime.InteropServices;

namespace Ravia;

/// <summary>Discriminant identifying an <see cref="ElementNode"/> kind.</summary>
public enum ElementKind : byte
{
    /// <summary>Container or visual box element.</summary>
    Container = 0,

    /// <summary>Leaf UTF-8 text element.</summary>
    Text = 1,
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
