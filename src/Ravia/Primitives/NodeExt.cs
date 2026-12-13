using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Ravia;

/// <summary>Horizontal text alignment for <c>&lt;Text&gt;</c> and <c>&lt;RichText&gt;</c>.</summary>
public enum TextAlign : byte
{
    /// <summary>Align text to the start (left in LTR).</summary>
    Start = 0,

    /// <summary>Center each visual line horizontally within the content box.</summary>
    Center = 1,

    /// <summary>Align text to the end (right in LTR).</summary>
    End = 2,
}

/// <summary>Overflow clipping behavior for <c>&lt;Text&gt;</c> and <c>&lt;RichText&gt;</c>.</summary>
public enum TextOverflow : byte
{
    /// <summary>Default clip/wrap behavior.</summary>
    Default = 0,

    /// <summary>Single-line truncation with a trailing ellipsis (<c>…</c>).</summary>
    Ellipsis = 1,

    /// <summary>Smooth right/bottom alpha fade-out when content overflows its bounds.</summary>
    Fade = 2,
}

/// <summary>Bitflags packed into <see cref="NodeExt.Flags"/>.</summary>
[Flags]
public enum NodeExtFlags : ushort
{
    /// <summary>No extended flags set.</summary>
    None = 0,

    /// <summary>Italic typography style.</summary>
    Italic = 1 << 0,

    /// <summary>Tabular figures (<c>tnum</c>) with uniform digit advance cells.</summary>
    TabularNums = 1 << 1,

    /// <summary>Opt out of <see cref="FramePacket.OsTextScale"/> accessibility scaling.</summary>
    IgnoreTextScale = 1 << 2,

    /// <summary>2-bit bitmask storing <see cref="TextAlign"/> in bits <c>3..4</c>.</summary>
    TextAlignMask = 0b11 << 3,

    /// <summary>Center horizontal alignment encoded in bits <c>3..4</c>.</summary>
    TextAlignCenter = (ushort)TextAlign.Center << 3,

    /// <summary>End horizontal alignment encoded in bits <c>3..4</c>.</summary>
    TextAlignEnd = (ushort)TextAlign.End << 3,

    /// <summary>2-bit bitmask storing <see cref="TextOverflow"/> in bits <c>5..6</c>.</summary>
    TextOverflowMask = 0b11 << 5,

    /// <summary>Ellipsis overflow encoded in bits <c>5..6</c>.</summary>
    TextOverflowEllipsis = (ushort)TextOverflow.Ellipsis << 5,

    /// <summary>Smooth alpha fade overflow encoded in bits <c>5..6</c>.</summary>
    TextOverflowFade = (ushort)TextOverflow.Fade << 5,

    /// <summary>Underline text decoration.</summary>
    Underline = 1 << 7,

    /// <summary>Strikethrough text decoration.</summary>
    Strikethrough = 1 << 8,

    /// <summary>Custom float aspect ratio active (<see cref="NodeExt.CustomAspectRatio"/>).</summary>
    HasCustomAspectRatio = 1 << 9,

    /// <summary>Focal/zoom <see cref="ImageCrop"/> side-table entry active.</summary>
    HasImageCrop = 1 << 10,

    /// <summary>GPU <see cref="GradientSpec"/> background side-table entry active.</summary>
    HasGradient = 1 << 11,

    /// <summary>4-bit bitmask storing <see cref="CursorStyle"/> in bits <c>12..15</c>.</summary>
    CursorStyleMask = 0b1111 << 12,
}

