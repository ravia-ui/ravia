using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Ravia;

/// <summary>
/// Blittable post-layout GPU transform and opacity entry stored in <see cref="FrameArena"/>'s
/// side-table (<c>32</c> bytes, align <c>4</c>), referenced by <see cref="Style.VisualEffectIndex"/>
/// so <see cref="ElementNode"/> stays exactly <c>256</c> bytes.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct VisualEffect : IEquatable<VisualEffect>
{
    /// <summary>Identity visual effect: zero translation, unit scale, full opacity, zero rotation, center origin.</summary>
    public static VisualEffect Identity => new(0f, 0f, 1f, 1f, 1f, 0f, 0.5f, 0.5f);

    /// <summary>Post-layout horizontal translation in logical points (offset <c>0</c>).</summary>
    public float TranslateX;

    /// <summary>Post-layout vertical translation in logical points (offset <c>4</c>).</summary>
    public float TranslateY;

    /// <summary>Post-layout horizontal scale factor around <see cref="OriginX"/> (offset <c>8</c>, default <c>1.0</c>).</summary>
    public float ScaleX;

    /// <summary>Post-layout vertical scale factor around <see cref="OriginY"/> (offset <c>12</c>, default <c>1.0</c>).</summary>
    public float ScaleY;

    /// <summary>Multiplicative subtree opacity in <c>[0, 1]</c> (offset <c>16</c>, default <c>1.0</c>).</summary>
    public float Opacity;

    /// <summary>Clockwise 2D rotation in radians around (<see cref="OriginX"/>, <see cref="OriginY"/>) (offset <c>20</c>, default <c>0.0</c>).</summary>
    public float RotationRadians;

    /// <summary>Normalized horizontal transform pivot within the laid-out box in <c>[0, 1]</c> (offset <c>24</c>, default <c>0.5</c>).</summary>
    public float OriginX;

    /// <summary>Normalized vertical transform pivot within the laid-out box in <c>[0, 1]</c> (offset <c>28</c>, default <c>0.5</c>).</summary>
    public float OriginY;

    /// <summary>Creates a <see cref="VisualEffect"/>.</summary>
    public VisualEffect(
        float translateX,
        float translateY,
        float scaleX,
        float scaleY,
        float opacity,
        float rotationRadians = 0f,
        float originX = 0.5f,
        float originY = 0.5f)
    {
        TranslateX = translateX;
        TranslateY = translateY;
        ScaleX = scaleX;
        ScaleY = scaleY;
        Opacity = opacity;
        RotationRadians = rotationRadians;
        OriginX = originX;
        OriginY = originY;
    }

    /// <summary>True when all transform, opacity, and rotation fields are identity (origin is irrelevant at identity).</summary>
    public readonly bool IsIdentity =>
        MathF.Abs(TranslateX) <= 1e-6f &&
        MathF.Abs(TranslateY) <= 1e-6f &&
        MathF.Abs(ScaleX - 1f) <= 1e-6f &&
        MathF.Abs(ScaleY - 1f) <= 1e-6f &&
        MathF.Abs(Opacity - 1f) <= 1e-6f &&
        MathF.Abs(RotationRadians) <= 1e-6f;

    /// <summary>Returns a sanitized copy with finite values and <see cref="Opacity"/> clamped to <c>[0, 1]</c>.</summary>
    public readonly VisualEffect Sanitize() => new(
        float.IsFinite(TranslateX) ? TranslateX : 0f,
        float.IsFinite(TranslateY) ? TranslateY : 0f,
        float.IsFinite(ScaleX) ? ScaleX : 1f,
        float.IsFinite(ScaleY) ? ScaleY : 1f,
        float.IsFinite(Opacity) ? Math.Clamp(Opacity, 0f, 1f) : 1f,
        float.IsFinite(RotationRadians) ? RotationRadians : 0f,
        float.IsFinite(OriginX) ? OriginX : 0.5f,
        float.IsFinite(OriginY) ? OriginY : 0.5f);

    /// <inheritdoc />
    public readonly bool Equals(VisualEffect other) =>
        BitConverter.SingleToInt32Bits(TranslateX) == BitConverter.SingleToInt32Bits(other.TranslateX) &&
        BitConverter.SingleToInt32Bits(TranslateY) == BitConverter.SingleToInt32Bits(other.TranslateY) &&
        BitConverter.SingleToInt32Bits(ScaleX) == BitConverter.SingleToInt32Bits(other.ScaleX) &&
        BitConverter.SingleToInt32Bits(ScaleY) == BitConverter.SingleToInt32Bits(other.ScaleY) &&
        BitConverter.SingleToInt32Bits(Opacity) == BitConverter.SingleToInt32Bits(other.Opacity) &&
        BitConverter.SingleToInt32Bits(RotationRadians) == BitConverter.SingleToInt32Bits(other.RotationRadians) &&
        BitConverter.SingleToInt32Bits(OriginX) == BitConverter.SingleToInt32Bits(other.OriginX) &&
        BitConverter.SingleToInt32Bits(OriginY) == BitConverter.SingleToInt32Bits(other.OriginY);

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is VisualEffect other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode() => HashCode.Combine(
        BitConverter.SingleToInt32Bits(TranslateX),
        BitConverter.SingleToInt32Bits(TranslateY),
        BitConverter.SingleToInt32Bits(ScaleX),
        BitConverter.SingleToInt32Bits(ScaleY),
        BitConverter.SingleToInt32Bits(Opacity),
        BitConverter.SingleToInt32Bits(RotationRadians),
        BitConverter.SingleToInt32Bits(OriginX),
        BitConverter.SingleToInt32Bits(OriginY));

    /// <summary>Equality operator.</summary>
    public static bool operator ==(VisualEffect left, VisualEffect right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(VisualEffect left, VisualEffect right) => !left.Equals(right);
}

/// <summary>
/// Hierarchical 2D affine transform (<c>[A, B, TranslateX; C, D, TranslateY]</c>) plus accumulated
/// opacity shared across <see cref="HitTester"/>, <see cref="NativeHostManager"/>, and
/// <see cref="AccessibilityTreeBuilder"/> (0 B GC). Uses a zero-trig fast path when axis-aligned.
/// </summary>
public readonly struct Transform2D
{
    /// <summary>Identity transform with full opacity.</summary>
    public static Transform2D Identity => new(1f, 0f, 0f, 1f, 0f, 0f, 1f);

    /// <summary>Affine matrix entry <c>m00</c> (<c>cos(r) * sx</c>).</summary>
    public readonly float A;

    /// <summary>Affine matrix entry <c>m01</c> (<c>-sin(r) * sy</c>).</summary>
    public readonly float B;

    /// <summary>Affine matrix entry <c>m10</c> (<c>sin(r) * sx</c>).</summary>
    public readonly float C;

    /// <summary>Affine matrix entry <c>m11</c> (<c>cos(r) * sy</c>).</summary>
    public readonly float D;

    /// <summary>Accumulated horizontal translation in logical points.</summary>
    public readonly float TranslateX;

    /// <summary>Accumulated vertical translation in logical points.</summary>
    public readonly float TranslateY;

    /// <summary>Accumulated hierarchical opacity in <c>[0, 1]</c>.</summary>
    public readonly float Opacity;

    /// <summary>Creates an axis-aligned <see cref="Transform2D"/>.</summary>
    public Transform2D(float scaleX, float scaleY, float translateX, float translateY, float opacity)
        : this(scaleX, 0f, 0f, scaleY, translateX, translateY, opacity)
    {
    }

    /// <summary>Creates a general 2D affine <see cref="Transform2D"/>.</summary>
    public Transform2D(float a, float b, float c, float d, float translateX, float translateY, float opacity)
    {
        A = a;
        B = b;
        C = c;
        D = d;
        TranslateX = translateX;
        TranslateY = translateY;
        Opacity = opacity;
    }

    /// <summary>True when the transform has zero rotation and non-negative scale (fast axis-aligned path).</summary>
    public bool IsAxisAligned =>
        MathF.Abs(B) <= 1e-6f &&
        MathF.Abs(C) <= 1e-6f &&
        A >= -1e-6f &&
        D >= -1e-6f;

    /// <summary>Accumulated horizontal scale factor (<c>hypot(A, C)</c>).</summary>
    public float ScaleX => IsAxisAligned ? MathF.Abs(A) : MathF.Sqrt((A * A) + (C * C));

    /// <summary>Accumulated vertical scale factor (<c>hypot(B, D)</c>).</summary>
    public float ScaleY => IsAxisAligned ? MathF.Abs(D) : MathF.Sqrt((B * B) + (D * D));

    /// <summary>Accumulated clockwise 2D rotation in radians (<c>atan2(C, A)</c>).</summary>
    public float RotationRadians => IsAxisAligned ? 0f : MathF.Atan2(C, A);

    /// <summary>True when scale is <c>(1, 1)</c>, rotation is <c>0</c>, and translation is <c>(0, 0)</c>.</summary>
    public bool IsGeometricIdentity =>
        MathF.Abs(A - 1f) <= 1e-6f &&
        MathF.Abs(B) <= 1e-6f &&
        MathF.Abs(C) <= 1e-6f &&
        MathF.Abs(D - 1f) <= 1e-6f &&
        MathF.Abs(TranslateX) <= 1e-6f &&
        MathF.Abs(TranslateY) <= 1e-6f;

    /// <summary>True when either scale axis or the 2×2 determinant has collapsed to zero.</summary>
    public bool IsCollapsed =>
        ScaleX <= 1e-5f ||
        ScaleY <= 1e-5f ||
        MathF.Abs((A * D) - (B * C)) <= 1e-8f;

    /// <summary>True when opacity is effectively invisible (<c>&lt;= 0.001</c>).</summary>
    public bool IsInvisible => Opacity <= 0.001f;

    /// <summary>Composes <paramref name="effect"/> anchored at <paramref name="box"/> onto this parent transform (0 B GC).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Transform2D Compose(in VisualEffect effect, in LayoutBox box)
    {
        float sx = float.IsFinite(effect.ScaleX) ? effect.ScaleX : 1f;
        float sy = float.IsFinite(effect.ScaleY) ? effect.ScaleY : 1f;
        float tx = float.IsFinite(effect.TranslateX) ? effect.TranslateX : 0f;
        float ty = float.IsFinite(effect.TranslateY) ? effect.TranslateY : 0f;
        float op = float.IsFinite(effect.Opacity) ? Math.Clamp(effect.Opacity, 0f, 1f) : 1f;
        float rot = float.IsFinite(effect.RotationRadians) ? effect.RotationRadians : 0f;
        float ox = float.IsFinite(effect.OriginX) ? effect.OriginX : 0.5f;
        float oy = float.IsFinite(effect.OriginY) ? effect.OriginY : 0.5f;
        float nextOp = Opacity * op;

        if (MathF.Abs(sx - 1f) <= 1e-6f &&
            MathF.Abs(sy - 1f) <= 1e-6f &&
            MathF.Abs(tx) <= 1e-6f &&
            MathF.Abs(ty) <= 1e-6f &&
            MathF.Abs(rot) <= 1e-6f)
        {
            return new Transform2D(A, B, C, D, TranslateX, TranslateY, nextOp);
        }

        float pivotX = box.X + (ox * box.Width);
        float pivotY = box.Y + (oy * box.Height);

        float la, lb, lc, ld, ltx, lty;
        if (MathF.Abs(rot) <= 1e-6f)
        {
            la = sx;
            lb = 0f;
            lc = 0f;
            ld = sy;
            ltx = tx + (pivotX * (1f - sx));
            lty = ty + (pivotY * (1f - sy));
        }
        else
        {
            (float sinR, float cosR) = MathF.SinCos(rot);
            la = cosR * sx;
            lb = -sinR * sy;
            lc = sinR * sx;
            ld = cosR * sy;
            ltx = pivotX + tx - ((la * pivotX) + (lb * pivotY));
            lty = pivotY + ty - ((lc * pivotX) + (ld * pivotY));
        }

        return new Transform2D(
            (A * la) + (B * lc),
            (A * lb) + (B * ld),
            (C * la) + (D * lc),
            (C * lb) + (D * ld),
            (A * ltx) + (B * lty) + TranslateX,
            (C * ltx) + (D * lty) + TranslateY,
            nextOp);
    }

    /// <summary>Composes the node's optional <see cref="VisualEffect"/> from <paramref name="effects"/> when indexed (0 B GC).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Transform2D ComposeNode(in ElementNode node, in LayoutBox box, ReadOnlySpan<VisualEffect> effects)
    {
        uint idx = node.Style.VisualEffectIndex;
        if (idx == 0 || idx > (uint)effects.Length)
        {
            return this;
        }

        return Compose(in effects[(int)(idx - 1)], in box);
    }

    /// <summary>Maps a local logical point into screen logical coordinates.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void TransformPoint(float x, float y, out float outX, out float outY)
    {
        outX = (A * x) + (B * y) + TranslateX;
        outY = (C * x) + (D * y) + TranslateY;
    }

    /// <summary>Maps a screen logical point back into local logical coordinates using the 2x2 matrix inverse.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryInverseTransformPoint(float screenX, float screenY, out float localX, out float localY)
    {
        if (IsAxisAligned)
        {
            if (MathF.Abs(A) <= 1e-6f || MathF.Abs(D) <= 1e-6f)
            {
                localX = 0f;
                localY = 0f;
                return false;
            }

            localX = (screenX - TranslateX) / A;
            localY = (screenY - TranslateY) / D;
            return true;
        }

        float det = (A * D) - (B * C);
        if (!float.IsFinite(det) || MathF.Abs(det) <= 1e-10f)
        {
            localX = 0f;
            localY = 0f;
            return false;
        }

        float dx = screenX - TranslateX;
        float dy = screenY - TranslateY;
        float invDet = 1f / det;
        localX = ((D * dx) - (B * dy)) * invDet;
        localY = ((-C * dx) + (A * dy)) * invDet;
        return true;
    }

    /// <summary>
    /// Transforms a logical rectangle (<paramref name="x"/>, <paramref name="y"/>, <paramref name="w"/>, <paramref name="h"/>)
    /// into its screen-space axis-aligned bounding box (exact 4-corner AABB when rotated).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void TransformRect(
        float x,
        float y,
        float w,
        float h,
        out float outX,
        out float outY,
        out float outW,
        out float outH)
    {
        if (IsAxisAligned)
        {
            outX = (x * A) + TranslateX;
            outY = (y * D) + TranslateY;
            outW = MathF.Max(0f, w * A);
            outH = MathF.Max(0f, h * D);
            return;
        }

        TransformPoint(x, y, out float x0, out float y0);
        TransformPoint(x + w, y, out float x1, out float y1);
        TransformPoint(x, y + h, out float x2, out float y2);
        TransformPoint(x + w, y + h, out float x3, out float y3);

        float minX = MathF.Min(MathF.Min(x0, x1), MathF.Min(x2, x3));
        float minY = MathF.Min(MathF.Min(y0, y1), MathF.Min(y2, y3));
        float maxX = MathF.Max(MathF.Max(x0, x1), MathF.Max(x2, x3));
        float maxY = MathF.Max(MathF.Max(y0, y1), MathF.Max(y2, y3));

        outX = minX;
        outY = minY;
        outW = MathF.Max(0f, maxX - minX);
        outH = MathF.Max(0f, maxY - minY);
    }

    /// <summary>
    /// Transforms a logical rectangle into an unrotated, axis-aligned scaled box centered at the
    /// transformed center — matching the GPU hole-punch geometry used for axis-aligned OS underlays.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void TransformUnrotatedBox(
        float x,
        float y,
        float w,
        float h,
        out float outX,
        out float outY,
        out float outW,
        out float outH)
    {
        if (IsAxisAligned)
        {
            TransformRect(x, y, w, h, out outX, out outY, out outW, out outH);
            return;
        }

        TransformPoint(x + (w * 0.5f), y + (h * 0.5f), out float cx, out float cy);
        outW = MathF.Max(0f, w * ScaleX);
        outH = MathF.Max(0f, h * ScaleY);
        outX = cx - (outW * 0.5f);
        outY = cy - (outH * 0.5f);
    }

    /// <summary>Resolves the accumulated <see cref="Transform2D"/> for <paramref name="nodeIndex"/> using a parent-index table (0 B GC).</summary>
    public static Transform2D ResolveForNode(
        ReadOnlySpan<ElementNode> nodes,
        ReadOnlySpan<LayoutBox> boxes,
        ReadOnlySpan<VisualEffect> effects,
        ReadOnlySpan<uint> parents,
        uint nodeIndex)
    {
        if (effects.IsEmpty || nodeIndex >= (uint)nodes.Length || nodeIndex >= (uint)boxes.Length)
        {
            return Identity;
        }

        Span<uint> chain = stackalloc uint[FrameBuilder.MaxDepth + 2];
        int count = 0;
        uint cursor = nodeIndex;
        while (cursor != ElementNode.NoneIndex && cursor < (uint)nodes.Length && count < chain.Length)
        {
            chain[count++] = cursor;
            cursor = cursor < (uint)parents.Length ? parents[(int)cursor] : ElementNode.NoneIndex;
        }

        Transform2D transform = Identity;
        for (int i = count - 1; i >= 0; i--)
        {
            uint idx = chain[i];
            transform = transform.ComposeNode(in nodes[(int)idx], in boxes[(int)idx], effects);
        }

        return transform;
    }
}

