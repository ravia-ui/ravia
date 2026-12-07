using System.Text.Json;

namespace Ravia.MapLibre;

/// <summary>
/// NativeAOT-safe (zero-reflection) MapLibre style filter expression evaluator used by
/// <see cref="MockMapLibreEngine"/> for filtered <c>QueryRenderedFeaturesAsync</c> and
/// <c>QuerySourceFeaturesAsync</c> queries. Supports both modern expression filters
/// (<c>["==", ["get", "k"], v]</c>, <c>["has", "k"]</c>, <c>["all", ...]</c>, <c>["any", ...]</c>,
/// <c>["!", ...]</c>, <c>["in", ...]</c>, <c>["geometry-type"]</c>, <c>["id"]</c>) and legacy
/// shorthand comparison filters (<c>["==", "k", v]</c>, <c>["in", "k", v1, v2]</c>, <c>["!has", "k"]</c>).
/// </summary>
internal static class MapLibreFilterEvaluator
{
    internal static bool Matches(string? filterJson, string featureGeoJson)
    {
        if (string.IsNullOrWhiteSpace(filterJson))
        {
            return true;
        }

        using JsonDocument filterDoc = JsonDocument.Parse(filterJson);
        JsonElement filterRoot = filterDoc.RootElement;
        if (filterRoot.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (filterRoot.ValueKind == JsonValueKind.True)
        {
            return true;
        }

        if (filterRoot.ValueKind == JsonValueKind.False)
        {
            return false;
        }

        if (filterRoot.ValueKind != JsonValueKind.Array || filterRoot.GetArrayLength() == 0)
        {
            throw new ArgumentException("MapLibre filter expression must be a JSON array or boolean.", nameof(filterJson));
        }

        using JsonDocument featureDoc = JsonDocument.Parse(string.IsNullOrWhiteSpace(featureGeoJson) ? "{}" : featureGeoJson);
        return EvaluateBoolean(filterRoot, featureDoc.RootElement);
    }

    private static bool EvaluateBoolean(JsonElement expr, JsonElement feature)
    {
        if (expr.ValueKind == JsonValueKind.True)
        {
            return true;
        }

        if (expr.ValueKind == JsonValueKind.False || expr.ValueKind == JsonValueKind.Null)
        {
            return false;
        }

        if (expr.ValueKind != JsonValueKind.Array || expr.GetArrayLength() == 0)
        {
            return false;
        }

        string? op = expr[0].ValueKind == JsonValueKind.String ? expr[0].GetString() : null;
        int len = expr.GetArrayLength();
        switch (op)
        {
            case "all":
                for (int i = 1; i < len; i++)
                {
                    if (!EvaluateBoolean(expr[i], feature))
                    {
                        return false;
                    }
                }

                return true;

            case "any":
                for (int i = 1; i < len; i++)
                {
                    if (EvaluateBoolean(expr[i], feature))
                    {
                        return true;
                    }
                }

                return false;

            case "!":
                return len >= 2 && !EvaluateBoolean(expr[1], feature);

            case "has":
                return len >= 2 && HasProperty(expr[1], feature);

            case "!has":
                return len >= 2 && !HasProperty(expr[1], feature);

            case "==":
                return len >= 3 && CompareValues(EvaluateOperand(expr[1], feature, allowLegacyKey: true), EvaluateOperand(expr[2], feature, allowLegacyKey: false)) == 0;

            case "!=":
                return len >= 3 && CompareValues(EvaluateOperand(expr[1], feature, allowLegacyKey: true), EvaluateOperand(expr[2], feature, allowLegacyKey: false)) != 0;

            case "<":
                return len >= 3 && CompareNumericOrString(EvaluateOperand(expr[1], feature, allowLegacyKey: true), EvaluateOperand(expr[2], feature, allowLegacyKey: false), out int lt) && lt < 0;

            case "<=":
                return len >= 3 && CompareNumericOrString(EvaluateOperand(expr[1], feature, allowLegacyKey: true), EvaluateOperand(expr[2], feature, allowLegacyKey: false), out int le) && le <= 0;

            case ">":
                return len >= 3 && CompareNumericOrString(EvaluateOperand(expr[1], feature, allowLegacyKey: true), EvaluateOperand(expr[2], feature, allowLegacyKey: false), out int gt) && gt > 0;

            case ">=":
                return len >= 3 && CompareNumericOrString(EvaluateOperand(expr[1], feature, allowLegacyKey: true), EvaluateOperand(expr[2], feature, allowLegacyKey: false), out int ge) && ge >= 0;

            case "in":
                return EvaluateIn(expr, feature, negated: false);

            case "!in":
                return EvaluateIn(expr, feature, negated: true);

            case "get":
                return EvaluateOperand(expr, feature, allowLegacyKey: false).IsTruthy();

            default:
                return false;
        }
    }

    private static bool EvaluateIn(JsonElement expr, JsonElement feature, bool negated)
    {
        int len = expr.GetArrayLength();
        if (len < 3)
        {
            return negated;
        }

        // Expression form: ["in", needleExpr, ["literal", [...]]]
        if (len == 3 && expr[2].ValueKind == JsonValueKind.Array && expr[2].GetArrayLength() >= 2 &&
            expr[2][0].ValueKind == JsonValueKind.String && expr[2][0].GetString() == "literal" &&
            expr[2][1].ValueKind == JsonValueKind.Array)
        {
            EvalValue needle = EvaluateOperand(expr[1], feature, allowLegacyKey: false);
            bool found = false;
            foreach (JsonElement item in expr[2][1].EnumerateArray())
            {
                if (CompareValues(needle, FromJsonElement(item)) == 0)
                {
                    found = true;
                    break;
                }
            }

            return negated ? !found : found;
        }

        // Legacy filter form: ["in", "propKey", v1, v2, ...]
        EvalValue lhs = EvaluateOperand(expr[1], feature, allowLegacyKey: true);
        bool match = false;
        for (int i = 2; i < len; i++)
        {
            EvalValue rhs = EvaluateOperand(expr[i], feature, allowLegacyKey: false);
            if (CompareValues(lhs, rhs) == 0)
            {
                match = true;
                break;
            }
        }

        return negated ? !match : match;
    }

    private static bool HasProperty(JsonElement keyExpr, JsonElement feature)
    {
        if (keyExpr.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        string? key = keyExpr.GetString();
        if (string.IsNullOrEmpty(key))
        {
            return false;
        }

        if (feature.ValueKind == JsonValueKind.Object &&
            feature.TryGetProperty("properties", out JsonElement props) &&
            props.ValueKind == JsonValueKind.Object)
        {
            return props.TryGetProperty(key, out _);
        }

        return false;
    }

    private static EvalValue EvaluateOperand(JsonElement token, JsonElement feature, bool allowLegacyKey)
    {
        if (token.ValueKind == JsonValueKind.Array && token.GetArrayLength() >= 1 && token[0].ValueKind == JsonValueKind.String)
        {
            string? op = token[0].GetString();
            switch (op)
            {
                case "get" when token.GetArrayLength() >= 2 && token[1].ValueKind == JsonValueKind.String:
                    return GetFeatureProperty(feature, token[1].GetString());

                case "geometry-type":
                    return GetGeometryType(feature);

                case "id":
                    return GetFeatureId(feature);

                case "literal" when token.GetArrayLength() >= 2:
                    return FromJsonElement(token[1]);
            }
        }

        if (allowLegacyKey && token.ValueKind == JsonValueKind.String)
        {
            string? key = token.GetString();
            if (string.Equals(key, "$type", StringComparison.Ordinal))
            {
                return GetGeometryType(feature);
            }

            if (string.Equals(key, "$id", StringComparison.Ordinal))
            {
                return GetFeatureId(feature);
            }

            return GetFeatureProperty(feature, key);
        }

        return FromJsonElement(token);
    }

    private static EvalValue GetFeatureProperty(JsonElement feature, string? key)
    {
        if (string.IsNullOrEmpty(key) ||
            feature.ValueKind != JsonValueKind.Object ||
            !feature.TryGetProperty("properties", out JsonElement props) ||
            props.ValueKind != JsonValueKind.Object ||
            !props.TryGetProperty(key, out JsonElement val))
        {
            return EvalValue.Null;
        }

        return FromJsonElement(val);
    }

    private static EvalValue GetGeometryType(JsonElement feature)
    {
        if (feature.ValueKind == JsonValueKind.Object &&
            feature.TryGetProperty("geometry", out JsonElement geom) &&
            geom.ValueKind == JsonValueKind.Object &&
            geom.TryGetProperty("type", out JsonElement gType) &&
            gType.ValueKind == JsonValueKind.String)
        {
            return EvalValue.FromString(gType.GetString());
        }

        return EvalValue.Null;
    }

    private static EvalValue GetFeatureId(JsonElement feature)
    {
        if (feature.ValueKind == JsonValueKind.Object &&
            feature.TryGetProperty("id", out JsonElement idEl))
        {
            return FromJsonElement(idEl);
        }

        return EvalValue.Null;
    }

    private static EvalValue FromJsonElement(JsonElement el) => el.ValueKind switch
    {
        JsonValueKind.String => EvalValue.FromString(el.GetString()),
        JsonValueKind.Number => el.TryGetDouble(out double d) ? EvalValue.FromNumber(d) : EvalValue.Null,
        JsonValueKind.True => EvalValue.FromBool(true),
        JsonValueKind.False => EvalValue.FromBool(false),
        _ => EvalValue.Null,
    };

    private static int CompareValues(in EvalValue a, in EvalValue b)
    {
        if (a.Kind != b.Kind)
        {
            return a.Kind.CompareTo(b.Kind);
        }

        return a.Kind switch
        {
            EvalKind.Null => 0,
            EvalKind.Bool => a.BoolValue.CompareTo(b.BoolValue),
            EvalKind.Number => a.NumberValue.CompareTo(b.NumberValue),
            EvalKind.String => string.Compare(a.StringValue, b.StringValue, StringComparison.Ordinal),
            _ => 0,
        };
    }

    private static bool CompareNumericOrString(in EvalValue a, in EvalValue b, out int cmp)
    {
        if (a.Kind == EvalKind.Number && b.Kind == EvalKind.Number)
        {
            cmp = a.NumberValue.CompareTo(b.NumberValue);
            return true;
        }

        if (a.Kind == EvalKind.String && b.Kind == EvalKind.String)
        {
            cmp = string.Compare(a.StringValue, b.StringValue, StringComparison.Ordinal);
            return true;
        }

        cmp = 0;
        return false;
    }

    private enum EvalKind : byte
    {
        Null = 0,
        Bool = 1,
        Number = 2,
        String = 3,
    }

    private readonly struct EvalValue
    {
        public readonly EvalKind Kind;
        public readonly bool BoolValue;
        public readonly double NumberValue;
        public readonly string? StringValue;

        public static EvalValue Null => default;

        private EvalValue(EvalKind kind, bool b, double n, string? s)
        {
            Kind = kind;
            BoolValue = b;
            NumberValue = n;
            StringValue = s;
        }

        public static EvalValue FromBool(bool b) => new(EvalKind.Bool, b, 0.0, null);
        public static EvalValue FromNumber(double n) => new(EvalKind.Number, false, n, null);
        public static EvalValue FromString(string? s) => s is null ? Null : new(EvalKind.String, false, 0.0, s);

        public bool IsTruthy() => Kind switch
        {
            EvalKind.Bool => BoolValue,
            EvalKind.Number => NumberValue != 0.0 && !double.IsNaN(NumberValue),
            EvalKind.String => !string.IsNullOrEmpty(StringValue),
            _ => false,
        };
    }
}
