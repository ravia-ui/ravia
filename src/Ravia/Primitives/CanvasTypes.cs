using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Ravia;

/// <summary>
/// Portable desktop mouse pointer cursor shape packed into bits <c>12..15</c> of <see cref="NodeExt.Flags"/>
/// (<c>0</c> = inherit/default; triggers 0 <c>taffy</c> relayouts).
/// </summary>
public enum CursorStyle : byte
{
    /// <summary>Inherit cursor from nearest explicit ancestor, or resolve implicit control defaults.</summary>
    Auto = 0,

    /// <summary>Standard system arrow pointer (<c>cursor-default</c>).</summary>
    Default = 1,

    /// <summary>Pointing hand cursor for interactive links and buttons (<c>cursor-pointer</c>).</summary>
    Pointer = 2,

    /// <summary>I-beam text selection cursor (<c>cursor-text</c>).</summary>
    Text = 3,

    /// <summary>Open hand indicating a grabbable/draggable item (<c>cursor-grab</c>).</summary>
    Grab = 4,

    /// <summary>Closed hand indicating an active drag or pan (<c>cursor-grabbing</c>).</summary>
    Grabbing = 5,

    /// <summary>Omnidirectional move cursor (<c>cursor-move</c>).</summary>
    Move = 6,

    /// <summary>Precision crosshair cursor for studio canvas / drawing tools (<c>cursor-crosshair</c>).</summary>
    Crosshair = 7,

    /// <summary>Prohibited / drop-rejected cursor (<c>cursor-not-allowed</c>).</summary>
    NotAllowed = 8,

    /// <summary>Horizontal east-west resize cursor (<c>cursor-ew-resize</c>).</summary>
    ResizeEw = 9,

    /// <summary>Vertical north-south resize cursor (<c>cursor-ns-resize</c>).</summary>
    ResizeNs = 10,

    /// <summary>Diagonal NW-SE resize cursor (<c>cursor-nwse-resize</c>).</summary>
    ResizeNwse = 11,

    /// <summary>Diagonal NE-SW resize cursor (<c>cursor-nesw-resize</c>).</summary>
    ResizeNesw = 12,
}

/// <summary>Operation discriminant for <see cref="CanvasCommand.Op"/> matching <c>ravia_native::abi_m5b1::CANVAS_OP_*</c>.</summary>
public enum CanvasOp : byte
{
    /// <summary>Inactive / empty command.</summary>
    None = 0,

    /// <summary>Rounded or sharp rectangle with optional fill and/or stroke.</summary>
    Rect = 1,

    /// <summary>Oval, ellipse, or circle/pin with optional fill and/or stroke.</summary>
    Oval = 2,

    /// <summary>Solid line segment with butt or round caps.</summary>
    Line = 3,

    /// <summary>Dashed line segment with optional contrast halo.</summary>
    DashedLine = 4,

    /// <summary>Dashed rounded-rectangle perimeter outline with optional contrast halo.</summary>
    DashedRect = 5,

    /// <summary>Stroked polyline referencing a slice of <see cref="CanvasPoint"/> entries.</summary>
    Polyline = 6,

    /// <summary>Sub-rectangle image blit referencing a resident <see cref="ImageHandle"/>.</summary>
    ImageRect = 7,

    /// <summary>Pushes a local axis-aligned clip rectangle onto the canvas clip stack.</summary>
    PushClipRect = 8,

    /// <summary>Pushes a local asymmetric rounded clip rectangle onto the canvas clip stack.</summary>
    PushClipRoundedRect = 9,

    /// <summary>Pops the innermost clip rectangle or rounded clip from the canvas clip stack.</summary>
    PopClip = 10,

    /// <summary>Filled and/or stroked vector Bezier path referencing verb packets in <c>CanvasPoints</c>.</summary>
    Path = 11,

    /// <summary>Direct UTF-8 text draw inside <c>&lt;Canvas&gt;</c> using the BiDi / OS-fallback glyph atlas.</summary>
    Text = 12,

    /// <summary>Pushes a canvas-local 2D affine transform (<c>[m00, m01, m10, m11, tx, ty]</c>) onto the transform stack.</summary>
    PushTransform = 13,

    /// <summary>Pops the innermost canvas-local 2D affine transform from the transform stack.</summary>
    PopTransform = 14,
}

