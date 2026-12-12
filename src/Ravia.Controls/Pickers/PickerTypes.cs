namespace Ravia.Controls;

/// <summary>
/// Immutable option entry rendered inside <see cref="Select"/>.
/// </summary>
/// <param name="Value">Stable string value bound to <see cref="Select.Value"/>.</param>
/// <param name="Label">Visible option label.</param>
/// <param name="Icon">Optional leading monochrome icon.</param>
/// <param name="IsDisabled">When <c>true</c>, option cannot be focused or selected.</param>
/// <param name="Description">Optional secondary helper text rendered beneath <paramref name="Label"/>.</param>
public readonly record struct SelectOption(
    string Value,
    string Label,
    RaviaIcon? Icon = null,
    bool IsDisabled = false,
    string? Description = null);

/// <summary>
/// Controls how <see cref="Select"/> and <see cref="DatePicker"/> present their selection surface.
/// </summary>
public enum PickerPresentationMode : byte
{
    /// <summary>Opens an adaptive modal bottom sheet on <see cref="WindowSizeClass.Compact"/> (when <see cref="IOverlayService"/> is cascaded) and an anchored popover on <see cref="WindowSizeClass.Medium"/>/<see cref="WindowSizeClass.Expanded"/>.</summary>
    Auto = 0,

    /// <summary>Always opens an anchored <see cref="StyleFlags.OverlayPortal"/> popover.</summary>
    Popover = 1,

    /// <summary>Always opens a modal sheet via cascaded <see cref="IOverlayService"/> (falling back to popover if no <see cref="OverlayHost"/> is mounted).</summary>
    Sheet = 2,
}

/// <summary>
/// Inclusive calendar date span (<see cref="Start"/> through <see cref="End"/>) used by
/// <see cref="DateRangePicker"/> and <see cref="Calendar"/>.
/// </summary>
/// <param name="Start">Inclusive start date.</param>
/// <param name="End">Inclusive end date.</param>
public readonly record struct DateRange(DateOnly Start, DateOnly End)
{
    /// <summary>Returns a normalized <see cref="DateRange"/> where <c>Start &lt;= End</c>.</summary>
    public DateRange Normalize() => End < Start ? new DateRange(End, Start) : this;

    /// <summary>Inclusive count of days in this range (<c>End.DayNumber - Start.DayNumber + 1</c>; same-day range equals <c>1</c>).</summary>
    public int DaysCount => End >= Start
        ? (End.DayNumber - Start.DayNumber) + 1
        : (Start.DayNumber - End.DayNumber) + 1;

    /// <summary>Returns <c>true</c> when <paramref name="date"/> lies inclusively within the normalized range.</summary>
    public bool Contains(DateOnly date)
    {
        DateOnly lo = Start <= End ? Start : End;
        DateOnly hi = Start <= End ? End : Start;
        return date >= lo && date <= hi;
    }
}

internal readonly record struct SelectSheetResult(bool Cleared, string? Value, IReadOnlyList<string>? Values = null);

internal readonly record struct DatePickerSheetResult(bool Cleared, DateOnly? Value);

internal readonly record struct TimePickerSheetResult(bool Cleared, TimeOnly? Value);

internal readonly record struct DateTimePickerSheetResult(bool Cleared, DateTime? Value);

internal readonly record struct DateRangePickerSheetResult(bool Cleared, DateRange? Value);

internal static class PickerSearchMatcher
{
    /// <summary>Stack decode buffer capacity for the fast path; longer filters match chunk-by-chunk with 0 B GC.</summary>
    internal const int MaxFilterChars = 256;

    /// <summary>
    /// Decodes UTF-8 filter bytes into a caller-provided stack buffer with 0 B GC.
    /// Sets <paramref name="wasTruncated"/> to <c>true</c> when the filter exceeds <paramref name="destination"/>
    /// so <see cref="MatchesDecoded"/> performs exact chunked tail verification.
    /// </summary>
    internal static ReadOnlySpan<char> DecodeFilter(
        ReadOnlySpan<byte> filterUtf8,
        Span<char> destination,
        out bool wasTruncated)
    {
        wasTruncated = false;
        ReadOnlySpan<byte> trimmedBytes = TrimAsciiWhitespace(filterUtf8);
        if (trimmedBytes.IsEmpty || destination.IsEmpty)
        {
            return ReadOnlySpan<char>.Empty;
        }

        System.Buffers.OperationStatus status = System.Text.Unicode.Utf8.ToUtf16(
            trimmedBytes,
            destination,
            out _,
            out int charsWritten,
            replaceInvalidSequences: true,
            isFinalBlock: true);
        if (status == System.Buffers.OperationStatus.DestinationTooSmall)
        {
            wasTruncated = true;
            return destination[..charsWritten];
        }

        return destination[..charsWritten].Trim();
    }

