// Ported from three.js r186 (src/math/Color.js, setStyle/setColorName), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// three.js parses with regular expressions; this port hand-scans spans to accept exactly the same grammar without
// allocating:
//   ^(\w+)\(([^\)]*)\)  with  rgb|rgba: ^\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*(?:,\s*(\d*\.?\d+)\s*)?$
//                              (or the same with \% after each integer)
//                         hsl|hsla: ^\s*(\d*\.?\d+)\s*,\s*(\d*\.?\d+)\%\s*,\s*(\d*\.?\d+)\%\s*(?:,\s*(\d*\.?\d+)\s*)?$
//   ^\#([A-Fa-f\d]+)$     (3 or 6 digits)
//   otherwise a CSS color keyword.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Ravia.Three;

public partial struct Color
{
    /// <summary>
    /// Sets this color from a CSS-style string: <c>rgb(r, g, b)</c>/<c>rgba(...)</c> with integers or percentages,
    /// <c>hsl(h, s%, l%)</c>/<c>hsla(...)</c>, <c>#rgb</c>, <c>#rrggbb</c> or a CSS color keyword. Alpha is ignored
    /// (with a debug warning); unknown styles leave the color unchanged. Allocation-free.
    /// </summary>
    [UnscopedRef]
    public ref Color SetStyle(ReadOnlySpan<char> style, ColorSpace colorSpace = ColorSpace.SRGB)
    {
        int word = 0;
        while (word < style.Length && IsWordChar(style[word]))
        {
            word++;
        }

        if (word > 0 && word < style.Length && style[word] == '(')
        {
            int close = style[(word + 1)..].IndexOf(')');
            if (close >= 0)
            {
                ReadOnlySpan<char> name = style[..word];
                ReadOnlySpan<char> components = style.Slice(word + 1, close);
                if (name.SequenceEqual("rgb") || name.SequenceEqual("rgba"))
                {
                    if (TryParseTriple(components, percent: false, hsl: false, out double r, out double g, out double b, out bool hasAlpha, out double alpha))
                    {
                        HandleAlpha(style, hasAlpha, alpha);
                        return ref SetRGB(
                            (float)(System.Math.Min(255, r) / 255),
                            (float)(System.Math.Min(255, g) / 255),
                            (float)(System.Math.Min(255, b) / 255),
                            colorSpace);
                    }

                    if (TryParseTriple(components, percent: true, hsl: false, out r, out g, out b, out hasAlpha, out alpha))
                    {
                        HandleAlpha(style, hasAlpha, alpha);
                        return ref SetRGB(
                            (float)(System.Math.Min(100, r) / 100),
                            (float)(System.Math.Min(100, g) / 100),
                            (float)(System.Math.Min(100, b) / 100),
                            colorSpace);
                    }
                }
                else if (name.SequenceEqual("hsl") || name.SequenceEqual("hsla"))
                {
                    if (TryParseTriple(components, percent: true, hsl: true, out double h, out double s, out double l, out bool hasAlpha, out double alpha))
                    {
                        HandleAlpha(style, hasAlpha, alpha);
                        return ref SetHSLCore(h / 360, s / 100, l / 100, colorSpace);
                    }
                }
                else
                {
                    Debug.WriteLine($"THREE.Color: Unknown color model {style}");
                }

                return ref this;
            }
        }

        if (style.Length > 1 && style[0] == '#' && IsAllHex(style[1..]))
        {
            ReadOnlySpan<char> hex = style[1..];
            if (hex.Length == 3)
            {
                return ref SetRGB(HexValue(hex[0]) / 15f, HexValue(hex[1]) / 15f, HexValue(hex[2]) / 15f, colorSpace);
            }

            if (hex.Length == 6)
            {
                int value = 0;
                for (int i = 0; i < 6; i++)
                {
                    value = (value << 4) | HexValue(hex[i]);
                }

                return ref SetHex(value, colorSpace);
            }

            Debug.WriteLine($"THREE.Color: Invalid hex color {style}");
            return ref this;
        }

        if (style.Length > 0)
        {
            return ref SetColorName(style, colorSpace);
        }

        return ref this;
    }

    /// <summary>Sets this color from a CSS-style string (see <see cref="SetStyle(ReadOnlySpan{char}, ColorSpace)"/>).</summary>
    [UnscopedRef]
    public ref Color SetStyle(string? style, ColorSpace colorSpace = ColorSpace.SRGB)
    {
        if (style is null)
        {
            Debug.WriteLine("THREE.Color: null style string ignored.");
            return ref this;
        }

        return ref SetStyle(style.AsSpan(), colorSpace);
    }

    /// <summary>
    /// Sets this color from a CSS color keyword (ASCII case-insensitive, e.g. <c>"hotpink"</c>). Unknown names leave
    /// the color unchanged (with a debug warning). Allocation-free.
    /// </summary>
    [UnscopedRef]
    public ref Color SetColorName(ReadOnlySpan<char> style, ColorSpace colorSpace = ColorSpace.SRGB)
    {
        if (Names.TryGetNamedColor(style, out int hex))
        {
            return ref SetHex(hex, colorSpace);
        }

        Debug.WriteLine($"THREE.Color: Unknown color {style}");
        return ref this;
    }

