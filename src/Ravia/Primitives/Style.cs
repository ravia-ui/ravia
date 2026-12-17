using System.Runtime.InteropServices;

namespace Ravia;

/// <summary>Flexbox main-axis layout direction.</summary>
public enum FlexDirection : byte
{
    /// <summary>Horizontal left-to-right flow.</summary>
    Row = 0,

    /// <summary>Vertical top-to-bottom flow.</summary>
    Column = 1,

    /// <summary>Horizontal right-to-left flow.</summary>
    RowReverse = 2,

    /// <summary>Vertical bottom-to-top flow.</summary>
    ColumnReverse = 3,
}

/// <summary>Flexbox main-axis alignment.</summary>
public enum JustifyContent : byte
{
    /// <summary>Pack items toward the start of the main axis.</summary>
    FlexStart = 0,

    /// <summary>Pack items toward the end of the main axis.</summary>
    FlexEnd = 1,

    /// <summary>Center items along the main axis.</summary>
    Center = 2,

    /// <summary>Distribute items evenly with first/last flush to edges.</summary>
    SpaceBetween = 3,

    /// <summary>Distribute items evenly with half-size spaces on edges.</summary>
    SpaceAround = 4,

    /// <summary>Distribute items with equal space between and around them.</summary>
    SpaceEvenly = 5,
}

/// <summary>Flexbox cross-axis alignment.</summary>
public enum AlignItems : byte
{
    /// <summary>Stretch children to fill the cross axis.</summary>
    Stretch = 0,

    /// <summary>Align children to the start of the cross axis.</summary>
    FlexStart = 1,

    /// <summary>Align children to the end of the cross axis.</summary>
    FlexEnd = 2,

    /// <summary>Center children along the cross axis.</summary>
    Center = 3,
}

/// <summary>Flexbox wrapping behavior.</summary>
public enum FlexWrap : byte
{
    /// <summary>Single line without wrapping.</summary>
    NoWrap = 0,

    /// <summary>Wrap onto multiple lines.</summary>
    Wrap = 1,

    /// <summary>Wrap onto multiple lines in reverse order.</summary>
    WrapReverse = 2,
}

/// <summary>Positioning strategy.</summary>
public enum PositionMode : byte
{
    /// <summary>Participate in normal Flexbox flow.</summary>
    Relative = 0,

    /// <summary>Position relative to the parent container via <see cref="Style.Inset"/>.</summary>
    Absolute = 1,
}

/// <summary>Container overflow clipping and scrolling mode.</summary>
public enum OverflowMode : byte
{
    /// <summary>Children may paint outside this container's bounds.</summary>
    Visible = 0,

    /// <summary>Children are clipped to this container's physical bounds in the GPU shader.</summary>
    Clip = 1,

    /// <summary>Children are clipped and scrollable along this axis.</summary>
    Scroll = 2,
}

/// <summary>Per-axis vertical overflow mode override on <see cref="Style.OverflowY"/>.</summary>
public enum OverflowAxis : byte
{
    /// <summary>Inherits <see cref="Style.Overflow"/>.</summary>
    Inherit = 0,

    /// <summary>Children may paint outside vertical bounds.</summary>
    Visible = 1,

    /// <summary>Children are clipped vertically.</summary>
    Clip = 2,

    /// <summary>Children are clipped and vertically scrollable.</summary>
    Scroll = 3,
}

/// <summary>Preferred anchor placement strategy for <see cref="StyleFlags.OverlayPortal"/> subtrees.</summary>
public enum OverlayPlacement : byte
{
    /// <summary>Default placement (<see cref="BottomStart"/>).</summary>
    None = 0,

    /// <summary>Below the anchor aligned to its leading (left) edge.</summary>
    BottomStart = 1,

    /// <summary>Below the anchor horizontally centered.</summary>
    BottomCenter = 2,

    /// <summary>Below the anchor aligned to its trailing (right) edge.</summary>
    BottomEnd = 3,

    /// <summary>Above the anchor aligned to its leading (left) edge.</summary>
    TopStart = 4,

