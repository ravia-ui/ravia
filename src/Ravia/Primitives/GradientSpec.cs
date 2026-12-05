using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Ravia;

/// <summary>Analytical GPU gradient kind stored in <see cref="GradientSpec.Kind"/>.</summary>
public enum GradientKind : byte
{
    /// <summary>No gradient active.</summary>
    None = 0,

    /// <summary>CSS-compatible linear gradient (clockwise angle where <c>0°</c> points up / <c>to-t</c>).</summary>
    Linear = 1,

    /// <summary>Analytical circular or elliptical radial gradient.</summary>
    Radial = 2,
}

/// <summary>
/// Blittable 2- or 3-stop GPU linear or radial gradient descriptor (<c>48</c> bytes, align <c>4</c>)
/// matching <c>ravia_native::abi_m5a2::GradientSpec</c>.
/// </summary>
/// <remarks>
/// Stores <see cref="ColorToken"/> stops directly so Light/Dark theme swaps update every gradient
/// on screen in <c>O(1)</c> with 0 relayouts and 0 B GC.
/// </remarks>
[StructLayout(LayoutKind.Sequential)]
public struct GradientSpec : IEquatable<GradientSpec>
{
    /// <summary>First stop color token (<c>from-*</c>, offset <c>0</c>).</summary>
    public ColorToken Stop0;

    /// <summary>Second stop color token (<c>via-*</c> for 3-stop or <c>to-*</c> for 2-stop, offset <c>8</c>).</summary>
    public ColorToken Stop1;

    /// <summary>Third stop color token (<c>to-*</c> for 3-stop, offset <c>16</c>).</summary>
    public ColorToken Stop2;

    /// <summary>Linear: clockwise CSS angle in radians (<c>0</c> = to-top, <c>π/2</c> = to-right); Radial: <c>centerX</c> (offset <c>24</c>).</summary>
    public float Param0;

    /// <summary>Linear: <c>0</c>; Radial: <c>centerY</c> (offset <c>28</c>).</summary>
    public float Param1;

    /// <summary>Linear: <c>0</c>; Radial: <c>radiusX</c> (<c>&lt;= 0</c> = auto farthest-corner circle, offset <c>32</c>).</summary>
    public float Param2;

    /// <summary>Linear: <c>0</c>; Radial: <c>radiusY</c> (<c>&lt;= 0</c> = match <c>radiusX</c>, offset <c>36</c>).</summary>
    public float Param3;

    /// <summary>Gradient geometry kind (<see cref="GradientKind"/>, offset <c>40</c>).</summary>
    public GradientKind Kind;

    /// <summary>Number of active stops (<c>2</c> or <c>3</c>, offset <c>41</c>).</summary>
    public byte StopCount;

    /// <summary>First stop normalized position quantized over <c>0..65535</c> (offset <c>42</c>).</summary>
    public ushort Stop0PosU16;

    /// <summary>Second stop normalized position quantized over <c>0..65535</c> (offset <c>44</c>).</summary>
    public ushort Stop1PosU16;

    /// <summary>Third stop normalized position quantized over <c>0..65535</c> (offset <c>46</c>).</summary>
    public ushort Stop2PosU16;

    /// <summary>Empty inactive gradient sentinel.</summary>
    public static readonly GradientSpec None;

    /// <summary>True when this descriptor represents a valid active 2- or 3-stop gradient.</summary>
    public readonly bool IsActive =>
        (Kind == GradientKind.Linear || Kind == GradientKind.Radial) &&
        (StopCount == 2 || StopCount == 3);

    /// <summary>
    /// Creates a 2-stop linear gradient using CSS angle convention (<c>0°</c> = to-top, <c>90°</c> = to-right,
    /// <c>135°</c> = to-bottom-right, <c>180°</c> = to-bottom).
    /// </summary>
    public static GradientSpec Linear(
        float degrees,
        ColorToken from,
        ColorToken to,
        float fromPos = 0f,
        float toPos = 1f) =>
        LinearRadians(degrees * (MathF.PI / 180f), from, to, fromPos, toPos);

    /// <summary>Creates a 2-stop linear gradient with an explicit angle in radians.</summary>
    public static GradientSpec LinearRadians(
        float angleRadians,
        ColorToken from,
        ColorToken to,
        float fromPos = 0f,
        float toPos = 1f) =>
        new()
        {
            Stop0 = from,
            Stop1 = to,
            Stop2 = to,
            Param0 = float.IsFinite(angleRadians) ? angleRadians : 0f,
            Param1 = 0f,
            Param2 = 0f,
            Param3 = 0f,
            Kind = GradientKind.Linear,
            StopCount = 2,
            Stop0PosU16 = QuantizeStop(fromPos),
            Stop1PosU16 = QuantizeStop(toPos),
            Stop2PosU16 = ushort.MaxValue,
        };

    /// <summary>Creates a 3-stop linear gradient using CSS angle convention in degrees.</summary>
    public static GradientSpec Linear(
        float degrees,
        ColorToken from,
        ColorToken via,
        ColorToken to,
        float fromPos = 0f,
        float viaPos = 0.5f,
        float toPos = 1f) =>
        LinearRadians(degrees * (MathF.PI / 180f), from, via, to, fromPos, viaPos, toPos);

