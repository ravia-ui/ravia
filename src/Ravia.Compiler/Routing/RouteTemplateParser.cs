using System.Globalization;
using System.Text;
using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Routing;

internal readonly struct RouteConstraintInfo
{
    public readonly string Name;
    public readonly string ClrFullTypeName;
    public readonly string Summary;

    public RouteConstraintInfo(string name, string clrFullTypeName, string summary)
    {
        Name = name;
        ClrFullTypeName = clrFullTypeName;
        Summary = summary;
    }
}

internal readonly struct RouteTemplateSegment : IEquatable<RouteTemplateSegment>
{
    public readonly string Text;
    public readonly bool IsParam;
    public readonly string? Constraint;
    public readonly int RawOffset;
    public readonly int NameOffset;
    public readonly int NameLength;
    public readonly int ConstraintOffset;
    public readonly int ConstraintLength;

    public RouteTemplateSegment(
        string text,
        bool isParam,
        string? constraint,
        int rawOffset,
        int nameOffset,
        int nameLength,
        int constraintOffset,
        int constraintLength)
    {
        Text = text;
        IsParam = isParam;
        Constraint = constraint;
        RawOffset = rawOffset;
        NameOffset = nameOffset;
        NameLength = nameLength;
        ConstraintOffset = constraintOffset;
        ConstraintLength = constraintLength;
    }

    public bool Equals(RouteTemplateSegment other) =>
        string.Equals(Text, other.Text, StringComparison.Ordinal) &&
        IsParam == other.IsParam &&
        string.Equals(Constraint, other.Constraint, StringComparison.Ordinal) &&
        RawOffset == other.RawOffset &&
        NameOffset == other.NameOffset &&
        NameLength == other.NameLength &&
        ConstraintOffset == other.ConstraintOffset &&
        ConstraintLength == other.ConstraintLength;

    public override bool Equals(object? obj) => obj is RouteTemplateSegment other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = StringComparer.Ordinal.GetHashCode(Text);
            h = (h * 397) ^ (IsParam ? 1 : 0);
            h = (h * 397) ^ (Constraint is null ? 0 : StringComparer.Ordinal.GetHashCode(Constraint));
            h = (h * 397) ^ RawOffset;
            h = (h * 397) ^ NameOffset;
            h = (h * 397) ^ NameLength;
            h = (h * 397) ^ ConstraintOffset;
            h = (h * 397) ^ ConstraintLength;
            return h;
        }
    }
}

internal sealed class ParsedRouteTemplate
{
    public string RawTemplate { get; }
    public string NormalizedRegistryPattern { get; }
    public string StructuralKey { get; }
    public EquatableArray<RouteTemplateSegment> Segments { get; }

    public ParsedRouteTemplate(
        string rawTemplate,
        string normalizedRegistryPattern,
        string structuralKey,
        EquatableArray<RouteTemplateSegment> segments)
    {
        RawTemplate = rawTemplate;
        NormalizedRegistryPattern = normalizedRegistryPattern;
        StructuralKey = structuralKey;
        Segments = segments;
    }
}

internal static class RouteTemplateParser
{
    public static readonly RouteConstraintInfo[] BuiltInConstraints =
    {
        new("int", "global::System.Int32", "32-bit signed integer (`int`, InvariantCulture)"),
        new("long", "global::System.Int64", "64-bit signed integer (`long`, InvariantCulture)"),
        new("short", "global::System.Int16", "16-bit signed integer (`short`, InvariantCulture)"),
        new("byte", "global::System.Byte", "8-bit unsigned integer (`byte`, InvariantCulture)"),
        new("uint", "global::System.UInt32", "32-bit unsigned integer (`uint`, InvariantCulture)"),
        new("ulong", "global::System.UInt64", "64-bit unsigned integer (`ulong`, InvariantCulture)"),
        new("bool", "global::System.Boolean", "Boolean (`true` / `false`)"),
        new("decimal", "global::System.Decimal", "Decimal number (`decimal`, InvariantCulture)"),
        new("double", "global::System.Double", "Double-precision floating point (`double`, InvariantCulture)"),
        new("float", "global::System.Single", "Single-precision floating point (`float`, InvariantCulture)"),
        new("guid", "global::System.Guid", "Globally unique identifier (`Guid`)"),
        new("datetime", "global::System.DateTime", "ISO-8601 date/time (`DateTime`, InvariantCulture)"),
        new("datetimeoffset", "global::System.DateTimeOffset", "ISO-8601 date/time with offset (`DateTimeOffset`, InvariantCulture)"),
        new("dateonly", "global::System.DateOnly", "ISO-8601 calendar date (`DateOnly`, yyyy-MM-dd)"),
        new("timeonly", "global::System.TimeOnly", "ISO-8601 time of day (`TimeOnly`, HH:mm[:ss])"),
        new("string", "global::System.String", "Unconstrained URL-decoded string segment (`string`)"),
    };