/// <summary>
/// Blittable extended per-node metadata side-table entry (<c>32</c> bytes, align <c>4</c>) matching
/// <c>ravia_native::abi_m5a::NodeExt</c>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct NodeExt : IEquatable<NodeExt>
{
    /// <summary>Registered custom font family alias ID (<c>0</c> = default OS sans-serif, offset <c>0</c>).</summary>
    public ushort FontFamilyId;

    /// <summary>Extended typography and reserved <c>M5a.2</c> feature bitflags (offset <c>2</c>).</summary>
    public NodeExtFlags Flags;

    /// <summary>Extra horizontal letter spacing in logical pixels (<c>0</c> = default, offset <c>4</c>).</summary>
    public float LetterSpacingPx;

    /// <summary>Custom float aspect ratio (<c>width / height</c>, reserved <c>0</c> for <c>M5a.2</c>, offset <c>8</c>).</summary>
    public float CustomAspectRatio;

    /// <summary>Zero-based start index into <see cref="FramePacket.RichTextSpans"/> (offset <c>12</c>).</summary>
    public uint RichSpanStart;

    /// <summary>Number of contiguous <see cref="RichTextSpan"/> entries owned by this node (offset <c>16</c>).</summary>
    public uint RichSpanCount;

    /// <summary>Packed 1-based <see cref="ImageCrop"/> (low 16) and <see cref="GradientSpec"/> (high 16) indices (offset <c>20</c>).</summary>
    public uint VisualExtIndex;

    /// <summary>Zero-based start index into <see cref="FramePacket.CanvasCommands"/> for <see cref="ElementKind.Canvas"/> (offset <c>24</c>).</summary>
    public uint CanvasCmdStart;

    /// <summary>Number of contiguous <see cref="CanvasCommand"/> entries owned by this canvas node (offset <c>28</c>).</summary>
    public uint CanvasCmdCount;

    /// <summary>Bit 16 of <see cref="RichSpanStart"/> on <see cref="ElementKind.Image"/> nodes marking a synthetic placeholder (<c>ThumbHash</c>/<c>BlurHash</c>).</summary>
    public const uint ImageSyntheticPlaceholderFlag = 1u << 16;

    /// <summary>Low 16-bit mask inside <see cref="RichSpanStart"/> on <see cref="ElementKind.Image"/> nodes storing packed cross-fade alpha (<c>0</c> = inactive, <c>1..=65535</c> = <c>[0, 1]</c>).</summary>
    public const uint ImageCrossfadeAlphaMask = 0x0000_FFFFu;

    /// <summary>Default empty extended node descriptor (zero overhead; omitted from side-table when default).</summary>
    public static readonly NodeExt Default;

    /// <summary>True when all fields are at their default zero values.</summary>
    public readonly bool IsDefault =>
        FontFamilyId == 0 &&
        Flags == NodeExtFlags.None &&
        LetterSpacingPx == 0f &&
        CustomAspectRatio == 0f &&
        RichSpanStart == 0 &&
        RichSpanCount == 0 &&
        VisualExtIndex == 0 &&
        CanvasCmdStart == 0 &&
        CanvasCmdCount == 0;

    /// <summary>Explicit desktop mouse cursor shape packed in bits <c>12..15</c> of <see cref="Flags"/>.</summary>
    public CursorStyle CursorStyle
    {
        readonly get
        {
            byte raw = (byte)(((ushort)(Flags & NodeExtFlags.CursorStyleMask)) >> 12);
            return raw <= (byte)CursorStyle.ResizeNesw ? (CursorStyle)raw : CursorStyle.Auto;
        }
        set => Flags = (Flags & ~NodeExtFlags.CursorStyleMask) | (NodeExtFlags)(((ushort)value & 0b1111) << 12);
    }

    /// <summary>True when italic style is enabled.</summary>
    public bool IsItalic
    {
        readonly get => (Flags & NodeExtFlags.Italic) != 0;
        set => Flags = value ? (Flags | NodeExtFlags.Italic) : (Flags & ~NodeExtFlags.Italic);
    }

    /// <summary>True when tabular figures (<c>tnum</c>) are enabled.</summary>
    public bool IsTabularNums
    {
        readonly get => (Flags & NodeExtFlags.TabularNums) != 0;
        set => Flags = value ? (Flags | NodeExtFlags.TabularNums) : (Flags & ~NodeExtFlags.TabularNums);
    }

    /// <summary>True when OS accessibility text scaling is ignored.</summary>
    public bool IgnoreTextScale
    {
        readonly get => (Flags & NodeExtFlags.IgnoreTextScale) != 0;
        set => Flags = value ? (Flags | NodeExtFlags.IgnoreTextScale) : (Flags & ~NodeExtFlags.IgnoreTextScale);
    }

    /// <summary>Horizontal text alignment (<see cref="Ravia.TextAlign"/>).</summary>
    public TextAlign TextAlign
    {
        readonly get
        {
            byte raw = (byte)(((ushort)(Flags & NodeExtFlags.TextAlignMask)) >> 3);
            return raw <= (byte)TextAlign.End ? (TextAlign)raw : TextAlign.Start;
        }
        set => Flags = (Flags & ~NodeExtFlags.TextAlignMask) | (NodeExtFlags)(((ushort)value & 0b11) << 3);
    }

    /// <summary>Text overflow behavior (<see cref="Ravia.TextOverflow"/>).</summary>
    public TextOverflow TextOverflow
    {
        readonly get
        {
            byte raw = (byte)(((ushort)(Flags & NodeExtFlags.TextOverflowMask)) >> 5);
            return raw <= (byte)TextOverflow.Fade ? (TextOverflow)raw : TextOverflow.Default;
        }
        set => Flags = (Flags & ~NodeExtFlags.TextOverflowMask) | (NodeExtFlags)(((ushort)value & 0b11) << 5);
    }

    /// <summary>True when a custom float <see cref="CustomAspectRatio"/> is active.</summary>
    public readonly bool HasCustomAspectRatio =>
        (Flags & NodeExtFlags.HasCustomAspectRatio) != 0 &&
        float.IsFinite(CustomAspectRatio) &&
        CustomAspectRatio > 0f;

    /// <summary>True when an <see cref="ImageCrop"/> side-table entry is attached.</summary>
    public readonly bool HasImageCrop => (Flags & NodeExtFlags.HasImageCrop) != 0 && ImageCropIndex != 0;

    /// <summary>True when a <see cref="GradientSpec"/> side-table entry is attached.</summary>
    public readonly bool HasGradient => (Flags & NodeExtFlags.HasGradient) != 0 && GradientIndex != 0;

    /// <summary>1-based <see cref="ImageCrop"/> side-table index packed in low 16 bits of <see cref="VisualExtIndex"/>.</summary>
    public ushort ImageCropIndex
    {
        readonly get => (ushort)(VisualExtIndex & 0xFFFFu);
        set
        {
            VisualExtIndex = (VisualExtIndex & 0xFFFF_0000u) | value;
            Flags = value != 0 ? (Flags | NodeExtFlags.HasImageCrop) : (Flags & ~NodeExtFlags.HasImageCrop);
        }
    }

    /// <summary>1-based <see cref="GradientSpec"/> side-table index packed in high 16 bits of <see cref="VisualExtIndex"/>.</summary>
    public ushort GradientIndex
    {
        readonly get => (ushort)(VisualExtIndex >> 16);
        set
        {
            VisualExtIndex = (VisualExtIndex & 0x0000_FFFFu) | ((uint)value << 16);
            Flags = value != 0 ? (Flags | NodeExtFlags.HasGradient) : (Flags & ~NodeExtFlags.HasGradient);
        }
    }

    /// <summary>Sets or clears <see cref="CustomAspectRatio"/> alongside <see cref="NodeExtFlags.HasCustomAspectRatio"/>.</summary>
    public void SetCustomAspectRatio(float? ratio)
    {
        if (ratio.HasValue && float.IsFinite(ratio.Value) && ratio.Value > 0f)
        {
            CustomAspectRatio = ratio.Value;
            Flags |= NodeExtFlags.HasCustomAspectRatio;
        }
        else
        {
            CustomAspectRatio = 0f;
            Flags &= ~NodeExtFlags.HasCustomAspectRatio;
        }
    }

    /// <summary>True when underline decoration is enabled.</summary>
    public bool IsUnderline
    {
        readonly get => (Flags & NodeExtFlags.Underline) != 0;
        set => Flags = value ? (Flags | NodeExtFlags.Underline) : (Flags & ~NodeExtFlags.Underline);
    }

    /// <summary>True when strikethrough decoration is enabled.</summary>
    public bool IsStrikethrough
    {
        readonly get => (Flags & NodeExtFlags.Strikethrough) != 0;
        set => Flags = value ? (Flags | NodeExtFlags.Strikethrough) : (Flags & ~NodeExtFlags.Strikethrough);
    }

    /// <summary>
    /// Placeholder texture handle aliased into <see cref="CanvasCmdStart"/> (<c>Id</c>) and
    /// <see cref="CanvasCmdCount"/> (<c>Generation</c>) strictly on <see cref="ElementKind.Image"/> nodes.
    /// </summary>
    public ImageHandle ImagePlaceholderHandle
    {
        readonly get => new(CanvasCmdStart, CanvasCmdCount);
        set
        {
            CanvasCmdStart = value.Id;
            CanvasCmdCount = value.Generation;
        }
    }

    /// <summary>
    /// True on <see cref="ElementKind.Image"/> nodes when <see cref="ImagePlaceholderHandle"/> is a
    /// synthetic placeholder (<c>ThumbHash</c>/<c>BlurHash</c>) rather than a <c>Gapless</c> previous image.
    /// Stored in bit <c>16</c> of <see cref="RichSpanStart"/> independently of <see cref="ImageCrossfadeAlpha"/>.
    /// </summary>
    public bool ImageIsSyntheticPlaceholder
    {
        readonly get => (RichSpanStart & ImageSyntheticPlaceholderFlag) != 0;
        set => RichSpanStart = value
            ? (RichSpanStart | ImageSyntheticPlaceholderFlag)
            : (RichSpanStart & ~ImageSyntheticPlaceholderFlag);
    }

    /// <summary>
    /// True on <see cref="ElementKind.Image"/> nodes when an active GPU cross-fade alpha is packed in
    /// the low 16 bits of <see cref="RichSpanStart"/> (<c>1..=65535</c>).
    /// </summary>
    public readonly bool HasImageCrossfade => (RichSpanStart & ImageCrossfadeAlphaMask) != 0;

    /// <summary>
    /// Packed GPU cross-fade alpha (<c>[0, 1]</c>) stored in the low 16 bits of <see cref="RichSpanStart"/>
    /// strictly on <see cref="ElementKind.Image"/> nodes (<c>0</c> = inactive returning <c>1.0</c>,
    /// <c>1..=65535</c> mapping linearly to <c>[0.0, 1.0]</c>). Preserves <see cref="ImageIsSyntheticPlaceholder"/> on write.
    /// </summary>
    public float ImageCrossfadeAlpha
    {
        readonly get
        {
            uint raw = RichSpanStart & ImageCrossfadeAlphaMask;
            return raw == 0 ? 1f : (raw - 1u) / 65534f;
        }
        set
        {
            uint encoded = float.IsFinite(value)
                ? (uint)Math.Clamp((int)MathF.Round(Math.Clamp(value, 0f, 1f) * 65534f), 0, 65534) + 1u
                : 65535u;
            RichSpanStart = (RichSpanStart & ~ImageCrossfadeAlphaMask) | encoded;
        }
    }

    /// <summary>Clears the packed <see cref="ImageCrossfadeAlpha"/> bits (marking cross-fade inactive) while preserving <see cref="ImageIsSyntheticPlaceholder"/>.</summary>
    public void ClearImageCrossfade() => RichSpanStart &= ~ImageCrossfadeAlphaMask;

    /// <summary>Returns a sanitized copy with finite clamped letter spacing.</summary>
    public readonly NodeExt Sanitize()
    {
        NodeExt copy = this;
        copy.LetterSpacingPx = float.IsFinite(LetterSpacingPx) ? Math.Clamp(LetterSpacingPx, -64f, 256f) : 0f;
        copy.CustomAspectRatio = float.IsFinite(CustomAspectRatio) && CustomAspectRatio > 0f ? CustomAspectRatio : 0f;
        return copy;
    }

    /// <inheritdoc />
    public readonly bool Equals(NodeExt other) =>
        FontFamilyId == other.FontFamilyId &&
        Flags == other.Flags &&
        BitConverter.SingleToInt32Bits(LetterSpacingPx) == BitConverter.SingleToInt32Bits(other.LetterSpacingPx) &&
        BitConverter.SingleToInt32Bits(CustomAspectRatio) == BitConverter.SingleToInt32Bits(other.CustomAspectRatio) &&
        RichSpanStart == other.RichSpanStart &&
        RichSpanCount == other.RichSpanCount &&
        VisualExtIndex == other.VisualExtIndex &&
        CanvasCmdStart == other.CanvasCmdStart &&
        CanvasCmdCount == other.CanvasCmdCount;

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is NodeExt other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode()
    {
        HashCode hc = default;
        hc.Add(FontFamilyId);
        hc.Add(Flags);
        hc.Add(BitConverter.SingleToInt32Bits(LetterSpacingPx));
        hc.Add(BitConverter.SingleToInt32Bits(CustomAspectRatio));
        hc.Add(RichSpanStart);
        hc.Add(RichSpanCount);
        hc.Add(VisualExtIndex);
        hc.Add(CanvasCmdStart);
        hc.Add(CanvasCmdCount);
        return hc.ToHashCode();
    }

    /// <summary>Value equality.</summary>
    public static bool operator ==(in NodeExt left, in NodeExt right) => left.Equals(right);

    /// <summary>Value inequality.</summary>
    public static bool operator !=(in NodeExt left, in NodeExt right) => !left.Equals(right);
}

