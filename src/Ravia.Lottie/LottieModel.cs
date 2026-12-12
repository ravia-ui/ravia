namespace Ravia.Lottie;

/// <summary>Maximum permitted precomp, shape-group, and layer-parenting nesting depth.</summary>
public static class LottieLimits
{
    /// <summary>Hard recursion cap enforced during JSON parsing and runtime evaluation.</summary>
    public const int MaxNestingDepth = 16;
}

/// <summary>Immutable 2D vector point used inside <see cref="LottieAnimation"/> models.</summary>
public readonly struct LottieVec2
{
    /// <summary>Horizontal coordinate.</summary>
    public readonly float X;

    /// <summary>Vertical coordinate.</summary>
    public readonly float Y;

    /// <summary>Creates a <see cref="LottieVec2"/>.</summary>
    public LottieVec2(float x, float y)
    {
        X = x;
        Y = y;
    }
}

/// <summary>Immutable normalized RGBA color (<c>[0..1]</c> per channel) stored in Lottie models.</summary>
public readonly struct LottieRgba
{
    /// <summary>Red channel in <c>[0, 1]</c>.</summary>
    public readonly float R;

    /// <summary>Green channel in <c>[0, 1]</c>.</summary>
    public readonly float G;

    /// <summary>Blue channel in <c>[0, 1]</c>.</summary>
    public readonly float B;

    /// <summary>Alpha channel in <c>[0, 1]</c>.</summary>
    public readonly float A;

    /// <summary>Creates a <see cref="LottieRgba"/>.</summary>
    public LottieRgba(float r, float g, float b, float a = 1f)
    {
        R = r;
        G = g;
        B = b;
        A = a;
    }

    /// <summary>Converts to a literal <see cref="ColorToken"/> multiplied by <paramref name="opacityScale"/>.</summary>
    public ColorToken ToColorToken(float opacityScale)
    {
        byte r = (byte)Math.Clamp((int)MathF.Round(R * 255f), 0, 255);
        byte g = (byte)Math.Clamp((int)MathF.Round(G * 255f), 0, 255);
        byte b = (byte)Math.Clamp((int)MathF.Round(B * 255f), 0, 255);
        byte a = (byte)Math.Clamp((int)MathF.Round(A * opacityScale * 255f), 0, 255);
        return ColorToken.FromRgba(r, g, b, a);
    }
}

/// <summary>Cubic-Bezier easing keyframe for scalar/vector/color/path properties.</summary>
public readonly struct LottieKeyframe<T>
{
    /// <summary>Frame time at which this keyframe begins.</summary>
    public readonly float Time;

    /// <summary>Value at <see cref="Time"/>.</summary>
    public readonly T StartValue;

    /// <summary>Optional explicit end value (legacy Bodymovin v4/v5 compatibility).</summary>
    public readonly T EndValue;

    /// <summary>True when <see cref="EndValue"/> was explicitly provided.</summary>
    public readonly bool HasEndValue;

    /// <summary>Hold keyframe flag (no interpolation to next keyframe).</summary>
    public readonly bool Hold;

    /// <summary>Cubic-Bezier outgoing tangent X (<c>[0, 1]</c>).</summary>
    public readonly float OutX;

    /// <summary>Cubic-Bezier outgoing tangent Y.</summary>
    public readonly float OutY;

    /// <summary>Cubic-Bezier incoming tangent X (<c>[0, 1]</c>).</summary>
    public readonly float InX;

    /// <summary>Cubic-Bezier incoming tangent Y.</summary>
    public readonly float InY;

    /// <summary>Creates a <see cref="LottieKeyframe{T}"/>.</summary>
    public LottieKeyframe(
        float time,
        T startValue,
        T endValue,
        bool hasEndValue,
        bool hold,
        float outX,
        float outY,
        float inX,
        float inY)
    {
        Time = time;
        StartValue = startValue;
        EndValue = endValue;
        HasEndValue = hasEndValue;
        Hold = hold;
        OutX = outX;
        OutY = outY;
        InX = inX;
        InY = inY;
    }
}

