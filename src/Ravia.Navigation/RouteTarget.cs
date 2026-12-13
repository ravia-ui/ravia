namespace Ravia.Navigation;

/// <summary>
/// Allocation-free, null-safe navigation target pairing a route path (with optional query string,
/// <c>#fragment</c> stripped) with optional <see cref="Transition"/> and <see cref="Replace"/> modifiers.
/// Implicitly converts from <see cref="string"/> (including generated <c>Routes.*</c> helpers) at <c>0 B</c> GC.
/// </summary>
public readonly struct RouteTarget : IEquatable<RouteTarget>
{
    private readonly string? _path;
    private readonly NavTransitionKind _transition;
    private readonly bool _replace;

    /// <summary>
    /// Creates a <see cref="RouteTarget"/> from <paramref name="path"/>, stripping any <c>#fragment</c>
    /// without allocating when no fragment is present.
    /// </summary>
    /// <param name="path">Route path with optional query string (e.g., <c>"/notes/42?mode=Edit"</c>).</param>
    /// <param name="transition">Optional transition override (defaults to <see cref="NavTransitionKind.Auto"/>).</param>
    /// <param name="replace">When <c>true</c>, replaces the active top route instead of pushing.</param>
    public RouteTarget(
        string? path,
        NavTransitionKind transition = NavTransitionKind.Auto,
        bool replace = false)
    {
        _path = StripFragment(path);
        _transition = transition;
        _replace = replace;
    }

    /// <summary>Empty route target with <see cref="Path"/> equal to <see cref="string.Empty"/>.</summary>
    public static RouteTarget Empty => default;

    /// <summary>Target route path (never <c>null</c>; <see cref="string.Empty"/> for <c>default(RouteTarget)</c>).</summary>
    public string Path => _path ?? string.Empty;

    /// <summary>Transition style requested for this target (defaults to <see cref="NavTransitionKind.Auto"/>).</summary>
    public NavTransitionKind Transition => _transition;

    /// <summary>When <c>true</c>, requests replacing the current top route instead of pushing a new entry.</summary>
    public bool Replace => _replace;

    /// <summary>True when <see cref="Path"/> is empty or contains only whitespace.</summary>
    public bool IsEmpty => string.IsNullOrWhiteSpace(_path);

    /// <summary>Returns a copy of this target with <see cref="Transition"/> set to <paramref name="transition"/> (0 B GC).</summary>
    public RouteTarget WithTransition(NavTransitionKind transition) =>
        new(_path, transition, _replace);

    /// <summary>Returns a copy of this target with <see cref="Replace"/> set to <paramref name="replace"/> (0 B GC).</summary>
    public RouteTarget WithReplace(bool replace = true) =>
        new(_path, _transition, replace);

    /// <summary>
    /// Implicitly wraps a route <see cref="string"/> (such as a generated <c>Routes.*</c> URL) into a
    /// <see cref="RouteTarget"/> at <c>0 B</c> GC when no <c>#fragment</c> is present.
    /// </summary>
    public static implicit operator RouteTarget(string? path) => new(path);

    /// <summary>
    /// Strips any <c>#fragment</c> suffix from <paramref name="path"/>, returning <paramref name="path"/>
    /// verbatim (<c>0 B</c> GC) when no <c>'#'</c> character is present or <see cref="string.Empty"/> when <c>null</c>.
    /// </summary>
    internal static string StripFragment(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return string.Empty;
        }

        int hashIndex = path.IndexOf('#');
        return hashIndex < 0 ? path : path[..hashIndex];
    }

    /// <summary>Strips any <c>#fragment</c> suffix from <paramref name="path"/> without allocating (0 B GC).</summary>
    internal static ReadOnlySpan<char> StripFragmentSpan(ReadOnlySpan<char> path)
    {
        int hashIndex = path.IndexOf('#');
        return hashIndex < 0 ? path : path[..hashIndex];
    }

    /// <inheritdoc />
    public bool Equals(RouteTarget other) =>
        string.Equals(Path, other.Path, StringComparison.Ordinal) &&
        _transition == other._transition &&
        _replace == other._replace;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is RouteTarget other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Path, _transition, _replace);

    /// <inheritdoc />
    public override string ToString() => Path;

    /// <summary>Equality operator.</summary>
    public static bool operator ==(RouteTarget left, RouteTarget right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(RouteTarget left, RouteTarget right) => !left.Equals(right);
}
