using System.Globalization;
using System.Text.Json;

namespace Ravia.Lottie;

/// <summary>
/// Zero-reflection, NativeAOT-safe Bodymovin v5.x JSON parser built directly on
/// <see cref="Utf8JsonReader"/> with a strict <see cref="LottieLimits.MaxNestingDepth"/> (<c>16</c>)
/// recursion cap.
/// </summary>
public static partial class LottieJsonParser
{
    private static LottieScalarProperty ReadScalarProperty(ref Utf8JsonReader reader, float fallback)
    {
        if (!reader.Read())
        {
            return new LottieScalarProperty(fallback);
        }

        if (reader.TokenType == JsonTokenType.Number)
        {
            return new LottieScalarProperty(reader.GetSingle());
        }

        if (reader.TokenType != JsonTokenType.StartObject)
        {
            reader.Skip();
            return new LottieScalarProperty(fallback);
        }

        return ReadScalarPropertyBody(ref reader, fallback);
    }

    private static LottieScalarProperty ReadScalarPropertyBody(ref Utf8JsonReader reader, float fallback)
    {
        float staticVal = fallback;
        LottieKeyframe<float>[]? kfs = null;

        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                continue;
            }

            if (reader.ValueTextEquals("k"u8))
            {
                if (!reader.Read())
                {
                    break;
                }

                if (reader.TokenType == JsonTokenType.Number)
                {
                    staticVal = reader.GetSingle();
                }
                else if (reader.TokenType == JsonTokenType.StartArray)
                {
                    List<LottieKeyframe<float>> list = new();
                    bool isKf = false;
                    bool gotNum = false;
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                    {
                        if (reader.TokenType == JsonTokenType.StartObject)
                        {
                            isKf = true;
                            list.Add(ReadScalarKeyframe(ref reader, fallback));
                        }
                        else if (reader.TokenType == JsonTokenType.Number && !gotNum)
                        {
                            staticVal = reader.GetSingle();
                            gotNum = true;
                        }
                        else
                        {
                            reader.Skip();
                        }
                    }

                    if (isKf && list.Count > 0)
                    {
                        kfs = list.ToArray();
                    }
                }
                else
                {
                    reader.Skip();
                }
            }
            else
            {
                reader.Read();
                reader.Skip();
            }
        }

        return kfs is not null ? new LottieScalarProperty(kfs) : new LottieScalarProperty(staticVal);
    }

    private static LottieVec2Property ReadVec2Property(ref Utf8JsonReader reader, LottieVec2 fallback)
    {
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
        {
            reader.Skip();
            return new LottieVec2Property(fallback);
        }

        bool isSplit = false;
        LottieScalarProperty splitX = new(fallback.X);
        LottieScalarProperty splitY = new(fallback.Y);
        LottieVec2 staticVal = fallback;
        LottieKeyframe<LottieVec2>[]? kfs = null;

        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                continue;
            }

            if (reader.ValueTextEquals("s"u8))
            {
                isSplit = ReadBoolValue(ref reader);
            }
            else if (reader.ValueTextEquals("x"u8))
            {
                splitX = ReadScalarProperty(ref reader, fallback.X);
            }
            else if (reader.ValueTextEquals("y"u8))
            {
                splitY = ReadScalarProperty(ref reader, fallback.Y);
            }
            else if (reader.ValueTextEquals("k"u8))
            {
                ReadVec2K(ref reader, fallback, out staticVal, out kfs);
            }
            else
            {
                reader.Read();
                reader.Skip();
            }
        }

        if (isSplit)
        {
            return new LottieVec2Property(splitX, splitY);
        }

        return kfs is not null ? new LottieVec2Property(kfs) : new LottieVec2Property(staticVal);
    }

    private static void ReadDualScalarOrVec2Body(
        ref Utf8JsonReader reader,
        out LottieScalarProperty scalarProp,
        out LottieVec2Property vecProp)
    {
        float staticScalar = 0f;
        LottieVec2 staticVec = default;
        LottieKeyframe<float>[]? scalarKfs = null;
        LottieKeyframe<LottieVec2>[]? vecKfs = null;

        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                continue;
            }

            if (reader.ValueTextEquals("k"u8))
            {
                if (!reader.Read())
                {
                    break;
                }

                if (reader.TokenType == JsonTokenType.Number)
                {
                    staticScalar = reader.GetSingle();
                    staticVec = new LottieVec2(staticScalar, staticScalar);
                }
                else if (reader.TokenType == JsonTokenType.StartArray)
                {
                    List<float> nums = new();
                    List<LottieKeyframe<float>> sKfs = new();
                    List<LottieKeyframe<LottieVec2>> vKfs = new();
                    bool isKf = false;
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                    {
                        if (reader.TokenType == JsonTokenType.StartObject)
                        {
                            isKf = true;
                            LottieKeyframe<LottieVec2> vkf = ReadVec2Keyframe(ref reader, default);
                            vKfs.Add(vkf);
                            sKfs.Add(new LottieKeyframe<float>(
                                vkf.Time,
                                vkf.StartValue.X,
                                vkf.EndValue.X,
                                vkf.HasEndValue,
                                vkf.Hold,
                                vkf.OutX,
                                vkf.OutY,
                                vkf.InX,
                                vkf.InY));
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
                        scalarKfs = sKfs.ToArray();
                        vecKfs = vKfs.ToArray();
                    }
                    else if (nums.Count > 0)
                    {
                        staticScalar = nums[0];
                        staticVec = new LottieVec2(nums[0], nums.Count > 1 ? nums[1] : nums[0]);
                    }
                }
                else
                {
                    reader.Skip();
                }
            }
            else
            {
                reader.Read();
                reader.Skip();
            }
        }

        scalarProp = scalarKfs is not null ? new LottieScalarProperty(scalarKfs) : new LottieScalarProperty(staticScalar);
        vecProp = vecKfs is not null ? new LottieVec2Property(vecKfs) : new LottieVec2Property(staticVec);
    }

    private static void ReadVec2K(
        ref Utf8JsonReader reader,
        LottieVec2 fallback,
        out LottieVec2 staticVal,
        out LottieKeyframe<LottieVec2>[]? kfs)
    {
        staticVal = fallback;
        kfs = null;
        if (!reader.Read())
        {
            return;
        }

        if (reader.TokenType != JsonTokenType.StartArray)
        {
            reader.Skip();
            return;
        }

        List<float> nums = new();
        List<LottieKeyframe<LottieVec2>> kfList = new();
        bool isKf = false;
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType == JsonTokenType.StartObject)
            {
                isKf = true;
                kfList.Add(ReadVec2Keyframe(ref reader, fallback));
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

        if (isKf && kfList.Count > 0)
        {
            kfs = kfList.ToArray();
        }
        else if (nums.Count >= 2)
        {
            staticVal = new LottieVec2(nums[0], nums[1]);
        }
        else if (nums.Count == 1)
        {
            staticVal = new LottieVec2(nums[0], nums[0]);
        }
    }

    private static LottieColorProperty ReadColorProperty(ref Utf8JsonReader reader)
    {
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
        {
            reader.Skip();
            return new LottieColorProperty(new LottieRgba(1f, 1f, 1f, 1f));
        }

        LottieRgba staticColor = new(1f, 1f, 1f, 1f);
        LottieKeyframe<LottieRgba>[]? kfs = null;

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
                List<LottieKeyframe<LottieRgba>> kfList = new();
                bool isKf = false;
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                {
                    if (reader.TokenType == JsonTokenType.StartObject)
                    {
                        isKf = true;
                        kfList.Add(ReadColorKeyframe(ref reader));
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

                if (isKf && kfList.Count > 0)
                {
                    kfs = kfList.ToArray();
                }
                else
                {
                    staticColor = NormalizeColorArray(nums);
                }
            }
            else
            {
                reader.Read();
                reader.Skip();
            }
        }

        return kfs is not null ? new LottieColorProperty(kfs) : new LottieColorProperty(staticColor);
    }

    private static LottiePathProperty ReadPathProperty(ref Utf8JsonReader reader)
    {
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
        {
            reader.Skip();
            return default;
        }

        LottieBezierData? staticData = null;
        LottieKeyframe<LottieBezierData>[]? kfs = null;

        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                continue;
            }

            if (reader.ValueTextEquals("k"u8))
            {
                if (!reader.Read())
                {
                    break;
                }

                if (reader.TokenType == JsonTokenType.StartObject)
                {
                    staticData = ReadBezierDataObject(ref reader);
                }
                else if (reader.TokenType == JsonTokenType.StartArray)
                {
                    List<LottieKeyframe<LottieBezierData>> kfList = new();
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                    {
                        if (reader.TokenType == JsonTokenType.StartObject)
                        {
                            kfList.Add(ReadPathKeyframe(ref reader));
                        }
                        else
                        {
                            reader.Skip();
                        }
                    }

                    if (kfList.Count > 0)
                    {
                        kfs = kfList.ToArray();
                    }
                }
                else
                {
                    reader.Skip();
                }
            }
            else
            {
                reader.Read();
                reader.Skip();
            }
        }

        return kfs is not null ? new LottiePathProperty(kfs) : new LottiePathProperty(staticData);
    }

    private static LottieBezierData ReadBezierDataObject(ref Utf8JsonReader reader)
    {
        LottieVec2[] v = [];
        LottieVec2[] i = [];
        LottieVec2[] o = [];
        bool c = false;

        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                continue;
            }

            if (reader.ValueTextEquals("v"u8))
            {
                v = ReadVec2Array(ref reader);
            }
            else if (reader.ValueTextEquals("i"u8))
            {
                i = ReadVec2Array(ref reader);
            }
            else if (reader.ValueTextEquals("o"u8))
            {
                o = ReadVec2Array(ref reader);
            }
            else if (reader.ValueTextEquals("c"u8))
            {
                c = ReadBoolValue(ref reader);
            }
            else
            {
                reader.Read();
                reader.Skip();
            }
        }

        return new LottieBezierData(v, i, o, c);
    }

    private static LottieKeyframe<LottieBezierData> ReadPathKeyframe(ref Utf8JsonReader reader)
    {
        float t = 0f;
        LottieBezierData s = new([], [], [], false);
        LottieBezierData e = s;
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
                s = ReadBezierFromKeyframeField(ref reader);
            }
            else if (reader.ValueTextEquals("e"u8))
            {
                e = ReadBezierFromKeyframeField(ref reader);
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

        return new LottieKeyframe<LottieBezierData>(t, s, e, hasE, hold, ox, oy, ix, iy);
    }

    private static LottieBezierData ReadBezierFromKeyframeField(ref Utf8JsonReader reader)
    {
        if (!reader.Read())
        {
            return new LottieBezierData([], [], [], false);
        }

        if (reader.TokenType == JsonTokenType.StartObject)
        {
            return ReadBezierDataObject(ref reader);
        }

        if (reader.TokenType == JsonTokenType.StartArray)
        {
            LottieBezierData result = new([], [], [], false);
            bool found = false;
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
                if (!found && reader.TokenType == JsonTokenType.StartObject)
                {
                    result = ReadBezierDataObject(ref reader);
                    found = true;
                }
                else
                {
                    reader.Skip();
                }
            }

            return result;
        }

        reader.Skip();
        return new LottieBezierData([], [], [], false);
    }

    private static LottieKeyframe<float> ReadScalarKeyframe(ref Utf8JsonReader reader, float fallback)
    {
        float t = 0f;
        float s = fallback;
        float e = fallback;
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
                s = ReadFirstFloatOrNumber(ref reader, fallback);
            }
            else if (reader.ValueTextEquals("e"u8))
            {
                e = ReadFirstFloatOrNumber(ref reader, fallback);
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

        return new LottieKeyframe<float>(t, s, e, hasE, hold, ox, oy, ix, iy);
    }

    private static LottieKeyframe<LottieVec2> ReadVec2Keyframe(ref Utf8JsonReader reader, LottieVec2 fallback)
    {
        float t = 0f;
        LottieVec2 s = fallback;
        LottieVec2 e = fallback;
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
                s = ReadVec2FromArray(ref reader, fallback);
            }
            else if (reader.ValueTextEquals("e"u8))
            {
                e = ReadVec2FromArray(ref reader, fallback);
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

        return new LottieKeyframe<LottieVec2>(t, s, e, hasE, hold, ox, oy, ix, iy);
    }

    private static LottieKeyframe<LottieRgba> ReadColorKeyframe(ref Utf8JsonReader reader)
    {
        float t = 0f;
        LottieRgba s = new(1f, 1f, 1f, 1f);
        LottieRgba e = s;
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
                s = NormalizeColorArray(ReadFloatList(ref reader));
            }
            else if (reader.ValueTextEquals("e"u8))
            {
                e = NormalizeColorArray(ReadFloatList(ref reader));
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

        return new LottieKeyframe<LottieRgba>(t, s, e, hasE, hold, ox, oy, ix, iy);
    }

    private static void ReadTangent(ref Utf8JsonReader reader, out float x, out float y, float defX, float defY)
    {
        x = defX;
        y = defY;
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

            if (reader.ValueTextEquals("x"u8))
            {
                x = ReadFirstFloatOrNumber(ref reader, defX);
            }
            else if (reader.ValueTextEquals("y"u8))
            {
                y = ReadFirstFloatOrNumber(ref reader, defY);
            }
            else
            {
                reader.Read();
                reader.Skip();
            }
        }
    }

    private static LottieVec2[] ReadVec2Array(ref Utf8JsonReader reader)
    {
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartArray)
        {
            reader.Skip();
            return [];
        }

        List<LottieVec2> list = new();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType == JsonTokenType.StartArray)
            {
                float x = 0f, y = 0f;
                int idx = 0;
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                {
                    if (reader.TokenType == JsonTokenType.Number)
                    {
                        if (idx == 0) x = reader.GetSingle();
                        else if (idx == 1) y = reader.GetSingle();
                        idx++;
                    }
                    else
                    {
                        reader.Skip();
                    }
                }

                list.Add(new LottieVec2(x, y));
            }
            else
            {
                reader.Skip();
            }
        }

        return list.ToArray();
    }

    private static float[] ReadFloatList(ref Utf8JsonReader reader)
    {
        if (!reader.Read())
        {
            return [];
        }

        if (reader.TokenType == JsonTokenType.Number)
        {
            return [reader.GetSingle()];
        }

        if (reader.TokenType != JsonTokenType.StartArray)
        {
            reader.Skip();
            return [];
        }

        List<float> list = new();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType == JsonTokenType.Number)
            {
                list.Add(reader.GetSingle());
            }
            else
            {
                reader.Skip();
            }
        }

        return list.ToArray();
    }

    private static LottieVec2 ReadVec2FromArray(ref Utf8JsonReader reader, LottieVec2 fallback)
    {
        float[] nums = ReadFloatList(ref reader);
        if (nums.Length >= 2) return new LottieVec2(nums[0], nums[1]);
        if (nums.Length == 1) return new LottieVec2(nums[0], nums[0]);
        return fallback;
    }

    private static float ReadFirstFloatOrNumber(ref Utf8JsonReader reader, float fallback)
    {
        if (!reader.Read())
        {
            return fallback;
        }

        if (reader.TokenType == JsonTokenType.Number)
        {
            return reader.GetSingle();
        }

        if (reader.TokenType == JsonTokenType.StartArray)
        {
            float val = fallback;
            bool got = false;
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
                if (!got && reader.TokenType == JsonTokenType.Number)
                {
                    val = reader.GetSingle();
                    got = true;
                }
                else
                {
                    reader.Skip();
                }
            }

            return val;
        }

        reader.Skip();
        return fallback;
    }

    private static float ReadFloatValue(ref Utf8JsonReader reader, float fallback)
    {
        if (!reader.Read()) return fallback;
        if (reader.TokenType == JsonTokenType.Number) return reader.GetSingle();
        reader.Skip();
        return fallback;
    }

    private static int ReadIntValue(ref Utf8JsonReader reader, int fallback)
    {
        if (!reader.Read()) return fallback;
        if (reader.TokenType == JsonTokenType.Number)
        {
            return reader.TryGetInt32(out int v) ? v : (int)MathF.Round(reader.GetSingle());
        }

        reader.Skip();
        return fallback;
    }

    private static bool ReadBoolValue(ref Utf8JsonReader reader)
    {
        if (!reader.Read()) return false;
        if (reader.TokenType == JsonTokenType.True) return true;
        if (reader.TokenType == JsonTokenType.False) return false;
        if (reader.TokenType == JsonTokenType.Number) return reader.GetSingle() != 0f;
        reader.Skip();
        return false;
    }

    private static LottieRgba NormalizeColorArray(IReadOnlyList<float> nums)
    {
        if (nums.Count < 3)
        {
            return new LottieRgba(1f, 1f, 1f, 1f);
        }

        float r = nums[0];
        float g = nums[1];
        float b = nums[2];
        float a = nums.Count >= 4 ? nums[3] : 1f;
        if (r > 1f || g > 1f || b > 1f)
        {
            r /= 255f;
            g /= 255f;
            b /= 255f;
            if (a > 1f) a /= 255f;
        }

        return new LottieRgba(
            Math.Clamp(r, 0f, 1f),
            Math.Clamp(g, 0f, 1f),
            Math.Clamp(b, 0f, 1f),
            Math.Clamp(a, 0f, 1f));
    }

    private static LottieRgba ParseHexColor(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            return new LottieRgba(0f, 0f, 0f, 1f);
        }

        ReadOnlySpan<char> s = hex.AsSpan().Trim();
        if (s.StartsWith("#", StringComparison.Ordinal))
        {
            s = s[1..];
        }

        if (s.Length == 6 &&
            byte.TryParse(s[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r) &&
            byte.TryParse(s[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g) &&
            byte.TryParse(s[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b))
        {
            return new LottieRgba(r / 255f, g / 255f, b / 255f, 1f);
        }

        return new LottieRgba(0f, 0f, 0f, 1f);
    }
}
