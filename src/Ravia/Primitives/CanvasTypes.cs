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