    /// <summary>Above the anchor horizontally centered.</summary>
    TopCenter = 5,

    /// <summary>Above the anchor aligned to its trailing (right) edge.</summary>
    TopEnd = 6,

    /// <summary>To the left of the anchor vertically centered.</summary>
    LeftCenter = 7,

    /// <summary>To the right of the anchor vertically centered.</summary>
    RightCenter = 8,

    /// <summary>Centered inside the viewport.</summary>
    ViewportCenter = 9,

    /// <summary>Horizontally centered and docked to the bottom edge of the viewport (shifted up by <see cref="Style.OverlayOffsetPx"/>).</summary>
    ViewportBottom = 10,

    /// <summary>Anchored to an explicit viewport point (<see cref="Style.Inset"/> <c>Left</c>, <c>Top</c>) with 2-axis cursor flip and viewport clamping.</summary>
    ViewportPoint = 11,
}

/// <summary>Image fitting strategy inside a laid-out <c>&lt;Image&gt;</c> box (CSS <c>object-fit</c>).</summary>
public enum ImageFit : byte
{
    /// <summary>Stretch to fill the image box (CSS <c>object-fit: fill</c> default).</summary>
    Fill = 0,

    /// <summary>Scale uniformly to cover the box, cropping overflow symmetrically.</summary>
    Cover = 1,

    /// <summary>Scale uniformly to fit inside the box without cropping.</summary>
    Contain = 2,

    /// <summary>Render at natural logical size centered inside the box, clipped to bounds.</summary>
    None = 3,
}

/// <summary>Preferred Flexbox aspect ratio preset packed into <see cref="Style.Flags"/> bits <c>13..15</c>.</summary>
public enum AspectRatioPreset : byte
{
    /// <summary>Unconstrained (<c>aspect-auto</c>).</summary>
    None = 0,

    /// <summary>Square <c>1:1</c> (<c>aspect-square</c>).</summary>
    Square = 1,

    /// <summary>Widescreen <c>16:9</c> (<c>aspect-video</c>).</summary>
    Video = 2,

    /// <summary>Classic <c>4:3</c> photo ratio.</summary>
    Photo = 3,

    /// <summary>Vertical <c>9:16</c> portrait video ratio.</summary>
    Portrait = 4,
}

/// <summary>Bitflags modifying layout, overlay, text wrapping, and rendering behavior.</summary>
[Flags]
public enum StyleFlags : uint
{
    /// <summary>No flags set.</summary>
    None = 0,

    /// <summary>Relaxes HiDPI edge snapping during active motion animations.</summary>
    ActiveMotionNoSnap = 1u << 0,

    /// <summary>Hoists this subtree into the viewport overlay layer escaping ancestor clips.</summary>
    OverlayPortal = 1u << 1,

    /// <summary>Traps keyboard <c>Tab</c> traversal inside this overlay subtree.</summary>
    OverlayFocusTrap = 1u << 2,

    /// <summary>Dismisses this overlay when clicking outside the overlay and its anchor.</summary>
    OverlayDismissOnOutsideClick = 1u << 3,

    /// <summary>Occludes Pass-1 pointer hits underneath this overlay's bounds (set on <c>&lt;Popover&gt;</c>).</summary>
    OverlayOccludesPointer = 1u << 4,

    /// <summary>Disables line wrapping (<c>Wrap::None</c>, used by single-line <c>&lt;TextInput&gt;</c>).</summary>
    TextNoWrap = 1u << 5,

    /// <summary>3-bit bitmask storing <see cref="ImageFit"/> in bits <c>6..8</c>.</summary>
    ImageFitMask = 0b111u << 6,

    /// <summary>Bitmask encoding <see cref="ImageFit.Cover"/> inside <see cref="Style.Flags"/>.</summary>
    ImageFitCover = (uint)ImageFit.Cover << 6,

    /// <summary>Bitmask encoding <see cref="ImageFit.Contain"/> inside <see cref="Style.Flags"/>.</summary>
    ImageFitContain = (uint)ImageFit.Contain << 6,