    public static bool TryGetBuiltInConstraint(string constraint, out RouteConstraintInfo info)
    {
        for (int i = 0; i < BuiltInConstraints.Length; i++)
        {
            if (string.Equals(BuiltInConstraints[i].Name, constraint, StringComparison.Ordinal))
            {
                info = BuiltInConstraints[i];
                return true;
            }
        }

        info = default;
        return false;
    }

    public static bool TryParse(
        string rawTemplate,
        out ParsedRouteTemplate? parsed,
        out string? error,
        bool allowNestedMetadataSeparator = false)
    {
        parsed = null;
        error = null;

        if (string.IsNullOrEmpty(rawTemplate))
        {
            error = "route template cannot be empty; routes must start with '/'.";
            return false;
        }

        if (rawTemplate[0] != '/')
        {
            error = "route template must start with '/'.";
            return false;
        }

        int braceDepth = 0;
        for (int i = 0; i < rawTemplate.Length; i++)
        {
            char c = rawTemplate[i];
            if (char.IsWhiteSpace(c))
            {
                error = "route template cannot contain whitespace.";
                return false;
            }

            if (c == '{')
            {
                braceDepth++;
            }
            else if (c == '}')
            {
                braceDepth = Math.Max(0, braceDepth - 1);
            }
            else if (c == '?' && braceDepth == 0)
            {
                error = "route template cannot contain a '?' query string; use '[SupplyParameterFromQuery]' on a '[Parameter]' property instead.";
                return false;
            }

            if (c == '#')
            {
                error = "route template cannot contain a '#' fragment.";
                return false;
            }
        }

        if (rawTemplate.Length > 1 && rawTemplate[rawTemplate.Length - 1] == '/')
        {
            string trimmed = rawTemplate.TrimEnd('/');
            string suggestion = trimmed.Length == 0 ? "/" : trimmed;
            error = $"non-root route template cannot end with a trailing '/'; use '{suggestion}' instead.";
            return false;
        }

        if (string.Equals(rawTemplate, "/", StringComparison.Ordinal))
        {
            parsed = new ParsedRouteTemplate("/", "/", "/", EquatableArray<RouteTemplateSegment>.Empty);
            return true;
        }

        var segments = new List<RouteTemplateSegment>(4);
        var seenParamNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var normBuilder = new StringBuilder(rawTemplate.Length);
        var keyBuilder = new StringBuilder(rawTemplate.Length);

        int pos = 1;
        while (pos <= rawTemplate.Length)
        {
            int nextSlash = rawTemplate.IndexOf('/', pos);
            int segEnd = nextSlash < 0 ? rawTemplate.Length : nextSlash;
            int segLen = segEnd - pos;

            if (segLen == 0)
            {
                error = "route template contains an empty path segment ('//').";
                return false;
            }

            string seg = rawTemplate.Substring(pos, segLen);
            int openBrace = seg.IndexOf('{');
            int closeBrace = seg.IndexOf('}');

            if (openBrace >= 0 || closeBrace >= 0)
            {
                if (seg[0] != '{' || seg[seg.Length - 1] != '}' ||
                    seg.IndexOf('{', 1) >= 0 ||
                    seg.IndexOf('}') != seg.Length - 1)
                {
                    error = $"malformed parameter segment '{seg}'; parameter placeholders must span the entire path segment as '{{Name}}' or '{{Name:constraint}}'.";
                    return false;
                }

                string inner = seg.Substring(1, seg.Length - 2);
                if (inner.Length == 0)
                {
                    error = "route template contains an empty parameter placeholder '{}'.";
                    return false;
                }

                if (inner[0] == '*')
                {
                    error = $"catch-all route parameter '{{{inner}}}' is not supported; declare explicit '@page' templates or bind extra data via '[SupplyParameterFromQuery]'.";
                    return false;
                }

                int colonIdx = inner.IndexOf(':');
                string paramName;
                string? constraint = null;
                int nameOffset = pos + 1;
                int constraintOffset = -1;
                int constraintLength = 0;

                if (colonIdx >= 0)
                {
                    paramName = inner.Substring(0, colonIdx);
                    constraint = inner.Substring(colonIdx + 1);
                    constraintOffset = pos + 1 + colonIdx + 1;
                    constraintLength = constraint.Length;

                    if (paramName.EndsWith("?", StringComparison.Ordinal) ||
                        constraint.EndsWith("?", StringComparison.Ordinal))
                    {
                        error = $"optional route parameter '{{{inner}}}' is not supported; declare multiple '@page' directives on the component or use '[SupplyParameterFromQuery]' instead.";
                        return false;
                    }

                    if (constraint.Length == 0)
                    {
                        error = $"missing type constraint after ':' in route parameter '{{{inner}}}'.";
                        return false;
                    }

                    if (!IsValidConstraintSyntax(constraint, allowNestedMetadataSeparator))
                    {
                        error = $"invalid route constraint '{constraint}' in parameter '{{{inner}}}'.";
                        return false;
                    }
                }
                else
                {
                    paramName = inner;
                    if (paramName.EndsWith("?", StringComparison.Ordinal))
                    {
                        error = $"optional route parameter '{{{inner}}}' is not supported; declare multiple '@page' directives on the component or use '[SupplyParameterFromQuery]' instead.";
                        return false;
                    }
                }

                if (!IsValidIdentifier(paramName))
                {
                    error = $"invalid route parameter identifier '{paramName}' in '{{{inner}}}'.";
                    return false;
                }

                if (!seenParamNames.Add(paramName))
                {
                    error = $"duplicate route parameter name '{paramName}' in template '{rawTemplate}'.";
                    return false;
                }

                segments.Add(new RouteTemplateSegment(
                    paramName,
                    isParam: true,
                    constraint,
                    rawOffset: pos,
                    nameOffset: nameOffset,
                    nameLength: paramName.Length,
                    constraintOffset: constraintOffset,
                    constraintLength: constraintLength));

                normBuilder.Append("/{").Append(paramName).Append('}');
                keyBuilder.Append("/{}");
            }
            else
            {
                segments.Add(new RouteTemplateSegment(
                    seg,
                    isParam: false,
                    constraint: null,
                    rawOffset: pos,
                    nameOffset: pos,
                    nameLength: seg.Length,
                    constraintOffset: -1,
                    constraintLength: 0));

                normBuilder.Append('/').Append(seg);
                keyBuilder.Append('/').Append(seg);
            }

            if (nextSlash < 0)
            {
                break;
            }

            pos = nextSlash + 1;
        }

        parsed = new ParsedRouteTemplate(
            rawTemplate,
            normBuilder.ToString(),
            keyBuilder.ToString(),
            EquatableArray<RouteTemplateSegment>.FromList(segments));
        return true;
    }

