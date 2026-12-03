namespace Ravia.Navigation;

/// <summary>
/// Composable, reflection-free route registration unit implemented by app feature libraries
/// (referenced via <c>&lt;ProjectReference&gt;</c> or NuGet) to contribute routes cleanly under NativeAOT.
/// </summary>
public interface IRouteModule
{
    /// <summary>Registers this module's routes into <paramref name="registry"/>.</summary>
    void RegisterRoutes(RouteRegistry registry);
}

/// <summary>
/// Explicit, reflection-free route template registry mapping path patterns (such as <c>/</c>,
/// <c>/albums/{id}</c>, or <c>/settings/{section}</c>) to NativeAOT-safe component factory delegates.
/// Literal path segments always take precedence over parameterized <c>{name}</c> segments.
/// </summary>
public sealed class RouteRegistry
{
    private readonly struct RouteSegment
    {
        public readonly string Text;
        public readonly bool IsParam;

        public RouteSegment(string text, bool isParam)
        {
            Text = text;
            IsParam = isParam;
        }
    }

    private sealed class RouteDefinition
    {
        public readonly string Pattern;
        public readonly RouteSegment[] Segments;
        public readonly int LiteralCount;
        public readonly Func<RouteParams, RaviaComponent> Factory;

        public RouteDefinition(string pattern, RouteSegment[] segments, int literalCount, Func<RouteParams, RaviaComponent> factory)
        {
            Pattern = pattern;
            Segments = segments;
            LiteralCount = literalCount;
            Factory = factory;
        }
    }

    private readonly List<RouteDefinition> _routes = new(16);

    /// <summary>Total number of registered route patterns.</summary>
    public int Count => _routes.Count;

    /// <summary>Registers a parameterized route <paramref name="pattern"/> with factory <paramref name="factory"/>.</summary>
    public RouteRegistry Map(string pattern, Func<RouteParams, RaviaComponent> factory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pattern);
        ArgumentNullException.ThrowIfNull(factory);

        RouteSegment[] segments = ParsePattern(pattern, out int literalCount);
        string normalized = NormalizePathOnly(pattern);

        // Replace existing identical pattern if re-mapped; otherwise append.
        for (int i = 0; i < _routes.Count; i++)
        {
            if (string.Equals(_routes[i].Pattern, normalized, StringComparison.Ordinal))
            {
                _routes[i] = new RouteDefinition(normalized, segments, literalCount, factory);
                return this;
            }
        }