/// <summary>Hardware single-pass premultiplied blend mode supported across all <c>&lt;Canvas&gt;</c> primitives.</summary>
public enum CanvasBlendMode : byte
{
    /// <summary>Standard Porter-Duff source-over alpha blending (<c>0</c>).</summary>
    SrcOver = 0,

    /// <summary>Premultiplied multiply blend (<c>Dst * Src + Dst * (1 - SrcA)</c>, <c>1</c>).</summary>
    Multiply = 1,

    /// <summary>Premultiplied screen blend (<c>Src + Dst * (1 - Src)</c>, <c>2</c>).</summary>
    Screen = 2,

    /// <summary>Additive linear dodge / plus blend (<c>Src + Dst</c>, <c>3</c>).</summary>
    Plus = 3,
}

/// <summary>Fill winding rule for <see cref="CanvasOp.Path"/> rasterization.</summary>
public enum CanvasFillRule : byte
{
    /// <summary>Non-zero winding fill rule (<c>0</c>).</summary>
    NonZero = 0,

    /// <summary>Even-odd parity fill rule (<c>1</c>).</summary>
    EvenOdd = 1,
}

/// <summary>Stroke endpoint cap style for <see cref="CanvasOp.Path"/>.</summary>
public enum CanvasLineCap : byte
{
    /// <summary>Flat butt cap ending cleanly at the path endpoint (<c>0</c>).</summary>
    Butt = 0,

    /// <summary>Semicircular round cap extending by half the stroke width (<c>1</c>).</summary>
    Round = 1,

    /// <summary>Square cap extending past the endpoint by half the stroke width (<c>2</c>).</summary>
    Square = 2,
}

/// <summary>Stroke corner join style for <see cref="CanvasOp.Path"/>.</summary>
public enum CanvasLineJoin : byte
{
    /// <summary>Sharp miter join clipped by <c>miterLimit</c> (<c>0</c>).</summary>
    Miter = 0,

    /// <summary>Circular arc join (<c>1</c>).</summary>
    Round = 1,

    /// <summary>Flat beveled join (<c>2</c>).</summary>
    Bevel = 2,
}

/// <summary>Wire verb tags stored in <see cref="CanvasPoint.X"/> (with <c>Y == 0</c>) for <see cref="CanvasOp.Path"/>.</summary>
public enum CanvasPathVerb : byte
{
    /// <summary>Start a new subpath at <c>(x, y)</c> (<c>1</c> trailing point).</summary>
    MoveTo = 1,

    /// <summary>Draw a straight line segment to <c>(x, y)</c> (<c>1</c> trailing point).</summary>
    LineTo = 2,

    /// <summary>Draw a quadratic Bezier curve with control <c>(cx, cy)</c> to <c>(x, y)</c> (<c>2</c> trailing points).</summary>
    QuadTo = 3,

    /// <summary>Draw a cubic Bezier curve with controls <c>(c1x, c1y)</c>, <c>(c2x, c2y)</c> to <c>(x, y)</c> (<c>3</c> trailing points).</summary>
    CubicTo = 4,

    /// <summary>Close the active subpath back to its initial <see cref="MoveTo"/> point (<c>0</c> trailing points).</summary>
    Close = 5,
}