    public static bool TrySplitNavigationLiteral(string literalPath, out string[] pathSegments, out string normalizedPathOnly)
    {
        pathSegments = Array.Empty<string>();
        normalizedPathOnly = string.Empty;

        if (string.IsNullOrWhiteSpace(literalPath))
        {
            return false;
        }

        string trimmed = literalPath.Trim();
        int qIdx = trimmed.IndexOf('?');
        string pathPart = qIdx >= 0 ? trimmed.Substring(0, qIdx) : trimmed;
        int hashIdx = pathPart.IndexOf('#');
        if (hashIdx >= 0)
        {
            pathPart = pathPart.Substring(0, hashIdx);
        }

        if (pathPart.Length == 0 || pathPart[0] != '/')
        {
            return false;
        }

        string stripped = pathPart.Trim('/');
        if (stripped.Length == 0)
        {
            normalizedPathOnly = "/";
            pathSegments = Array.Empty<string>();
            return true;
        }

        string[] raw = stripped.Split('/');
        var list = new List<string>(raw.Length);
        var norm = new StringBuilder(pathPart.Length);
        for (int i = 0; i < raw.Length; i++)
        {
            if (raw[i].Length == 0)
            {
                return false;
            }

            list.Add(raw[i]);
            norm.Append('/').Append(raw[i]);
        }

        pathSegments = list.ToArray();
        normalizedPathOnly = norm.ToString();
        return true;
    }