/// <summary>Static or keyframed scalar property.</summary>
public readonly struct LottieScalarProperty
{
    /// <summary>Constant value when <see cref="Keyframes"/> is empty.</summary>
    public readonly float StaticValue;

    /// <summary>Sorted keyframes when animated.</summary>
    public readonly LottieKeyframe<float>[]? Keyframes;

    /// <summary>Creates a static scalar property.</summary>
    public LottieScalarProperty(float value)
    {
        StaticValue = value;
        Keyframes = null;
    }

    /// <summary>Creates a keyframed scalar property.</summary>
    public LottieScalarProperty(LottieKeyframe<float>[] keyframes)
    {
        StaticValue = keyframes.Length > 0 ? keyframes[0].StartValue : 0f;
        Keyframes = keyframes;
    }
}

/// <summary>Static or keyframed 2D vector property (supporting split X/Y channels).</summary>
public readonly struct LottieVec2Property
{
    /// <summary>Constant value when non-animated.</summary>
    public readonly LottieVec2 StaticValue;

    /// <summary>Combined 2D keyframes when animated without split dimensions.</summary>
    public readonly LottieKeyframe<LottieVec2>[]? Keyframes;

    /// <summary>True when X and Y are animated independently.</summary>
    public readonly bool IsSplit;

    /// <summary>Independent X scalar channel when <see cref="IsSplit"/> is <c>true</c>.</summary>
    public readonly LottieScalarProperty SplitX;

    /// <summary>Independent Y scalar channel when <see cref="IsSplit"/> is <c>true</c>.</summary>
    public readonly LottieScalarProperty SplitY;

    /// <summary>Creates a static 2D vector property.</summary>
    public LottieVec2Property(LottieVec2 value)
    {
        StaticValue = value;
        Keyframes = null;
        IsSplit = false;
        SplitX = default;
        SplitY = default;
    }

    /// <summary>Creates a keyframed 2D vector property.</summary>
    public LottieVec2Property(LottieKeyframe<LottieVec2>[] keyframes)
    {
        StaticValue = keyframes.Length > 0 ? keyframes[0].StartValue : default;
        Keyframes = keyframes;
        IsSplit = false;
        SplitX = default;
        SplitY = default;
    }

    /// <summary>Creates a split-dimension 2D vector property.</summary>
    public LottieVec2Property(LottieScalarProperty splitX, LottieScalarProperty splitY)
    {
        StaticValue = new LottieVec2(splitX.StaticValue, splitY.StaticValue);
        Keyframes = null;
        IsSplit = true;
        SplitX = splitX;
        SplitY = splitY;
    }
}

/// <summary>Static or keyframed RGBA color property.</summary>
public readonly struct LottieColorProperty
{
    /// <summary>Constant color when non-animated.</summary>
    public readonly LottieRgba StaticValue;

    /// <summary>Color keyframes when animated.</summary>
    public readonly LottieKeyframe<LottieRgba>[]? Keyframes;

    /// <summary>Creates a static color property.</summary>
    public LottieColorProperty(LottieRgba value)
    {
        StaticValue = value;
        Keyframes = null;
    }

    /// <summary>Creates a keyframed color property.</summary>
    public LottieColorProperty(LottieKeyframe<LottieRgba>[] keyframes)
    {
        StaticValue = keyframes.Length > 0 ? keyframes[0].StartValue : new LottieRgba(1f, 1f, 1f, 1f);
        Keyframes = keyframes;
    }
}

/// <summary>Immutable Bezier contour vertex/tangent set parsed from a Bodymovin <c>ks</c> shape.</summary>
public sealed class LottieBezierData
{
    /// <summary>Anchor vertices.</summary>
    public LottieVec2[] Vertices { get; }

    /// <summary>Incoming relative Bezier tangents.</summary>
    public LottieVec2[] InTangents { get; }

    /// <summary>Outgoing relative Bezier tangents.</summary>
    public LottieVec2[] OutTangents { get; }

    /// <summary>Whether the contour is closed.</summary>
    public bool Closed { get; }

    /// <summary>Creates an immutable <see cref="LottieBezierData"/>.</summary>
    public LottieBezierData(LottieVec2[] vertices, LottieVec2[] inTangents, LottieVec2[] outTangents, bool closed)
    {
        Vertices = vertices;
        InTangents = inTangents;
        OutTangents = outTangents;
        Closed = closed;
    }
}