/// <summary>
/// Zero-GC 2D affine transform matrix (<c>[M00, M01, Tx; M10, M11, Ty]</c>) in logical <c>&lt;Canvas&gt;</c>
/// coordinates for <see cref="CanvasDrawContext.PushTransform(in CanvasTransform)"/>.
/// </summary>
public readonly struct CanvasTransform : IEquatable<CanvasTransform>
{
    /// <summary>Identity transform.</summary>
    public static readonly CanvasTransform Identity = new(1f, 0f, 0f, 1f, 0f, 0f);

    /// <summary>Row 0, column 0 (X scale / cosine).</summary>
    public float M00 { get; }

    /// <summary>Row 0, column 1 (X skew / -sine).</summary>
    public float M01 { get; }

    /// <summary>Row 1, column 0 (Y skew / sine).</summary>
    public float M10 { get; }

    /// <summary>Row 1, column 1 (Y scale / cosine).</summary>
    public float M11 { get; }

    /// <summary>Horizontal translation in logical canvas coordinates.</summary>
    public float Tx { get; }

    /// <summary>Vertical translation in logical canvas coordinates.</summary>
    public float Ty { get; }

    /// <summary>Constructs an explicit 2D affine transform <c>[m00, m01, tx; m10, m11, ty]</c>.</summary>
    public CanvasTransform(float m00, float m01, float m10, float m11, float tx, float ty)
    {
        M00 = float.IsFinite(m00) ? m00 : 1f;
        M01 = float.IsFinite(m01) ? m01 : 0f;
        M10 = float.IsFinite(m10) ? m10 : 0f;
        M11 = float.IsFinite(m11) ? m11 : 1f;
        Tx = float.IsFinite(tx) ? tx : 0f;
        Ty = float.IsFinite(ty) ? ty : 0f;
    }

    /// <summary>Creates a translation transform by (<paramref name="tx"/>, <paramref name="ty"/>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CanvasTransform Translate(float tx, float ty) => new(1f, 0f, 0f, 1f, tx, ty);

    /// <summary>Creates a counter-clockwise/clockwise screen-space rotation transform in radians.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CanvasTransform FromRotation(float radians)
    {
        float safe = float.IsFinite(radians) ? radians : 0f;
        (float s, float c) = MathF.SinCos(safe);
        return new(c, -s, s, c, 0f, 0f);
    }

    /// <summary>Creates a rotation transform around (<paramref name="cx"/>, <paramref name="cy"/>) in radians.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CanvasTransform FromRotation(float radians, float cx, float cy) =>
        Translate(cx, cy).Rotate(radians).ThenTranslate(-cx, -cy);

    /// <summary>Creates a non-uniform scale transform.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CanvasTransform FromScale(float sx, float sy) => new(sx, 0f, 0f, sy, 0f, 0f);

    /// <summary>Creates a uniform scale transform.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CanvasTransform FromScale(float s) => new(s, 0f, 0f, s, 0f, 0f);

    /// <summary>Creates a 2D skew transform (angles in radians).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CanvasTransform FromSkew(float skewXRadians, float skewYRadians)
    {
        float kx = float.IsFinite(skewXRadians) ? MathF.Tan(skewXRadians) : 0f;
        float ky = float.IsFinite(skewYRadians) ? MathF.Tan(skewYRadians) : 0f;
        return new(1f, kx, ky, 1f, 0f, 0f);
    }

    /// <summary>Multiplies two affine transforms (<paramref name="left"/> * <paramref name="right"/>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CanvasTransform Multiply(in CanvasTransform left, in CanvasTransform right) =>
        new(
            (left.M00 * right.M00) + (left.M01 * right.M10),
            (left.M00 * right.M01) + (left.M01 * right.M11),
            (left.M10 * right.M00) + (left.M11 * right.M10),
            (left.M10 * right.M01) + (left.M11 * right.M11),
            (left.M00 * right.Tx) + (left.M01 * right.Ty) + left.Tx,
            (left.M10 * right.Tx) + (left.M11 * right.Ty) + left.Ty);

    /// <summary>Post-multiplies a translation (<c>this * Translate(tx, ty)</c>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public CanvasTransform ThenTranslate(float tx, float ty) => Multiply(in this, Translate(tx, ty));

    /// <summary>Post-multiplies a rotation in radians (<c>this * FromRotation(radians)</c>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public CanvasTransform Rotate(float radians) => Multiply(in this, FromRotation(radians));

    /// <summary>Post-multiplies a rotation in degrees.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public CanvasTransform RotateDegrees(float degrees) => Rotate(degrees * (MathF.PI / 180f));

    /// <summary>Post-multiplies a non-uniform scale (<c>this * FromScale(sx, sy)</c>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public CanvasTransform Scale(float sx, float sy) => Multiply(in this, FromScale(sx, sy));

    /// <summary>Post-multiplies a uniform scale (<c>this * FromScale(s)</c>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public CanvasTransform Scale(float s) => Multiply(in this, FromScale(s));

    /// <summary>Post-multiplies an arbitrary affine transform (<c>this * other</c>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public CanvasTransform Concat(in CanvasTransform other) => Multiply(in this, in other);

    /// <summary>Maps a 2D logical point through this transform.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public CanvasPoint TransformPoint(float x, float y) =>
        new((M00 * x) + (M01 * y) + Tx, (M10 * x) + (M11 * y) + Ty);

    /// <inheritdoc />
    public bool Equals(CanvasTransform other) =>
        BitConverter.SingleToInt32Bits(M00) == BitConverter.SingleToInt32Bits(other.M00) &&
        BitConverter.SingleToInt32Bits(M01) == BitConverter.SingleToInt32Bits(other.M01) &&
        BitConverter.SingleToInt32Bits(M10) == BitConverter.SingleToInt32Bits(other.M10) &&
        BitConverter.SingleToInt32Bits(M11) == BitConverter.SingleToInt32Bits(other.M11) &&
        BitConverter.SingleToInt32Bits(Tx) == BitConverter.SingleToInt32Bits(other.Tx) &&
        BitConverter.SingleToInt32Bits(Ty) == BitConverter.SingleToInt32Bits(other.Ty);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is CanvasTransform other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() =>
        HashCode.Combine(
            BitConverter.SingleToInt32Bits(M00),
            BitConverter.SingleToInt32Bits(M01),
            BitConverter.SingleToInt32Bits(M10),
            BitConverter.SingleToInt32Bits(M11),
            BitConverter.SingleToInt32Bits(Tx),
            BitConverter.SingleToInt32Bits(Ty));

    /// <summary>Value equality.</summary>
    public static bool operator ==(in CanvasTransform left, in CanvasTransform right) => left.Equals(right);

    /// <summary>Value inequality.</summary>
    public static bool operator !=(in CanvasTransform left, in CanvasTransform right) => !left.Equals(right);
}