/// <summary>Explicit override/value flag pairs packed into <see cref="RichTextSpan.Flags"/>.</summary>
[Flags]
public enum RichTextSpanFlags : ushort
{
    /// <summary>Inherit all boolean typography flags from owning <c>&lt;RichText&gt;</c>.</summary>
    None = 0,

    /// <summary>Explicitly override <see cref="NodeExtFlags.Italic"/>.</summary>
    ItalicSet = 1 << 0,

    /// <summary>Italic value when <see cref="ItalicSet"/> is set.</summary>
    ItalicValue = 1 << 1,

    /// <summary>Shorthand setting italic = true.</summary>
    Italic = ItalicSet | ItalicValue,

    /// <summary>Shorthand setting italic = false (not-italic).</summary>
    NotItalic = ItalicSet,

    /// <summary>Explicitly override <see cref="NodeExtFlags.Underline"/>.</summary>
    UnderlineSet = 1 << 2,

    /// <summary>Underline value when <see cref="UnderlineSet"/> is set.</summary>
    UnderlineValue = 1 << 3,

    /// <summary>Shorthand setting underline = true.</summary>
    Underline = UnderlineSet | UnderlineValue,

    /// <summary>Shorthand setting underline = false (no-underline).</summary>
    NoUnderline = UnderlineSet,