    /// <summary>Bitmask encoding <see cref="ImageFit.None"/> inside <see cref="Style.Flags"/>.</summary>
    ImageFitNone = (uint)ImageFit.None << 6,

    /// <summary>Semantic accessibility role hint identifying a <c>&lt;Button&gt;</c> container.</summary>
    RoleButton = 1u << 9,

    /// <summary>Semantic accessibility role hint identifying a <c>&lt;TextInput&gt;</c> container.</summary>
    RoleTextInput = 1u << 10,

    /// <summary>Semantic accessibility role hint identifying a <c>&lt;ScrollView&gt;</c> viewport.</summary>
    RoleScrollArea = 1u << 11,

    /// <summary>Truncates overflowing single-line text with an ellipsis (<c>…</c>) when paired with <see cref="TextNoWrap"/>.</summary>
    TextEllipsis = 1u << 12,

    /// <summary>3-bit bitmask storing <see cref="AspectRatioPreset"/> in bits <c>13..15</c>.</summary>
    AspectRatioMask = 0b111u << 13,

    /// <summary>Bitmask encoding <see cref="AspectRatioPreset.Square"/> (<c>1:1</c>) inside <see cref="Style.Flags"/>.</summary>
    AspectRatioSquare = (uint)AspectRatioPreset.Square << 13,

    /// <summary>Bitmask encoding <see cref="AspectRatioPreset.Video"/> (<c>16:9</c>) inside <see cref="Style.Flags"/>.</summary>
    AspectRatioVideo = (uint)AspectRatioPreset.Video << 13,

    /// <summary>Bitmask encoding <see cref="AspectRatioPreset.Photo"/> (<c>4:3</c>) inside <see cref="Style.Flags"/>.</summary>
    AspectRatioPhoto = (uint)AspectRatioPreset.Photo << 13,

    /// <summary>Bitmask encoding <see cref="AspectRatioPreset.Portrait"/> (<c>9:16</c>) inside <see cref="Style.Flags"/>.</summary>
    AspectRatioPortrait = (uint)AspectRatioPreset.Portrait << 13,

    /// <summary>Removes this node and its entire subtree from layout, painting, hit-testing, focus, and accessibility (CSS <c>display: none</c>).</summary>
    DisplayNone = 1u << 16,

    /// <summary>Enables CSS Grid container layout (<c>display: grid</c>) using <c>taffy</c> CSS Grid.</summary>
    DisplayGrid = 1u << 17,

    /// <summary>Enables <c>repeat(auto-fit, minmax(minPx, 1fr))</c> columns when paired with <see cref="DisplayGrid"/>.</summary>
    GridAutoFit = 1u << 18,

    /// <summary>Indicates this grid item carries packed <see cref="Style.GridColSpan"/> / <see cref="Style.GridRowSpan"/> values inside <see cref="Style.FlexBasis"/>.</summary>
    GridItemSpan = 1u << 19,

    /// <summary>12-bit bitmask storing a 1-based <see cref="VisualEffect"/> side-table index (<c>0</c> = none, <c>1..4095</c>) in bits <c>20..31</c>.</summary>
    VisualEffectIndexMask = 0xFFF0_0000u,
}

