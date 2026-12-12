using System.Text;
using System.Text.Json;

namespace Ravia.Lottie;

/// <summary>
/// Zero-reflection, NativeAOT-safe Bodymovin v5.x JSON parser built directly on
/// <see cref="Utf8JsonReader"/> with a strict <see cref="LottieLimits.MaxNestingDepth"/> (<c>16</c>)
/// recursion cap.
/// </summary>
public static partial class LottieJsonParser
{
    /// <summary>Parses a Bodymovin v5.x JSON string into an immutable <see cref="LottieAnimation"/>.</summary>
    public static LottieAnimation Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        return Parse(Encoding.UTF8.GetBytes(json));
    }

    /// <summary>Parses UTF-8 Bodymovin v5.x JSON bytes into an immutable <see cref="LottieAnimation"/>.</summary>
    public static LottieAnimation Parse(ReadOnlySpan<byte> utf8Json)
    {
        var reader = new Utf8JsonReader(utf8Json, new JsonReaderOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            MaxDepth = 64,
        });

        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
        {
            throw new FormatException("Lottie JSON root must be a JSON object.");
        }

        string name = string.Empty;
        float w = 100f;
        float h = 100f;
        float ip = 0f;
        float op = 60f;
        float fr = 60f;
        LottieLayer[] layers = [];
        LottiePrecompAsset[] assets = [];

        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                continue;
            }

            if (reader.ValueTextEquals("nm"u8))
            {
                reader.Read();
                name = reader.TokenType == JsonTokenType.String ? reader.GetString() ?? string.Empty : string.Empty;
            }
            else if (reader.ValueTextEquals("w"u8))
            {
                w = ReadFloatValue(ref reader, 100f);
            }
            else if (reader.ValueTextEquals("h"u8))
            {
                h = ReadFloatValue(ref reader, 100f);
            }
            else if (reader.ValueTextEquals("ip"u8))
            {
                ip = ReadFloatValue(ref reader, 0f);
            }
            else if (reader.ValueTextEquals("op"u8))
            {
                op = ReadFloatValue(ref reader, 60f);
            }
            else if (reader.ValueTextEquals("fr"u8))
            {
                fr = ReadFloatValue(ref reader, 60f);
            }
            else if (reader.ValueTextEquals("layers"u8))
            {
                layers = ReadLayersArray(ref reader, depth: 0);
            }
            else if (reader.ValueTextEquals("assets"u8))
            {
                assets = ReadAssetsArray(ref reader);
            }
            else
            {
                reader.Read();
                reader.Skip();
            }
        }

        return new LottieAnimation
        {
            Name = name,
            Width = float.IsFinite(w) && w > 0f ? w : 100f,
            Height = float.IsFinite(h) && h > 0f ? h : 100f,
            InPoint = float.IsFinite(ip) ? ip : 0f,
            OutPoint = float.IsFinite(op) ? op : 60f,
            FrameRate = float.IsFinite(fr) && fr > 0f ? fr : 60f,
            Layers = layers,
            Assets = assets,
        };
    }

    private static LottiePrecompAsset[] ReadAssetsArray(ref Utf8JsonReader reader)
    {
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartArray)
        {
            reader.Skip();
            return [];
        }

        List<LottiePrecompAsset> list = new();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType != JsonTokenType.StartObject)
            {
                reader.Skip();
                continue;
            }

            string id = string.Empty;
            LottieLayer[] layers = [];
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                if (reader.TokenType != JsonTokenType.PropertyName)
                {
                    continue;
                }

                if (reader.ValueTextEquals("id"u8))
                {
                    reader.Read();
                    id = reader.TokenType == JsonTokenType.String ? reader.GetString() ?? string.Empty : string.Empty;
                }
                else if (reader.ValueTextEquals("layers"u8))
                {
                    layers = ReadLayersArray(ref reader, depth: 1);
                }
                else
                {
                    reader.Read();
                    reader.Skip();
                }
            }

            if (!string.IsNullOrEmpty(id) && layers.Length > 0)
            {
                list.Add(new LottiePrecompAsset { Id = id, Layers = layers });
            }
        }

        return list.ToArray();
    }

    private static LottieLayer[] ReadLayersArray(ref Utf8JsonReader reader, int depth)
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

        List<LottieLayer> layers = new();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType != JsonTokenType.StartObject)
            {
                reader.Skip();
                continue;
            }

            layers.Add(ReadLayer(ref reader, depth));
        }

        return layers.ToArray();
    }

    private static LottieLayer ReadLayer(ref Utf8JsonReader reader, int depth)
    {
        int ind = -1;
        int parent = -1;
        LottieLayerType type = LottieLayerType.Unknown;
        float ip = 0f;
        float op = 0f;
        float st = 0f;
        bool hd = false;
        CanvasBlendMode bm = CanvasBlendMode.SrcOver;
        LottieTransform ks = new();
        string? refId = null;
        LottieRgba solidColor = new(0f, 0f, 0f, 0f);
        float sw = 0f;
        float sh = 0f;
        LottieShapeItem[] shapes = [];

        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                continue;
            }

            if (reader.ValueTextEquals("ind"u8))
            {
                ind = ReadIntValue(ref reader, -1);
            }
            else if (reader.ValueTextEquals("parent"u8))
            {
                parent = ReadIntValue(ref reader, -1);
            }
            else if (reader.ValueTextEquals("ty"u8))
            {
                type = ReadIntValue(ref reader, -1) switch
                {
                    0 => LottieLayerType.Precomp,
                    1 => LottieLayerType.Solid,
                    3 => LottieLayerType.Null,
                    4 => LottieLayerType.Shape,
                    _ => LottieLayerType.Unknown,
                };
            }
            else if (reader.ValueTextEquals("ip"u8))
            {
                ip = ReadFloatValue(ref reader, 0f);
            }
            else if (reader.ValueTextEquals("op"u8))
            {
                op = ReadFloatValue(ref reader, 0f);
            }
            else if (reader.ValueTextEquals("st"u8))
            {
                st = ReadFloatValue(ref reader, 0f);
            }
            else if (reader.ValueTextEquals("hd"u8))
            {
                hd = ReadBoolValue(ref reader);
            }
            else if (reader.ValueTextEquals("bm"u8))
            {
                bm = ReadIntValue(ref reader, 0) switch
                {
                    1 => CanvasBlendMode.Multiply,
                    2 => CanvasBlendMode.Screen,
                    15 or 16 => CanvasBlendMode.Plus,
                    _ => CanvasBlendMode.SrcOver,
                };
            }
            else if (reader.ValueTextEquals("ks"u8))
            {
                ks = ReadTransformObject(ref reader);
            }
            else if (reader.ValueTextEquals("refId"u8))
            {
                reader.Read();
                refId = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
            }
            else if (reader.ValueTextEquals("sc"u8))
            {
                reader.Read();
                if (reader.TokenType == JsonTokenType.String)
                {
                    solidColor = ParseHexColor(reader.GetString());
                }
            }
            else if (reader.ValueTextEquals("sw"u8))
            {
                sw = ReadFloatValue(ref reader, 0f);
            }
            else if (reader.ValueTextEquals("sh"u8))
            {
                sh = ReadFloatValue(ref reader, 0f);
            }
            else if (reader.ValueTextEquals("shapes"u8))
            {
                shapes = ReadShapesArray(ref reader, depth + 1);
            }
            else
            {
                reader.Read();
                reader.Skip();
            }
        }

        return new LottieLayer
        {
            Index = ind,
            ParentIndex = parent,
            Type = type,
            InPoint = ip,
            OutPoint = op,
            StartTime = st,
            Hidden = hd,
            BlendMode = bm,
            Transform = ks,
            RefId = refId,
            SolidColor = solidColor,
            SolidWidth = sw,
            SolidHeight = sh,
            Shapes = shapes,
        };
    }

    private static LottieTransform ReadTransformObject(ref Utf8JsonReader reader)
    {
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
        {
            reader.Skip();
            return new LottieTransform();
        }

        var anchor = new LottieVec2Property(new LottieVec2(0f, 0f));
        var position = new LottieVec2Property(new LottieVec2(0f, 0f));
        var scale = new LottieVec2Property(new LottieVec2(100f, 100f));
        var rotation = new LottieScalarProperty(0f);
        var opacity = new LottieScalarProperty(100f);
        var skew = new LottieScalarProperty(0f);
        var skewAxis = new LottieScalarProperty(0f);

        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                continue;
            }

            if (reader.ValueTextEquals("a"u8))
            {
                anchor = ReadVec2Property(ref reader, default);
            }
            else if (reader.ValueTextEquals("p"u8))
            {
                position = ReadVec2Property(ref reader, default);
            }
            else if (reader.ValueTextEquals("s"u8))
            {
                scale = ReadVec2Property(ref reader, new LottieVec2(100f, 100f));
            }
            else if (reader.ValueTextEquals("r"u8))
            {
                rotation = ReadScalarProperty(ref reader, 0f);
            }
            else if (reader.ValueTextEquals("o"u8))
            {
                opacity = ReadScalarProperty(ref reader, 100f);
            }
            else if (reader.ValueTextEquals("sk"u8))
            {
                skew = ReadScalarProperty(ref reader, 0f);
            }
            else if (reader.ValueTextEquals("sa"u8))
            {
                skewAxis = ReadScalarProperty(ref reader, 0f);
            }
            else
            {
                reader.Read();
                reader.Skip();
            }
        }

        return new LottieTransform
        {
            Anchor = anchor,
            Position = position,
            Scale = scale,
            Rotation = rotation,
            Opacity = opacity,
            Skew = skew,
            SkewAxis = skewAxis,
        };
    }

}