/// <summary>Feature bitflags packed into <see cref="CanvasCommand.Flags"/>.</summary>
[Flags]
public enum CanvasFlags : byte
{
    /// <summary>No flags set.</summary>
    None = 0,

    /// <summary>Use round line caps (and round joins for polylines).</summary>
    RoundCapsAndJoins = 1 << 0,

    /// <summary>Close a <see cref="CanvasOp.Polyline"/> loop from last point back to first.</summary>
    ClosedPolyline = 1 << 1,

    /// <summary>Render a contrast halo behind a dashed line or dashed rect using <see cref="CanvasCommand.StrokeColor"/>.</summary>
    HasStrokeHalo = 1 << 2,

    /// <summary>Fill interior using <see cref="CanvasCommand.Color"/>.</summary>
    FillActive = 1 << 3,

    /// <summary>Stroke outline using <see cref="CanvasCommand.StrokeColor"/>.</summary>
    StrokeActive = 1 << 4,

    /// <summary>Enable stroke dashing on <see cref="CanvasOp.Path"/> using <c>P2</c>/<c>P3</c>/<c>P4</c>.</summary>
    HasDash = 1 << 5,
}

/// <summary>
/// Blittable 2D logical point stored in <see cref="FrameArena"/>'s <c>CanvasPoints</c> slab
/// (<c>8</c> bytes, align <c>4</c>) matching <c>ravia_native::abi_m5b1::CanvasPoint</c>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct CanvasPoint : IEquatable<CanvasPoint>
{
    /// <summary>Logical X coordinate relative to the owning <c>&lt;Canvas&gt;</c> top-left (offset <c>0</c>).</summary>
    public float X;

    /// <summary>Logical Y coordinate relative to the owning <c>&lt;Canvas&gt;</c> top-left (offset <c>4</c>).</summary>
    public float Y;

    /// <summary>Creates a <see cref="CanvasPoint"/> at (<paramref name="x"/>, <paramref name="y"/>).</summary>
    public CanvasPoint(float x, float y)
    {
        X = x;
        Y = y;
    }

    /// <inheritdoc />
    public readonly bool Equals(CanvasPoint other) =>
        BitConverter.SingleToInt32Bits(X) == BitConverter.SingleToInt32Bits(other.X) &&
        BitConverter.SingleToInt32Bits(Y) == BitConverter.SingleToInt32Bits(other.Y);

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is CanvasPoint other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode() =>
        HashCode.Combine(BitConverter.SingleToInt32Bits(X), BitConverter.SingleToInt32Bits(Y));

    /// <summary>Value equality.</summary>
    public static bool operator ==(CanvasPoint left, CanvasPoint right) => left.Equals(right);

    /// <summary>Value inequality.</summary>
    public static bool operator !=(CanvasPoint left, CanvasPoint right) => !left.Equals(right);
}