    /// <summary>Creates a 3-stop linear gradient with an explicit angle in radians.</summary>
    public static GradientSpec LinearRadians(
        float angleRadians,
        ColorToken from,
        ColorToken via,
        ColorToken to,
        float fromPos = 0f,
        float viaPos = 0.5f,
        float toPos = 1f) =>
        new()
        {
            Stop0 = from,
            Stop1 = via,
            Stop2 = to,
            Param0 = float.IsFinite(angleRadians) ? angleRadians : 0f,
            Param1 = 0f,
            Param2 = 0f,
            Param3 = 0f,
            Kind = GradientKind.Linear,
            StopCount = 3,
            Stop0PosU16 = QuantizeStop(fromPos),
            Stop1PosU16 = QuantizeStop(viaPos),
            Stop2PosU16 = QuantizeStop(toPos),
        };

    /// <summary>
    /// Creates a 2-stop radial gradient centered at normalized <c>(centerX, centerY)</c>
    /// (<c>radiusX &lt;= 0</c> computes the farthest-corner circle automatically).
    /// </summary>
    public static GradientSpec Radial(
        ColorToken from,
        ColorToken to,
        float centerX = 0.5f,
        float centerY = 0.5f,
        float radiusX = 0f,
        float radiusY = 0f,
        float fromPos = 0f,
        float toPos = 1f) =>
        new()
        {
            Stop0 = from,
            Stop1 = to,
            Stop2 = to,
            Param0 = float.IsFinite(centerX) ? centerX : 0.5f,
            Param1 = float.IsFinite(centerY) ? centerY : 0.5f,
            Param2 = float.IsFinite(radiusX) && radiusX > 0f ? radiusX : 0f,
            Param3 = float.IsFinite(radiusY) && radiusY > 0f ? radiusY : 0f,
            Kind = GradientKind.Radial,
            StopCount = 2,
            Stop0PosU16 = QuantizeStop(fromPos),
            Stop1PosU16 = QuantizeStop(toPos),
            Stop2PosU16 = ushort.MaxValue,
        };

    /// <summary>Creates a 3-stop radial gradient.</summary>
    public static GradientSpec Radial(
        ColorToken from,
        ColorToken via,
        ColorToken to,
        float centerX = 0.5f,
        float centerY = 0.5f,
        float radiusX = 0f,
        float radiusY = 0f,
        float fromPos = 0f,
        float viaPos = 0.5f,
        float toPos = 1f) =>
        new()
        {
            Stop0 = from,
            Stop1 = via,
            Stop2 = to,
            Param0 = float.IsFinite(centerX) ? centerX : 0.5f,
            Param1 = float.IsFinite(centerY) ? centerY : 0.5f,
            Param2 = float.IsFinite(radiusX) && radiusX > 0f ? radiusX : 0f,
            Param3 = float.IsFinite(radiusY) && radiusY > 0f ? radiusY : 0f,
            Kind = GradientKind.Radial,
            StopCount = 3,
            Stop0PosU16 = QuantizeStop(fromPos),
            Stop1PosU16 = QuantizeStop(viaPos),
            Stop2PosU16 = QuantizeStop(toPos),
        };

    /// <summary>Quantizes a normalized stop position in <c>[0, 1]</c> to <c>0..65535</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ushort QuantizeStop(float normalizedPosition)
    {
        if (!float.IsFinite(normalizedPosition))
        {
            return 0;
        }

        float clamped = Math.Clamp(normalizedPosition, 0f, 1f);
        return (ushort)MathF.Round(clamped * 65535f);
    }

    /// <inheritdoc />
    public readonly bool Equals(GradientSpec other) =>
        Stop0 == other.Stop0 &&
        Stop1 == other.Stop1 &&
        Stop2 == other.Stop2 &&
        BitConverter.SingleToInt32Bits(Param0) == BitConverter.SingleToInt32Bits(other.Param0) &&
        BitConverter.SingleToInt32Bits(Param1) == BitConverter.SingleToInt32Bits(other.Param1) &&
        BitConverter.SingleToInt32Bits(Param2) == BitConverter.SingleToInt32Bits(other.Param2) &&
        BitConverter.SingleToInt32Bits(Param3) == BitConverter.SingleToInt32Bits(other.Param3) &&
        Kind == other.Kind &&
        StopCount == other.StopCount &&
        Stop0PosU16 == other.Stop0PosU16 &&
        Stop1PosU16 == other.Stop1PosU16 &&
        Stop2PosU16 == other.Stop2PosU16;

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is GradientSpec other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode()
    {
        var hc = new HashCode();
        hc.Add(Stop0);
        hc.Add(Stop1);
        hc.Add(Stop2);
        hc.Add(BitConverter.SingleToInt32Bits(Param0));
        hc.Add(BitConverter.SingleToInt32Bits(Param1));
        hc.Add(BitConverter.SingleToInt32Bits(Param2));
        hc.Add(BitConverter.SingleToInt32Bits(Param3));
        hc.Add(Kind);
        hc.Add(StopCount);
        hc.Add(Stop0PosU16);
        hc.Add(Stop1PosU16);
        hc.Add(Stop2PosU16);
        return hc.ToHashCode();
    }

    /// <summary>Value equality.</summary>
    public static bool operator ==(in GradientSpec left, in GradientSpec right) => left.Equals(right);

    /// <summary>Value inequality.</summary>
    public static bool operator !=(in GradientSpec left, in GradientSpec right) => !left.Equals(right);
}
