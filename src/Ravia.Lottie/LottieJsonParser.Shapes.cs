using System.Text.Json;

namespace Ravia.Lottie;

/// <summary>
/// Zero-reflection, NativeAOT-safe Bodymovin v5.x JSON parser built directly on
/// <see cref="Utf8JsonReader"/> with a strict <see cref="LottieLimits.MaxNestingDepth"/> (<c>16</c>)
/// recursion cap.
/// </summary>
public static partial class LottieJsonParser
{
    private static LottieShapeItem[] ReadShapesArray(ref Utf8JsonReader reader, int depth)
    {
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartArray)
        {
            reader.Skip();
            return [];
        }

        if (depth > LottieLimits.MaxNestingDepth)
        {
            reader.Skip();
            return [];
        }

        List<LottieShapeItem> items = new();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType != JsonTokenType.StartObject)
            {
                reader.Skip();
                continue;
            }

            LottieShapeItem? item = ReadShapeItem(ref reader, depth);
            if (item is not null)
            {
                items.Add(item);
            }
        }

        return items.ToArray();
    }

    private static LottieShapeItem? ReadShapeItem(ref Utf8JsonReader reader, int depth)
    {
        string ty = string.Empty;
        bool hd = false;
        LottieShapeItem[]? groupItems = null;
        LottieTransform? groupTransform = null;
        LottieScalarProperty pointsOrDash = new(0f);
        LottieScalarProperty rotOrGap = new(0f);
        LottieScalarProperty dashOffset = new(0f);
        LottiePathProperty path = default;
        LottieColorProperty color = new(new LottieRgba(1f, 1f, 1f, 1f));
        CanvasFillRule fillRule = CanvasFillRule.NonZero;
        CanvasLineCap lineCap = CanvasLineCap.Round;
        CanvasLineJoin lineJoin = CanvasLineJoin.Round;
        float miterLimit = 4f;
        LottieGradientStopsProperty gradStops = default;
        bool hasDash = false;
        bool isTransform = false;

        // Track fields that collide across shape types (`r`, `s`, `e`, `o`, `p`, `w`, `d`, `t`, `g`, `ks`).
        LottieScalarProperty? propR = null;
        LottieScalarProperty? propW = null;
        LottieScalarProperty? propS = null;
        LottieScalarProperty? propE = null;
        LottieScalarProperty? propO = null;
        LottieScalarProperty? propOr = null;
        LottieScalarProperty? propIr = null;
        LottieScalarProperty? propPt = null;
        LottieVec2Property? propP = null;
        LottieVec2Property? propS2 = null;
        LottieVec2Property? propE2 = null;
        int? propSy = null;
        int? propT = null;

        // For transform items (`ty == "tr"`), capture raw transform fields if encountered before `ty`.
        LottieVec2Property trA = new(default(LottieVec2));
        LottieVec2Property trP = new(default(LottieVec2));
        LottieVec2Property trS = new(new LottieVec2(100f, 100f));
        LottieScalarProperty trR = new(0f);
        LottieScalarProperty trO = new(100f);
        LottieScalarProperty trSk = new(0f);
        LottieScalarProperty trSa = new(0f);

        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                continue;
            }

            if (reader.ValueTextEquals("ty"u8))
            {
                reader.Read();
                ty = reader.TokenType == JsonTokenType.String ? reader.GetString() ?? string.Empty : string.Empty;
                isTransform = ty == "tr";
            }
            else if (reader.ValueTextEquals("hd"u8))
            {
                hd = ReadBoolValue(ref reader);
            }
            else if (reader.ValueTextEquals("it"u8))
            {
                groupItems = ReadGroupItems(ref reader, depth + 1, out groupTransform);
            }
            else if (reader.ValueTextEquals("ks"u8))
            {
                path = ReadPathProperty(ref reader);
            }
            else if (reader.ValueTextEquals("c"u8))
            {
                color = ReadColorProperty(ref reader);
            }
            else if (reader.ValueTextEquals("o"u8))
            {
                LottieScalarProperty v = ReadScalarProperty(ref reader, 100f);
                propO = v;
                trO = v;
            }
            else if (reader.ValueTextEquals("w"u8))
            {
                propW = ReadScalarProperty(ref reader, 1f);
            }
            else if (reader.ValueTextEquals("r"u8))
            {
                // `r` is scalar roundness (`rc`), fill rule (`fl`/`gf`: int 1 or 2), or rotation (`sr`/`tr`).
                if (reader.Read())
                {
                    if (reader.TokenType == JsonTokenType.Number)
                    {
                        float num = reader.GetSingle();
                        fillRule = (int)num == 2 ? CanvasFillRule.EvenOdd : CanvasFillRule.NonZero;
                        propR = new LottieScalarProperty(num);
                        trR = new LottieScalarProperty(num);
                    }
                    else if (reader.TokenType == JsonTokenType.StartObject)
                    {
                        LottieScalarProperty sc = ReadScalarPropertyBody(ref reader, 0f);
                        propR = sc;
                        trR = sc;
                    }
                    else
                    {
                        reader.Skip();
                    }
                }
            }
            else if (reader.ValueTextEquals("p"u8))
            {
                LottieVec2Property v = ReadVec2Property(ref reader, default);
                propP = v;
                trP = v;
            }
            else if (reader.ValueTextEquals("a"u8))
            {
                trA = ReadVec2Property(ref reader, default);
            }
            else if (reader.ValueTextEquals("s"u8))
            {
                // `s` is Vec2 for `rc`/`el`/`gf`/`gs`/`tr` and Scalar for `tm` (trim start).
                if (reader.Read())
                {
                    if (reader.TokenType == JsonTokenType.StartObject)
                    {
                        ReadDualScalarOrVec2Body(ref reader, out LottieScalarProperty sVal, out LottieVec2Property vVal);
                        propS = sVal;
                        propS2 = vVal;
                        trS = vVal;
                    }
                    else
                    {
                        reader.Skip();
                    }
                }
            }
            else if (reader.ValueTextEquals("e"u8))
            {
                if (reader.Read())
                {
                    if (reader.TokenType == JsonTokenType.StartObject)
                    {
                        ReadDualScalarOrVec2Body(ref reader, out LottieScalarProperty sVal, out LottieVec2Property vVal);
                        propE = sVal;
                        propE2 = vVal;
                    }
                    else
                    {
                        reader.Skip();
                    }
                }
            }
            else if (reader.ValueTextEquals("sk"u8))
            {
                trSk = ReadScalarProperty(ref reader, 0f);
            }
            else if (reader.ValueTextEquals("sa"u8))
            {
                trSa = ReadScalarProperty(ref reader, 0f);
            }
            else if (reader.ValueTextEquals("lc"u8))
            {
                lineCap = ReadIntValue(ref reader, 2) switch
                {
                    1 => CanvasLineCap.Butt,
                    3 => CanvasLineCap.Square,
                    _ => CanvasLineCap.Round,
                };
            }
            else if (reader.ValueTextEquals("lj"u8))
            {
                lineJoin = ReadIntValue(ref reader, 2) switch
                {
                    1 => CanvasLineJoin.Miter,
                    3 => CanvasLineJoin.Bevel,
                    _ => CanvasLineJoin.Round,
                };
            }
            else if (reader.ValueTextEquals("ml"u8))
            {
                miterLimit = ReadFloatValue(ref reader, 4f);
            }
            else if (reader.ValueTextEquals("d"u8))
            {
                if (reader.Read() && reader.TokenType == JsonTokenType.StartArray)
                {
                    hasDash = ReadDashArray(ref reader, out pointsOrDash, out rotOrGap, out dashOffset);
                }
                else
                {
                    reader.Skip();
                }
            }
            else if (reader.ValueTextEquals("t"u8))
            {
                propT = ReadIntValue(ref reader, 1);
            }
            else if (reader.ValueTextEquals("g"u8))
            {
                gradStops = ReadGradientStopsObject(ref reader);
            }
            else if (reader.ValueTextEquals("sy"u8))
            {
                propSy = ReadIntValue(ref reader, 1);
            }
            else if (reader.ValueTextEquals("pt"u8))
            {
                propPt = ReadScalarProperty(ref reader, 5f);
            }
            else if (reader.ValueTextEquals("or"u8))
            {
                propOr = ReadScalarProperty(ref reader, 50f);
            }
            else if (reader.ValueTextEquals("ir"u8))
            {
                propIr = ReadScalarProperty(ref reader, 25f);
            }
            else
            {
                reader.Read();
                reader.Skip();
            }
        }

        if (isTransform)
        {
            var parsedTr = new LottieTransform
            {
                Anchor = trA,
                Position = trP,
                Scale = trS,
                Rotation = trR,
                Opacity = trO,
                Skew = trSk,
                SkewAxis = trSa,
            };
            return new LottieShapeItem { Kind = LottieShapeKind.Group, GroupTransform = parsedTr, Hidden = true };
        }

        switch (ty)
        {
            case "gr":
                return new LottieShapeItem
                {
                    Kind = LottieShapeKind.Group,
                    Hidden = hd,
                    Items = groupItems ?? [],
                    GroupTransform = groupTransform ?? new LottieTransform(),
                };

            case "rc":
                return new LottieShapeItem
                {
                    Kind = LottieShapeKind.Rect,
                    Hidden = hd,
                    Position = propP ?? default,
                    Size = propS2 ?? default,
                    ScalarA = propR ?? new LottieScalarProperty(0f),
                };

            case "el":
                return new LottieShapeItem
                {
                    Kind = LottieShapeKind.Ellipse,
                    Hidden = hd,
                    Position = propP ?? default,
                    Size = propS2 ?? default,
                };

            case "sr":
                return new LottieShapeItem
                {
                    Kind = LottieShapeKind.PolyStar,
                    Hidden = hd,
                    SubType = propSy ?? 1,
                    Position = propP ?? default,
                    ScalarB = propOr ?? new LottieScalarProperty(50f),
                    ScalarC = propIr ?? new LottieScalarProperty(25f),
                    ScalarD = propPt ?? new LottieScalarProperty(5f),
                    ScalarE = propR ?? new LottieScalarProperty(0f),
                };

            case "sh":
                return new LottieShapeItem
                {
                    Kind = LottieShapeKind.Path,
                    Hidden = hd,
                    Path = path,
                };

            case "fl":
                return new LottieShapeItem
                {
                    Kind = LottieShapeKind.Fill,
                    Hidden = hd,
                    Color = color,
                    Opacity = propO ?? new LottieScalarProperty(100f),
                    FillRule = fillRule,
                };

            case "st":
                return new LottieShapeItem
                {
                    Kind = LottieShapeKind.Stroke,
                    Hidden = hd,
                    Color = color,
                    Opacity = propO ?? new LottieScalarProperty(100f),
                    ScalarA = propW ?? new LottieScalarProperty(1f),
                    LineCap = lineCap,
                    LineJoin = lineJoin,
                    MiterLimit = miterLimit,
                    HasDash = hasDash,
                    ScalarD = pointsOrDash,
                    ScalarE = rotOrGap,
                    ScalarF = dashOffset,
                };

            case "gf":
                return new LottieShapeItem
                {
                    Kind = LottieShapeKind.GradientFill,
                    Hidden = hd,
                    SubType = propT ?? 1,
                    GradientStart = propS2 ?? default,
                    GradientEnd = propE2 ?? default,
                    GradientStops = gradStops,
                    Opacity = propO ?? new LottieScalarProperty(100f),
                    FillRule = fillRule,
                };

            case "gs":
                return new LottieShapeItem
                {
                    Kind = LottieShapeKind.GradientStroke,
                    Hidden = hd,
                    SubType = propT ?? 1,
                    GradientStart = propS2 ?? default,
                    GradientEnd = propE2 ?? default,
                    GradientStops = gradStops,
                    Opacity = propO ?? new LottieScalarProperty(100f),
                    ScalarA = propW ?? new LottieScalarProperty(1f),
                    LineCap = lineCap,
                    LineJoin = lineJoin,
                    MiterLimit = miterLimit,
                    HasDash = hasDash,
                    ScalarD = pointsOrDash,
                    ScalarE = rotOrGap,
                    ScalarF = dashOffset,
                };

            case "tm":
                return new LottieShapeItem
                {
                    Kind = LottieShapeKind.TrimPath,
                    Hidden = hd,
                    ScalarA = propS ?? new LottieScalarProperty(0f),
                    ScalarB = propE ?? new LottieScalarProperty(100f),
                    ScalarC = propO ?? new LottieScalarProperty(0f),
                };

            default:
                return null;
        }
    }

    private static LottieShapeItem[] ReadGroupItems(ref Utf8JsonReader reader, int depth, out LottieTransform? groupTransform)
    {
        groupTransform = null;
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartArray)
        {
            reader.Skip();
            return [];
        }

        if (depth > LottieLimits.MaxNestingDepth)
        {
            reader.Skip();
            return [];
        }

        List<LottieShapeItem> items = new();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType != JsonTokenType.StartObject)
            {
                reader.Skip();
                continue;
            }

            LottieShapeItem? child = ReadShapeItem(ref reader, depth);
            if (child is null)
            {
                continue;
            }

            if (child.Kind == LottieShapeKind.Group && child.Hidden && child.Items is null && child.GroupTransform is not null)
            {
                groupTransform = child.GroupTransform;
            }
            else
            {
                items.Add(child);
            }
        }

        return items.ToArray();
    }

    private static bool ReadDashArray(
        ref Utf8JsonReader reader,
        out LottieScalarProperty dashLen,
        out LottieScalarProperty gapLen,
        out LottieScalarProperty offset)
    {
        dashLen = new LottieScalarProperty(0f);
        gapLen = new LottieScalarProperty(0f);
        offset = new LottieScalarProperty(0f);
        bool hasDash = false;
        bool hasGap = false;

        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType != JsonTokenType.StartObject)
            {
                reader.Skip();
                continue;
            }

            string n = string.Empty;
            LottieScalarProperty val = new(0f);
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                if (reader.TokenType != JsonTokenType.PropertyName)
                {
                    continue;
                }

                if (reader.ValueTextEquals("n"u8))
                {
                    reader.Read();
                    n = reader.TokenType == JsonTokenType.String ? reader.GetString() ?? string.Empty : string.Empty;
                }
                else if (reader.ValueTextEquals("v"u8))
                {
                    val = ReadScalarProperty(ref reader, 0f);
                }
                else
                {
                    reader.Read();
                    reader.Skip();
                }
            }

            if (n == "d" && !hasDash)
            {
                dashLen = val;
                hasDash = true;
            }
            else if (n == "g" && !hasGap)
            {
                gapLen = val;
                hasGap = true;
            }
            else if (n == "o")
            {
                offset = val;
            }
        }

        if (hasDash && !hasGap)
        {
            gapLen = dashLen;
        }

        return hasDash;
    }

    private static LottieGradientStopsProperty ReadGradientStopsObject(ref Utf8JsonReader reader)
    {
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
        {
            reader.Skip();
            return default;
        }

        int p = 2;
        float[]? staticVals = null;
        LottieKeyframe<float[]>[]? kfs = null;

        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                continue;
            }

            if (reader.ValueTextEquals("p"u8))
            {
                p = ReadIntValue(ref reader, 2);
            }
            else if (reader.ValueTextEquals("k"u8))
            {
                ReadFloatArrayProperty(ref reader, out staticVals, out kfs);
            }
            else
            {
                reader.Read();
                reader.Skip();
            }
        }

        return kfs is not null
            ? new LottieGradientStopsProperty(p, kfs)
            : new LottieGradientStopsProperty(p, staticVals);
    }

    private static void ReadFloatArrayProperty(
        ref Utf8JsonReader reader,
        out float[]? staticValues,
        out LottieKeyframe<float[]>[]? keyframes)
    {
        staticValues = null;
        keyframes = null;
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
        {
            reader.Skip();
            return;
        }

        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                continue;
            }

            if (reader.ValueTextEquals("k"u8))
            {
                if (!reader.Read() || reader.TokenType != JsonTokenType.StartArray)
                {
                    reader.Skip();
                    continue;
                }

                List<float> nums = new();
                List<LottieKeyframe<float[]>> kfList = new();
                bool isKf = false;
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                {
                    if (reader.TokenType == JsonTokenType.StartObject)
                    {
                        isKf = true;
                        kfList.Add(ReadFloatArrayKeyframe(ref reader));
                    }
                    else if (reader.TokenType == JsonTokenType.Number)
                    {
                        nums.Add(reader.GetSingle());
                    }
                    else
                    {
                        reader.Skip();
                    }
                }

                if (isKf)
                {
                    keyframes = kfList.ToArray();
                }
                else
                {
                    staticValues = nums.ToArray();
                }
            }
            else
            {
                reader.Read();
                reader.Skip();
            }
        }
    }

    private static LottieKeyframe<float[]> ReadFloatArrayKeyframe(ref Utf8JsonReader reader)
    {
        float t = 0f;
        float[] s = [];
        float[] e = [];
        bool hasE = false;
        bool hold = false;
        float ox = 0f, oy = 0f, ix = 1f, iy = 1f;

        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                continue;
            }

            if (reader.ValueTextEquals("t"u8))
            {
                t = ReadFloatValue(ref reader, 0f);
            }
            else if (reader.ValueTextEquals("s"u8))
            {
                s = ReadFloatList(ref reader);
            }
            else if (reader.ValueTextEquals("e"u8))
            {
                e = ReadFloatList(ref reader);
                hasE = true;
            }
            else if (reader.ValueTextEquals("h"u8))
            {
                hold = ReadIntValue(ref reader, 0) != 0;
            }
            else if (reader.ValueTextEquals("o"u8))
            {
                ReadTangent(ref reader, out ox, out oy, 0f, 0f);
            }
            else if (reader.ValueTextEquals("i"u8))
            {
                ReadTangent(ref reader, out ix, out iy, 1f, 1f);
            }
            else
            {
                reader.Read();
                reader.Skip();
            }
        }

        return new LottieKeyframe<float[]>(t, s, e, hasE, hold, ox, oy, ix, iy);
    }

}
