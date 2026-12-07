using System.Text;

namespace Ravia.A2Ui;

/// <summary>
/// RFC 6901 JSON Pointer parsing, unescaping (<c>~1</c> → <c>/</c>, <c>~0</c> → <c>~</c>),
/// escaping, and template-relative scope resolution utilities.
/// </summary>
public static class A2UiPointer
{
    /// <summary>
    /// Validates and splits an absolute RFC 6901 JSON Pointer into unescaped reference tokens.
    /// Both <c>""</c> and <c>"/"</c> represent the root document (0 segments).
    /// </summary>
    public static bool TryParse(string? pointer, out string[] segments)
    {
        if (string.IsNullOrEmpty(pointer) || pointer == "/")
        {
            segments = Array.Empty<string>();
            return true;
        }

        if (pointer[0] != '/')
        {
            segments = Array.Empty<string>();
            return false;
        }

        int segCount = 0;
        for (int i = 0; i < pointer.Length; i++)
        {
            if (pointer[i] == '/')
            {
                segCount++;
            }
        }

        var result = new string[segCount];
        int segIndex = 0;
        int start = 1;
        for (int i = 1; i <= pointer.Length; i++)
        {
            if (i == pointer.Length || pointer[i] == '/')
            {
                ReadOnlySpan<char> raw = pointer.AsSpan(start, i - start);
                if (!TryUnescapeSegment(raw, out string? unescaped))
                {
                    segments = Array.Empty<string>();
                    return false;
                }

                result[segIndex++] = unescaped!;
                start = i + 1;
            }
        }

        segments = result;
        return true;
    }

    /// <summary>
    /// Resolves a potentially relative pointer against an optional active template <paramref name="scopePrefix"/>
    /// (e.g., <c>scopePrefix="/items/0"</c> + <c>pointer="name"</c> → <c>"/items/0/name"</c>;
    /// <c>pointer=""</c> or <c>"."</c> → <c>"/items/0"</c>; absolute pointers starting with <c>'/'</c> are returned directly).
    /// </summary>
    public static string Resolve(string? pointer, string? scopePrefix)
    {
        if (string.IsNullOrEmpty(pointer) || pointer == ".")
        {
            return string.IsNullOrEmpty(scopePrefix) ? A2UiConstants.RootPointer : scopePrefix;
        }

        if (pointer[0] == '/')
        {
            return pointer;
        }

        if (string.IsNullOrEmpty(scopePrefix) || scopePrefix == "/")
        {
            return "/" + pointer;
        }

        return scopePrefix.EndsWith('/')
            ? scopePrefix + pointer
            : scopePrefix + "/" + pointer;
    }

    /// <summary>
    /// Appends an array index segment to <paramref name="basePointer"/> (e.g., <c>"/items"</c> + <c>2</c> → <c>"/items/2"</c>).
    /// </summary>
    public static string AppendIndex(string basePointer, int index)
    {
        if (string.IsNullOrEmpty(basePointer) || basePointer == "/")
        {
            return "/" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        return basePointer + "/" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>Escapes a property token according to RFC 6901 (<c>~</c> → <c>~0</c>, <c>/</c> → <c>~1</c>).</summary>
    public static string EscapeSegment(string segment)
    {
        if (segment.IndexOf('~') < 0 && segment.IndexOf('/') < 0)
        {
            return segment;
        }

        var sb = new StringBuilder(segment.Length + 4);
        for (int i = 0; i < segment.Length; i++)
        {
            char c = segment[i];
            if (c == '~')
            {
                sb.Append("~0");
            }
            else if (c == '/')
            {
                sb.Append("~1");
            }
            else
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }

    /// <summary>Unescapes a single RFC 6901 reference token (<c>~1</c> → <c>/</c>, <c>~0</c> → <c>~</c>).</summary>
    public static bool TryUnescapeSegment(ReadOnlySpan<char> raw, out string? unescaped)
    {
        int tildeIdx = raw.IndexOf('~');
        if (tildeIdx < 0)
        {
            unescaped = raw.Length == 0 ? string.Empty : raw.ToString();
            return true;
        }

        var sb = new StringBuilder(raw.Length);
        for (int i = 0; i < raw.Length; i++)
        {
            char c = raw[i];
            if (c == '~')
            {
                if (i + 1 >= raw.Length)
                {
                    unescaped = null;
                    return false;
                }

                char next = raw[++i];
                if (next == '0')
                {
                    sb.Append('~');
                }
                else if (next == '1')
                {
                    sb.Append('/');
                }
                else
                {
                    unescaped = null;
                    return false;
                }
            }
            else
            {
                sb.Append(c);
            }
        }

        unescaped = sb.ToString();
        return true;
    }

    /// <summary>
    /// Parses a non-negative canonical RFC 6901 array index (<c>"0"</c> or no leading zeros), or recognizes <c>"-"</c> as append.
    /// </summary>
    public static bool TryParseArrayIndex(string segment, out int index, out bool isAppend)
    {
        if (segment == "-")
        {
            index = -1;
            isAppend = true;
            return true;
        }

        isAppend = false;
        if (segment.Length == 0 || (segment.Length > 1 && segment[0] == '0'))
        {
            index = -1;
            return false;
        }

        long acc = 0;
        for (int i = 0; i < segment.Length; i++)
        {
            char c = segment[i];
            if (c is < '0' or > '9')
            {
                index = -1;
                return false;
            }

            acc = (acc * 10) + (c - '0');
            if (acc > int.MaxValue)
            {
                index = -1;
                return false;
            }
        }

        index = (int)acc;
        return true;
    }
}