    /// <summary>
    /// Exact parity with <c>RouteRegistry.ScoreMatch</c>: returns <c>-1</c> on mismatch,
    /// <c>+100</c> per <c>Ordinal</c> literal match, and <c>+1</c> per parameter segment.
    /// </summary>
    public static int ScoreMatch(ParsedRouteTemplate template, string[] pathSegments)
    {
        EquatableArray<RouteTemplateSegment> segs = template.Segments;
        if (segs.Length != pathSegments.Length)
        {
            return -1;
        }

        int score = 0;
        for (int i = 0; i < pathSegments.Length; i++)
        {
            RouteTemplateSegment seg = segs[i];
            if (seg.IsParam)
            {
                score += 1;
            }
            else if (string.Equals(seg.Text, pathSegments[i], StringComparison.Ordinal))
            {
                score += 100;
            }
            else
            {
                return -1;
            }
        }

        return score;
    }

    public static bool TryValidateSegmentConstraints(
        ParsedRouteTemplate template,
        string[] pathSegments,
        Func<string, string, bool>? customConstraintValidator,
        out string? mismatchError)
    {
        mismatchError = null;
        EquatableArray<RouteTemplateSegment> segs = template.Segments;
        if (segs.Length != pathSegments.Length)
        {
            mismatchError = $"expected {segs.Length} path segments for '{template.RawTemplate}'.";
            return false;
        }

        for (int i = 0; i < segs.Length; i++)
        {
            RouteTemplateSegment seg = segs[i];
            if (!seg.IsParam || string.IsNullOrEmpty(seg.Constraint))
            {
                continue;
            }

            string rawVal = pathSegments[i];
            string unescaped;
            try
            {
                unescaped = Uri.UnescapeDataString(rawVal);
            }
            catch (UriFormatException)
            {
                mismatchError = $"segment '{rawVal}' for parameter '{{{seg.Text}:{seg.Constraint}}}' contains an invalid URI escape sequence.";
                return false;
            }

            string constraint = seg.Constraint!;
            if (TryValidateBuiltInConstraintValue(constraint, unescaped, out bool isBuiltIn))
            {
                continue;
            }

            if (isBuiltIn)
            {
                mismatchError = $"segment '{unescaped}' does not satisfy constraint '{constraint}' for parameter '{{{seg.Text}:{constraint}}}' in route '{template.RawTemplate}'.";
                return false;
            }

            if (customConstraintValidator is not null && !customConstraintValidator(constraint, unescaped))
            {
                mismatchError = $"segment '{unescaped}' does not satisfy constraint '{constraint}' for parameter '{{{seg.Text}:{constraint}}}' in route '{template.RawTemplate}'.";
                return false;
            }
        }

        return true;
    }

    public static bool TryValidateBuiltInConstraintValue(string constraint, string unescapedValue, out bool isBuiltIn)
    {
        isBuiltIn = true;
        switch (constraint)
        {
            case "string":
                return unescapedValue.Length > 0;
            case "int":
                return int.TryParse(unescapedValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out _);
            case "long":
                return long.TryParse(unescapedValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out _);
            case "short":
                return short.TryParse(unescapedValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out _);
            case "byte":
                return byte.TryParse(unescapedValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out _);
            case "uint":
                return uint.TryParse(unescapedValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out _);
            case "ulong":
                return ulong.TryParse(unescapedValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out _);
            case "bool":
                return bool.TryParse(unescapedValue, out _);
            case "decimal":
                return decimal.TryParse(unescapedValue, NumberStyles.Float, CultureInfo.InvariantCulture, out _);
            case "double":
                return double.TryParse(unescapedValue, NumberStyles.Float, CultureInfo.InvariantCulture, out _);
            case "float":
                return float.TryParse(unescapedValue, NumberStyles.Float, CultureInfo.InvariantCulture, out _);
            case "guid":
                return Guid.TryParse(unescapedValue, out _);
            case "datetime":
                return DateTime.TryParse(unescapedValue, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _);
            case "datetimeoffset":
                return DateTimeOffset.TryParse(unescapedValue, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _);
            case "dateonly":
                return unescapedValue.IndexOf('T') < 0 &&
                       unescapedValue.IndexOf('t') < 0 &&
                       unescapedValue.IndexOf(':') < 0 &&
                       DateTime.TryParseExact(
                           unescapedValue,
                           new[] { "yyyy-MM-dd", "yyyy/MM/dd", "MM/dd/yyyy" },
                           CultureInfo.InvariantCulture,
                           DateTimeStyles.None,
                           out _);
            case "timeonly":
                return unescapedValue.IndexOf(':') >= 0 &&
                       unescapedValue.IndexOf('.') != 1 &&
                       TimeSpan.TryParse(unescapedValue, CultureInfo.InvariantCulture, out TimeSpan ts) &&
                       ts >= TimeSpan.Zero &&
                       ts < TimeSpan.FromDays(1);
            default:
                isBuiltIn = false;
                return false;
        }
    }

