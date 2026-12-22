using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Unicode;

namespace Ravia;

/// <summary>
/// Zero-GC interpolated string handler writing UTF-8 bytes directly into a <see cref="FrameArena"/> slab.
/// </summary>
/// <remarks>
/// Copies raw unmanaged slab base pointer and starting offset from <see cref="FrameBuilder"/> by
/// <c>scoped in</c> (never storing a <c>ref FrameBuilder</c> field), avoiding C# receiver ref-escape
/// errors (<c>CS8350</c>/<c>CS8975</c>). On slab overflow, rolls back its write cursor to the start
/// offset so partial UTF-8 sequences are never committed to <c>ravia_native</c>.
/// </remarks>
[InterpolatedStringHandler]
public unsafe ref struct ArenaInterpolatedStringHandler
{
    private readonly FrameArena? _arena;
    private readonly byte* _utf8Base;
    private readonly uint _generation;
    private readonly uint _capacity;
    private readonly uint _startOffset;
    private uint _writeOffset;
    private bool _overflowed;

    /// <summary>Initializes the handler from a <see cref="FrameBuilder"/> without capturing a <c>ref</c> field.</summary>
    /// <param name="literalLength">Estimated literal character count.</param>
    /// <param name="formattedCount">Number of interpolated holes.</param>
    /// <param name="builder">Active stack-allocated frame builder.</param>
    /// <param name="shouldAppend">Outputs <c>true</c> when formatting should proceed.</param>
    public ArenaInterpolatedStringHandler(
        int literalLength,
        int formattedCount,
        scoped in FrameBuilder builder,
        out bool shouldAppend)
        : this(literalLength, formattedCount, in builder._state, out shouldAppend)
    {
    }

    /// <summary>Initializes the handler from a <see cref="FluentFrameBuilder"/> without capturing a <c>ref</c> field.</summary>
    /// <param name="literalLength">Estimated literal character count.</param>
    /// <param name="formattedCount">Number of interpolated holes.</param>
    /// <param name="builder">Active fluent frame builder wrapper.</param>
    /// <param name="shouldAppend">Outputs <c>true</c> when formatting should proceed.</param>
    public ArenaInterpolatedStringHandler(
        int literalLength,
        int formattedCount,
        scoped in FluentFrameBuilder builder,
        out bool shouldAppend)
    {
        _ = literalLength;
        _ = formattedCount;
        if (builder.IsNull)
        {
            _arena = null;
            _generation = 0;
            _utf8Base = null;
            _capacity = FrameArena.Utf8CapacityBytes;
            _startOffset = 0;
            _writeOffset = 0;
            _overflowed = true;
            shouldAppend = false;
            return;
        }

        ref FrameBuilderState state = ref builder.State;
        state.EnsureNotInCanvasScope();
        _arena = state.Arena;
        _generation = state.Generation;
        _utf8Base = state.Utf8BasePointer;
        _capacity = FrameArena.Utf8CapacityBytes;
        _startOffset = state.Utf8ByteCount;
        _writeOffset = _startOffset;
        _overflowed = !state.CanAcceptText || _utf8Base == null || _startOffset > _capacity;
        shouldAppend = !_overflowed;
    }

    private ArenaInterpolatedStringHandler(
        int literalLength,
        int formattedCount,
        scoped in FrameBuilderState state,
        out bool shouldAppend)
    {
        _ = literalLength;
        _ = formattedCount;
        state.EnsureNotInCanvasScope();
        _arena = state.Arena;
        _generation = state.Generation;
        _utf8Base = state.Utf8BasePointer;
        _capacity = FrameArena.Utf8CapacityBytes;
        _startOffset = state.Utf8ByteCount;
        _writeOffset = _startOffset;
        _overflowed = !state.CanAcceptText || _utf8Base == null || _startOffset > _capacity;
        shouldAppend = !_overflowed;
    }

    /// <summary>Start byte offset within the UTF-8 slab.</summary>
    public readonly uint StartOffset => _startOffset;

    /// <summary>End byte offset within the UTF-8 slab (equals <see cref="StartOffset"/> on overflow).</summary>
    public readonly uint EndOffset => _overflowed ? _startOffset : _writeOffset;

    /// <summary>Committed UTF-8 byte length (<c>0</c> if overflowed).</summary>
    public readonly uint Length => _overflowed ? 0u : (_writeOffset - _startOffset);

    /// <summary>Returns <c>true</c> if any append exceeded the <see cref="FrameArena.Utf8CapacityBytes"/> slab or was invalidated and rolled back.</summary>
    public readonly bool Overflowed => _overflowed;

    /// <summary>Raw UTF-8 slab pointer captured from <see cref="FrameBuilder"/>.</summary>
    internal readonly byte* Utf8BasePointer => _utf8Base;

    /// <summary>
    /// Returns <c>true</c> when this handler was constructed for the exact active
    /// <see cref="FrameArena"/>, generation, UTF-8 slab pointer, and current write cursor of <paramref name="state"/>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal readonly bool MatchesCursor(scoped in FrameBuilderState state) =>
        ReferenceEquals(_arena, state.Arena) &&
        _generation == state.Generation &&
        _utf8Base == state.Utf8BasePointer &&
        _startOffset == state.Utf8ByteCount;

    private readonly bool IsTargetValid =>
        !_overflowed &&
        _arena is not null &&
        _arena.IsBuilderActive(_generation) &&
        _arena.ActiveCanvasScopeSeq == 0u &&
        _arena.Utf8ByteCount == _startOffset;

    /// <summary>Appends a UTF-16 string literal encoded as UTF-8 into the arena slab.</summary>
    public bool AppendLiteral(string value) => AppendUtf16Span(value.AsSpan());

    /// <summary>Appends a nullable UTF-16 string encoded as UTF-8 into the arena slab.</summary>
    public bool AppendFormatted(string? value) => AppendUtf16Span(value.AsSpan());

    /// <summary>Appends a UTF-16 character span encoded as UTF-8 into the arena slab.</summary>
    public bool AppendFormatted(ReadOnlySpan<char> value) => AppendUtf16Span(value);

    /// <summary>Appends a boolean value directly as UTF-8 (<c>"True"</c> or <c>"False"</c>) with zero heap allocations.</summary>
    public bool AppendFormatted(bool value) => AppendFormatted(value ? "True"u8 : "False"u8);

    /// <summary>Appends a nullable boolean value directly as UTF-8 (writing nothing when <c>null</c>) with zero heap allocations.</summary>
    public bool AppendFormatted(bool? value)
    {
        if (!value.HasValue)
        {
            if (!IsTargetValid)
            {
                Rollback();
                return false;
            }

            return true;
        }

        return AppendFormatted(value.Value);
    }

    /// <summary>Appends pre-encoded UTF-8 bytes directly into the arena slab.</summary>
    public bool AppendFormatted(ReadOnlySpan<byte> value)
    {
        if (!IsTargetValid)
        {
            Rollback();
            return false;
        }

        if (value.IsEmpty)
        {
            return true;
        }

        uint remaining = _capacity - _writeOffset;
        if ((uint)value.Length > remaining)
        {
            Rollback();
            return false;
        }

        value.CopyTo(new Span<byte>(_utf8Base + _writeOffset, value.Length));
        _writeOffset += (uint)value.Length;
        return true;
    }

    /// <summary>Formats an <see cref="int"/> directly to UTF-8 without generic interface boxing on Mono WASM.</summary>
    public bool AppendFormatted(int value, ReadOnlySpan<char> format = default)
    {
        if (!IsTargetValid)
        {
            Rollback();
            return false;
        }

        int remaining = (int)(_capacity - _writeOffset);
        Span<byte> destination = new(_utf8Base + _writeOffset, remaining);
        int bytesWritten;
        if (format.IsEmpty)
        {
            if (!TryFormatInt64Ascii(value, destination, out bytesWritten))
            {
                Rollback();
                return false;
            }
        }
        else if (!value.TryFormat(destination, out bytesWritten, format, CultureInfo.InvariantCulture))
        {
            Rollback();
            return false;
        }

        _writeOffset += (uint)bytesWritten;
        return true;
    }

    /// <summary>Formats a <see cref="uint"/> directly to UTF-8 without generic interface boxing on Mono WASM.</summary>
    public bool AppendFormatted(uint value, ReadOnlySpan<char> format = default)
    {
        if (!IsTargetValid)
        {
            Rollback();
            return false;
        }

        int remaining = (int)(_capacity - _writeOffset);
        Span<byte> destination = new(_utf8Base + _writeOffset, remaining);
        int bytesWritten;
        if (format.IsEmpty)
        {
            if (!TryFormatUInt64Ascii(value, destination, out bytesWritten))
            {
                Rollback();
                return false;
            }
        }
        else if (!value.TryFormat(destination, out bytesWritten, format, CultureInfo.InvariantCulture))
        {
            Rollback();
            return false;
        }

        _writeOffset += (uint)bytesWritten;
        return true;
    }

    /// <summary>Formats a <see cref="long"/> directly to UTF-8 without generic interface boxing on Mono WASM.</summary>
    public bool AppendFormatted(long value, ReadOnlySpan<char> format = default)
    {
        if (!IsTargetValid)
        {
            Rollback();
            return false;
        }

        int remaining = (int)(_capacity - _writeOffset);
        Span<byte> destination = new(_utf8Base + _writeOffset, remaining);
        int bytesWritten;
        if (format.IsEmpty)
        {
            if (!TryFormatInt64Ascii(value, destination, out bytesWritten))
            {
                Rollback();
                return false;
            }
        }
        else if (!value.TryFormat(destination, out bytesWritten, format, CultureInfo.InvariantCulture))
        {
            Rollback();
            return false;
        }

        _writeOffset += (uint)bytesWritten;
        return true;
    }

    /// <summary>Formats a <see cref="ulong"/> directly to UTF-8 without generic interface boxing on Mono WASM.</summary>
    public bool AppendFormatted(ulong value, ReadOnlySpan<char> format = default)
    {
        if (!IsTargetValid)
        {
            Rollback();
            return false;
        }

        int remaining = (int)(_capacity - _writeOffset);
        Span<byte> destination = new(_utf8Base + _writeOffset, remaining);
        int bytesWritten;
        if (format.IsEmpty)
        {
            if (!TryFormatUInt64Ascii(value, destination, out bytesWritten))
            {
                Rollback();
                return false;
            }
        }
        else if (!value.TryFormat(destination, out bytesWritten, format, CultureInfo.InvariantCulture))
        {
            Rollback();
            return false;
        }

        _writeOffset += (uint)bytesWritten;
        return true;
    }

    /// <summary>Formats a <see cref="float"/> directly to UTF-8 without generic interface boxing on Mono WASM.</summary>
    public bool AppendFormatted(float value, ReadOnlySpan<char> format = default)
    {
        if (!IsTargetValid)
        {
            Rollback();
            return false;
        }

        int remaining = (int)(_capacity - _writeOffset);
        Span<byte> destination = new(_utf8Base + _writeOffset, remaining);
        int bytesWritten;
        if (TryParseFixedFormatDecimals(format, out int fixedDecimals) &&
            TryFormatFixedDoubleAscii(value, fixedDecimals, destination, out bytesWritten))
        {
            _writeOffset += (uint)bytesWritten;
            return true;
        }

        if (!value.TryFormat(destination, out bytesWritten, format, CultureInfo.InvariantCulture))
        {
            Rollback();
            return false;
        }

        _writeOffset += (uint)bytesWritten;
        return true;
    }

    /// <summary>Formats a <see cref="double"/> directly to UTF-8 without generic interface boxing on Mono WASM.</summary>
    public bool AppendFormatted(double value, ReadOnlySpan<char> format = default)
    {
        if (!IsTargetValid)
        {
            Rollback();
            return false;
        }

        int remaining = (int)(_capacity - _writeOffset);
        Span<byte> destination = new(_utf8Base + _writeOffset, remaining);
        int bytesWritten;
        if (TryParseFixedFormatDecimals(format, out int fixedDecimals) &&
            TryFormatFixedDoubleAscii(value, fixedDecimals, destination, out bytesWritten))
        {
            _writeOffset += (uint)bytesWritten;
            return true;
        }

        if (!value.TryFormat(destination, out bytesWritten, format, CultureInfo.InvariantCulture))
        {
            Rollback();
            return false;
        }

        _writeOffset += (uint)bytesWritten;
        return true;
    }

    private static bool TryParseFixedFormatDecimals(ReadOnlySpan<char> format, out int decimals)
    {
        if (format.Length == 2 && (format[0] == 'F' || format[0] == 'f'))
        {
            char d = format[1];
            if (d >= '0' && d <= '4')
            {
                decimals = d - '0';
                return true;
            }
        }

        decimals = 0;
        return false;
    }

    private static bool TryFormatFixedDoubleAscii(double value, int decimals, Span<byte> destination, out int bytesWritten)
    {
        bytesWritten = 0;
        if (!double.IsFinite(value))
        {
            return false;
        }

        double scale = decimals switch
        {
            0 => 1.0,
            1 => 10.0,
            2 => 100.0,
            3 => 1000.0,
            _ => 10000.0,
        };
        double scaledDouble = Math.Round(value * scale, MidpointRounding.AwayFromZero);
        if (Math.Abs(scaledDouble) >= 9e15)
        {
            return false;
        }

        long scaled = (long)scaledDouble;
        int pos = 0;
        if (scaled < 0)
        {
            if (destination.IsEmpty)
            {
                return false;
            }

            destination[pos++] = (byte)'-';
            scaled = -scaled;
        }

        ulong mag = (ulong)scaled;
        ulong divisor = (ulong)scale;
        ulong intPart = mag / divisor;
        ulong fracPart = mag % divisor;

        if (!TryFormatUInt64Ascii(intPart, destination.Slice(pos), out int intLen))
        {
            return false;
        }

        pos += intLen;
        if (decimals > 0)
        {
            if (pos + 1 + decimals > destination.Length)
            {
                return false;
            }

            destination[pos++] = (byte)'.';
            for (int i = decimals - 1; i >= 0; i--)
            {
                ulong q = fracPart / 10UL;
                destination[pos + i] = (byte)('0' + (int)(fracPart - (q * 10UL)));
                fracPart = q;
            }

            pos += decimals;
        }

        bytesWritten = pos;
        return true;
    }

    internal static bool TryFormatInt64Ascii(long value, Span<byte> destination, out int bytesWritten)
    {
        if (value < 0)
        {
            if (destination.IsEmpty)
            {
                bytesWritten = 0;
                return false;
            }

            destination[0] = (byte)'-';
            ulong mag = unchecked((ulong)(-(value + 1)) + 1UL);
            if (!TryFormatUInt64Ascii(mag, destination.Slice(1), out int magLen))
            {
                bytesWritten = 0;
                return false;
            }

            bytesWritten = magLen + 1;
            return true;
        }

        return TryFormatUInt64Ascii((ulong)value, destination, out bytesWritten);
    }

    internal static bool TryFormatUInt64Ascii(ulong value, Span<byte> destination, out int bytesWritten)
    {
        Span<byte> tmp = stackalloc byte[20];
        int pos = tmp.Length;
        do
        {
            ulong q = value / 10UL;
            tmp[--pos] = (byte)('0' + (int)(value - (q * 10UL)));
            value = q;
        }
        while (value != 0UL);

        int len = tmp.Length - pos;
        if (len > destination.Length)
        {
            bytesWritten = 0;
            return false;
        }

        tmp.Slice(pos, len).CopyTo(destination);
        bytesWritten = len;
        return true;
    }

    /// <summary>
    /// Formats a value implementing <see cref="IUtf8SpanFormattable"/> directly to UTF-8 using
    /// <see cref="CultureInfo.InvariantCulture"/> with zero boxing and zero managed heap allocations.
    /// </summary>
    public bool AppendFormatted<T>(T value, ReadOnlySpan<char> format = default)
        where T : IUtf8SpanFormattable
    {
        if (!IsTargetValid)
        {
            Rollback();
            return false;
        }

        int remaining = (int)(_capacity - _writeOffset);
        Span<byte> destination = new(_utf8Base + _writeOffset, remaining);

        if (!value.TryFormat(destination, out int bytesWritten, format, CultureInfo.InvariantCulture))
        {
            Rollback();
            return false;
        }

        _writeOffset += (uint)bytesWritten;
        return true;
    }

    /// <summary>
    /// Formats a nullable value implementing <see cref="IUtf8SpanFormattable"/> directly to UTF-8
    /// (writing nothing when <c>null</c>) with zero boxing and zero managed heap allocations.
    /// </summary>
    public bool AppendFormatted<T>(T? value, ReadOnlySpan<char> format = default)
        where T : struct, IUtf8SpanFormattable
    {
        if (!value.HasValue)
        {
            if (!IsTargetValid)
            {
                Rollback();
                return false;
            }

            return true;
        }

        return AppendFormatted(value.Value, format);
    }

    private bool AppendUtf16Span(ReadOnlySpan<char> source)
    {
        if (!IsTargetValid)
        {
            Rollback();
            return false;
        }

        if (source.IsEmpty)
        {
            return true;
        }

        int remaining = (int)(_capacity - _writeOffset);
        Span<byte> destination = new(_utf8Base + _writeOffset, remaining);

        System.Buffers.OperationStatus status = Utf8.FromUtf16(
            source,
            destination,
            out _,
            out int bytesWritten,
            replaceInvalidSequences: true,
            isFinalBlock: true);

        if (status != System.Buffers.OperationStatus.Done)
        {
            Rollback();
            return false;
        }

        _writeOffset += (uint)bytesWritten;
        return true;
    }

    private void Rollback()
    {
        _overflowed = true;
        _writeOffset = _startOffset;
    }
}