    /// <summary>
    /// Exact case-insensitive ordinal substring match against a pre-decoded UTF-16 filter query (0 B GC for any length).
    /// </summary>
    internal static bool MatchesDecoded(
        in SelectOption option,
        ReadOnlySpan<char> query,
        ReadOnlySpan<byte> rawFilterUtf8 = default,
        bool wasTruncated = false)
    {
        if (query.IsEmpty && !wasTruncated)
        {
            return true;
        }

        if (!wasTruncated)
        {
            if (!string.IsNullOrEmpty(option.Label) &&
                option.Label.AsSpan().Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (!string.IsNullOrEmpty(option.Description) &&
                option.Description.AsSpan().Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return !string.IsNullOrEmpty(option.Value) &&
                option.Value.AsSpan().Contains(query, StringComparison.OrdinalIgnoreCase);
        }

        ReadOnlySpan<byte> trimmedUtf8 = TrimAsciiWhitespace(rawFilterUtf8);
        return ContainsLongUtf8(option.Label, query, trimmedUtf8) ||
               ContainsLongUtf8(option.Description, query, trimmedUtf8) ||
               ContainsLongUtf8(option.Value, query, trimmedUtf8);
    }

    /// <summary>
    /// Exact case-insensitive ordinal substring match against one or two text fields with 0 B GC for any length.
    /// </summary>
    internal static bool MatchesText(
        string? primary,
        string? secondary,
        ReadOnlySpan<char> query,
        ReadOnlySpan<byte> rawFilterUtf8 = default,
        bool wasTruncated = false)
    {
        if (query.IsEmpty && !wasTruncated)
        {
            return true;
        }

        if (!wasTruncated)
        {
            if (!string.IsNullOrEmpty(primary) &&
                primary.AsSpan().Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return !string.IsNullOrEmpty(secondary) &&
                secondary.AsSpan().Contains(query, StringComparison.OrdinalIgnoreCase);
        }

        ReadOnlySpan<byte> trimmedUtf8 = TrimAsciiWhitespace(rawFilterUtf8);
        return ContainsLongUtf8(primary, query, trimmedUtf8) ||
               ContainsLongUtf8(secondary, query, trimmedUtf8);
    }

    /// <summary>
    /// Exact case-insensitive ordinal substring match against a single text value with 0 B GC for any length.
    /// </summary>
    internal static bool MatchesSingleText(
        string? text,
        ReadOnlySpan<char> query,
        ReadOnlySpan<byte> rawFilterUtf8 = default,
        bool wasTruncated = false) =>
        MatchesText(text, secondary: null, query, rawFilterUtf8, wasTruncated);

    /// <summary>
    /// Exact case-insensitive ordinal substring match against UTF-8 filter bytes with 0 B GC for any input length.
    /// </summary>
    internal static bool Matches(in SelectOption option, ReadOnlySpan<byte> filterUtf8)
    {
        if (filterUtf8.IsEmpty)
        {
            return true;
        }

        Span<char> filterChars = stackalloc char[MaxFilterChars];
        ReadOnlySpan<char> query = DecodeFilter(filterUtf8, filterChars, out bool wasTruncated);
        return MatchesDecoded(in option, query, filterUtf8, wasTruncated);
    }

    private static bool ContainsLongUtf8(string? candidate, ReadOnlySpan<char> prefix, ReadOnlySpan<byte> fullTrimmedUtf8)
    {
        if (string.IsNullOrEmpty(candidate) || prefix.IsEmpty)
        {
            return false;
        }

        ReadOnlySpan<char> haystack = candidate.AsSpan();
        int searchStart = 0;
        Span<char> chunk = stackalloc char[128];

        while (searchStart <= haystack.Length - prefix.Length)
        {
            int rel = haystack[searchStart..].IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
            if (rel < 0)
            {
                return false;
            }

            int matchStart = searchStart + rel;
            if (StartsWithUtf8IgnoreCase(haystack[matchStart..], fullTrimmedUtf8, chunk))
            {
                return true;
            }

            searchStart = matchStart + 1;
        }

        return false;
    }

    private static bool StartsWithUtf8IgnoreCase(
        ReadOnlySpan<char> remainingHaystack,
        ReadOnlySpan<byte> remainingUtf8,
        Span<char> chunk)
    {
        while (!remainingUtf8.IsEmpty)
        {
            System.Buffers.OperationStatus status = System.Text.Unicode.Utf8.ToUtf16(
                remainingUtf8,
                chunk,
                out int bytesConsumed,
                out int charsWritten,
                replaceInvalidSequences: true,
                isFinalBlock: true);

            if (charsWritten == 0)
            {
                return false;
            }

            if (remainingHaystack.Length < charsWritten ||
                !remainingHaystack[..charsWritten].Equals(chunk[..charsWritten], StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            remainingHaystack = remainingHaystack[charsWritten..];
            remainingUtf8 = remainingUtf8[bytesConsumed..];
            if (status == System.Buffers.OperationStatus.Done)
            {
                return true;
            }
        }

        return true;
    }

    private static ReadOnlySpan<byte> TrimAsciiWhitespace(ReadOnlySpan<byte> utf8)
    {
        int start = 0;
        while (start < utf8.Length && IsAsciiSpace(utf8[start]))
        {
            start++;
        }

        int end = utf8.Length;
        while (end > start && IsAsciiSpace(utf8[end - 1]))
        {
            end--;
        }

        return utf8[start..end];
    }

    private static bool IsAsciiSpace(byte b) => b is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n';
}