    public static string? FindClosestRouteSuggestion(string literalPath, IReadOnlyList<ParsedRouteTemplate> knownRoutes)
    {
        if (string.IsNullOrWhiteSpace(literalPath) || knownRoutes.Count == 0)
        {
            return null;
        }

        string candidate = literalPath.Trim();
        int qIdx = candidate.IndexOf('?');
        if (qIdx >= 0)
        {
            candidate = candidate.Substring(0, qIdx);
        }

        string[] candSegs = candidate.Trim('/').Length == 0
            ? Array.Empty<string>()
            : candidate.Trim('/').Split('/');

        string? bestRoute = null;
        int bestDist = int.MaxValue;

        for (int i = 0; i < knownRoutes.Count; i++)
        {
            ParsedRouteTemplate route = knownRoutes[i];
            int dist = ComputeEditDistance(candidate, route.NormalizedRegistryPattern);

            // Also score segment-wise distance so typos in parameterized routes like `/notes/item/42`
            // suggest `/notes/items/{Id}` accurately.
            if (candSegs.Length == route.Segments.Length && candSegs.Length > 0)
            {
                int segDist = 0;
                for (int s = 0; s < candSegs.Length; s++)
                {
                    if (!route.Segments[s].IsParam)
                    {
                        segDist += ComputeEditDistance(candSegs[s], route.Segments[s].Text);
                    }
                }

                if (segDist < dist)
                {
                    dist = segDist;
                }
            }

            if (dist < bestDist ||
                (dist == bestDist && bestRoute is not null &&
                 StringComparer.Ordinal.Compare(route.NormalizedRegistryPattern, bestRoute) < 0))
            {
                bestDist = dist;
                bestRoute = route.NormalizedRegistryPattern;
            }
        }

        int threshold = Math.Max(3, candidate.Length / 2);
        return bestRoute is not null && bestDist <= threshold ? bestRoute : null;
    }

    private static bool IsValidIdentifier(string ident)
    {
        if (ident.Length == 0 || !(char.IsLetter(ident[0]) || ident[0] == '_'))
        {
            return false;
        }

        for (int i = 1; i < ident.Length; i++)
        {
            if (!(char.IsLetterOrDigit(ident[i]) || ident[i] == '_'))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsValidConstraintSyntax(string constraint, bool allowNestedMetadataSeparator)
    {
        if (constraint.Length == 0)
        {
            return false;
        }

        string s = constraint;
        if (s.StartsWith("global::", StringComparison.Ordinal))
        {
            s = s.Substring("global::".Length);
        }

        if (s.Length == 0)
        {
            return false;
        }

        char[] separators = allowNestedMetadataSeparator ? new[] { '.', '+' } : new[] { '.' };
        string[] parts = s.Split(separators);
        for (int i = 0; i < parts.Length; i++)
        {
            if (!IsValidIdentifier(parts[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static int ComputeEditDistance(string a, string b)
    {
        int n = a.Length;
        int m = b.Length;
        if (n == 0) return m;
        if (m == 0) return n;

        int[] prev = new int[m + 1];
        int[] curr = new int[m + 1];
        for (int j = 0; j <= m; j++)
        {
            prev[j] = j;
        }

        for (int i = 1; i <= n; i++)
        {
            curr[0] = i;
            for (int j = 1; j <= m; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                int del = prev[j] + 1;
                int ins = curr[j - 1] + 1;
                int sub = prev[j - 1] + cost;
                curr[j] = Math.Min(Math.Min(del, ins), sub);
            }

            (prev, curr) = (curr, prev);
        }

        return prev[m];
    }
}