    /// <summary>Explicitly override <see cref="NodeExtFlags.Strikethrough"/>.</summary>
    StrikethroughSet = 1 << 4,

    /// <summary>Strikethrough value when <see cref="StrikethroughSet"/> is set.</summary>
    StrikethroughValue = 1 << 5,

    /// <summary>Shorthand setting strikethrough = true.</summary>
    Strikethrough = StrikethroughSet | StrikethroughValue,

    /// <summary>Shorthand setting strikethrough = false.</summary>
    NoStrikethrough = StrikethroughSet,

    /// <summary>Explicitly override <see cref="NodeExtFlags.TabularNums"/>.</summary>
    TabularNumsSet = 1 << 6,

    /// <summary>Tabular-figures value when <see cref="TabularNumsSet"/> is set.</summary>
    TabularNumsValue = 1 << 7,

    /// <summary>Shorthand setting tabular-nums = true.</summary>
    TabularNums = TabularNumsSet | TabularNumsValue,

    /// <summary>Shorthand setting tabular-nums = false (normal-nums).</summary>
    NormalNums = TabularNumsSet,
}

/// <summary>
/// Blittable inline <c>&lt;RichText&gt;</c> span descriptor (<c>32</c> bytes, align <c>4</c>) matching
/// <c>ravia_native::abi_m5a::RichTextSpan</c>. Byte offsets are node-relative.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct RichTextSpan : IEquatable<RichTextSpan>
{
    /// <summary>Sentinel <see cref="FontFamilyId"/> forcing the default OS sans-serif family.</summary>
    public const ushort ForceSystemFontFamilyId = 0xFFFF;

    /// <summary>Node-relative start UTF-8 byte offset inside the owning node's text slice (offset <c>0</c>).</summary>
    public uint ByteStart;

    /// <summary>UTF-8 byte length of this span inside the owning node's text slice (offset <c>4</c>).</summary>
    public uint ByteLength;

    /// <summary>Foreground color override (<see cref="ColorToken.Transparent"/> inherits owning text color, offset <c>8</c>).</summary>
    public ColorToken Color;

    /// <summary>Logical font size override (<c>&lt;= 0</c> inherits owning font size, offset <c>16</c>).</summary>
    public float FontSize;

    /// <summary>Logical letter-spacing override (<see cref="float.NaN"/> inherits owning letter spacing, offset <c>20</c>).</summary>
    public float LetterSpacingPx;

    /// <summary>CSS font weight override (<c>0</c> inherits owning font weight, offset <c>24</c>).</summary>
    public ushort FontWeight;

    /// <summary>Font family alias override (<c>0</c> inherits, <see cref="ForceSystemFontFamilyId"/> forces system default, offset <c>26</c>).</summary>
    public ushort FontFamilyId;

    /// <summary>Explicit style override/value flag pairs (offset <c>28</c>).</summary>
    public RichTextSpanFlags Flags;

    /// <summary>Optional 1-based interactive click event slot (<c>0</c> = non-interactive, offset <c>30</c>).</summary>
    public ushort LinkId;

    /// <summary>Default inheriting span style with <c>LetterSpacingPx = NaN</c>.</summary>
    public static RichTextSpan Inherit => new()
    {
        LetterSpacingPx = float.NaN,
    };

    /// <summary>Sets or clears an explicit italic override on this span.</summary>
    public void SetItalic(bool italic) =>
        Flags = (Flags & ~(RichTextSpanFlags.ItalicSet | RichTextSpanFlags.ItalicValue)) |
                (italic ? RichTextSpanFlags.Italic : RichTextSpanFlags.NotItalic);

    /// <summary>Sets or clears an explicit underline override on this span.</summary>
    public void SetUnderline(bool underline) =>
        Flags = (Flags & ~(RichTextSpanFlags.UnderlineSet | RichTextSpanFlags.UnderlineValue)) |
                (underline ? RichTextSpanFlags.Underline : RichTextSpanFlags.NoUnderline);

    /// <summary>Sets or clears an explicit strikethrough override on this span.</summary>
    public void SetStrikethrough(bool strikethrough) =>
        Flags = (Flags & ~(RichTextSpanFlags.StrikethroughSet | RichTextSpanFlags.StrikethroughValue)) |
                (strikethrough ? RichTextSpanFlags.Strikethrough : RichTextSpanFlags.NoStrikethrough);

    /// <summary>Sets or clears an explicit tabular-figures (<c>tnum</c>) override on this span.</summary>
    public void SetTabularNums(bool tabularNums) =>
        Flags = (Flags & ~(RichTextSpanFlags.TabularNumsSet | RichTextSpanFlags.TabularNumsValue)) |
                (tabularNums ? RichTextSpanFlags.TabularNums : RichTextSpanFlags.NormalNums);

    /// <inheritdoc />
    public readonly bool Equals(RichTextSpan other) =>
        ByteStart == other.ByteStart &&
        ByteLength == other.ByteLength &&
        Color.Equals(other.Color) &&
        BitConverter.SingleToInt32Bits(FontSize) == BitConverter.SingleToInt32Bits(other.FontSize) &&
        BitConverter.SingleToInt32Bits(LetterSpacingPx) == BitConverter.SingleToInt32Bits(other.LetterSpacingPx) &&
        FontWeight == other.FontWeight &&
        FontFamilyId == other.FontFamilyId &&
        Flags == other.Flags &&
        LinkId == other.LinkId;

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is RichTextSpan other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode() =>
        HashCode.Combine(ByteStart, ByteLength, Color, FontSize, FontWeight, FontFamilyId, Flags, LinkId);

    /// <summary>Value equality.</summary>
    public static bool operator ==(in RichTextSpan left, in RichTextSpan right) => left.Equals(right);

    /// <summary>Value inequality.</summary>
    public static bool operator !=(in RichTextSpan left, in RichTextSpan right) => !left.Equals(right);
}

