namespace Ravia.Navigation;

/// <summary>
/// Declarative routing metadata associated with a registered route template in <see cref="RouteRegistry"/>.
/// </summary>
/// <param name="ParentPath">
/// Optional logical parent route template (e.g., <c>"/locations/{locId}"</c>) synthesized when navigating
/// back from a deep-linked route at stack depth <c>1</c>. Any <c>{param}</c> placeholders must appear in
/// the route's own pattern and cannot form a self-cycle.
/// </param>
/// <param name="BranchId">
/// Optional shell branch identifier owning this route inside a <see cref="ShellNavigationController"/>
/// (used by <see cref="ShellNavigationController.NavigateDeepLinkAsync(string, NavTransitionKind, CancellationToken)"/> to select the owning tab).
/// </param>
public readonly record struct RouteOptions(
    string? ParentPath = null,
    string? BranchId = null);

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

    private sealed class EmptyRouteServiceProvider : IServiceProvider
    {
        public static readonly EmptyRouteServiceProvider Instance = new();
        public object? GetService(Type serviceType) => null;
    }

    private sealed class RouteDefinition
    {
        public readonly string Pattern;
        public readonly RouteSegment[] Segments;
        public readonly int LiteralCount;
        public readonly Func<RouteParams, RaviaComponent> Factory;
        public readonly Func<RouteParams, IServiceProvider, RaviaComponent> ServiceFactory;
        public readonly RouteOptions Options;

        public RouteDefinition(
            string pattern,
            RouteSegment[] segments,
            int literalCount,
            Func<RouteParams, RaviaComponent> factory,
            Func<RouteParams, IServiceProvider, RaviaComponent> serviceFactory,
            RouteOptions options)
        {
            Pattern = pattern;
            Segments = segments;
            LiteralCount = literalCount;
            Factory = factory;
            ServiceFactory = serviceFactory;
            Options = options;
        }
    }

    private readonly List<RouteDefinition> _routes = new(16);

    /// <summary>Total number of registered route patterns.</summary>
    public int Count => _routes.Count;

    /// <summary>Registers a parameterized route <paramref name="pattern"/> with factory <paramref name="factory"/>.</summary>
    public RouteRegistry Map(string pattern, Func<RouteParams, RaviaComponent> factory) =>
        Map(pattern, factory, default);

    /// <summary>Registers a parameterized route <paramref name="pattern"/> with factory <paramref name="factory"/> and <paramref name="options"/>.</summary>
    public RouteRegistry Map(string pattern, Func<RouteParams, RaviaComponent> factory, RouteOptions options)
    {
        ArgumentNullException.ThrowIfNull(factory);
        return RegisterRoute(pattern, factory, (p, _) => factory(p), options);
    }

    /// <summary>
    /// Registers a parameterized route <paramref name="pattern"/> whose factory receives both
    /// <see cref="RouteParams"/> and the active <see cref="IServiceProvider"/> from <see cref="NavHost"/>
    /// (zero reflection; NativeAOT-safe).
    /// </summary>
    public RouteRegistry Map(string pattern, Func<RouteParams, IServiceProvider, RaviaComponent> factory) =>
        Map(pattern, factory, default);

    /// <summary>
    /// Registers a parameterized route <paramref name="pattern"/> with <paramref name="options"/> whose factory
    /// receives both <see cref="RouteParams"/> and the active <see cref="IServiceProvider"/> from <see cref="NavHost"/>.
    /// </summary>
    public RouteRegistry Map(string pattern, Func<RouteParams, IServiceProvider, RaviaComponent> factory, RouteOptions options)
    {
        ArgumentNullException.ThrowIfNull(factory);
        return RegisterRoute(pattern, p => factory(p, EmptyRouteServiceProvider.Instance), factory, options);
    }

    private RouteRegistry RegisterRoute(
        string pattern,
        Func<RouteParams, RaviaComponent> factory,
        Func<RouteParams, IServiceProvider, RaviaComponent> serviceFactory,
        RouteOptions options)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pattern);

        RouteSegment[] segments = ParsePattern(pattern, out int literalCount);
        string normalized = NormalizePathOnly(pattern);

        string? normalizedParent = null;
        if (!string.IsNullOrWhiteSpace(options.ParentPath))
        {
            RouteSegment[] parentSegments = ParsePattern(options.ParentPath, out _);
            normalizedParent = NormalizePathOnly(options.ParentPath);
            if (string.Equals(normalizedParent, normalized, StringComparison.Ordinal))
            {
                throw new ArgumentException(
                    $"Route '{normalized}' cannot declare itself as its own ParentPath.",
                    nameof(options));
            }

            ValidateParentPlaceholders(normalized, segments, normalizedParent, parentSegments);
        }

        string? branchId = string.IsNullOrWhiteSpace(options.BranchId) ? null : options.BranchId.Trim();
        var normalizedOptions = new RouteOptions(normalizedParent, branchId);
        var candidate = new RouteDefinition(normalized, segments, literalCount, factory, serviceFactory, normalizedOptions);

        int replaceIndex = -1;
        for (int i = 0; i < _routes.Count; i++)
        {
            if (string.Equals(_routes[i].Pattern, normalized, StringComparison.Ordinal))
            {
                replaceIndex = i;
                break;
            }
        }

        if (normalizedParent is not null && TryFindParentCycle(candidate, replaceIndex, out string? cycleVia))
        {
            throw new ArgumentException(
                $"Route '{normalized}' creates a cyclic ParentPath chain via '{cycleVia}'.",
                nameof(options));
        }

        // Replace existing identical pattern if re-mapped; otherwise append.
        if (replaceIndex >= 0)
        {
            _routes[replaceIndex] = candidate;
            return this;
        }

        _routes.Add(candidate);
        return this;
    }

    /// <summary>Registers a parameterless route <paramref name="pattern"/> with factory <paramref name="factory"/>.</summary>
    public RouteRegistry Map(string pattern, Func<RaviaComponent> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        return Map(pattern, _ => factory(), default);
    }

    /// <summary>Registers a parameterless route <paramref name="pattern"/> with factory <paramref name="factory"/> and <paramref name="options"/>.</summary>
    public RouteRegistry Map(string pattern, Func<RaviaComponent> factory, RouteOptions options)
    {
        ArgumentNullException.ThrowIfNull(factory);
        return Map(pattern, _ => factory(), options);
    }

    /// <summary>Composes all routes contributed by <paramref name="module"/> with zero reflection.</summary>
    public RouteRegistry MapModule(IRouteModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        module.RegisterRoutes(this);
        return this;
    }

    /// <summary>Returns <c>true</c> if <paramref name="pathWithOptionalQuery"/> matches any registered route pattern.</summary>
    public bool CanMatch(string? pathWithOptionalQuery)
    {
        if (string.IsNullOrWhiteSpace(pathWithOptionalQuery))
        {
            return false;
        }

        return TryMatchDefinition(pathWithOptionalQuery, out _, out _, out _);
    }

    /// <summary>
    /// Matches <paramref name="pathWithOptionalQuery"/> against registered routes. Literal segments
    /// outrank parameterized segments; URL-decoded query parameters merge behind path parameters.
    /// </summary>
    public bool TryMatch(
        string pathWithOptionalQuery,
        out Func<RouteParams, RaviaComponent> factory,
        out RouteParams parameters) =>
        TryMatch(pathWithOptionalQuery, out factory, out parameters, out _);

    /// <summary>
    /// Matches <paramref name="pathWithOptionalQuery"/> against registered routes, returning the matched
    /// component factory, decoded <see cref="RouteParams"/>, and declarative <see cref="RouteOptions"/>.
    /// </summary>
    public bool TryMatch(
        string pathWithOptionalQuery,
        out Func<RouteParams, RaviaComponent> factory,
        out RouteParams parameters,
        out RouteOptions options)
    {
        if (!TryMatchDefinition(pathWithOptionalQuery, out RouteDefinition? best, out string[] pathSegments, out ReadOnlySpan<char> querySpan) ||
            best is null)
        {
            factory = null!;
            parameters = RouteParams.Empty;
            options = default;
            return false;
        }

        factory = best.Factory;
        parameters = ExtractParams(best.Segments, pathSegments, querySpan);
        options = best.Options;
        return true;
    }

    internal bool TryMatchWithServices(
        string pathWithOptionalQuery,
        out Func<RouteParams, IServiceProvider, RaviaComponent> factory,
        out RouteParams parameters,
        out RouteOptions options)
    {
        if (!TryMatchDefinition(pathWithOptionalQuery, out RouteDefinition? best, out string[] pathSegments, out ReadOnlySpan<char> querySpan) ||
            best is null)
        {
            factory = null!;
            parameters = RouteParams.Empty;
            options = default;
            return false;
        }

        factory = best.ServiceFactory;
        parameters = ExtractParams(best.Segments, pathSegments, querySpan);
        options = best.Options;
        return true;
    }

    internal static string? ResolveParentPath(string? parentTemplate, RouteParams parameters)
    {
        if (string.IsNullOrWhiteSpace(parentTemplate))
        {
            return null;
        }

        RouteSegment[] segments = ParsePattern(parentTemplate, out _);
        if (segments.Length == 0)
        {
            return "/";
        }

        var sb = new System.Text.StringBuilder(parentTemplate.Length + 16);
        for (int i = 0; i < segments.Length; i++)
        {
            sb.Append('/');
            if (segments[i].IsParam)
            {
                if (!parameters.TryGetString(segments[i].Text, out string value) || string.IsNullOrEmpty(value))
                {
                    return null;
                }

                sb.Append(Uri.EscapeDataString(value));
            }
            else
            {
                sb.Append(segments[i].Text);
            }
        }

        return sb.ToString();
    }

    private bool TryMatchDefinition(
        string pathWithOptionalQuery,
        out RouteDefinition? best,
        out string[] pathSegments,
        out ReadOnlySpan<char> querySpan)
    {
        if (string.IsNullOrWhiteSpace(pathWithOptionalQuery))
        {
            best = null;
            pathSegments = [];
            querySpan = ReadOnlySpan<char>.Empty;
            return false;
        }

        SplitPathAndQuery(pathWithOptionalQuery, out ReadOnlySpan<char> pathSpan, out querySpan);
        pathSegments = SplitSegments(pathSpan);

        best = null;
        int bestScore = -1;

        for (int i = 0; i < _routes.Count; i++)
        {
            RouteDefinition candidate = _routes[i];
            int score = ScoreMatch(candidate.Segments, pathSegments);
            if (score > bestScore)
            {
                best = candidate;
                bestScore = score;
            }
        }

        return best is not null;
    }

    private bool TryFindParentCycle(RouteDefinition candidate, int replaceIndex, out string? cycleVia)
    {
        int totalRoutes = replaceIndex >= 0 ? _routes.Count : _routes.Count + 1;
        int maxHops = totalRoutes + 2;
        string[] visited = new string[maxHops];

        // Check from candidate first, then from every existing route (catches mixed literal/param cycles
        // such as `/b/foo` -> `/a/foo` paired with `/a/{id}` -> `/b/{id}` regardless of registration order).
        if (HasCycleFromRoute(candidate, candidate, replaceIndex, visited, out cycleVia))
        {
            return true;
        }

        for (int i = 0; i < _routes.Count; i++)
        {
            if (i == replaceIndex || string.IsNullOrEmpty(_routes[i].Options.ParentPath))
            {
                continue;
            }

            if (HasCycleFromRoute(_routes[i], candidate, replaceIndex, visited, out cycleVia))
            {
                return true;
            }
        }

        cycleVia = null;
        return false;
    }

    private bool HasCycleFromRoute(
        RouteDefinition startRoute,
        RouteDefinition candidate,
        int replaceIndex,
        string[] visited,
        out string? cycleVia)
    {
        string? cursorPath = BuildSamplePath(startRoute.Segments);
        int visitedCount = 0;

        for (int hop = 0; hop < visited.Length && !string.IsNullOrEmpty(cursorPath); hop++)
        {
            for (int v = 0; v < visitedCount; v++)
            {
                if (string.Equals(visited[v], cursorPath, StringComparison.Ordinal))
                {
                    cycleVia = cursorPath;
                    return true;
                }
            }

            visited[visitedCount++] = cursorPath;

            RouteDefinition? matched = MatchWithCandidate(cursorPath, candidate, replaceIndex, out string[] pathSegments);
            if (matched is null || string.IsNullOrEmpty(matched.Options.ParentPath))
            {
                cycleVia = null;
                return false;
            }

            RouteParams parameters = ExtractParams(matched.Segments, pathSegments, ReadOnlySpan<char>.Empty);
            cursorPath = ResolveParentPath(matched.Options.ParentPath, parameters);
        }

        cycleVia = null;
        return false;
    }

    private static string BuildSamplePath(RouteSegment[] segments)
    {
        if (segments.Length == 0)
        {
            return "/";
        }

        var sb = new System.Text.StringBuilder(segments.Length * 12);
        for (int i = 0; i < segments.Length; i++)
        {
            sb.Append('/');
            if (segments[i].IsParam)
            {
                sb.Append("__ravia_p").Append(i);
            }
            else
            {
                sb.Append(segments[i].Text);
            }
        }

        return sb.ToString();
    }

    private RouteDefinition? MatchWithCandidate(
        string normalizedPath,
        RouteDefinition candidate,
        int replaceIndex,
        out string[] pathSegments)
    {
        pathSegments = SplitSegments(normalizedPath.AsSpan());
        RouteDefinition? best = null;
        int bestScore = -1;

        for (int i = 0; i < _routes.Count; i++)
        {
            RouteDefinition entry = i == replaceIndex ? candidate : _routes[i];
            int score = ScoreMatch(entry.Segments, pathSegments);
            if (score > bestScore)
            {
                best = entry;
                bestScore = score;
            }
        }

        if (replaceIndex < 0)
        {
            int score = ScoreMatch(candidate.Segments, pathSegments);
            if (score > bestScore)
            {
                best = candidate;
            }
        }

        return best;
    }

    private static int ScoreMatch(RouteSegment[] patternSegments, string[] pathSegments)
    {
        if (patternSegments.Length != pathSegments.Length)
        {
            return -1;
        }

        int score = 0;
        for (int s = 0; s < pathSegments.Length; s++)
        {
            RouteSegment seg = patternSegments[s];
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
                return -1;
            }
        }

        return score;
    }

    private static void ValidateParentPlaceholders(
        string routePattern,
        RouteSegment[] routeSegments,
        string parentPattern,
        RouteSegment[] parentSegments)
    {
        for (int i = 0; i < parentSegments.Length; i++)
        {
            if (!parentSegments[i].IsParam)
            {
                continue;
            }

            string requiredParam = parentSegments[i].Text;
            bool found = false;
            for (int r = 0; r < routeSegments.Length; r++)
            {
                if (routeSegments[r].IsParam &&
                    string.Equals(routeSegments[r].Text, requiredParam, StringComparison.Ordinal))
                {
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                throw new ArgumentException(
                    $"ParentPath '{parentPattern}' for route '{routePattern}' references placeholder '{{{requiredParam}}}' which is not present in '{routePattern}'.",
                    nameof(parentPattern));
            }
        }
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