/// <summary>
/// Blittable 2D <c>&lt;Canvas&gt;</c> draw or clip command stored in <see cref="FrameArena"/>
/// (<c>64</c> bytes, align <c>4</c>, exact 1 cache line) matching <c>ravia_native::abi_m5b1::CanvasCommand</c>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct CanvasCommand : IEquatable<CanvasCommand>
{
    /// <summary>Operation discriminant (offset <c>0</c>).</summary>
    public CanvasOp Op;

    /// <summary>Feature bitflags (offset <c>1</c>).</summary>
    public CanvasFlags Flags;

    /// <summary>Auxiliary 16-bit field (<see cref="CanvasOp.ImageRect"/>: inverted opacity <c>0 == 1.0</c>, <c>65535 == 0.0</c>, offset <c>2</c>).</summary>
    public ushort Aux;

    /// <summary>Primary fill, line, or polyline color token (offset <c>4</c>, <c>8</c> bytes).</summary>
    public ColorToken Color;

    /// <summary>Secondary stroke or contrast-halo color token (offset <c>12</c>, <c>8</c> bytes).</summary>
    public ColorToken StrokeColor;

    /// <summary>Auxiliary <c>uint</c> #0 (<c>Polyline</c>: <c>point_start</c>; <c>ImageRect</c>: <c>ImageHandle.Id</c>, offset <c>20</c>).</summary>
    public uint U0;

    /// <summary>Auxiliary <c>uint</c> #1 (<c>Polyline</c>: <c>point_count</c>; <c>ImageRect</c>: <c>ImageHandle.Generation</c>, offset <c>24</c>).</summary>
    public uint U1;

    /// <summary>Per-op logical geometry parameter 0 (offset <c>28</c>).</summary>
    public float P0;

    /// <summary>Per-op logical geometry parameter 1 (offset <c>32</c>).</summary>
    public float P1;

    /// <summary>Per-op logical geometry parameter 2 (offset <c>36</c>).</summary>
    public float P2;

    /// <summary>Per-op logical geometry parameter 3 (offset <c>40</c>).</summary>
    public float P3;

    /// <summary>Per-op logical geometry parameter 4 (offset <c>44</c>).</summary>
    public float P4;

    /// <summary>Per-op logical geometry parameter 5 (offset <c>48</c>).</summary>
    public float P5;

    /// <summary>Per-op logical geometry parameter 6 (offset <c>52</c>).</summary>
    public float P6;

    /// <summary>Per-op logical geometry parameter 7 (offset <c>56</c>).</summary>
    public float P7;

    /// <summary>Per-op logical geometry parameter 8 (offset <c>60</c>).</summary>
    public float P8;

    /// <summary>Encodes an opacity in <c>[0, 1]</c> into inverted 16-bit <see cref="Aux"/> (<c>1.0 -> 0</c>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ushort EncodeInvertedOpacity(float opacity)
    {
        float clamped = float.IsFinite(opacity) ? Math.Clamp(opacity, 0f, 1f) : 1f;
        return (ushort)MathF.Round((1f - clamped) * 65535f);
    }

    /// <summary>Packs <see cref="CanvasOp.Rect"/> / <see cref="CanvasOp.Oval"/> / <see cref="CanvasOp.Path"/> <see cref="Aux"/> metadata.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ushort PackShapeAux(ushort fillGradientIndex, CanvasBlendMode blendMode, CanvasFillRule fillRule = CanvasFillRule.NonZero) =>
        (ushort)((fillGradientIndex & 0x03FFu) | (((uint)blendMode & 0x3u) << 10) | (((uint)fillRule & 0x1u) << 12));

    /// <summary>Extracts the 1-based fill <see cref="GradientSpec"/> index (<c>0..=512</c>) from <see cref="Aux"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ushort DecodeFillGradientIndex(ushort aux) => (ushort)(aux & 0x03FFu);

    /// <summary>Replaces the 1-based fill <see cref="GradientSpec"/> index in <see cref="Aux"/> while preserving blend mode and fill rule bits.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ushort WithFillGradientIndex(ushort aux, ushort fillGradientIndex) =>
        (ushort)((aux & ~0x03FFu) | (fillGradientIndex & 0x03FFu));

    /// <summary>Packs independent <see cref="CanvasLineCap"/> and <see cref="CanvasLineJoin"/> into exact integer <c>f32</c> (<c>P6</c>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float EncodePathCapJoin(CanvasLineCap cap, CanvasLineJoin join) =>
        (float)(((uint)cap & 0xFFu) | (((uint)join & 0xFFu) << 8));

    /// <summary>Decodes the 1-based stroke <see cref="GradientSpec"/> index stored in <see cref="CanvasOp.Path"/> <see cref="P7"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ushort DecodePathStrokeGradientIndex(float p7) =>
        float.IsFinite(p7) && p7 >= 1f && p7 <= FrameArena.MaxGradients ? (ushort)p7 : (ushort)0;

    /// <summary>Packs <see cref="CanvasOp.ImageRect"/> or <see cref="CanvasOp.Text"/> <see cref="Flags"/> bits.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CanvasFlags PackBlendModeFlags(CanvasBlendMode blendMode, bool ignoreOsTextScale = false) =>
        (CanvasFlags)((ignoreOsTextScale ? 1u : 0u) | (((uint)blendMode & 0x3u) << 1));

    /// <summary>Packs <see cref="CanvasOp.Text"/> <see cref="Aux"/> metadata (font family, weight bucket, italic, align, RTL).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ushort PackTextAux(
        ushort fontFamilyId,
        ushort fontWeight,
        bool italic,
        TextAlign align,
        bool rtl)
    {
        uint fam = (uint)fontFamilyId & 0xFFu;
        uint weightBucket = (uint)Math.Clamp((fontWeight + 50) / 100 - 1, 0, 8);
        uint italicBit = italic ? 1u : 0u;
        uint alignBits = (uint)align & 0x3u;
        uint rtlBit = rtl ? 1u : 0u;
        return (ushort)(fam | (weightBucket << 8) | (italicBit << 12) | (alignBits << 13) | (rtlBit << 15));
    }

    /// <inheritdoc />
    public readonly bool Equals(CanvasCommand other) =>
        Op == other.Op &&
        Flags == other.Flags &&
        Aux == other.Aux &&
        Color.Equals(other.Color) &&
        StrokeColor.Equals(other.StrokeColor) &&
        U0 == other.U0 &&
        U1 == other.U1 &&
        BitConverter.SingleToInt32Bits(P0) == BitConverter.SingleToInt32Bits(other.P0) &&
        BitConverter.SingleToInt32Bits(P1) == BitConverter.SingleToInt32Bits(other.P1) &&
        BitConverter.SingleToInt32Bits(P2) == BitConverter.SingleToInt32Bits(other.P2) &&
        BitConverter.SingleToInt32Bits(P3) == BitConverter.SingleToInt32Bits(other.P3) &&
        BitConverter.SingleToInt32Bits(P4) == BitConverter.SingleToInt32Bits(other.P4) &&
        BitConverter.SingleToInt32Bits(P5) == BitConverter.SingleToInt32Bits(other.P5) &&
        BitConverter.SingleToInt32Bits(P6) == BitConverter.SingleToInt32Bits(other.P6) &&
        BitConverter.SingleToInt32Bits(P7) == BitConverter.SingleToInt32Bits(other.P7) &&
        BitConverter.SingleToInt32Bits(P8) == BitConverter.SingleToInt32Bits(other.P8);

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is CanvasCommand other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode()
    {
        HashCode hc = default;
        hc.Add(Op);
        hc.Add(Flags);
        hc.Add(Aux);
        hc.Add(Color);
        hc.Add(StrokeColor);
        hc.Add(U0);
        hc.Add(U1);
        hc.Add(BitConverter.SingleToInt32Bits(P0));
        hc.Add(BitConverter.SingleToInt32Bits(P1));
        hc.Add(BitConverter.SingleToInt32Bits(P2));
        hc.Add(BitConverter.SingleToInt32Bits(P3));
        hc.Add(BitConverter.SingleToInt32Bits(P4));
        hc.Add(BitConverter.SingleToInt32Bits(P5));
        hc.Add(BitConverter.SingleToInt32Bits(P6));
        hc.Add(BitConverter.SingleToInt32Bits(P7));
        hc.Add(BitConverter.SingleToInt32Bits(P8));
        return hc.ToHashCode();
    }

    /// <summary>Value equality.</summary>
    public static bool operator ==(in CanvasCommand left, in CanvasCommand right) => left.Equals(right);

    /// <summary>Value inequality.</summary>
    public static bool operator !=(in CanvasCommand left, in CanvasCommand right) => !left.Equals(right);
}