/// <summary>
/// Blittable behind-text selection highlight descriptor (<c>24</c> bytes, align <c>4</c>) matching
/// <c>ravia_native::abi_m5a::SelectionHighlight</c>. Byte offsets are node-relative.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct SelectionHighlight : IEquatable<SelectionHighlight>
{
    /// <summary>Target <see cref="ElementNode"/> index in the active half-arena (offset <c>0</c>).</summary>
    public uint TargetNodeIndex;

    /// <summary>Node-relative inclusive start UTF-8 byte offset (offset <c>4</c>).</summary>
    public uint StartByte;

    /// <summary>Node-relative exclusive end UTF-8 byte offset (offset <c>8</c>).</summary>
    public uint EndByte;

    /// <summary>Translucent highlight fill color token (offset <c>12</c>).</summary>
    public ColorToken Color;

    /// <summary>Reserved alignment padding (<c>0</c>, offset <c>20</c>).</summary>
    public uint Reserved;

    /// <summary>Creates a new behind-text selection highlight.</summary>
    public SelectionHighlight(uint targetNodeIndex, uint startByte, uint endByte, ColorToken color)
    {
        TargetNodeIndex = targetNodeIndex;
        StartByte = startByte;
        EndByte = endByte;
        Color = color;
        Reserved = 0;
    }

    /// <inheritdoc />
    public readonly bool Equals(SelectionHighlight other) =>
        TargetNodeIndex == other.TargetNodeIndex &&
        StartByte == other.StartByte &&
        EndByte == other.EndByte &&
        Color.Equals(other.Color) &&
        Reserved == other.Reserved;

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is SelectionHighlight other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode() =>
        HashCode.Combine(TargetNodeIndex, StartByte, EndByte, Color, Reserved);

    /// <summary>Value equality.</summary>
    public static bool operator ==(in SelectionHighlight left, in SelectionHighlight right) => left.Equals(right);

    /// <summary>Value inequality.</summary>
    public static bool operator !=(in SelectionHighlight left, in SelectionHighlight right) => !left.Equals(right);
}