/// <summary>Static or keyframed Bezier shape property.</summary>
public readonly struct LottiePathProperty
{
    /// <summary>Static Bezier contour.</summary>
    public readonly LottieBezierData? StaticValue;

    /// <summary>Keyframed Bezier contours (morphed vertex-by-vertex when vertex counts match).</summary>
    public readonly LottieKeyframe<LottieBezierData>[]? Keyframes;

    /// <summary>Creates a static path property.</summary>
    public LottiePathProperty(LottieBezierData? value)
    {
        StaticValue = value;
        Keyframes = null;
    }

    /// <summary>Creates a keyframed path property.</summary>
    public LottiePathProperty(LottieKeyframe<LottieBezierData>[] keyframes)
    {
        StaticValue = keyframes.Length > 0 ? keyframes[0].StartValue : null;
        Keyframes = keyframes;
    }
}

/// <summary>Static or keyframed gradient stop array (<c>[p0, r0, g0, b0, ...]</c>).</summary>
public readonly struct LottieGradientStopsProperty
{
    /// <summary>Declared number of RGB color stops (<c>g.p</c>).</summary>
    public readonly int ColorStopCount;

    /// <summary>Static packed float stops.</summary>
    public readonly float[]? StaticValues;

    /// <summary>Animated packed float stops.</summary>
    public readonly LottieKeyframe<float[]>[]? Keyframes;

    /// <summary>Creates a static gradient stops property.</summary>
    public LottieGradientStopsProperty(int colorStopCount, float[]? staticValues)
    {
        ColorStopCount = colorStopCount;
        StaticValues = staticValues;
        Keyframes = null;
    }

    /// <summary>Creates a keyframed gradient stops property.</summary>
    public LottieGradientStopsProperty(int colorStopCount, LottieKeyframe<float[]>[] keyframes)
    {
        ColorStopCount = colorStopCount;
        StaticValues = keyframes.Length > 0 ? keyframes[0].StartValue : null;
        Keyframes = keyframes;
    }
}

/// <summary>Animated 2D layer or shape-group transform (<c>ks</c> / <c>tr</c>).</summary>
public sealed class LottieTransform
{
    /// <summary>Anchor point (<c>a</c>).</summary>
    public LottieVec2Property Anchor { get; init; } = new(new LottieVec2(0f, 0f));

    /// <summary>Position (<c>p</c>).</summary>
    public LottieVec2Property Position { get; init; } = new(new LottieVec2(0f, 0f));

    /// <summary>Scale in percent (<c>s</c>, default <c>100, 100</c>).</summary>
    public LottieVec2Property Scale { get; init; } = new(new LottieVec2(100f, 100f));

    /// <summary>Clockwise rotation in degrees (<c>r</c>).</summary>
    public LottieScalarProperty Rotation { get; init; } = new(0f);

    /// <summary>Opacity in percent (<c>o</c>, default <c>100</c>).</summary>
    public LottieScalarProperty Opacity { get; init; } = new(100f);

    /// <summary>Skew angle in degrees (<c>sk</c>).</summary>
    public LottieScalarProperty Skew { get; init; } = new(0f);

    /// <summary>Skew axis angle in degrees (<c>sa</c>).</summary>
    public LottieScalarProperty SkewAxis { get; init; } = new(0f);
}

/// <summary>Discriminant for Bodymovin shape items inside a shape layer or group.</summary>
public enum LottieShapeKind : byte
{
    /// <summary>Nested shape group (<c>gr</c>).</summary>
    Group = 0,

    /// <summary>Rounded or sharp rectangle (<c>rc</c>).</summary>
    Rect = 1,

    /// <summary>Ellipse (<c>el</c>).</summary>
    Ellipse = 2,

    /// <summary>Polygon or star (<c>sr</c>).</summary>
    PolyStar = 3,

    /// <summary>Explicit Bezier path (<c>sh</c>).</summary>
    Path = 4,

    /// <summary>Solid color fill (<c>fl</c>).</summary>
    Fill = 5,

    /// <summary>Solid color stroke (<c>st</c>).</summary>
    Stroke = 6,

    /// <summary>Linear or radial gradient fill (<c>gf</c>).</summary>
    GradientFill = 7,

    /// <summary>Linear or radial gradient stroke (<c>gs</c>).</summary>
    GradientStroke = 8,

    /// <summary>Trim path modifier (<c>tm</c>).</summary>
    TrimPath = 9,
}

/// <summary>Immutable shape element inside a Bodymovin shape layer or group.</summary>
public sealed class LottieShapeItem
{
    /// <summary>Shape item kind.</summary>
    public LottieShapeKind Kind { get; init; }

