namespace Ravia;

/// <summary>
/// Zero-GC shared-element identifier pairing a source element on an outgoing <c>NavHost</c> route
/// with a destination element on an incoming route during Push, Pop, and interactive swipe-back transitions.
/// </summary>
public readonly struct HeroKey : IEquatable<HeroKey>
{
    private const uint FnvOffsetBasis = 2166136261u;
    private const uint FnvPrime = 16777619u;

    /// <summary>Empty hero key (no shared-element flight).</summary>
    public static readonly HeroKey None;

    /// <summary>Non-zero hashed key value (<c>0</c> = none).</summary>
    public readonly uint Value;

    /// <summary>Creates a <see cref="HeroKey"/> from a raw non-zero key value.</summary>
    public HeroKey(uint value)
    {
        Value = value;
    }

    /// <summary>True when this key identifies a Hero target (<see cref="Value"/> != 0).</summary>
    public bool IsValid => Value != 0u;

    /// <summary>Creates a <see cref="HeroKey"/> from a raw <see cref="uint"/> identifier (0 B GC).</summary>
    public static HeroKey From(uint raw) => new(raw);

    /// <summary>Hashes a character span via FNV-1a 32-bit into a zero-GC <see cref="HeroKey"/>.</summary>
    public static HeroKey From(ReadOnlySpan<char> name)
    {
        if (name.IsEmpty)
        {
            return None;
        }

        uint hash = FnvOffsetBasis;
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            hash ^= (byte)(c & 0xFF);
            hash *= FnvPrime;
            if (c > 0xFF)
            {
                hash ^= (byte)(c >> 8);
                hash *= FnvPrime;
            }
        }

        return new HeroKey(hash == 0u ? 1u : hash);
    }

    /// <summary>Hashes a prefix + 64-bit numeric ID into a zero-GC <see cref="HeroKey"/> without string interpolation.</summary>
    public static HeroKey From(ReadOnlySpan<char> prefix, long id)
    {
        uint hash = FnvOffsetBasis;
        for (int i = 0; i < prefix.Length; i++)
        {
            char c = prefix[i];
            hash ^= (byte)(c & 0xFF);
            hash *= FnvPrime;
            if (c > 0xFF)
            {
                hash ^= (byte)(c >> 8);
                hash *= FnvPrime;
            }
        }

        hash ^= (byte)':';
        hash *= FnvPrime;
        ulong bits = (ulong)id;
        for (int i = 0; i < 8; i++)
        {
            hash ^= (byte)((bits >> (i * 8)) & 0xFF);
            hash *= FnvPrime;
        }

        return new HeroKey(hash == 0u ? 1u : hash);
    }

    /// <summary>Hashes a prefix + 32-bit numeric ID into a zero-GC <see cref="HeroKey"/>.</summary>
    public static HeroKey From(ReadOnlySpan<char> prefix, int id) => From(prefix, (long)id);

    /// <summary>Hashes an optional string into a <see cref="HeroKey"/> (<c>null</c>/empty returns <see cref="None"/>).</summary>
    public static HeroKey From(string? name) => string.IsNullOrEmpty(name) ? None : From(name.AsSpan());

    /// <summary>Implicitly converts a string literal or dynamic string to a <see cref="HeroKey"/>.</summary>
    public static implicit operator HeroKey(string? name) => From(name);

    /// <summary>Implicitly converts a raw <see cref="uint"/> key to a <see cref="HeroKey"/>.</summary>
    public static implicit operator HeroKey(uint raw) => new(raw);

    /// <inheritdoc />
    public bool Equals(HeroKey other) => Value == other.Value;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is HeroKey other && Value == other.Value;

    /// <inheritdoc />
    public override int GetHashCode() => (int)Value;

    /// <summary>Equality operator.</summary>
    public static bool operator ==(HeroKey left, HeroKey right) => left.Value == right.Value;

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(HeroKey left, HeroKey right) => left.Value != right.Value;
}