/// <summary>Field mask for lossless partial merging of <see cref="NodeExtPatch"/>.</summary>
[Flags]
public enum NodeExtPatchMask : ushort
{
    /// <summary>No extended typography fields specified.</summary>
    None = 0,

    /// <summary>Overrides <see cref="NodeExt.FontFamilyId"/>.</summary>
    FontFamilyId = 1 << 0,

    /// <summary>Overrides <see cref="NodeExt.IsItalic"/>.</summary>
    Italic = 1 << 1,

    /// <summary>Overrides <see cref="NodeExt.IsTabularNums"/>.</summary>
    TabularNums = 1 << 2,

    /// <summary>Overrides <see cref="NodeExt.IgnoreTextScale"/>.</summary>
    IgnoreTextScale = 1 << 3,

    /// <summary>Overrides <see cref="NodeExt.TextAlign"/>.</summary>
    TextAlign = 1 << 4,

    /// <summary>Overrides <see cref="NodeExt.TextOverflow"/>.</summary>
    TextOverflow = 1 << 5,

    /// <summary>Overrides <see cref="NodeExt.IsUnderline"/>.</summary>
    Underline = 1 << 6,

    /// <summary>Overrides <see cref="NodeExt.IsStrikethrough"/>.</summary>
    Strikethrough = 1 << 7,

    /// <summary>Overrides <see cref="NodeExt.LetterSpacingPx"/>.</summary>
    LetterSpacingPx = 1 << 8,

    /// <summary>Overrides <see cref="NodeExt.CustomAspectRatio"/> (and <see cref="NodeExtFlags.HasCustomAspectRatio"/>).</summary>
    CustomAspectRatio = 1 << 9,

    /// <summary>Overrides <see cref="NodeExt.CursorStyle"/>.</summary>
    CursorStyle = 1 << 10,
}

/// <summary>
/// Compact zero-GC partial override patch for <see cref="NodeExt"/> fields carried inside
/// <see cref="StyleOverride"/> (<c>StyleOverrideMask.NodeExt</c>).
/// </summary>
public struct NodeExtPatch : IEquatable<NodeExtPatch>
{
    /// <summary>Mask of explicitly specified <see cref="NodeExt"/> fields.</summary>
    public NodeExtPatchMask Mask;

    /// <summary>Font family alias ID value.</summary>
    public ushort FontFamilyId;

    /// <summary>Boolean/enum flag values.</summary>
    public NodeExtFlags Flags;

    /// <summary>Extra letter spacing in logical pixels.</summary>
    public float LetterSpacingPx;

    /// <summary>Custom float aspect ratio (<c>&gt; 0</c> when <see cref="NodeExtFlags.HasCustomAspectRatio"/> is set, <c>0</c> to clear).</summary>
    public float CustomAspectRatio;

    /// <summary>Creates a <see cref="NodeExtPatch"/> with explicit mask and field values.</summary>
    public NodeExtPatch(
        NodeExtPatchMask mask,
        ushort fontFamilyId,
        NodeExtFlags flags,
        float letterSpacingPx,
        float customAspectRatio = 0f)
    {
        Mask = mask;
        FontFamilyId = fontFamilyId;
        Flags = flags;
        LetterSpacingPx = letterSpacingPx;
        CustomAspectRatio = customAspectRatio;
    }

    /// <summary>True when at least one field is specified.</summary>
    public readonly bool HasAny => Mask != NodeExtPatchMask.None;