/// <summary>
/// Post-layout visual property groups eligible for automatic zero-relayout declarative transitions
/// (<c>transition*</c> Tailwind utilities). <see cref="Style.BorderWidth"/> is intentionally excluded
/// because border thickness affects <c>taffy</c> layout geometry.
/// </summary>
[Flags]
public enum TransitionProperty : ushort
{
    /// <summary>No automatic transitions (<c>transition-none</c>).</summary>
    None = 0,

    /// <summary>Background, border, text, and shadow colors (<c>transition-colors</c>).</summary>
    Colors = 1 << 0,

    /// <summary>Post-layout GPU opacity (<c>transition-opacity</c>).</summary>
    Opacity = 1 << 1,

    /// <summary>Post-layout GPU translate and scale (<c>transition-transform</c>).</summary>
    Transform = 1 << 2,

    /// <summary>Drop shadow offset, blur, spread, and color (<c>transition-shadow</c>).</summary>
    Shadow = 1 << 3,

    /// <summary>Per-corner border radii (included in <c>transition-all</c>).</summary>
    BorderRadius = 1 << 4,

    /// <summary>Automatic post-layout FLIP position gliding (<c>transition-layout</c>; opt-in, excluded from <see cref="All"/>).</summary>
    Layout = 1 << 5,