    /// <summary>Hidden flag (<c>hd</c>).</summary>
    public bool Hidden { get; init; }

    /// <summary>Child items when <see cref="Kind"/> is <see cref="LottieShapeKind.Group"/>.</summary>
    public LottieShapeItem[]? Items { get; init; }

    /// <summary>Group transform when <see cref="Kind"/> is <see cref="LottieShapeKind.Group"/>.</summary>
    public LottieTransform? GroupTransform { get; init; }

    /// <summary>Position property (<c>rc</c>, <c>el</c>, <c>sr</c>).</summary>
    public LottieVec2Property Position { get; init; }

    /// <summary>Size property (<c>rc</c>, <c>el</c>).</summary>
    public LottieVec2Property Size { get; init; }

    /// <summary>Corner roundness (<c>rc</c>) or stroke width (<c>st</c>, <c>gs</c>).</summary>
    public LottieScalarProperty ScalarA { get; init; }

    /// <summary>Trim end (<c>tm</c>) or outer radius (<c>sr</c>).</summary>
    public LottieScalarProperty ScalarB { get; init; }

    /// <summary>Trim offset (<c>tm</c>) or inner radius (<c>sr</c>).</summary>
    public LottieScalarProperty ScalarC { get; init; }

    /// <summary>Star point count (<c>sr</c>) or dash length (<c>st</c>).</summary>
    public LottieScalarProperty ScalarD { get; init; }

    /// <summary>Star rotation (<c>sr</c>) or dash gap (<c>st</c>).</summary>
    public LottieScalarProperty ScalarE { get; init; }

    /// <summary>Dash offset (<c>st</c>).</summary>
    public LottieScalarProperty ScalarF { get; init; }

    /// <summary>Star type (<c>1</c>=star, <c>2</c>=polygon) or gradient type (<c>1</c>=linear, <c>2</c>=radial).</summary>
    public int SubType { get; init; }

    /// <summary>Explicit Bezier path (<c>sh</c>).</summary>
    public LottiePathProperty Path { get; init; }

    /// <summary>Fill or stroke solid color (<c>fl</c>, <c>st</c>).</summary>
    public LottieColorProperty Color { get; init; }

    /// <summary>Fill or stroke opacity in percent (<c>0..100</c>).</summary>
    public LottieScalarProperty Opacity { get; init; } = new(100f);

    /// <summary>Fill rule (<c>fl</c>, <c>gf</c>).</summary>
    public CanvasFillRule FillRule { get; init; }

    /// <summary>Stroke line cap (<c>st</c>, <c>gs</c>).</summary>
    public CanvasLineCap LineCap { get; init; } = CanvasLineCap.Round;

    /// <summary>Stroke line join (<c>st</c>, <c>gs</c>).</summary>
    public CanvasLineJoin LineJoin { get; init; } = CanvasLineJoin.Round;

    /// <summary>Stroke miter limit (<c>st</c>, <c>gs</c>).</summary>
    public float MiterLimit { get; init; } = 4f;

    /// <summary>Gradient start point (<c>gf</c>, <c>gs</c>).</summary>
    public LottieVec2Property GradientStart { get; init; }

    /// <summary>Gradient end point (<c>gf</c>, <c>gs</c>).</summary>
    public LottieVec2Property GradientEnd { get; init; }

    /// <summary>Gradient stops (<c>gf</c>, <c>gs</c>).</summary>
    public LottieGradientStopsProperty GradientStops { get; init; }

    /// <summary>True when a stroke carries a dash pattern.</summary>
    public bool HasDash { get; init; }
}

/// <summary>Bodymovin layer type discriminant.</summary>
public enum LottieLayerType : byte
{
    /// <summary>Precomposition reference layer (<c>ty = 0</c>).</summary>
    Precomp = 0,

    /// <summary>Solid color rectangle layer (<c>ty = 1</c>).</summary>
    Solid = 1,

    /// <summary>Null transform parent layer (<c>ty = 3</c>).</summary>
    Null = 3,

    /// <summary>Vector shape layer (<c>ty = 4</c>).</summary>
    Shape = 4,

    /// <summary>Unsupported / ignored layer type.</summary>
    Unknown = 255,
}

/// <summary>Immutable Bodymovin animation layer.</summary>
public sealed class LottieLayer
{
    /// <summary>Layer index (<c>ind</c>) referenced by child layers' <see cref="ParentIndex"/>.</summary>
    public int Index { get; init; } = -1;