    /// <summary>Applies only masked fields onto <paramref name="target"/> with 0 B GC.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly void ApplyTo(ref NodeExt target)
    {
        NodeExtPatchMask m = Mask;
        if (m == NodeExtPatchMask.None)
        {
            return;
        }

        if ((m & NodeExtPatchMask.FontFamilyId) != 0)
        {
            target.FontFamilyId = FontFamilyId;
        }

        if ((m & NodeExtPatchMask.Italic) != 0)
        {
            target.IsItalic = (Flags & NodeExtFlags.Italic) != 0;
        }

        if ((m & NodeExtPatchMask.TabularNums) != 0)
        {
            target.IsTabularNums = (Flags & NodeExtFlags.TabularNums) != 0;
        }

        if ((m & NodeExtPatchMask.IgnoreTextScale) != 0)
        {
            target.IgnoreTextScale = (Flags & NodeExtFlags.IgnoreTextScale) != 0;
        }

        if ((m & NodeExtPatchMask.TextAlign) != 0)
        {
            target.Flags = (target.Flags & ~NodeExtFlags.TextAlignMask) | (Flags & NodeExtFlags.TextAlignMask);
        }

        if ((m & NodeExtPatchMask.TextOverflow) != 0)
        {
            target.Flags = (target.Flags & ~NodeExtFlags.TextOverflowMask) | (Flags & NodeExtFlags.TextOverflowMask);
        }

        if ((m & NodeExtPatchMask.Underline) != 0)
        {
            target.IsUnderline = (Flags & NodeExtFlags.Underline) != 0;
        }

        if ((m & NodeExtPatchMask.Strikethrough) != 0)
        {
            target.IsStrikethrough = (Flags & NodeExtFlags.Strikethrough) != 0;
        }

        if ((m & NodeExtPatchMask.LetterSpacingPx) != 0)
        {
            target.LetterSpacingPx = LetterSpacingPx;
        }

        if ((m & NodeExtPatchMask.CustomAspectRatio) != 0)
        {
            if ((Flags & NodeExtFlags.HasCustomAspectRatio) != 0 &&
                float.IsFinite(CustomAspectRatio) &&
                CustomAspectRatio > 0f)
            {
                target.CustomAspectRatio = CustomAspectRatio;
                target.Flags |= NodeExtFlags.HasCustomAspectRatio;
            }
            else
            {
                target.CustomAspectRatio = 0f;
                target.Flags &= ~NodeExtFlags.HasCustomAspectRatio;
            }
        }

        if ((m & NodeExtPatchMask.CursorStyle) != 0)
        {
            target.Flags = (target.Flags & ~NodeExtFlags.CursorStyleMask) | (Flags & NodeExtFlags.CursorStyleMask);
        }
    }

    /// <summary>Creates a patch setting <see cref="FontFamilyId"/>.</summary>
    public static NodeExtPatch ForFontFamily(ushort familyId) =>
        new(NodeExtPatchMask.FontFamilyId, familyId, NodeExtFlags.None, 0f);

    /// <summary>Creates a patch setting italic styling.</summary>
    public static NodeExtPatch ForItalic(bool italic) =>
        new(NodeExtPatchMask.Italic, 0, italic ? NodeExtFlags.Italic : NodeExtFlags.None, 0f);

    /// <summary>Creates a patch setting tabular figures (<c>tnum</c>).</summary>
    public static NodeExtPatch ForTabularNums(bool tabularNums) =>
        new(NodeExtPatchMask.TabularNums, 0, tabularNums ? NodeExtFlags.TabularNums : NodeExtFlags.None, 0f);

    /// <summary>Creates a patch setting OS text-scale opt-out.</summary>
    public static NodeExtPatch ForIgnoreTextScale(bool ignoreTextScale) =>
        new(NodeExtPatchMask.IgnoreTextScale, 0, ignoreTextScale ? NodeExtFlags.IgnoreTextScale : NodeExtFlags.None, 0f);

    /// <summary>Creates a patch setting horizontal <see cref="TextAlign"/>.</summary>
    public static NodeExtPatch ForTextAlign(TextAlign align) =>
        new(NodeExtPatchMask.TextAlign, 0, (NodeExtFlags)(((ushort)align & 0b11) << 3), 0f);

    /// <summary>Creates a patch setting <see cref="TextOverflow"/>.</summary>
    public static NodeExtPatch ForTextOverflow(TextOverflow overflow) =>
        new(NodeExtPatchMask.TextOverflow, 0, (NodeExtFlags)(((ushort)overflow & 0b11) << 5), 0f);

    /// <summary>Creates a patch setting underline text decoration.</summary>
    public static NodeExtPatch ForUnderline(bool underline) =>
        new(NodeExtPatchMask.Underline, 0, underline ? NodeExtFlags.Underline : NodeExtFlags.None, 0f);

    /// <summary>Creates a patch setting strikethrough text decoration.</summary>
    public static NodeExtPatch ForStrikethrough(bool strikethrough) =>
        new(NodeExtPatchMask.Strikethrough, 0, strikethrough ? NodeExtFlags.Strikethrough : NodeExtFlags.None, 0f);

    /// <summary>Creates a patch setting extra letter spacing in logical pixels.</summary>
    public static NodeExtPatch ForLetterSpacing(float letterSpacingPx) =>
        new(NodeExtPatchMask.LetterSpacingPx, 0, NodeExtFlags.None, letterSpacingPx);

    /// <summary>
    /// Creates a patch setting an arbitrary positive float aspect ratio (<c>width / height</c>),
    /// or clearing <see cref="NodeExtFlags.HasCustomAspectRatio"/> when <paramref name="ratio"/> is <c>null</c> or non-positive.
    /// </summary>
    public static NodeExtPatch ForCustomAspectRatio(float? ratio) =>
        ratio.HasValue && float.IsFinite(ratio.Value) && ratio.Value > 0f
            ? new(NodeExtPatchMask.CustomAspectRatio, 0, NodeExtFlags.HasCustomAspectRatio, 0f, ratio.Value)
            : new(NodeExtPatchMask.CustomAspectRatio, 0, NodeExtFlags.None, 0f, 0f);