/// <summary>
/// Blittable Flexbox, CSS Grid, typography, border, shadow, and overlay style descriptor (<c>212</c> bytes, align <c>4</c>).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public partial struct Style : IEquatable<Style>
{
    /// <summary>Flexbox main-axis direction.</summary>
    public FlexDirection Direction;

    /// <summary>Flexbox main-axis justification.</summary>
    public JustifyContent JustifyContent;

    /// <summary>Flexbox cross-axis alignment.</summary>
    public AlignItems AlignItems;

    /// <summary>Flexbox wrapping mode.</summary>
    public FlexWrap FlexWrap;

    /// <summary>Positioning mode (relative or absolute).</summary>
    public PositionMode Position;

    /// <summary>Overflow clipping mode.</summary>
    public OverflowMode Overflow;

    /// <summary>CSS font weight (e.g., 400 regular, 600 semibold, 700 bold).</summary>
    public ushort FontWeight;

    /// <summary>Preferred width.</summary>
    public Dimension Width;

    /// <summary>Preferred height.</summary>
    public Dimension Height;

    /// <summary>Minimum width constraint.</summary>
    public Dimension MinWidth;

    /// <summary>Minimum height constraint.</summary>
    public Dimension MinHeight;

    /// <summary>Maximum width constraint.</summary>
    public Dimension MaxWidth;

    /// <summary>Maximum height constraint.</summary>
    public Dimension MaxHeight;

    /// <summary>Inner padding in logical pixels.</summary>
    public Edges Padding;

    /// <summary>Outer margin in logical pixels.</summary>
    public Edges Margin;

    /// <summary>Position inset in logical pixels (<see cref="Edges.Auto"/> by default).</summary>
    public Edges Inset;

    /// <summary>Flex grow factor.</summary>
    public float FlexGrow;

    /// <summary>Flex shrink factor.</summary>
    public float FlexShrink;

    /// <summary>Flex basis dimension.</summary>
    public Dimension FlexBasis;

    /// <summary>Row gap between children in logical pixels.</summary>
    public float GapRow;

    /// <summary>Column gap between children in logical pixels.</summary>
    public float GapColumn;

    /// <summary>Per-corner border radii in logical pixels.</summary>
    public Corners BorderRadius;

    /// <summary>Uniform border thickness in logical pixels.</summary>
    public float BorderWidth;

    /// <summary>Font size in logical pixels.</summary>
    public float FontSize;

    /// <summary>Line height in logical pixels (<c>0</c> = auto <c>1.35 × FontSize</c>).</summary>
    public float LineHeight;

    /// <summary>Additional rendering flags.</summary>
    public StyleFlags Flags;

    /// <summary>Background fill color token.</summary>
    public ColorToken Background;

    /// <summary>Border stroke color token.</summary>
    public ColorToken BorderColor;

    /// <summary>Text foreground color token.</summary>
    public ColorToken TextColor;

    /// <summary>Drop shadow horizontal offset in logical pixels.</summary>
    public float ShadowOffsetX;

    /// <summary>Drop shadow vertical offset in logical pixels.</summary>
    public float ShadowOffsetY;

    /// <summary>Drop shadow blur radius in logical pixels.</summary>
    public float ShadowBlur;

    /// <summary>Drop shadow spread radius in logical pixels.</summary>
    public float ShadowSpread;

    /// <summary>Drop shadow color token.</summary>
    public ColorToken ShadowColor;

    /// <summary>Per-axis vertical overflow override (<see cref="OverflowAxis.Inherit"/> uses <see cref="Overflow"/>).</summary>
    public OverflowAxis OverflowY;

    /// <summary>Preferred anchor placement when <see cref="StyleFlags.OverlayPortal"/> is set.</summary>
    public OverlayPlacement OverlayPlacement;

    /// <summary>Signed logical pixel offset between an overlay and its anchor box.</summary>
    public short OverlayOffsetPx;

    /// <summary>Effective horizontal overflow mode.</summary>
    public readonly OverflowMode EffectiveOverflowX => Overflow switch
    {
        OverflowMode.Clip => OverflowMode.Clip,
        OverflowMode.Scroll => OverflowMode.Scroll,
        _ => OverflowMode.Visible,
    };

    /// <summary>Effective vertical overflow mode.</summary>
    public readonly OverflowMode EffectiveOverflowY => OverflowY switch
    {
        OverflowAxis.Visible => OverflowMode.Visible,
        OverflowAxis.Clip => OverflowMode.Clip,
        OverflowAxis.Scroll => OverflowMode.Scroll,
        _ => EffectiveOverflowX,
    };

    /// <summary>Gets or sets the packed <see cref="Ravia.ImageFit"/> mode inside <see cref="Flags"/> bits <c>6..8</c>.</summary>
    public ImageFit ImageFit
    {
        readonly get
        {
            uint raw = ((uint)Flags & (uint)StyleFlags.ImageFitMask) >> 6;
            return raw <= (uint)ImageFit.None ? (ImageFit)raw : ImageFit.Fill;
        }
        set => Flags = (StyleFlags)(((uint)Flags & ~(uint)StyleFlags.ImageFitMask) | (((uint)value & 0b111u) << 6));
    }

    /// <summary>Gets or sets whether this node uses CSS <c>display: none</c> (<see cref="StyleFlags.DisplayNone"/>).</summary>
    public bool IsDisplayNone
    {
        readonly get => (Flags & StyleFlags.DisplayNone) != 0;
        set => Flags = value ? Flags | StyleFlags.DisplayNone : Flags & ~StyleFlags.DisplayNone;
    }

    /// <summary>Bit shift of the 12-bit 1-based <see cref="VisualEffect"/> side-table index inside <see cref="Flags"/>.</summary>
    public const int VisualEffectIndexShift = 20;

    /// <summary>Gets or sets the 12-bit 1-based <see cref="VisualEffect"/> side-table index (<c>0</c> = none, <c>1..4095</c>) inside <see cref="Flags"/> bits <c>20..31</c>.</summary>
    public uint VisualEffectIndex
    {
        readonly get => ((uint)Flags & (uint)StyleFlags.VisualEffectIndexMask) >> VisualEffectIndexShift;
        set => Flags = (StyleFlags)(((uint)Flags & ~(uint)StyleFlags.VisualEffectIndexMask) | ((value & 0xFFFu) << VisualEffectIndexShift));
    }

    /// <summary>Gets or sets the packed <see cref="Ravia.AspectRatioPreset"/> inside <see cref="Flags"/> bits <c>13..15</c>.</summary>
    public AspectRatioPreset AspectRatio
    {
        readonly get
        {
            uint raw = ((uint)Flags & (uint)StyleFlags.AspectRatioMask) >> 13;
            return raw <= (uint)AspectRatioPreset.Portrait ? (AspectRatioPreset)raw : AspectRatioPreset.None;
        }
        set => Flags = (StyleFlags)(((uint)Flags & ~(uint)StyleFlags.AspectRatioMask) | (((uint)value & 0b111u) << 13));
    }

    /// <summary>
    /// Returns the canonical default style with <see cref="Inset"/> set to <see cref="Edges.Auto"/>
    /// and <see cref="FlexShrink"/> set to <c>1</c>.
    /// </summary>
    public static Style Default => new()
    {
        Direction = FlexDirection.Row,
        JustifyContent = JustifyContent.FlexStart,
        AlignItems = AlignItems.Stretch,
        FlexWrap = FlexWrap.NoWrap,
        Position = PositionMode.Relative,
        Overflow = OverflowMode.Visible,
        FontWeight = 400,
        Width = Dimension.Auto,
        Height = Dimension.Auto,
        MinWidth = Dimension.Auto,
        MinHeight = Dimension.Auto,
        MaxWidth = Dimension.Auto,
        MaxHeight = Dimension.Auto,
        Padding = Edges.Zero,
        Margin = Edges.Zero,
        Inset = Edges.Auto,
        FlexGrow = 0f,
        FlexShrink = 1f,
        FlexBasis = Dimension.Auto,
        GapRow = 0f,
        GapColumn = 0f,
        BorderRadius = Corners.Zero,
        BorderWidth = 0f,
        FontSize = 14f,
        LineHeight = 0f,
        Flags = StyleFlags.None,
        Background = ColorToken.Transparent,
        BorderColor = ColorToken.Transparent,
        TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        ShadowOffsetX = 0f,
        ShadowOffsetY = 0f,
        ShadowBlur = 0f,
        ShadowSpread = 0f,
        ShadowColor = ColorToken.Transparent,
        OverflowY = OverflowAxis.Inherit,
        OverlayPlacement = OverlayPlacement.None,
        OverlayOffsetPx = 0,
    };

    /// <inheritdoc />
    public readonly bool Equals(Style other) =>
        Direction == other.Direction &&
        JustifyContent == other.JustifyContent &&
        AlignItems == other.AlignItems &&
        FlexWrap == other.FlexWrap &&
        Position == other.Position &&
        Overflow == other.Overflow &&
        FontWeight == other.FontWeight &&
        Width.Equals(other.Width) &&
        Height.Equals(other.Height) &&
        MinWidth.Equals(other.MinWidth) &&
        MinHeight.Equals(other.MinHeight) &&
        MaxWidth.Equals(other.MaxWidth) &&
        MaxHeight.Equals(other.MaxHeight) &&
        Padding.Equals(other.Padding) &&
        Margin.Equals(other.Margin) &&
        Inset.Equals(other.Inset) &&
        BitConverter.SingleToInt32Bits(FlexGrow) == BitConverter.SingleToInt32Bits(other.FlexGrow) &&
        BitConverter.SingleToInt32Bits(FlexShrink) == BitConverter.SingleToInt32Bits(other.FlexShrink) &&
        FlexBasis.Equals(other.FlexBasis) &&
        BitConverter.SingleToInt32Bits(GapRow) == BitConverter.SingleToInt32Bits(other.GapRow) &&
        BitConverter.SingleToInt32Bits(GapColumn) == BitConverter.SingleToInt32Bits(other.GapColumn) &&
        BorderRadius.Equals(other.BorderRadius) &&
        BitConverter.SingleToInt32Bits(BorderWidth) == BitConverter.SingleToInt32Bits(other.BorderWidth) &&
        BitConverter.SingleToInt32Bits(FontSize) == BitConverter.SingleToInt32Bits(other.FontSize) &&
        BitConverter.SingleToInt32Bits(LineHeight) == BitConverter.SingleToInt32Bits(other.LineHeight) &&
        Flags == other.Flags &&
        Background.Equals(other.Background) &&
        BorderColor.Equals(other.BorderColor) &&
        TextColor.Equals(other.TextColor) &&
        BitConverter.SingleToInt32Bits(ShadowOffsetX) == BitConverter.SingleToInt32Bits(other.ShadowOffsetX) &&
        BitConverter.SingleToInt32Bits(ShadowOffsetY) == BitConverter.SingleToInt32Bits(other.ShadowOffsetY) &&
        BitConverter.SingleToInt32Bits(ShadowBlur) == BitConverter.SingleToInt32Bits(other.ShadowBlur) &&
        BitConverter.SingleToInt32Bits(ShadowSpread) == BitConverter.SingleToInt32Bits(other.ShadowSpread) &&
        ShadowColor.Equals(other.ShadowColor) &&
        OverflowY == other.OverflowY &&
        OverlayPlacement == other.OverlayPlacement &&
        OverlayOffsetPx == other.OverlayOffsetPx;

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is Style other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode()
    {
        HashCode hash = default;
        hash.Add(Direction);
        hash.Add(JustifyContent);
        hash.Add(AlignItems);
        hash.Add(FlexWrap);
        hash.Add(Position);
        hash.Add(Overflow);
        hash.Add(FontWeight);
        hash.Add(Width);
        hash.Add(Height);
        hash.Add(MinWidth);
        hash.Add(MinHeight);
        hash.Add(MaxWidth);
        hash.Add(MaxHeight);
        hash.Add(Padding);
        hash.Add(Margin);
        hash.Add(Inset);
        hash.Add(BitConverter.SingleToInt32Bits(FlexGrow));
        hash.Add(BitConverter.SingleToInt32Bits(FlexShrink));
        hash.Add(FlexBasis);
        hash.Add(BitConverter.SingleToInt32Bits(GapRow));
        hash.Add(BitConverter.SingleToInt32Bits(GapColumn));
        hash.Add(BorderRadius);
        hash.Add(BitConverter.SingleToInt32Bits(BorderWidth));
        hash.Add(BitConverter.SingleToInt32Bits(FontSize));
        hash.Add(BitConverter.SingleToInt32Bits(LineHeight));
        hash.Add(Flags);
        hash.Add(Background);
        hash.Add(BorderColor);
        hash.Add(TextColor);
        hash.Add(BitConverter.SingleToInt32Bits(ShadowOffsetX));
        hash.Add(BitConverter.SingleToInt32Bits(ShadowOffsetY));
        hash.Add(BitConverter.SingleToInt32Bits(ShadowBlur));
        hash.Add(BitConverter.SingleToInt32Bits(ShadowSpread));
        hash.Add(ShadowColor);
        hash.Add(OverflowY);
        hash.Add(OverlayPlacement);
        hash.Add(OverlayOffsetPx);
        return hash.ToHashCode();
    }

    /// <summary>Equality operator.</summary>
    public static bool operator ==(Style left, Style right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(Style left, Style right) => !left.Equals(right);
}

/// <summary>
/// Zero-GC compile-time overload helpers invoked by <c>Ravia.Compiler</c> for dynamic <c>Style="@expr"</c>
/// attributes, supporting both partial <see cref="StyleOverride"/> merging and full <see cref="Style"/> replacement.
/// </summary>
public static class RaviaStyleMerge
{
    /// <summary>Merges only the masked fields of <paramref name="dynamicStyle"/> onto <paramref name="target"/> (0 B GC).</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public static void Apply(ref Style target, in StyleOverride dynamicStyle) =>
        dynamicStyle.ApplyTo(ref target);

    /// <summary>Replaces <paramref name="target"/> with <paramref name="dynamicStyle"/> (0 B GC).</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public static void Apply(ref Style target, in Style dynamicStyle) =>
        target = dynamicStyle;

    /// <summary>
    /// Merges masked style and <see cref="VisualEffect"/> fields of <paramref name="dynamicStyle"/> onto
    /// <paramref name="target"/> and <paramref name="effect"/> (0 B GC).
    /// </summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public static void Apply(
        ref Style target,
        ref VisualEffect effect,
        ref bool hasEffect,
        in StyleOverride dynamicStyle)
    {
        dynamicStyle.ApplyTo(ref target);
        if (dynamicStyle.HasVisualEffect)
        {
            dynamicStyle.ApplyVisualEffectTo(ref effect);
            hasEffect = true;
        }
    }

    /// <summary>
    /// Replaces <paramref name="target"/> with <paramref name="dynamicStyle"/> while preserving any
    /// <c>Class</c>-derived <paramref name="effect"/> (0 B GC).
    /// </summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public static void Apply(
        ref Style target,
        ref VisualEffect effect,
        ref bool hasEffect,
        in Style dynamicStyle)
    {
        _ = effect;
        _ = hasEffect;
        target = dynamicStyle;
    }

    /// <summary>Merges masked <see cref="NodeExt"/> typography fields of <paramref name="dynamicStyle"/> onto <paramref name="target"/> (0 B GC).</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public static void ApplyNodeExt(ref NodeExt target, in StyleOverride dynamicStyle) =>
        dynamicStyle.ApplyNodeExtTo(ref target);

    /// <summary>No-op overload for plain <see cref="Style"/> values (0 B GC).</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public static void ApplyNodeExt(ref NodeExt target, in Style dynamicStyle)
    {
        _ = target;
        _ = dynamicStyle;
    }

    /// <summary>
    /// Attaches element-local custom aspect ratio and/or gradient overrides from <paramref name="dynamicStyle"/>
    /// onto <paramref name="nodeIndex"/> inside <paramref name="builder"/> (0 B GC).
    /// </summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public static void ApplyNodeVisuals(
        ref FrameBuilder builder,
        uint nodeIndex,
        in StyleOverride dynamicStyle,
        bool applyEffects = true)
    {
        if (nodeIndex == ElementNode.NoneIndex)
        {
            return;
        }

        bool hasAr = (dynamicStyle.NodeExt.Mask & NodeExtPatchMask.CustomAspectRatio) != 0;
        float arVal = hasAr && (dynamicStyle.NodeExt.Flags & NodeExtFlags.HasCustomAspectRatio) != 0
            ? dynamicStyle.NodeExt.CustomAspectRatio
            : 0f;
        bool hasGrad = dynamicStyle.HasGradient;
        bool clearGrad = hasGrad && dynamicStyle.GradientCleared;
        bool hasCursor = (dynamicStyle.NodeExt.Mask & NodeExtPatchMask.CursorStyle) != 0;
        if (hasAr || hasGrad || hasCursor)
        {
            GradientSpec g = hasGrad && !clearGrad ? dynamicStyle.Gradient : GradientSpec.None;
            builder.AttachNodeVisuals(
                nodeIndex,
                arVal,
                hasAr,
                in g,
                hasGrad && !clearGrad,
                clearGrad,
                dynamicStyle.NodeExt.CursorStyle,
                hasCursor);
        }

        if (applyEffects && dynamicStyle.HasEffects)
        {
            builder.ApplyStyleOverrideEffects(nodeIndex, in dynamicStyle);
        }
    }

    /// <summary>No-op overload for plain <see cref="Style"/> values (0 B GC).</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public static void ApplyNodeVisuals(
        ref FrameBuilder builder,
        uint nodeIndex,
        in Style dynamicStyle,
        bool applyEffects = true)
    {
        _ = builder;
        _ = nodeIndex;
        _ = dynamicStyle;
        _ = applyEffects;
    }

    /// <summary>
    /// Applies M6c backdrop, foreground blur, multi-shadow, and ring effects from <paramref name="dynamicStyle"/>
    /// onto <paramref name="nodeIndex"/> in CSS cascade order (after Class base/responsive, before interactive variants).
    /// </summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public static void ApplyNodeEffects(ref FrameBuilder builder, uint nodeIndex, in StyleOverride dynamicStyle)
    {
        if (nodeIndex != ElementNode.NoneIndex && dynamicStyle.HasEffects)
        {
            builder.ApplyStyleOverrideEffects(nodeIndex, in dynamicStyle);
        }
    }

    /// <summary>No-op overload for plain <see cref="Style"/> values (0 B GC).</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public static void ApplyNodeEffects(ref FrameBuilder builder, uint nodeIndex, in Style dynamicStyle)
    {
        _ = builder;
        _ = nodeIndex;
        _ = dynamicStyle;
    }

    /// <summary>
    /// Applies M7a directionality, physical text alignment, and per-side border overrides from
    /// <paramref name="dynamicStyle"/> onto <paramref name="nodeIndex"/> in CSS cascade order (0 B GC).
    /// </summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public static void ApplyNodeLayout(ref FrameBuilder builder, uint nodeIndex, in StyleOverride dynamicStyle)
    {
        if (nodeIndex != ElementNode.NoneIndex)
        {
            builder.ApplyStyleOverrideLayout(nodeIndex, in dynamicStyle);
        }
    }

    /// <summary>
    /// Clears any base per-side border override when a full <see cref="Style"/> replacement sets uniform
    /// <see cref="Style.BorderWidth"/>, preserving directionality and alignment metadata (0 B GC).
    /// </summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public static void ApplyNodeLayout(ref FrameBuilder builder, uint nodeIndex, in Style dynamicStyle)
    {
        _ = dynamicStyle;
        if (nodeIndex != ElementNode.NoneIndex)
        {
            builder.ClearNodePerSideBorders(nodeIndex);
        }
    }

    /// <summary>
    /// Applies M13 Tier-1 visual-FX overrides (Liquid/Fluted Glass, Inner Shadow, Dither/Grain, Shimmer,
    /// Ring Glow) from <paramref name="dynamicStyle"/> onto <paramref name="nodeIndex"/> (0 B GC).
    /// </summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public static void ApplyNodeFx(ref FrameBuilder builder, uint nodeIndex, in StyleOverride dynamicStyle)
    {
        if (nodeIndex != ElementNode.NoneIndex && dynamicStyle.HasFxPatch)
        {
            builder.ApplyStyleOverrideFx(nodeIndex, in dynamicStyle);
        }
    }

    /// <summary>No-op overload for plain <see cref="Style"/> values (0 B GC).</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public static void ApplyNodeFx(ref FrameBuilder builder, uint nodeIndex, in Style dynamicStyle)
    {
        _ = builder;
        _ = nodeIndex;
        _ = dynamicStyle;
    }
}