    /// <summary>Sets this color from a CSS color keyword (see <see cref="SetColorName(ReadOnlySpan{char}, ColorSpace)"/>).</summary>
    [UnscopedRef]
    public ref Color SetColorName(string? style, ColorSpace colorSpace = ColorSpace.SRGB)
    {
        if (style is null)
        {
            Debug.WriteLine("THREE.Color: null color name ignored.");
            return ref this;
        }

        return ref SetColorName(style.AsSpan(), colorSpace);
    }

    private static void HandleAlpha(ReadOnlySpan<char> style, bool hasAlpha, double alpha)
    {
        if (hasAlpha && alpha < 1)
        {
            Debug.WriteLine($"THREE.Color: Alpha component of {style} will be ignored.");
        }
    }

    // Parses the three comma-separated components plus the optional alpha of rgb()/hsl() (see the file header).
    // rgb: integers (\d+), each followed by '%' when `percent`; hsl: decimals, the 2nd and 3rd followed by '%'.
    private static bool TryParseTriple(
        ReadOnlySpan<char> s,
        bool percent,
        bool hsl,
        out double a,
        out double b,
        out double c,
        out bool hasAlpha,
        out double alpha)
    {
        b = c = alpha = 0;
        hasAlpha = false;
        int i = 0;
        SkipWhiteSpace(s, ref i);
        if (!TryComponent(s, ref i, hsl, out a) || (percent && !hsl && !Expect(s, ref i, '%')))
        {
            return false;
        }

        SkipWhiteSpace(s, ref i);
        if (!Expect(s, ref i, ','))
        {
            return false;
        }

        SkipWhiteSpace(s, ref i);
        if (!TryComponent(s, ref i, hsl, out b) || (percent && !Expect(s, ref i, '%')))
        {
            return false;
        }

        SkipWhiteSpace(s, ref i);
        if (!Expect(s, ref i, ','))
        {
            return false;
        }

        SkipWhiteSpace(s, ref i);
        if (!TryComponent(s, ref i, hsl, out c) || (percent && !Expect(s, ref i, '%')))
        {
            return false;
        }

        SkipWhiteSpace(s, ref i);
        if (i == s.Length)
        {
            return true;
        }

        if (!Expect(s, ref i, ','))
        {
            return false;
        }

        SkipWhiteSpace(s, ref i);
        if (!TryDecimal(s, ref i, out alpha))
        {
            return false;
        }

        SkipWhiteSpace(s, ref i);
        hasAlpha = true;
        return i == s.Length;
    }

    private static bool TryComponent(ReadOnlySpan<char> s, ref int i, bool isDecimal, out double value) =>
        isDecimal ? TryDecimal(s, ref i, out value) : TryInteger(s, ref i, out value);

    // \d+ (JavaScript parseInt of the digits; saturates instead of overflowing).
    private static bool TryInteger(ReadOnlySpan<char> s, ref int i, out double value)
    {
        int start = i;
        double v = 0;
        while (i < s.Length && char.IsAsciiDigit(s[i]))
        {
            v = System.Math.Min((v * 10) + (s[i] - '0'), 1e9);
            i++;
        }

        value = v;
        return i > start;
    }

    // \d*\.?\d+ (JavaScript parseFloat of the match).
    private static bool TryDecimal(ReadOnlySpan<char> s, ref int i, out double value)
    {
        int start = i;
        while (i < s.Length && char.IsAsciiDigit(s[i]))
        {
            i++;
        }

        if (i + 1 < s.Length && s[i] == '.' && char.IsAsciiDigit(s[i + 1]))
        {
            i++;
            while (i < s.Length && char.IsAsciiDigit(s[i]))
            {
                i++;
            }
        }

        if (i == start)
        {
            value = 0;
            return false;
        }

        value = double.Parse(s[start..i], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
        return true;
    }

    private static void SkipWhiteSpace(ReadOnlySpan<char> s, ref int i)
    {
        while (i < s.Length && char.IsWhiteSpace(s[i]))
        {
            i++;
        }
    }

    private static bool Expect(ReadOnlySpan<char> s, ref int i, char c)
    {
        if (i < s.Length && s[i] == c)
        {
            i++;
            return true;
        }

        return false;
    }

    private static bool IsWordChar(char c) => char.IsAsciiLetterOrDigit(c) || c == '_';

    private static bool IsAllHex(ReadOnlySpan<char> s)
    {
        foreach (char c in s)
        {
            if (!char.IsAsciiHexDigit(c))
            {
                return false;
            }
        }

        return true;
    }

    private static int HexValue(char c) => c <= '9' ? c - '0' : (c | 0x20) - 'a' + 10;
}