    /// <summary>Creates a patch setting <see cref="NodeExt.CursorStyle"/>.</summary>
    public static NodeExtPatch ForCursorStyle(CursorStyle cursor) =>
        new(NodeExtPatchMask.CursorStyle, 0, (NodeExtFlags)(((ushort)cursor & 0b1111) << 12), 0f);

    /// <summary>Extracts the patched <see cref="Ravia.CursorStyle"/> encoded in <see cref="Flags"/>.</summary>
    public CursorStyle CursorStyle => (CursorStyle)(((ushort)Flags >> 12) & 0b1111);

    /// <summary>Merges <paramref name="overlay"/> on top of <paramref name="basePatch"/> losslessly.</summary>
    public static NodeExtPatch Merge(in NodeExtPatch basePatch, in NodeExtPatch overlay)
    {
        if (!overlay.HasAny)
        {
            return basePatch;
        }

        if (!basePatch.HasAny)
        {
            return overlay;
        }

        NodeExtPatch merged = basePatch;
        NodeExtPatchMask m = overlay.Mask;
        merged.Mask |= m;
        if ((m & NodeExtPatchMask.FontFamilyId) != 0)
        {
            merged.FontFamilyId = overlay.FontFamilyId;
        }

        if ((m & NodeExtPatchMask.Italic) != 0)
        {
            merged.Flags = (merged.Flags & ~NodeExtFlags.Italic) | (overlay.Flags & NodeExtFlags.Italic);
        }

        if ((m & NodeExtPatchMask.TabularNums) != 0)
        {
            merged.Flags = (merged.Flags & ~NodeExtFlags.TabularNums) | (overlay.Flags & NodeExtFlags.TabularNums);
        }

        if ((m & NodeExtPatchMask.IgnoreTextScale) != 0)
        {
            merged.Flags = (merged.Flags & ~NodeExtFlags.IgnoreTextScale) | (overlay.Flags & NodeExtFlags.IgnoreTextScale);
        }

        if ((m & NodeExtPatchMask.TextAlign) != 0)
        {
            merged.Flags = (merged.Flags & ~NodeExtFlags.TextAlignMask) | (overlay.Flags & NodeExtFlags.TextAlignMask);
        }

        if ((m & NodeExtPatchMask.TextOverflow) != 0)
        {
            merged.Flags = (merged.Flags & ~NodeExtFlags.TextOverflowMask) | (overlay.Flags & NodeExtFlags.TextOverflowMask);
        }

        if ((m & NodeExtPatchMask.Underline) != 0)
        {
            merged.Flags = (merged.Flags & ~NodeExtFlags.Underline) | (overlay.Flags & NodeExtFlags.Underline);
        }

        if ((m & NodeExtPatchMask.Strikethrough) != 0)
        {
            merged.Flags = (merged.Flags & ~NodeExtFlags.Strikethrough) | (overlay.Flags & NodeExtFlags.Strikethrough);
        }

        if ((m & NodeExtPatchMask.LetterSpacingPx) != 0)
        {
            merged.LetterSpacingPx = overlay.LetterSpacingPx;
        }

        if ((m & NodeExtPatchMask.CustomAspectRatio) != 0)
        {
            merged.Flags = (merged.Flags & ~NodeExtFlags.HasCustomAspectRatio) | (overlay.Flags & NodeExtFlags.HasCustomAspectRatio);
            merged.CustomAspectRatio = overlay.CustomAspectRatio;
        }

        if ((m & NodeExtPatchMask.CursorStyle) != 0)
        {
            merged.Flags = (merged.Flags & ~NodeExtFlags.CursorStyleMask) | (overlay.Flags & NodeExtFlags.CursorStyleMask);
        }

        return merged;
    }

    /// <inheritdoc />
    public readonly bool Equals(NodeExtPatch other) =>
        Mask == other.Mask &&
        FontFamilyId == other.FontFamilyId &&
        Flags == other.Flags &&
        BitConverter.SingleToInt32Bits(LetterSpacingPx) == BitConverter.SingleToInt32Bits(other.LetterSpacingPx) &&
        BitConverter.SingleToInt32Bits(CustomAspectRatio) == BitConverter.SingleToInt32Bits(other.CustomAspectRatio);

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is NodeExtPatch other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode() =>
        HashCode.Combine(
            Mask,
            FontFamilyId,
            Flags,
            BitConverter.SingleToInt32Bits(LetterSpacingPx),
            BitConverter.SingleToInt32Bits(CustomAspectRatio));

    /// <summary>Value equality.</summary>
    public static bool operator ==(in NodeExtPatch left, in NodeExtPatch right) => left.Equals(right);

    /// <summary>Value inequality.</summary>
    public static bool operator !=(in NodeExtPatch left, in NodeExtPatch right) => !left.Equals(right);
}