        _routes.Add(new RouteDefinition(normalized, segments, literalCount, factory));
        return this;
    }

    /// <summary>Registers a parameterless route <paramref name="pattern"/> with factory <paramref name="factory"/>.</summary>
    public RouteRegistry Map(string pattern, Func<RaviaComponent> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        return Map(pattern, _ => factory());
    }

    /// <summary>Composes all routes contributed by <paramref name="module"/> with zero reflection.</summary>
    public RouteRegistry MapModule(IRouteModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        module.RegisterRoutes(this);
        return this;
    }

    /// <summary>
    /// Matches <paramref name="pathWithOptionalQuery"/> against registered routes. Literal segments
    /// outrank parameterized segments; URL-decoded query parameters merge behind path parameters.
    /// </summary>
    public bool TryMatch(
        string pathWithOptionalQuery,
        out Func<RouteParams, RaviaComponent> factory,
        out RouteParams parameters)
    {
        if (string.IsNullOrWhiteSpace(pathWithOptionalQuery))
        {
            factory = null!;
            parameters = RouteParams.Empty;
            return false;
        }

        SplitPathAndQuery(pathWithOptionalQuery, out ReadOnlySpan<char> pathSpan, out ReadOnlySpan<char> querySpan);
        string[] pathSegments = SplitSegments(pathSpan);

        RouteDefinition? best = null;
        int bestScore = -1;

        for (int i = 0; i < _routes.Count; i++)
        {
            RouteDefinition candidate = _routes[i];
            if (candidate.Segments.Length != pathSegments.Length)
            {
                continue;
            }

            bool matched = true;
            int score = 0;
            for (int s = 0; s < pathSegments.Length; s++)
            {
                RouteSegment seg = candidate.Segments[s];
                if (seg.IsParam)
                {
                    score += 1;
                }
                else if (string.Equals(seg.Text, pathSegments[s], StringComparison.Ordinal))
                {
                    score += 100;
                }
                else
                {
                    matched = false;
                    break;
                }
            }

            if (matched && score > bestScore)
            {
                best = candidate;
                bestScore = score;
            }
        }

        if (best is null)
        {
            factory = null!;
            parameters = RouteParams.Empty;
            return false;
        }

        factory = best.Factory;
        parameters = ExtractParams(best.Segments, pathSegments, querySpan);
        return true;
    }

    internal static string NormalizeFullPath(string pathWithOptionalQuery)
    {
        SplitPathAndQuery(pathWithOptionalQuery, out ReadOnlySpan<char> pathSpan, out ReadOnlySpan<char> querySpan);
        string normPath = NormalizePathSpan(pathSpan);
        return querySpan.IsEmpty ? normPath : string.Concat(normPath, "?", querySpan.ToString());
    }

    private static string NormalizePathOnly(string pattern)
    {
        SplitPathAndQuery(pattern, out ReadOnlySpan<char> pathSpan, out _);
        return NormalizePathSpan(pathSpan);
    }

    private static string NormalizePathSpan(ReadOnlySpan<char> pathSpan)
    {
        ReadOnlySpan<char> trimmed = pathSpan.Trim().Trim('/');
        return trimmed.IsEmpty ? "/" : "/" + trimmed.ToString();
    }

    private static void SplitPathAndQuery(
        string input,
        out ReadOnlySpan<char> pathSpan,
        out ReadOnlySpan<char> querySpan)
    {
        ReadOnlySpan<char> span = input.AsSpan().Trim();
        int qIdx = span.IndexOf('?');
        if (qIdx < 0)
        {
            pathSpan = span;
            querySpan = ReadOnlySpan<char>.Empty;
        }
        else
        {
            pathSpan = span[..qIdx];
            querySpan = span[(qIdx + 1)..];
        }
    }

    private static RouteSegment[] ParsePattern(string pattern, out int literalCount)
    {
        SplitPathAndQuery(pattern, out ReadOnlySpan<char> pathSpan, out _);
        string[] raw = SplitSegments(pathSpan);
        var result = new RouteSegment[raw.Length];
        literalCount = 0;

        for (int i = 0; i < raw.Length; i++)
        {
            string seg = raw[i];
            if (seg.Length >= 3 && seg[0] == '{' && seg[^1] == '}')
            {
                string paramName = seg[1..^1].Trim();
                if (paramName.Length == 0)
                {
                    throw new ArgumentException($"Route pattern '{pattern}' contains an empty parameter segment '{{}}'.", nameof(pattern));
                }

                result[i] = new RouteSegment(paramName, isParam: true);
            }
            else
            {
                result[i] = new RouteSegment(seg, isParam: false);
                literalCount++;
            }
        }

        return result;
    }

    private static string[] SplitSegments(ReadOnlySpan<char> pathSpan)
    {
        ReadOnlySpan<char> trimmed = pathSpan.Trim().Trim('/');
        if (trimmed.IsEmpty)
        {
            return [];
        }

        int count = 1;
        for (int i = 0; i < trimmed.Length; i++)
        {
            if (trimmed[i] == '/')
            {
                count++;
            }
        }

        var parts = new string[count];
        int p = 0;
        int start = 0;
        for (int i = 0; i <= trimmed.Length; i++)
        {
            if (i == trimmed.Length || trimmed[i] == '/')
            {
                ReadOnlySpan<char> seg = trimmed[start..i];
                if (!seg.IsEmpty)
                {
                    parts[p++] = seg.ToString();
                }

                start = i + 1;
            }
        }

        if (p == parts.Length)
        {
            return parts;
        }

        Array.Resize(ref parts, p);
        return parts;
    }

    private static RouteParams ExtractParams(
        RouteSegment[] patternSegments,
        string[] pathSegments,
        ReadOnlySpan<char> querySpan)
    {
        List<RouteParam>? list = null;

        for (int i = 0; i < patternSegments.Length; i++)
        {
            if (patternSegments[i].IsParam)
            {
                list ??= new List<RouteParam>(4);
                list.Add(new RouteParam(patternSegments[i].Text, Uri.UnescapeDataString(pathSegments[i])));
            }
        }

        if (!querySpan.IsEmpty)
        {
            int start = 0;
            for (int i = 0; i <= querySpan.Length; i++)
            {
                if (i == querySpan.Length || querySpan[i] == '&')
                {
                    ReadOnlySpan<char> pair = querySpan[start..i];
                    start = i + 1;
                    if (pair.IsEmpty)
                    {
                        continue;
                    }

                    int eq = pair.IndexOf('=');
                    string key = Uri.UnescapeDataString((eq >= 0 ? pair[..eq] : pair).ToString().Replace('+', ' '));
                    string val = eq >= 0
                        ? Uri.UnescapeDataString(pair[(eq + 1)..].ToString().Replace('+', ' '))
                        : string.Empty;

                    if (string.IsNullOrEmpty(key))
                    {
                        continue;
                    }

                    // Path params win over query params on collision.
                    bool exists = false;
                    if (list is not null)
                    {
                        for (int k = 0; k < list.Count; k++)
                        {
                            if (string.Equals(list[k].Name, key, StringComparison.Ordinal))
                            {
                                exists = true;
                                break;
                            }
                        }
                    }

                    if (!exists)
                    {
                        list ??= new List<RouteParam>(4);
                        list.Add(new RouteParam(key, val));
                    }
                }
            }
        }

        return list is { Count: > 0 } ? new RouteParams(list.ToArray()) : RouteParams.Empty;
    }
}