    /// <summary>Standard Tailwind <c>transition</c> shorthand (colors, opacity, shadow, transform).</summary>
    Default = Colors | Opacity | Shadow | Transform,

    /// <summary>Tailwind <c>transition-all</c> post-layout visual set (colors, opacity, shadow, transform, border-radius).</summary>
    All = Colors | Opacity | Shadow | Transform | BorderRadius,
}

/// <summary>
/// Blittable declarative FLIP layout-motion configuration compiled from Tailwind <c>transition-layout</c>
/// paired with optional <c>duration-*</c>, <c>ease-*</c>, and <c>ease-spring</c> tokens (0 B GC).
/// </summary>
public readonly struct FlipLayoutSpec : IEquatable<FlipLayoutSpec>
{
    /// <summary>Default FLIP motion specification: damped harmonic spring (<see cref="SpringConfig.Default"/>).</summary>
    public static FlipLayoutSpec Default => new(
        TransitionSpec.DefaultDurationSeconds,
        EasingCurve.EaseInOut,
        useSpring: true,
        SpringConfig.Default);

    /// <summary>Duration in seconds when <see cref="UseSpring"/> is <c>false</c> (<c>0.15s</c> default).</summary>
    public readonly float DurationSeconds;

    /// <summary>Cubic-Bézier timing curve when <see cref="UseSpring"/> is <c>false</c>.</summary>
    public readonly EasingCurve Curve;

    /// <summary>When <c>true</c>, FLIP offsets glide via damped harmonic springs instead of timed cubic-Bézier tweens.</summary>
    public readonly bool UseSpring;

    /// <summary>Spring physics parameters used when <see cref="UseSpring"/> is <c>true</c>.</summary>
    public readonly SpringConfig Spring;

    /// <summary>Creates a <see cref="FlipLayoutSpec"/>.</summary>
    public FlipLayoutSpec(
        float durationSeconds = TransitionSpec.DefaultDurationSeconds,
        EasingCurve curve = default,
        bool useSpring = true,
        SpringConfig spring = default)
    {
        DurationSeconds = float.IsFinite(durationSeconds) && durationSeconds >= 0f
            ? durationSeconds
            : TransitionSpec.DefaultDurationSeconds;
        Curve = curve.Equals(default) ? EasingCurve.EaseInOut : curve;
        UseSpring = useSpring;
        Spring = spring.Stiffness > 0f ? spring.Sanitize() : SpringConfig.Default;
    }

    /// <inheritdoc />
    public bool Equals(FlipLayoutSpec other) =>
        BitConverter.SingleToInt32Bits(DurationSeconds) == BitConverter.SingleToInt32Bits(other.DurationSeconds) &&
        Curve.Equals(other.Curve) &&
        UseSpring == other.UseSpring &&
        Spring.Equals(other.Spring);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is FlipLayoutSpec other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(
        BitConverter.SingleToInt32Bits(DurationSeconds),
        Curve,
        UseSpring,
        Spring);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(FlipLayoutSpec left, FlipLayoutSpec right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(FlipLayoutSpec left, FlipLayoutSpec right) => !left.Equals(right);
}

/// <summary>
/// Blittable declarative transition configuration compiled from Tailwind <c>transition*</c>,
/// <c>duration-*</c>, and <c>ease-*</c> tokens (0 B GC).
/// </summary>
public readonly struct TransitionSpec : IEquatable<TransitionSpec>
{
    /// <summary>Disabled transition specification.</summary>
    public static TransitionSpec None => default;

    /// <summary>Default Tailwind transition duration (<c>150 ms</c>).</summary>
    public const float DefaultDurationSeconds = 0.15f;

    /// <summary>Property groups to interpolate when target values change between frames.</summary>
    public readonly TransitionProperty Properties;

    /// <summary>Duration in seconds for timed cubic-Bézier channels (<c>0.15s</c> default).</summary>
    public readonly float DurationSeconds;

    /// <summary>Cubic-Bézier timing curve for timed channels (default <see cref="EasingCurve.EaseInOut"/>).</summary>
    public readonly EasingCurve Curve;

    /// <summary>When <c>true</c> (<c>ease-spring</c>), scalar/transform/opacity channels use damped harmonic springs instead of timed tweens.</summary>
    public readonly bool UseSpring;

    /// <summary>Creates a <see cref="TransitionSpec"/>.</summary>
    public TransitionSpec(
        TransitionProperty properties,
        float durationSeconds = DefaultDurationSeconds,
        EasingCurve curve = default,
        bool useSpring = false)
    {
        Properties = properties;
        DurationSeconds = float.IsFinite(durationSeconds) && durationSeconds >= 0f ? durationSeconds : DefaultDurationSeconds;
        Curve = curve.Equals(default) ? EasingCurve.EaseInOut : curve;
        UseSpring = useSpring;
    }

    /// <summary>True when at least one transition property group is enabled.</summary>
    public bool IsEnabled => Properties != TransitionProperty.None;

    /// <inheritdoc />
    public bool Equals(TransitionSpec other) =>
        Properties == other.Properties &&
        BitConverter.SingleToInt32Bits(DurationSeconds) == BitConverter.SingleToInt32Bits(other.DurationSeconds) &&
        Curve.Equals(other.Curve) &&
        UseSpring == other.UseSpring;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is TransitionSpec other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Properties, BitConverter.SingleToInt32Bits(DurationSeconds), Curve, UseSpring);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(TransitionSpec left, TransitionSpec right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(TransitionSpec left, TransitionSpec right) => !left.Equals(right);
}

/// <summary>
/// Built-in zero-GC looping animation presets compiled from Tailwind <c>animate-*</c> utilities.
/// </summary>
public enum PresetAnimation : byte
{
    /// <summary>No preset loop (<c>animate-none</c>).</summary>
    None = 0,

    /// <summary>Continuous 360° linear clockwise rotation (<c>animate-spin</c>, 1.0 s period).</summary>
    Spin = 1,

    /// <summary>Smooth opacity pulse <c>1.0 ↔ 0.5</c> (<c>animate-pulse</c>, 2.0 s full cycle).</summary>
    Pulse = 2,

    /// <summary>Smooth vertical bounce <c>0 ↔ -6 pt</c> (<c>animate-bounce</c>, 1.0 s full cycle).</summary>
    Bounce = 3,

    /// <summary>Expanding scale <c>1.0 → 1.75</c> + opacity <c>1.0 → 0.0</c> ripple (<c>animate-ping</c>, 1.0 s period).</summary>
    Ping = 4,
}
