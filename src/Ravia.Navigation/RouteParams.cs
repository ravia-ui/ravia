using System.Globalization;

namespace Ravia.Navigation;

/// <summary>
/// Single decoded path or query-string route parameter pair.
/// </summary>
public readonly struct RouteParam : IEquatable<RouteParam>
{
    /// <summary>Parameter name (e.g., <c>id</c> from <c>/items/{id}</c> or <c>q</c> from <c>?q=test</c>).</summary>
    public readonly string Name;

    /// <summary>Decoded parameter value.</summary>
    public readonly string Value;

    /// <summary>Creates a <see cref="RouteParam"/>.</summary>
    public RouteParam(string name, string value)
    {
        Name = name ?? string.Empty;
        Value = value ?? string.Empty;
    }

    /// <inheritdoc />
    public bool Equals(RouteParam other) =>
        string.Equals(Name, other.Name, StringComparison.Ordinal) &&
        string.Equals(Value, other.Value, StringComparison.Ordinal);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is RouteParam other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Name, Value);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(RouteParam left, RouteParam right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(RouteParam left, RouteParam right) => !left.Equals(right);
}

/// <summary>
/// Read-only collection of decoded path and query parameters extracted when matching a route.
/// Lookups allocate 0 B on the managed GC heap.
/// </summary>
public readonly struct RouteParams
{
    /// <summary>Empty parameter set.</summary>
    public static RouteParams Empty => default;

    private readonly ReadOnlyMemory<RouteParam> _items;

    /// <summary>Creates a <see cref="RouteParams"/> wrapping <paramref name="items"/>.</summary>
    public RouteParams(ReadOnlyMemory<RouteParam> items)
    {
        _items = items;
    }

    /// <summary>Number of extracted parameters.</summary>
    public int Count => _items.Length;

    /// <summary>Zero-GC span view of all parameters.</summary>
    public ReadOnlySpan<RouteParam> Span => _items.Span;

    /// <summary>Attempts to read parameter <paramref name="name"/> as a string (0 B GC).</summary>
    public bool TryGetString(string name, out string value)
    {
        if (!string.IsNullOrEmpty(name))
        {
            ReadOnlySpan<RouteParam> span = _items.Span;
            for (int i = 0; i < span.Length; i++)
            {
                if (string.Equals(span[i].Name, name, StringComparison.Ordinal))
                {
                    value = span[i].Value;
                    return true;
                }
            }
        }

        value = string.Empty;
        return false;
    }

    /// <summary>Reads parameter <paramref name="name"/> or returns <paramref name="defaultValue"/> if absent (0 B GC).</summary>
    public string GetString(string name, string defaultValue = "") =>
        TryGetString(name, out string value) ? value : defaultValue;

    /// <summary>Attempts to parse parameter <paramref name="name"/> as an invariant <see cref="int"/> (0 B GC).</summary>
    public bool TryGetInt(string name, out int value)
    {
        if (TryGetString(name, out string raw) &&
            int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
        {
            return true;
        }

        value = 0;
        return false;
    }

    /// <summary>Attempts to parse parameter <paramref name="name"/> as a <see cref="Guid"/> (0 B GC).</summary>
    public bool TryGetGuid(string name, out Guid value)
    {
        if (TryGetString(name, out string raw) && Guid.TryParse(raw, out value))
        {
            return true;
        }

        value = Guid.Empty;
        return false;
    }
}
