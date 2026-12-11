using System.Buffers;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Unicode;

namespace Ravia.Localization;

/// <summary>
/// Stack-only zero-GC UTF-8 writer targeting a caller-supplied <see cref="Span{T}"/>
/// (typically the unmanaged <see cref="FrameArena"/> UTF-8 slab via <see cref="ArenaInterpolatedStringHandler"/>).
/// </summary>
public ref struct Utf8FormatWriter
{
    private readonly Span<byte> _destination;
    private int _position;

    /// <summary>Initializes a writer over <paramref name="destination"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Utf8FormatWriter(Span<byte> destination)
    {
        _destination = destination;
        _position = 0;
    }

    /// <summary>Total UTF-8 bytes written so far.</summary>
    public readonly int BytesWritten => _position;

    /// <summary>Appends pre-encoded UTF-8 bytes directly into the destination span with 0 B GC.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryWriteUtf8(ReadOnlySpan<byte> utf8)
    {
        if (utf8.IsEmpty)
        {
            return true;
        }

        if ((uint)utf8.Length > (uint)(_destination.Length - _position))
        {
            return false;
        }

        utf8.CopyTo(_destination[_position..]);
        _position += utf8.Length;
        return true;
    }

    /// <summary>Encodes a nullable UTF-16 <see cref="string"/> directly to UTF-8 with 0 B GC.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryWriteString(string? value) =>
        string.IsNullOrEmpty(value) || TryWriteChars(value.AsSpan());

    /// <summary>Encodes a UTF-16 character span directly to UTF-8 with 0 B GC.</summary>
    public bool TryWriteChars(ReadOnlySpan<char> value)
    {
        if (value.IsEmpty)
        {
            return true;
        }

        OperationStatus status = Utf8.FromUtf16(
            value,
            _destination[_position..],
            out _,
            out int written,
            replaceInvalidSequences: true,
            isFinalBlock: true);

        if (status != OperationStatus.Done)
        {
            return false;
        }

        _position += written;
        return true;
    }

    /// <summary>Formats a boolean value directly as UTF-8 (<c>"True"</c> or <c>"False"</c>) with 0 B GC.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryWriteBool(bool value) => TryWriteUtf8(value ? "True"u8 : "False"u8);

    /// <summary>
    /// Formats a value implementing <see cref="IUtf8SpanFormattable"/> directly into the destination
    /// UTF-8 span using <paramref name="culture"/> with zero boxing and 0 B GC.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryWriteFormatted<T>(T value, ReadOnlySpan<char> format, CultureInfo culture)
        where T : IUtf8SpanFormattable
    {
        if (!value.TryFormat(_destination[_position..], out int written, format, culture))
        {
            return false;
        }

        _position += written;
        return true;
    }
}

/// <summary>Static compile-time contract implemented by generated catalogs for 0-argument localized messages.</summary>
public interface ILocalizedCatalog0
{
    /// <summary>Returns a PE <c>.rodata</c> UTF-8 byte span for (<paramref name="localeIndex"/>, <paramref name="messageId"/>) with 0 B GC.</summary>
    static abstract ReadOnlySpan<byte> GetUtf8(int localeIndex, int messageId);

    /// <summary>Returns an interned C# string literal for (<paramref name="localeIndex"/>, <paramref name="messageId"/>) with 0 B GC.</summary>
    static abstract string GetString(int localeIndex, int messageId);
}

/// <summary>Static compile-time UTF-8 formatter contract for 1-argument localized messages.</summary>
/// <typeparam name="T0">First placeholder argument type.</typeparam>
public interface ILocalizedFormatter1<T0>
{
    /// <summary>Formats the localized message directly into <paramref name="destination"/> with 0 B GC.</summary>
    static abstract bool TryFormatUtf8(int localeIndex, CultureInfo culture, T0 arg0, Span<byte> destination, out int bytesWritten);
}

/// <summary>Static compile-time UTF-8 formatter contract for 2-argument localized messages.</summary>
/// <typeparam name="T0">First placeholder argument type.</typeparam>
/// <typeparam name="T1">Second placeholder argument type.</typeparam>
public interface ILocalizedFormatter2<T0, T1>
{
    /// <summary>Formats the localized message directly into <paramref name="destination"/> with 0 B GC.</summary>
    static abstract bool TryFormatUtf8(int localeIndex, CultureInfo culture, T0 arg0, T1 arg1, Span<byte> destination, out int bytesWritten);
}

