using System.Diagnostics.CodeAnalysis;

namespace Ravia.Samples.M4b;

/// <summary>Display mode enum demonstrating compile-time enum route &amp; query binding in M11a.1.</summary>
public enum M11a1NoteViewMode
{
    /// <summary>Read-only preview mode.</summary>
    Preview = 0,

    /// <summary>Interactive editing mode.</summary>
    Edit = 1,

    /// <summary>Revision audit diff mode.</summary>
    Audit = 2,
}

/// <summary>
/// Custom zero-boxing <see cref="ISpanParsable{TSelf}"/> value type demonstrating custom route
/// &amp; query parameter binding (format <c>N-1234</c>) under NativeAOT.
/// </summary>
public readonly record struct M11a1ShortCode(char Prefix, int Number) : ISpanParsable<M11a1ShortCode>, IFormattable
{
    /// <inheritdoc />
    public static M11a1ShortCode Parse(ReadOnlySpan<char> s, IFormatProvider? provider) =>
        TryParse(s, provider, out M11a1ShortCode result)
            ? result
            : throw new FormatException($"Invalid M11a1ShortCode '{s.ToString()}'.");

    /// <inheritdoc />
    public static M11a1ShortCode Parse(string s, IFormatProvider? provider) =>
        Parse(s.AsSpan(), provider);

    /// <inheritdoc />
    public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider? provider, [MaybeNullWhen(false)] out M11a1ShortCode result)
    {
        if (s.Length >= 3 &&
            char.IsAsciiLetter(s[0]) &&
            s[1] == '-' &&
            int.TryParse(s[2..], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int num) &&
            num >= 0)
        {
            result = new M11a1ShortCode(char.ToUpperInvariant(s[0]), num);
            return true;
        }

        result = default;
        return false;
    }

    /// <inheritdoc />
    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, [MaybeNullWhen(false)] out M11a1ShortCode result) =>
        TryParse(s.AsSpan(), provider, out result);

    /// <inheritdoc />
    public string ToString(string? format, IFormatProvider? formatProvider) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{char.ToUpperInvariant(Prefix)}-{Number}");

    /// <inheritdoc />
    public override string ToString() => ToString(null, System.Globalization.CultureInfo.InvariantCulture);
}