    /// <summary>Parent layer index (<c>parent</c>, <c>-1</c> = no parent).</summary>
    public int ParentIndex { get; init; } = -1;

    /// <summary>Layer type.</summary>
    public LottieLayerType Type { get; init; } = LottieLayerType.Unknown;

    /// <summary>In-point frame (inclusive).</summary>
    public float InPoint { get; init; }

    /// <summary>Out-point frame (exclusive).</summary>
    public float OutPoint { get; init; }

    /// <summary>Time start offset in frames (<c>st</c>).</summary>
    public float StartTime { get; init; }

    /// <summary>Hidden flag (<c>hd</c>).</summary>
    public bool Hidden { get; init; }

    /// <summary>Hardware blend mode mapped from Bodymovin <c>bm</c>.</summary>
    public CanvasBlendMode BlendMode { get; init; }

    /// <summary>Layer 2D transform (<c>ks</c>).</summary>
    public LottieTransform Transform { get; init; } = new();

    /// <summary>Referenced precomp asset ID (<c>refId</c>).</summary>
    public string? RefId { get; init; }

    /// <summary>Solid layer fill color (<c>sc</c>).</summary>
    public LottieRgba SolidColor { get; init; }

    /// <summary>Solid layer width (<c>sw</c>).</summary>
    public float SolidWidth { get; init; }

    /// <summary>Solid layer height (<c>sh</c>).</summary>
    public float SolidHeight { get; init; }

    /// <summary>Vector shapes when <see cref="Type"/> is <see cref="LottieLayerType.Shape"/>.</summary>
    public LottieShapeItem[] Shapes { get; init; } = [];
}

/// <summary>Precomposition asset containing nested layers.</summary>
public sealed class LottiePrecompAsset
{
    /// <summary>Asset identifier (<c>id</c>).</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>Layers inside this precomposition.</summary>
    public LottieLayer[] Layers { get; init; } = [];
}

/// <summary>
/// Immutable parsed Bodymovin v5.x vector animation model ready for zero-GC evaluation in
/// <see cref="LottieView"/> and <see cref="LottieEvaluator"/>.
/// </summary>
public sealed class LottieAnimation
{
    /// <summary>Optional composition name (<c>nm</c>).</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Natural composition width in logical units (<c>w</c>).</summary>
    public float Width { get; init; }

    /// <summary>Natural composition height in logical units (<c>h</c>).</summary>
    public float Height { get; init; }

    /// <summary>Start frame (<c>ip</c>).</summary>
    public float InPoint { get; init; }

    /// <summary>End frame (<c>op</c>).</summary>
    public float OutPoint { get; init; }

    /// <summary>Frames per second (<c>fr</c>).</summary>
    public float FrameRate { get; init; } = 60f;

    /// <summary>Root layers in Bodymovin top-to-bottom order.</summary>
    public LottieLayer[] Layers { get; init; } = [];

    /// <summary>Precomposition assets (<c>assets</c>).</summary>
    public LottiePrecompAsset[] Assets { get; init; } = [];

    /// <summary>Total frame count (<c>OutPoint - InPoint</c>).</summary>
    public float FrameCount => MathF.Max(0f, OutPoint - InPoint);

    /// <summary>Total playback duration in seconds.</summary>
    public float DurationSeconds => FrameRate > 0f ? FrameCount / FrameRate : 0f;

    /// <summary>Parses UTF-8 Bodymovin v5.x JSON using zero-reflection <see cref="System.Text.Json.Utf8JsonReader"/>.</summary>
    public static LottieAnimation Parse(ReadOnlySpan<byte> utf8Json) => LottieJsonParser.Parse(utf8Json);

    /// <summary>Parses a Bodymovin v5.x JSON string using zero-reflection <see cref="System.Text.Json.Utf8JsonReader"/>.</summary>
    public static LottieAnimation Parse(string json) => LottieJsonParser.Parse(json);

    internal LottiePrecompAsset? FindAsset(string? id)
    {
        if (string.IsNullOrEmpty(id))
        {
            return null;
        }

        for (int i = 0; i < Assets.Length; i++)
        {
            if (string.Equals(Assets[i].Id, id, StringComparison.Ordinal))
            {
                return Assets[i];
            }
        }

        return null;
    }
}