/// <summary>Static compile-time UTF-8 formatter contract for 3-argument localized messages.</summary>
/// <typeparam name="T0">First placeholder argument type.</typeparam>
/// <typeparam name="T1">Second placeholder argument type.</typeparam>
/// <typeparam name="T2">Third placeholder argument type.</typeparam>
public interface ILocalizedFormatter3<T0, T1, T2>
{
    /// <summary>Formats the localized message directly into <paramref name="destination"/> with 0 B GC.</summary>
    static abstract bool TryFormatUtf8(int localeIndex, CultureInfo culture, T0 arg0, T1 arg1, T2 arg2, Span<byte> destination, out int bytesWritten);
}

/// <summary>Static compile-time UTF-8 formatter contract for 4-argument localized messages.</summary>
/// <typeparam name="T0">First placeholder argument type.</typeparam>
/// <typeparam name="T1">Second placeholder argument type.</typeparam>
/// <typeparam name="T2">Third placeholder argument type.</typeparam>
/// <typeparam name="T3">Fourth placeholder argument type.</typeparam>
public interface ILocalizedFormatter4<T0, T1, T2, T3>
{
    /// <summary>Formats the localized message directly into <paramref name="destination"/> with 0 B GC.</summary>
    static abstract bool TryFormatUtf8(int localeIndex, CultureInfo culture, T0 arg0, T1 arg1, T2 arg2, T3 arg3, Span<byte> destination, out int bytesWritten);
}

/// <summary>
/// Zero-GC helper routines shared by <see cref="LocalizedText{TFormatter, T0}"/> structs and
/// generated 5+ argument localized message structs for UTF-16, <see cref="IBufferWriter{T}"/>, and <see cref="string"/> materialization.
/// </summary>
public static class LocalizedTextFormatHelper
{
    private const int StackUtf8Capacity = 256;
    private const int MaxPooledUtf8Capacity = 1_048_576;