/// <summary>
/// Input routing preset for <see cref="FrameBuilder.Canvas(in Style, InteractionMode, uint)"/> scopes.
/// </summary>
public enum InteractionMode : byte
{
    /// <summary>Passive canvas with no pointer/keyboard hit flags or event slot.</summary>
    None = 0,

    /// <summary>Clickable, hoverable, and focusable canvas routed to <see cref="RaviaComponent.OnEvent(in UiEvent)"/>.</summary>
    Click = 1,

    /// <summary>
    /// Pointer-capturing, pointer-move, hoverable, focusable, and key-input canvas (matching
    /// <c>Slider</c> track interaction flags) routed to <see cref="RaviaComponent.OnEvent(in UiEvent)"/>.
    /// </summary>
    Drag = 2,
}

/// <summary>
/// Read-only snapshot of remaining <see cref="FrameArena"/> 2D drawing capacity across commands,
/// polyline/path points, gradients, and UTF-8 bytes (0 B GC, value type).
/// </summary>
/// <remarks>
/// Command budget units match <see cref="CanvasDrawContext"/>: ordinary draw operations consume
/// <c>1</c> command slot; <c>PushClipRect</c>, <c>PushClipRoundedRect</c>, and <c>PushTransform</c>
/// require <c>2</c> command slots (the push plus a reserved auto-balance pop slot) and also respect
/// <see cref="FrameArena.MaxCanvasClipDepth"/> and <see cref="FrameArena.MaxCanvasTransformDepth"/> (<c>16</c>).
/// </remarks>
public readonly struct CanvasBudget : IEquatable<CanvasBudget>
{
    /// <summary>Remaining drawable <see cref="CanvasCommand"/> slots (already deducting reserved auto-balance pop slots for active clips and transforms).</summary>
    public uint RemainingCommands { get; }

    /// <summary>Remaining <see cref="CanvasPoint"/> entries available in the active half-arena.</summary>
    public uint RemainingPoints { get; }

    /// <summary>Remaining <see cref="GradientSpec"/> entries available in the active half-arena.</summary>
    public uint RemainingGradients { get; }

    /// <summary>Remaining UTF-8 bytes available in the active half-arena text slab.</summary>
    public uint RemainingUtf8Bytes { get; }

    /// <summary>Creates a <see cref="CanvasBudget"/> snapshot.</summary>
    public CanvasBudget(
        uint remainingCommands,
        uint remainingPoints,
        uint remainingGradients,
        uint remainingUtf8Bytes)
    {
        RemainingCommands = remainingCommands;
        RemainingPoints = remainingPoints;
        RemainingGradients = remainingGradients;
        RemainingUtf8Bytes = remainingUtf8Bytes;
    }

    /// <summary>
    /// Returns <c>true</c> when every requested resource count fits within the remaining budget
    /// without truncating the active frame (0 B GC).
    /// </summary>
    /// <param name="commands">Required command slots (1 per draw; 2 per clip or transform push).</param>
    /// <param name="points">Required <see cref="CanvasPoint"/> vertex/verb entries.</param>
    /// <param name="gradients">Required <see cref="GradientSpec"/> side-table entries.</param>
    /// <param name="utf8Bytes">Required UTF-8 text bytes.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool CanFit(
        uint commands = 0u,
        uint points = 0u,
        uint gradients = 0u,
        uint utf8Bytes = 0u) =>
        commands <= RemainingCommands &&
        points <= RemainingPoints &&
        gradients <= RemainingGradients &&
        utf8Bytes <= RemainingUtf8Bytes;

    /// <inheritdoc />
    public bool Equals(CanvasBudget other) =>
        RemainingCommands == other.RemainingCommands &&
        RemainingPoints == other.RemainingPoints &&
        RemainingGradients == other.RemainingGradients &&
        RemainingUtf8Bytes == other.RemainingUtf8Bytes;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is CanvasBudget other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() =>
        HashCode.Combine(RemainingCommands, RemainingPoints, RemainingGradients, RemainingUtf8Bytes);

    /// <summary>Value equality.</summary>
    public static bool operator ==(CanvasBudget left, CanvasBudget right) => left.Equals(right);

    /// <summary>Value inequality.</summary>
    public static bool operator !=(CanvasBudget left, CanvasBudget right) => !left.Equals(right);
}
