using System.Globalization;
using System.Runtime.CompilerServices;

namespace Ravia.Localization;

/// <summary>
/// CLDR v46 plural category selected for cardinal (<c>plural</c>) or ordinal (<c>selectordinal</c>) quantities.
/// </summary>
public enum CldrPluralCategory : byte
{
    /// <summary>Explicit zero category (e.g. Arabic <c>0</c>, Welsh <c>0</c>).</summary>
    Zero = 0,

    /// <summary>Singular / one category.</summary>
    One = 1,

    /// <summary>Dual / two category (e.g. Arabic <c>2</c>, English ordinal <c>2nd</c>).</summary>
    Two = 2,

    /// <summary>Few category (e.g. Polish <c>2..4, 22..24</c>, Arabic <c>3..10</c>, English ordinal <c>3rd</c>).</summary>
    Few = 3,

    /// <summary>Many category (e.g. Polish <c>0, 5..21</c>, Arabic <c>11..99</c>, French <c>1_000_000</c>).</summary>
    Many = 4,

    /// <summary>Default / other category required by every ICU plural block.</summary>
    Other = 5,
}

/// <summary>
/// Overflow-safe CLDR v46 numeric operand decomposition computed with <c>0 B</c> managed heap allocation
/// across <see cref="long"/>, 96-bit <see cref="decimal"/>, and <see cref="double"/> values.
/// </summary>
internal readonly struct CldrOperands
{
    /// <summary>Integer magnitude modulo <c>1_000_000</c>.</summary>
    public readonly ulong IMod1M;

    /// <summary>True when the integer magnitude is at least <c>1_000_000</c>.</summary>
    public readonly bool IAtLeast1M;

    /// <summary>Count of visible fractional digits (including trailing zeros for <see cref="decimal"/>).</summary>
    public readonly int V;

    /// <summary>Visible fractional digits as an unsigned integer modulo <c>1_000_000</c>.</summary>
    public readonly ulong FMod1M;

    /// <summary>True when the fractional value is zero (e.g. <c>1.0m</c> has <c>V == 1</c> and <c>FIs0 == true</c>).</summary>
    public readonly bool FIs0;

    private const ulong Million = 1_000_000UL;
    private const ulong TwoPow32Mod1M = 967_296UL; // 2^32 % 1_000_000
    private const ulong TwoPow64Mod1M = 551_616UL; // 2^64 % 1_000_000

    public CldrOperands(ulong iMod1M, bool iAtLeast1M, int v, ulong fMod1M, bool fIs0)
    {
        IMod1M = iMod1M;
        IAtLeast1M = iAtLeast1M;
        V = v;
        FMod1M = fMod1M;
        FIs0 = fIs0;
    }

    /// <summary>True when <c>n == k</c> exactly (<c>f == 0</c> and integer part equals <paramref name="k"/> &lt; 1,000,000).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsExactInt(ulong k) => FIs0 && !IAtLeast1M && IMod1M == k;

    /// <summary>True when the integer part <c>i == k</c> exactly (independent of fractional digits, <paramref name="k"/> &lt; 1,000,000).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsIntegerPart(ulong k) => !IAtLeast1M && IMod1M == k;

    /// <summary>Extracts exact CLDR operands from a signed 64-bit integer without overflowing on <see cref="long.MinValue"/> (0 B GC).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrOperands FromInt64(long count)
    {
        ulong abs = count < 0 ? (ulong)(-(count + 1)) + 1UL : (ulong)count;
        return new CldrOperands(abs % Million, abs >= Million, v: 0, fMod1M: 0UL, fIs0: true);
    }

    /// <summary>Extracts exact CLDR operands from a 96-bit <see cref="decimal"/> preserving visible trailing zeros with 0 B GC.</summary>
    public static CldrOperands FromDecimal(decimal value)
    {
        decimal abs = value < 0m ? -value : value;
        int v = abs.Scale;
        decimal intPart = decimal.Truncate(abs);
        bool iAtLeast1M = intPart >= 1_000_000m;
        ulong iMod1M = (ulong)(intPart % 1_000_000m);

        if (v == 0)
        {
            return new CldrOperands(iMod1M, iAtLeast1M, v: 0, fMod1M: 0UL, fIs0: true);
        }

        decimal frac = abs - intPart;
        bool fIs0 = frac == 0m;
        if (fIs0)
        {
            return new CldrOperands(iMod1M, iAtLeast1M, v, fMod1M: 0UL, fIs0: true);
        }

        Span<int> bits = stackalloc int[4];
        _ = decimal.GetBits(frac, bits);
        ulong lo = (uint)bits[0];
        ulong mid = (uint)bits[1];
        ulong hi = (uint)bits[2];
        ulong fMod1M = ((hi % Million) * TwoPow64Mod1M + (mid % Million) * TwoPow32Mod1M + (lo % Million)) % Million;

        int fracScale = frac.Scale;
        for (int s = fracScale; s < v; s++)
        {
            fMod1M = (fMod1M * 10UL) % Million;
        }

        return new CldrOperands(iMod1M, iAtLeast1M, v, fMod1M, fIs0: false);
    }

    /// <summary>
    /// Extracts CLDR operands from a <see cref="double"/> with 0 B GC. Returns <c>false</c> for
    /// <see cref="double.NaN"/> and infinities (callers map non-finite values to <see cref="CldrPluralCategory.Other"/>).
    /// </summary>
    public static bool TryFromDouble(double value, out CldrOperands operands)
    {
        if (!double.IsFinite(value))
        {
            operands = default;
            return false;
        }

        double abs = Math.Abs(value);
        if (abs == Math.Truncate(abs))
        {
            bool iAtLeast1M = abs >= 1_000_000.0;
            ulong iMod1M = (ulong)(abs % 1_000_000.0);
            operands = new CldrOperands(iMod1M, iAtLeast1M, v: 0, fMod1M: 0UL, fIs0: true);
            return true;
        }

        Span<char> buf = stackalloc char[64];
        if (!abs.TryFormat(buf, out int len, "G", CultureInfo.InvariantCulture))
        {
            operands = default;
            return false;
        }

        ReadOnlySpan<char> text = buf[..len];
        int eIdx = text.IndexOfAny('E', 'e');
        ReadOnlySpan<char> mantissaSpan = eIdx >= 0 ? text[..eIdx] : text;
        int exp = 0;
        if (eIdx >= 0 && eIdx + 1 < text.Length)
        {
            _ = int.TryParse(text[(eIdx + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out exp);
        }

        Span<byte> digits = stackalloc byte[32];
        int digitCount = 0;
        int dotPos = -1;
        for (int i = 0; i < mantissaSpan.Length; i++)
        {
            char c = mantissaSpan[i];
            if (c == '.')
            {
                dotPos = digitCount;
            }
            else if (c is >= '0' and <= '9' && digitCount < digits.Length)
            {
                digits[digitCount++] = (byte)(c - '0');
            }
        }

        if (dotPos < 0)
        {
            dotPos = digitCount;
        }

        // Trim trailing fractional zeros in IEEE-754 representation.
        int intDigits = dotPos + exp;
        int sigEnd = digitCount;
        while (sigEnd > 0 && sigEnd > intDigits && digits[sigEnd - 1] == 0)
        {
            sigEnd--;
        }

        ulong iMod = 0UL;
        bool iAtLeast = false;
        if (intDigits > 0)
        {
            int firstNonZero = 0;
            while (firstNonZero < sigEnd && firstNonZero < intDigits && digits[firstNonZero] == 0)
            {
                firstNonZero++;
            }

            int significantIntDigits = firstNonZero < intDigits ? (intDigits - firstNonZero) : 0;
            if (significantIntDigits >= 7)
            {
                iAtLeast = true;
            }

            for (int pos = firstNonZero; pos < intDigits; pos++)
            {
                byte d = pos < sigEnd ? digits[pos] : (byte)0;
                iMod = (iMod * 10UL + d) % Million;
            }
        }

        int v = 0;
        ulong fMod = 0UL;
        bool fIs0 = true;
        if (sigEnd > intDigits)
        {
            int leadingZeros = intDigits < 0 ? -intDigits : 0;
            int fracStart = intDigits > 0 ? intDigits : 0;
            v = leadingZeros + (sigEnd - fracStart);
            for (int pos = fracStart; pos < sigEnd; pos++)
            {
                byte d = digits[pos];
                if (d != 0)
                {
                    fIs0 = false;
                }

                fMod = (fMod * 10UL + d) % Million;
            }
        }

        operands = new CldrOperands(iMod, iAtLeast, v, fMod, fIs0);
        return true;
    }
}

/// <summary>
/// Zero-GC, reflection-free CLDR v46 cardinal and ordinal plural rule evaluators used by
/// compile-time generated Ravia localization catalogs and direct runtime callers.
/// </summary>
public static class CldrPluralRules
{
    /// <summary>Evaluates CLDR v46 cardinal plural category for <paramref name="language"/> and integer <paramref name="count"/> (0 B GC).</summary>
    public static CldrPluralCategory SelectCardinal(ReadOnlySpan<char> language, long count) =>
        SelectCardinalCore(ExtractPrimaryLanguage(language), CldrOperands.FromInt64(count));

    /// <summary>Evaluates CLDR v46 cardinal plural category for <paramref name="language"/> and <see cref="decimal"/> <paramref name="count"/> (0 B GC).</summary>
    public static CldrPluralCategory SelectCardinal(ReadOnlySpan<char> language, decimal count) =>
        SelectCardinalCore(ExtractPrimaryLanguage(language), CldrOperands.FromDecimal(count));

    /// <summary>Evaluates CLDR v46 cardinal plural category for <paramref name="language"/> and <see cref="double"/> <paramref name="count"/> (0 B GC).</summary>
    public static CldrPluralCategory SelectCardinal(ReadOnlySpan<char> language, double count) =>
        CldrOperands.TryFromDouble(count, out CldrOperands op)
            ? SelectCardinalCore(ExtractPrimaryLanguage(language), op)
            : CldrPluralCategory.Other;

    /// <summary>Evaluates CLDR v46 ordinal plural category for <paramref name="language"/> and integer <paramref name="count"/> (0 B GC).</summary>
    public static CldrPluralCategory SelectOrdinal(ReadOnlySpan<char> language, long count) =>
        SelectOrdinalCore(ExtractPrimaryLanguage(language), CldrOperands.FromInt64(count));

    /// <summary>Evaluates CLDR v46 ordinal plural category for <paramref name="language"/> and <see cref="decimal"/> <paramref name="count"/> (0 B GC).</summary>
    public static CldrPluralCategory SelectOrdinal(ReadOnlySpan<char> language, decimal count) =>
        SelectOrdinalCore(ExtractPrimaryLanguage(language), CldrOperands.FromDecimal(count));

    /// <summary>Evaluates CLDR v46 ordinal plural category for <paramref name="language"/> and <see cref="double"/> <paramref name="count"/> (0 B GC).</summary>
    public static CldrPluralCategory SelectOrdinal(ReadOnlySpan<char> language, double count) =>
        CldrOperands.TryFromDouble(count, out CldrOperands op)
            ? SelectOrdinalCore(ExtractPrimaryLanguage(language), op)
            : CldrPluralCategory.Other;

    /// <summary>Germanic / Western European cardinal rule (<c>en</c>, <c>de</c>, <c>nl</c>, <c>sv</c>, <c>da</c>, <c>nb</c>, <c>nn</c>, <c>no</c>, <c>fi</c>, <c>et</c>, <c>el</c>, <c>hu</c>, <c>tr</c>, <c>bg</c>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectCardinalOneOther(long count) => SelectCardinalOneOther(CldrOperands.FromInt64(count));

    /// <inheritdoc cref="SelectCardinalOneOther(long)" />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectCardinalOneOther(decimal count) => SelectCardinalOneOther(CldrOperands.FromDecimal(count));

    /// <inheritdoc cref="SelectCardinalOneOther(long)" />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectCardinalOneOther(double count) =>
        CldrOperands.TryFromDouble(count, out CldrOperands op) ? SelectCardinalOneOther(op) : CldrPluralCategory.Other;

    /// <summary>French / Portuguese cardinal rule (<c>fr</c>, <c>pt</c>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectCardinalFrench(long count) => SelectCardinalFrench(CldrOperands.FromInt64(count));

    /// <inheritdoc cref="SelectCardinalFrench(long)" />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectCardinalFrench(decimal count) => SelectCardinalFrench(CldrOperands.FromDecimal(count));

    /// <inheritdoc cref="SelectCardinalFrench(long)" />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectCardinalFrench(double count) =>
        CldrOperands.TryFromDouble(count, out CldrOperands op) ? SelectCardinalFrench(op) : CldrPluralCategory.Other;

    /// <summary>Spanish cardinal rule (<c>es</c>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectCardinalSpanish(long count) => SelectCardinalSpanish(CldrOperands.FromInt64(count));

    /// <inheritdoc cref="SelectCardinalSpanish(long)" />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectCardinalSpanish(decimal count) => SelectCardinalSpanish(CldrOperands.FromDecimal(count));

    /// <inheritdoc cref="SelectCardinalSpanish(long)" />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectCardinalSpanish(double count) =>
        CldrOperands.TryFromDouble(count, out CldrOperands op) ? SelectCardinalSpanish(op) : CldrPluralCategory.Other;

    /// <summary>Italian / Catalan cardinal rule (<c>it</c>, <c>ca</c>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectCardinalItalian(long count) => SelectCardinalItalian(CldrOperands.FromInt64(count));

    /// <inheritdoc cref="SelectCardinalItalian(long)" />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectCardinalItalian(decimal count) => SelectCardinalItalian(CldrOperands.FromDecimal(count));

    /// <inheritdoc cref="SelectCardinalItalian(long)" />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectCardinalItalian(double count) =>
        CldrOperands.TryFromDouble(count, out CldrOperands op) ? SelectCardinalItalian(op) : CldrPluralCategory.Other;

    /// <summary>Polish cardinal rule (<c>pl</c>: <c>one</c>, <c>few</c>, <c>many</c>, <c>other</c>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectCardinalPolish(long count) => SelectCardinalPolish(CldrOperands.FromInt64(count));

    /// <inheritdoc cref="SelectCardinalPolish(long)" />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectCardinalPolish(decimal count) => SelectCardinalPolish(CldrOperands.FromDecimal(count));

    /// <inheritdoc cref="SelectCardinalPolish(long)" />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectCardinalPolish(double count) =>
        CldrOperands.TryFromDouble(count, out CldrOperands op) ? SelectCardinalPolish(op) : CldrPluralCategory.Other;

    /// <summary>East Slavic cardinal rule (<c>ru</c>, <c>uk</c>, <c>be</c>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectCardinalEastSlavic(long count) => SelectCardinalEastSlavic(CldrOperands.FromInt64(count));

    /// <inheritdoc cref="SelectCardinalEastSlavic(long)" />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectCardinalEastSlavic(decimal count) => SelectCardinalEastSlavic(CldrOperands.FromDecimal(count));

    /// <inheritdoc cref="SelectCardinalEastSlavic(long)" />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectCardinalEastSlavic(double count) =>
        CldrOperands.TryFromDouble(count, out CldrOperands op) ? SelectCardinalEastSlavic(op) : CldrPluralCategory.Other;

    /// <summary>Czech / Slovak cardinal rule (<c>cs</c>, <c>sk</c>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectCardinalCzechSlovak(long count) => SelectCardinalCzechSlovak(CldrOperands.FromInt64(count));

    /// <inheritdoc cref="SelectCardinalCzechSlovak(long)" />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectCardinalCzechSlovak(decimal count) => SelectCardinalCzechSlovak(CldrOperands.FromDecimal(count));

    /// <inheritdoc cref="SelectCardinalCzechSlovak(long)" />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectCardinalCzechSlovak(double count) =>
        CldrOperands.TryFromDouble(count, out CldrOperands op) ? SelectCardinalCzechSlovak(op) : CldrPluralCategory.Other;

    /// <summary>Arabic 6-form cardinal rule (<c>ar</c>: <c>zero</c>, <c>one</c>, <c>two</c>, <c>few</c>, <c>many</c>, <c>other</c>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectCardinalArabic(long count) => SelectCardinalArabic(CldrOperands.FromInt64(count));

    /// <inheritdoc cref="SelectCardinalArabic(long)" />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectCardinalArabic(decimal count) => SelectCardinalArabic(CldrOperands.FromDecimal(count));

    /// <inheritdoc cref="SelectCardinalArabic(long)" />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectCardinalArabic(double count) =>
        CldrOperands.TryFromDouble(count, out CldrOperands op) ? SelectCardinalArabic(op) : CldrPluralCategory.Other;

    /// <summary>Lithuanian cardinal rule (<c>lt</c>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectCardinalLithuanian(long count) => SelectCardinalLithuanian(CldrOperands.FromInt64(count));

    /// <inheritdoc cref="SelectCardinalLithuanian(long)" />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectCardinalLithuanian(decimal count) => SelectCardinalLithuanian(CldrOperands.FromDecimal(count));

    /// <inheritdoc cref="SelectCardinalLithuanian(long)" />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectCardinalLithuanian(double count) =>
        CldrOperands.TryFromDouble(count, out CldrOperands op) ? SelectCardinalLithuanian(op) : CldrPluralCategory.Other;

    /// <summary>Romanian cardinal rule (<c>ro</c>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectCardinalRomanian(long count) => SelectCardinalRomanian(CldrOperands.FromInt64(count));

    /// <inheritdoc cref="SelectCardinalRomanian(long)" />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectCardinalRomanian(decimal count) => SelectCardinalRomanian(CldrOperands.FromDecimal(count));

    /// <inheritdoc cref="SelectCardinalRomanian(long)" />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectCardinalRomanian(double count) =>
        CldrOperands.TryFromDouble(count, out CldrOperands op) ? SelectCardinalRomanian(op) : CldrPluralCategory.Other;

    /// <summary>Welsh 6-form cardinal rule (<c>cy</c>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectCardinalWelsh(long count) => SelectCardinalWelsh(CldrOperands.FromInt64(count));

    /// <inheritdoc cref="SelectCardinalWelsh(long)" />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectCardinalWelsh(decimal count) => SelectCardinalWelsh(CldrOperands.FromDecimal(count));

    /// <inheritdoc cref="SelectCardinalWelsh(long)" />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectCardinalWelsh(double count) =>
        CldrOperands.TryFromDouble(count, out CldrOperands op) ? SelectCardinalWelsh(op) : CldrPluralCategory.Other;

    /// <summary>Other-only cardinal rule (<c>ja</c>, <c>zh</c>, <c>ko</c>, <c>th</c>, <c>vi</c>, <c>id</c>, <c>ms</c>, and fallback).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectCardinalOtherOnly(long count)
    {
        _ = count;
        return CldrPluralCategory.Other;
    }

    /// <inheritdoc cref="SelectCardinalOtherOnly(long)" />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectCardinalOtherOnly(decimal count)
    {
        _ = count;
        return CldrPluralCategory.Other;
    }

    /// <inheritdoc cref="SelectCardinalOtherOnly(long)" />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectCardinalOtherOnly(double count)
    {
        _ = count;
        return CldrPluralCategory.Other;
    }

    /// <summary>English ordinal rule (<c>en</c>: 1st, 2nd, 3rd, 4th, 11th, 21st).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectOrdinalEnglish(long count) => SelectOrdinalEnglish(CldrOperands.FromInt64(count));

    /// <inheritdoc cref="SelectOrdinalEnglish(long)" />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectOrdinalEnglish(decimal count) => SelectOrdinalEnglish(CldrOperands.FromDecimal(count));

    /// <inheritdoc cref="SelectOrdinalEnglish(long)" />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectOrdinalEnglish(double count) =>
        CldrOperands.TryFromDouble(count, out CldrOperands op) ? SelectOrdinalEnglish(op) : CldrPluralCategory.Other;

    /// <summary>French ordinal rule (<c>fr</c>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectOrdinalFrench(long count) => SelectOrdinalFrench(CldrOperands.FromInt64(count));

    /// <inheritdoc cref="SelectOrdinalFrench(long)" />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectOrdinalFrench(decimal count) => SelectOrdinalFrench(CldrOperands.FromDecimal(count));

    /// <inheritdoc cref="SelectOrdinalFrench(long)" />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectOrdinalFrench(double count) =>
        CldrOperands.TryFromDouble(count, out CldrOperands op) ? SelectOrdinalFrench(op) : CldrPluralCategory.Other;

    /// <summary>Italian ordinal rule (<c>it</c>: 8, 11, 80, 800 -&gt; <see cref="CldrPluralCategory.Many"/>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectOrdinalItalian(long count) => SelectOrdinalItalian(CldrOperands.FromInt64(count));

    /// <inheritdoc cref="SelectOrdinalItalian(long)" />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectOrdinalItalian(decimal count) => SelectOrdinalItalian(CldrOperands.FromDecimal(count));

    /// <inheritdoc cref="SelectOrdinalItalian(long)" />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectOrdinalItalian(double count) =>
        CldrOperands.TryFromDouble(count, out CldrOperands op) ? SelectOrdinalItalian(op) : CldrPluralCategory.Other;

    /// <summary>Swedish ordinal rule (<c>sv</c>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectOrdinalSwedish(long count) => SelectOrdinalSwedish(CldrOperands.FromInt64(count));

    /// <inheritdoc cref="SelectOrdinalSwedish(long)" />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectOrdinalSwedish(decimal count) => SelectOrdinalSwedish(CldrOperands.FromDecimal(count));

    /// <inheritdoc cref="SelectOrdinalSwedish(long)" />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectOrdinalSwedish(double count) =>
        CldrOperands.TryFromDouble(count, out CldrOperands op) ? SelectOrdinalSwedish(op) : CldrPluralCategory.Other;

    /// <summary>Ukrainian ordinal rule (<c>uk</c>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectOrdinalUkrainian(long count) => SelectOrdinalUkrainian(CldrOperands.FromInt64(count));

    /// <inheritdoc cref="SelectOrdinalUkrainian(long)" />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectOrdinalUkrainian(decimal count) => SelectOrdinalUkrainian(CldrOperands.FromDecimal(count));

    /// <inheritdoc cref="SelectOrdinalUkrainian(long)" />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectOrdinalUkrainian(double count) =>
        CldrOperands.TryFromDouble(count, out CldrOperands op) ? SelectOrdinalUkrainian(op) : CldrPluralCategory.Other;

    /// <summary>Other-only ordinal rule (<c>pl</c>, <c>ru</c>, <c>de</c>, <c>es</c>, <c>pt</c>, <c>ar</c>, <c>ja</c>, <c>zh</c>, <c>ko</c>, and fallback).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectOrdinalOtherOnly(long count)
    {
        _ = count;
        return CldrPluralCategory.Other;
    }

    /// <inheritdoc cref="SelectOrdinalOtherOnly(long)" />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectOrdinalOtherOnly(decimal count)
    {
        _ = count;
        return CldrPluralCategory.Other;
    }

    /// <inheritdoc cref="SelectOrdinalOtherOnly(long)" />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CldrPluralCategory SelectOrdinalOtherOnly(double count)
    {
        _ = count;
        return CldrPluralCategory.Other;
    }

    private static CldrPluralCategory SelectCardinalOneOther(in CldrOperands op) =>
        op.V == 0 && op.IsExactInt(1) ? CldrPluralCategory.One : CldrPluralCategory.Other;

    private static CldrPluralCategory SelectCardinalFrench(in CldrOperands op)
    {
        if (op.IsIntegerPart(0) || op.IsIntegerPart(1))
        {
            return CldrPluralCategory.One;
        }

        if (!op.IsIntegerPart(0) && op.IMod1M == 0 && op.V == 0)
        {
            return CldrPluralCategory.Many;
        }

        return CldrPluralCategory.Other;
    }

    private static CldrPluralCategory SelectCardinalSpanish(in CldrOperands op)
    {
        if (op.IsExactInt(1))
        {
            return CldrPluralCategory.One;
        }

        if (!op.IsIntegerPart(0) && op.IMod1M == 0 && op.V == 0)
        {
            return CldrPluralCategory.Many;
        }

        return CldrPluralCategory.Other;
    }

    private static CldrPluralCategory SelectCardinalItalian(in CldrOperands op)
    {
        if (op.V == 0 && op.IsExactInt(1))
        {
            return CldrPluralCategory.One;
        }

        if (!op.IsIntegerPart(0) && op.IMod1M == 0 && op.V == 0)
        {
            return CldrPluralCategory.Many;
        }

        return CldrPluralCategory.Other;
    }

    private static CldrPluralCategory SelectCardinalPolish(in CldrOperands op)
    {
        if (op.V != 0)
        {
            return CldrPluralCategory.Other;
        }

        if (op.IsExactInt(1))
        {
            return CldrPluralCategory.One;
        }

        ulong mod10 = op.IMod1M % 10UL;
        ulong mod100 = op.IMod1M % 100UL;
        if (mod10 is >= 2 and <= 4 && mod100 is < 12 or > 14)
        {
            return CldrPluralCategory.Few;
        }

        if (mod10 is 0 or 1 or (>= 5 and <= 9) || mod100 is >= 12 and <= 14)
        {
            return CldrPluralCategory.Many;
        }

        return CldrPluralCategory.Other;
    }

    private static CldrPluralCategory SelectCardinalEastSlavic(in CldrOperands op)
    {
        if (op.V != 0)
        {
            return CldrPluralCategory.Other;
        }

        ulong mod10 = op.IMod1M % 10UL;
        ulong mod100 = op.IMod1M % 100UL;
        if (mod10 == 1 && mod100 != 11)
        {
            return CldrPluralCategory.One;
        }

        if (mod10 is >= 2 and <= 4 && mod100 is < 12 or > 14)
        {
            return CldrPluralCategory.Few;
        }

        return CldrPluralCategory.Many;
    }

    private static CldrPluralCategory SelectCardinalCzechSlovak(in CldrOperands op)
    {
        if (op.V == 0 && op.IsExactInt(1))
        {
            return CldrPluralCategory.One;
        }

        if (op.V == 0 && op.FIs0 && !op.IAtLeast1M && op.IMod1M is >= 2 and <= 4)
        {
            return CldrPluralCategory.Few;
        }

        return op.V != 0 ? CldrPluralCategory.Many : CldrPluralCategory.Other;
    }

    private static CldrPluralCategory SelectCardinalArabic(in CldrOperands op)
    {
        if (op.IsExactInt(0))
        {
            return CldrPluralCategory.Zero;
        }

        if (op.IsExactInt(1))
        {
            return CldrPluralCategory.One;
        }

        if (op.IsExactInt(2))
        {
            return CldrPluralCategory.Two;
        }

        if (op.FIs0)
        {
            ulong mod100 = op.IMod1M % 100UL;
            if (mod100 is >= 3 and <= 10)
            {
                return CldrPluralCategory.Few;
            }

            if (mod100 is >= 11 and <= 99)
            {
                return CldrPluralCategory.Many;
            }
        }

        return CldrPluralCategory.Other;
    }

    private static CldrPluralCategory SelectCardinalLithuanian(in CldrOperands op)
    {
        if (op.FIs0)
        {
            ulong mod10 = op.IMod1M % 10UL;
            ulong mod100 = op.IMod1M % 100UL;
            if (mod10 == 1 && mod100 is < 11 or > 19)
            {
                return CldrPluralCategory.One;
            }

            if (mod10 is >= 2 and <= 9 && mod100 is < 11 or > 19)
            {
                return CldrPluralCategory.Few;
            }
        }

        return !op.FIs0 ? CldrPluralCategory.Many : CldrPluralCategory.Other;
    }

    private static CldrPluralCategory SelectCardinalRomanian(in CldrOperands op)
    {
        if (op.V == 0 && op.IsExactInt(1))
        {
            return CldrPluralCategory.One;
        }

        if (op.V != 0 || op.IsExactInt(0) || (op.FIs0 && !op.IsExactInt(1) && op.IMod1M % 100UL is >= 1 and <= 19))
        {
            return CldrPluralCategory.Few;
        }

        return CldrPluralCategory.Other;
    }

    private static CldrPluralCategory SelectCardinalWelsh(in CldrOperands op)
    {
        if (op.IsExactInt(0)) return CldrPluralCategory.Zero;
        if (op.IsExactInt(1)) return CldrPluralCategory.One;
        if (op.IsExactInt(2)) return CldrPluralCategory.Two;
        if (op.IsExactInt(3)) return CldrPluralCategory.Few;
        if (op.IsExactInt(6)) return CldrPluralCategory.Many;
        return CldrPluralCategory.Other;
    }

    private static CldrPluralCategory SelectOrdinalEnglish(in CldrOperands op)
    {
        if (!op.FIs0)
        {
            return CldrPluralCategory.Other;
        }

        ulong mod10 = op.IMod1M % 10UL;
        ulong mod100 = op.IMod1M % 100UL;
        if (mod10 == 1 && mod100 != 11) return CldrPluralCategory.One;
        if (mod10 == 2 && mod100 != 12) return CldrPluralCategory.Two;
        if (mod10 == 3 && mod100 != 13) return CldrPluralCategory.Few;
        return CldrPluralCategory.Other;
    }

    private static CldrPluralCategory SelectOrdinalFrench(in CldrOperands op) =>
        op.IsExactInt(1) ? CldrPluralCategory.One : CldrPluralCategory.Other;

    private static CldrPluralCategory SelectOrdinalItalian(in CldrOperands op) =>
        op.FIs0 && !op.IAtLeast1M && op.IMod1M is 8 or 11 or 80 or 800
            ? CldrPluralCategory.Many
            : CldrPluralCategory.Other;

    private static CldrPluralCategory SelectOrdinalSwedish(in CldrOperands op) =>
        op.FIs0 && op.IMod1M % 10UL is 1 or 2 && op.IMod1M % 100UL is not (11 or 12)
            ? CldrPluralCategory.One
            : CldrPluralCategory.Other;

    private static CldrPluralCategory SelectOrdinalUkrainian(in CldrOperands op) =>
        op.FIs0 && op.IMod1M % 10UL == 3 && op.IMod1M % 100UL != 13
            ? CldrPluralCategory.Few
            : CldrPluralCategory.Other;

    private static ReadOnlySpan<char> ExtractPrimaryLanguage(ReadOnlySpan<char> tag)
    {
        ReadOnlySpan<char> trimmed = tag.Trim();
        int sep = trimmed.IndexOfAny('-', '_');
        return sep > 0 ? trimmed[..sep] : trimmed;
    }

    private static CldrPluralCategory SelectCardinalCore(ReadOnlySpan<char> lang, in CldrOperands op)
    {
        if (lang.Equals("en", StringComparison.OrdinalIgnoreCase) ||
            lang.Equals("de", StringComparison.OrdinalIgnoreCase) ||
            lang.Equals("nl", StringComparison.OrdinalIgnoreCase) ||
            lang.Equals("sv", StringComparison.OrdinalIgnoreCase) ||
            lang.Equals("da", StringComparison.OrdinalIgnoreCase) ||
            lang.Equals("nb", StringComparison.OrdinalIgnoreCase) ||
            lang.Equals("nn", StringComparison.OrdinalIgnoreCase) ||
            lang.Equals("no", StringComparison.OrdinalIgnoreCase) ||
            lang.Equals("fi", StringComparison.OrdinalIgnoreCase) ||
            lang.Equals("et", StringComparison.OrdinalIgnoreCase) ||
            lang.Equals("el", StringComparison.OrdinalIgnoreCase) ||
            lang.Equals("hu", StringComparison.OrdinalIgnoreCase) ||
            lang.Equals("tr", StringComparison.OrdinalIgnoreCase) ||
            lang.Equals("bg", StringComparison.OrdinalIgnoreCase))
        {
            return SelectCardinalOneOther(in op);
        }

        if (lang.Equals("pl", StringComparison.OrdinalIgnoreCase)) return SelectCardinalPolish(in op);
        if (lang.Equals("ru", StringComparison.OrdinalIgnoreCase) ||
            lang.Equals("uk", StringComparison.OrdinalIgnoreCase) ||
            lang.Equals("be", StringComparison.OrdinalIgnoreCase))
        {
            return SelectCardinalEastSlavic(in op);
        }

        if (lang.Equals("cs", StringComparison.OrdinalIgnoreCase) ||
            lang.Equals("sk", StringComparison.OrdinalIgnoreCase))
        {
            return SelectCardinalCzechSlovak(in op);
        }

        if (lang.Equals("ar", StringComparison.OrdinalIgnoreCase)) return SelectCardinalArabic(in op);
        if (lang.Equals("fr", StringComparison.OrdinalIgnoreCase) ||
            lang.Equals("pt", StringComparison.OrdinalIgnoreCase))
        {
            return SelectCardinalFrench(in op);
        }

        if (lang.Equals("es", StringComparison.OrdinalIgnoreCase)) return SelectCardinalSpanish(in op);
        if (lang.Equals("it", StringComparison.OrdinalIgnoreCase) ||
            lang.Equals("ca", StringComparison.OrdinalIgnoreCase))
        {
            return SelectCardinalItalian(in op);
        }

        if (lang.Equals("lt", StringComparison.OrdinalIgnoreCase)) return SelectCardinalLithuanian(in op);
        if (lang.Equals("ro", StringComparison.OrdinalIgnoreCase)) return SelectCardinalRomanian(in op);
        if (lang.Equals("cy", StringComparison.OrdinalIgnoreCase)) return SelectCardinalWelsh(in op);
        return CldrPluralCategory.Other;
    }

    private static CldrPluralCategory SelectOrdinalCore(ReadOnlySpan<char> lang, in CldrOperands op)
    {
        if (lang.Equals("en", StringComparison.OrdinalIgnoreCase)) return SelectOrdinalEnglish(in op);
        if (lang.Equals("fr", StringComparison.OrdinalIgnoreCase)) return SelectOrdinalFrench(in op);
        if (lang.Equals("it", StringComparison.OrdinalIgnoreCase)) return SelectOrdinalItalian(in op);
        if (lang.Equals("sv", StringComparison.OrdinalIgnoreCase)) return SelectOrdinalSwedish(in op);
        if (lang.Equals("uk", StringComparison.OrdinalIgnoreCase)) return SelectOrdinalUkrainian(in op);
        return CldrPluralCategory.Other;
    }
}