    /// <summary>
    /// Formats <paramref name="formattable"/> as UTF-8 into a stack or pooled buffer and decodes UTF-16 into <paramref name="destination"/>.
    /// </summary>
    public static bool TryFormatChars<T>(in T formattable, Span<char> destination, out int charsWritten)
        where T : struct, IUtf8SpanFormattable
    {
        Span<byte> stackBuf = stackalloc byte[StackUtf8Capacity];
        if (formattable.TryFormat(stackBuf, out int utf8Written, default, null))
        {
            return TryDecodeUtf16(stackBuf[..utf8Written], destination, out charsWritten);
        }

        int size = StackUtf8Capacity * 2;
        while (size <= MaxPooledUtf8Capacity)
        {
            byte[] rented = ArrayPool<byte>.Shared.Rent(size);
            try
            {
                if (formattable.TryFormat(rented, out utf8Written, default, null))
                {
                    return TryDecodeUtf16(rented.AsSpan(0, utf8Written), destination, out charsWritten);
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(rented);
            }

            size *= 2;
        }

        charsWritten = 0;
        return false;
    }

    /// <summary>
    /// Writes UTF-8 output of <paramref name="formattable"/> directly into <paramref name="writer"/> using bounded doubling (0 B GC when capacity suffices).
    /// </summary>
    public static void WriteUtf8ToBuffer<T>(in T formattable, IBufferWriter<byte> writer)
        where T : struct, IUtf8SpanFormattable
    {
        ArgumentNullException.ThrowIfNull(writer);
        int hint = StackUtf8Capacity;
        while (hint <= MaxPooledUtf8Capacity)
        {
            Span<byte> span = writer.GetSpan(hint);
            if (formattable.TryFormat(span, out int written, default, null))
            {
                writer.Advance(written);
                return;
            }

            int next = Math.Max(hint * 2, span.Length > 0 && span.Length < MaxPooledUtf8Capacity ? span.Length * 2 : hint * 2);
            if (next > MaxPooledUtf8Capacity && hint < MaxPooledUtf8Capacity)
            {
                hint = MaxPooledUtf8Capacity;
            }
            else
            {
                hint = next;
            }
        }

        throw new InvalidOperationException("Localized message exceeded the 1 MiB UTF-8 formatting buffer limit.");
    }

    /// <summary>Materializes <paramref name="formattable"/> as a managed <see cref="string"/> using a stack buffer with pooled fallback.</summary>
    public static string FormatToString<T>(in T formattable)
        where T : struct, IUtf8SpanFormattable
    {
        Span<byte> stackBuf = stackalloc byte[StackUtf8Capacity];
        if (formattable.TryFormat(stackBuf, out int written, default, null))
        {
            return Encoding.UTF8.GetString(stackBuf[..written]);
        }

        int size = StackUtf8Capacity * 2;
        while (size <= MaxPooledUtf8Capacity)
        {
            byte[] rented = ArrayPool<byte>.Shared.Rent(size);
            try
            {
                if (formattable.TryFormat(rented, out written, default, null))
                {
                    return Encoding.UTF8.GetString(rented, 0, written);
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(rented);
            }

            size *= 2;
        }

        throw new InvalidOperationException("Localized message exceeded the 1 MiB UTF-8 formatting buffer limit.");
    }

    private static bool TryDecodeUtf16(ReadOnlySpan<byte> utf8, Span<char> destination, out int charsWritten)
    {
        OperationStatus status = Utf8.ToUtf16(
            utf8,
            destination,
            out _,
            out charsWritten,
            replaceInvalidSequences: true,
            isFinalBlock: true);

        if (status == OperationStatus.Done)
        {
            return true;
        }

        charsWritten = 0;
        return false;
    }
}

/// <summary>
/// 8-byte zero-GC localized message handle for 0-argument catalog entries. Writes directly into
/// <see cref="FrameArena"/> via <see cref="IUtf8SpanFormattable"/> and returns interned string literals
/// with <c>0 B</c> GC on <see cref="ToString()"/>.
/// </summary>
/// <typeparam name="TCatalog">Generated catalog implementing <see cref="ILocalizedCatalog0"/>.</typeparam>
public readonly struct LocalizedText<TCatalog> : IUtf8SpanFormattable, ISpanFormattable
    where TCatalog : ILocalizedCatalog0
{
    private readonly int _localeIndex;
    private readonly int _messageId;

    /// <summary>Creates a 0-argument localized text handle for (<paramref name="localeIndex"/>, <paramref name="messageId"/>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public LocalizedText(int localeIndex, int messageId)
    {
        _localeIndex = localeIndex;
        _messageId = messageId;
    }

    /// <summary>Returns the pre-encoded UTF-8 byte span directly from static <c>.rodata</c> (0 B GC).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ReadOnlySpan<byte> AsUtf8() => TCatalog.GetUtf8(_localeIndex, _messageId);

    /// <summary>Copies the UTF-8 message bytes into <paramref name="destination"/> with 0 B GC.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryFormatUtf8(Span<byte> destination, out int bytesWritten)
    {
        ReadOnlySpan<byte> src = TCatalog.GetUtf8(_localeIndex, _messageId);
        if ((uint)src.Length > (uint)destination.Length)
        {
            bytesWritten = 0;
            return false;
        }

        src.CopyTo(destination);
        bytesWritten = src.Length;
        return true;
    }

    /// <summary>Writes the UTF-8 message bytes directly into <paramref name="writer"/> with 0 B GC.</summary>
    public void WriteTo(IBufferWriter<byte> writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ReadOnlySpan<byte> src = TCatalog.GetUtf8(_localeIndex, _messageId);
        if (src.IsEmpty)
        {
            return;
        }

        Span<byte> dest = writer.GetSpan(src.Length);
        src.CopyTo(dest);
        writer.Advance(src.Length);
    }

    /// <summary>Returns the interned C# string literal for this localized entry with <c>0 B</c> GC.</summary>
    public override string ToString() => TCatalog.GetString(_localeIndex, _messageId);

    /// <inheritdoc />
    public string ToString(string? format, IFormatProvider? formatProvider)
    {
        _ = format;
        _ = formatProvider;
        return TCatalog.GetString(_localeIndex, _messageId);
    }

    /// <inheritdoc />
    public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
    {
        _ = format;
        _ = provider;
        return TryFormatUtf8(utf8Destination, out bytesWritten);
    }

    /// <inheritdoc />
    public bool TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
    {
        _ = format;
        _ = provider;
        ReadOnlySpan<char> src = TCatalog.GetString(_localeIndex, _messageId).AsSpan();
        if ((uint)src.Length > (uint)destination.Length)
        {
            charsWritten = 0;
            return false;
        }

        src.CopyTo(destination);
        charsWritten = src.Length;
        return true;
    }
}

/// <summary>Zero-GC localized message value carrying 1 strongly-typed placeholder argument.</summary>
public readonly struct LocalizedText<TFormatter, T0> : IUtf8SpanFormattable, ISpanFormattable
    where TFormatter : ILocalizedFormatter1<T0>
{
    private readonly int _localeIndex;
    private readonly CultureInfo _culture;
    private readonly T0 _arg0;

    /// <summary>Initializes a 1-argument localized message bound to <paramref name="localeIndex"/> and <paramref name="culture"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public LocalizedText(int localeIndex, CultureInfo culture, T0 arg0)
    {
        _localeIndex = localeIndex;
        _culture = culture;
        _arg0 = arg0;
    }

    /// <summary>Formats directly into <paramref name="destination"/> as UTF-8 with 0 B GC and zero boxing.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryFormatUtf8(Span<byte> destination, out int bytesWritten) =>
        TFormatter.TryFormatUtf8(_localeIndex, _culture, _arg0, destination, out bytesWritten);

    /// <summary>Writes UTF-8 output into <paramref name="writer"/> with bounded doubling.</summary>
    public void WriteTo(IBufferWriter<byte> writer) => LocalizedTextFormatHelper.WriteUtf8ToBuffer(in this, writer);

    /// <inheritdoc />
    public override string ToString() => LocalizedTextFormatHelper.FormatToString(in this);

    /// <inheritdoc />
    public string ToString(string? format, IFormatProvider? formatProvider)
    {
        _ = format;
        _ = formatProvider;
        return ToString();
    }

    /// <inheritdoc />
    public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
    {
        _ = format;
        _ = provider;
        return TryFormatUtf8(utf8Destination, out bytesWritten);
    }

    /// <inheritdoc />
    public bool TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
    {
        _ = format;
        _ = provider;
        return LocalizedTextFormatHelper.TryFormatChars(in this, destination, out charsWritten);
    }
}

/// <summary>Zero-GC localized message value carrying 2 strongly-typed placeholder arguments.</summary>
public readonly struct LocalizedText<TFormatter, T0, T1> : IUtf8SpanFormattable, ISpanFormattable
    where TFormatter : ILocalizedFormatter2<T0, T1>
{
    private readonly int _localeIndex;
    private readonly CultureInfo _culture;
    private readonly T0 _arg0;
    private readonly T1 _arg1;

    /// <summary>Initializes a 2-argument localized message bound to <paramref name="localeIndex"/> and <paramref name="culture"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public LocalizedText(int localeIndex, CultureInfo culture, T0 arg0, T1 arg1)
    {
        _localeIndex = localeIndex;
        _culture = culture;
        _arg0 = arg0;
        _arg1 = arg1;
    }

    /// <summary>Formats directly into <paramref name="destination"/> as UTF-8 with 0 B GC and zero boxing.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryFormatUtf8(Span<byte> destination, out int bytesWritten) =>
        TFormatter.TryFormatUtf8(_localeIndex, _culture, _arg0, _arg1, destination, out bytesWritten);

    /// <summary>Writes UTF-8 output into <paramref name="writer"/> with bounded doubling.</summary>
    public void WriteTo(IBufferWriter<byte> writer) => LocalizedTextFormatHelper.WriteUtf8ToBuffer(in this, writer);

    /// <inheritdoc />
    public override string ToString() => LocalizedTextFormatHelper.FormatToString(in this);

    /// <inheritdoc />
    public string ToString(string? format, IFormatProvider? formatProvider)
    {
        _ = format;
        _ = formatProvider;
        return ToString();
    }

    /// <inheritdoc />
    public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
    {
        _ = format;
        _ = provider;
        return TryFormatUtf8(utf8Destination, out bytesWritten);
    }

    /// <inheritdoc />
    public bool TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
    {
        _ = format;
        _ = provider;
        return LocalizedTextFormatHelper.TryFormatChars(in this, destination, out charsWritten);
    }
}

/// <summary>Zero-GC localized message value carrying 3 strongly-typed placeholder arguments.</summary>
public readonly struct LocalizedText<TFormatter, T0, T1, T2> : IUtf8SpanFormattable, ISpanFormattable
    where TFormatter : ILocalizedFormatter3<T0, T1, T2>
{
    private readonly int _localeIndex;
    private readonly CultureInfo _culture;
    private readonly T0 _arg0;
    private readonly T1 _arg1;
    private readonly T2 _arg2;

    /// <summary>Initializes a 3-argument localized message bound to <paramref name="localeIndex"/> and <paramref name="culture"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public LocalizedText(int localeIndex, CultureInfo culture, T0 arg0, T1 arg1, T2 arg2)
    {
        _localeIndex = localeIndex;
        _culture = culture;
        _arg0 = arg0;
        _arg1 = arg1;
        _arg2 = arg2;
    }

    /// <summary>Formats directly into <paramref name="destination"/> as UTF-8 with 0 B GC and zero boxing.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryFormatUtf8(Span<byte> destination, out int bytesWritten) =>
        TFormatter.TryFormatUtf8(_localeIndex, _culture, _arg0, _arg1, _arg2, destination, out bytesWritten);

    /// <summary>Writes UTF-8 output into <paramref name="writer"/> with bounded doubling.</summary>
    public void WriteTo(IBufferWriter<byte> writer) => LocalizedTextFormatHelper.WriteUtf8ToBuffer(in this, writer);

    /// <inheritdoc />
    public override string ToString() => LocalizedTextFormatHelper.FormatToString(in this);

    /// <inheritdoc />
    public string ToString(string? format, IFormatProvider? formatProvider)
    {
        _ = format;
        _ = formatProvider;
        return ToString();
    }

    /// <inheritdoc />
    public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
    {
        _ = format;
        _ = provider;
        return TryFormatUtf8(utf8Destination, out bytesWritten);
    }

    /// <inheritdoc />
    public bool TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
    {
        _ = format;
        _ = provider;
        return LocalizedTextFormatHelper.TryFormatChars(in this, destination, out charsWritten);
    }
}

/// <summary>Zero-GC localized message value carrying 4 strongly-typed placeholder arguments.</summary>
public readonly struct LocalizedText<TFormatter, T0, T1, T2, T3> : IUtf8SpanFormattable, ISpanFormattable
    where TFormatter : ILocalizedFormatter4<T0, T1, T2, T3>
{
    private readonly int _localeIndex;
    private readonly CultureInfo _culture;
    private readonly T0 _arg0;
    private readonly T1 _arg1;
    private readonly T2 _arg2;
    private readonly T3 _arg3;

    /// <summary>Initializes a 4-argument localized message bound to <paramref name="localeIndex"/> and <paramref name="culture"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public LocalizedText(int localeIndex, CultureInfo culture, T0 arg0, T1 arg1, T2 arg2, T3 arg3)
    {
        _localeIndex = localeIndex;
        _culture = culture;
        _arg0 = arg0;
        _arg1 = arg1;
        _arg2 = arg2;
        _arg3 = arg3;
    }

    /// <summary>Formats directly into <paramref name="destination"/> as UTF-8 with 0 B GC and zero boxing.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryFormatUtf8(Span<byte> destination, out int bytesWritten) =>
        TFormatter.TryFormatUtf8(_localeIndex, _culture, _arg0, _arg1, _arg2, _arg3, destination, out bytesWritten);

    /// <summary>Writes UTF-8 output into <paramref name="writer"/> with bounded doubling.</summary>
    public void WriteTo(IBufferWriter<byte> writer) => LocalizedTextFormatHelper.WriteUtf8ToBuffer(in this, writer);

    /// <inheritdoc />
    public override string ToString() => LocalizedTextFormatHelper.FormatToString(in this);

    /// <inheritdoc />
    public string ToString(string? format, IFormatProvider? formatProvider)
    {
        _ = format;
        _ = formatProvider;
        return ToString();
    }

    /// <inheritdoc />
    public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
    {
        _ = format;
        _ = provider;
        return TryFormatUtf8(utf8Destination, out bytesWritten);
    }

    /// <inheritdoc />
    public bool TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
    {
        _ = format;
        _ = provider;
        return LocalizedTextFormatHelper.TryFormatChars(in this, destination, out charsWritten);
    }
}
