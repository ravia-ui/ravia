using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Unicode;

namespace Ravia;

/// <summary>
/// Zero-GC interpolated string handler writing UTF-8 text directly into the active <see cref="FrameArena"/>
/// slab for <see cref="CanvasDrawContext.DrawText(float, float, float, float, ColorToken, CanvasUtf8InterpolatedStringHandler, ushort, ushort, bool, TextAlign, bool, float, float, float, bool, CanvasBlendMode)"/>
/// and <see cref="CanvasScope.DrawText(float, float, float, float, ColorToken, CanvasUtf8InterpolatedStringHandler, ushort, ushort, bool, TextAlign, bool, float, float, float, bool, CanvasBlendMode)"/>.
/// </summary>
[InterpolatedStringHandler]
public unsafe ref struct CanvasUtf8InterpolatedStringHandler
{
    private readonly FrameArena? _arena;
    private readonly byte* _utf8Base;
    private readonly uint _generation;
    private readonly uint _capacity;
    private readonly uint _startOffset;
    private readonly uint _expectedScopeSeq;
    private readonly uint _expectedScopeRevision;
    private uint _expectedHandlerSeq;
    private uint _writeOffset;
    private bool _overflowed;

    /// <summary>Initializes the handler from a <see cref="CanvasDrawContext"/> without capturing a <c>ref</c> field.</summary>
    public CanvasUtf8InterpolatedStringHandler(
        int literalLength,
        int formattedCount,
        scoped in CanvasDrawContext ctx,
        out bool shouldAppend)
    {
        _ = literalLength;
        _ = formattedCount;
        _arena = ctx.Arena;
        _generation = ctx.Generation;
        _utf8Base = ctx.Utf8BasePointer;
        _capacity = FrameArena.Utf8CapacityBytes;
        _startOffset = ctx.CurrentUtf8ByteCount;
        _expectedScopeSeq = 0u;
        _expectedScopeRevision = 0u;
        _expectedHandlerSeq = 0u;
        _writeOffset = _startOffset;
        _overflowed = !ctx.CanAcceptText || _startOffset > _capacity;
        shouldAppend = !_overflowed;
    }

    /// <summary>
    /// Initializes the handler from an exclusively guarded <see cref="CanvasScope"/> without
    /// capturing a <c>ref</c> field, validating the scope's generation, sequence, and revision token
    /// before writing any UTF-8 byte.
    /// </summary>
    public CanvasUtf8InterpolatedStringHandler(
        int literalLength,
        int formattedCount,
        scoped in CanvasScope scope,
        out bool shouldAppend)
    {
        _ = literalLength;
        _ = formattedCount;
        scope.ValidateActiveForInterpolatedText(
            out _arena,
            out _utf8Base,
            out _generation,
            out _startOffset,
            out _expectedScopeSeq,
            out _expectedScopeRevision,
            out _expectedHandlerSeq,
            out bool canAcceptText);
        _capacity = FrameArena.Utf8CapacityBytes;
        _writeOffset = _startOffset;
        _overflowed = !canAcceptText || _startOffset > _capacity;
        shouldAppend = !_overflowed;
    }

    /// <summary>Start byte offset within the UTF-8 slab.</summary>
    public readonly uint StartOffset => _startOffset;

    /// <summary>End byte offset within the UTF-8 slab (equals <see cref="StartOffset"/> on overflow).</summary>
    public readonly uint EndOffset => _overflowed ? _startOffset : _writeOffset;

    /// <summary>Committed UTF-8 byte length (<c>0</c> if overflowed).</summary>
    public readonly uint Length => _overflowed ? 0u : (_writeOffset - _startOffset);

    /// <summary>Returns <c>true</c> when any append exceeded the UTF-8 slab capacity and was rolled back.</summary>
    public readonly bool Overflowed => _overflowed;

    internal readonly byte* Utf8BasePointer => _utf8Base;
    internal readonly FrameArena? Arena => _arena;
    internal readonly uint Generation => _generation;
    internal readonly uint ExpectedScopeSeq => _expectedScopeSeq;
    internal readonly uint ExpectedScopeRevision => _expectedScopeRevision;
    internal readonly uint ExpectedHandlerSeq => _expectedHandlerSeq;

    private readonly bool IsTargetValid =>
        !_overflowed &&
        _utf8Base != null &&
        (_arena is null || _arena.IsBuilderActive(_generation)) &&
        (_expectedScopeSeq == 0u
            ? (_arena is null || _arena.ActiveCanvasScopeSeq == 0u)
            : (_arena is not null &&
               _arena.IsCanvasScopeCurrent(_generation, _expectedScopeSeq, _expectedScopeRevision) &&
               _arena.ActiveCanvasTextHandlerSeq == _expectedHandlerSeq));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryBeginWrite()
    {
        if (!IsTargetValid)
        {
            Rollback();
            return false;
        }

        if (_expectedScopeSeq != 0u)
        {
            _expectedHandlerSeq = _arena!.AcquireCanvasTextHandlerSeq();
        }

        return true;
    }

    /// <summary>Appends a UTF-16 string literal encoded as UTF-8 into the arena slab.</summary>
    public bool AppendLiteral(string value) => AppendUtf16Span(value.AsSpan());

    /// <summary>Appends a nullable UTF-16 string encoded as UTF-8 into the arena slab.</summary>
    public bool AppendFormatted(string? value) => AppendUtf16Span(value.AsSpan());

    /// <summary>Appends a UTF-16 character span encoded as UTF-8 into the arena slab.</summary>
    public bool AppendFormatted(ReadOnlySpan<char> value) => AppendUtf16Span(value);

    /// <summary>Appends a boolean value directly as UTF-8 (<c>"True"</c> or <c>"False"</c>) with zero heap allocations.</summary>
    public bool AppendFormatted(bool value) => AppendFormatted(value ? "True"u8 : "False"u8);

    /// <summary>Appends a nullable boolean value directly as UTF-8 (writing nothing when <c>null</c>).</summary>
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
        if (!TryBeginWrite())
        {
            return false;
        }

        if (value.IsEmpty)
        {
            return true;
        }

        if (!Utf8.IsValid(value))
        {
            Rollback();
            return false;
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
        if (!TryBeginWrite())
        {
            return false;
        }

        int remaining = (int)(_capacity - _writeOffset);
        Span<byte> destination = new(_utf8Base + _writeOffset, remaining);
        int bytesWritten;
        if (format.IsEmpty)
        {
            if (!ArenaInterpolatedStringHandler.TryFormatInt64Ascii(value, destination, out bytesWritten))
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
        if (!TryBeginWrite())
        {
            return false;
        }

        int remaining = (int)(_capacity - _writeOffset);
        Span<byte> destination = new(_utf8Base + _writeOffset, remaining);
        int bytesWritten;
        if (format.IsEmpty)
        {
            if (!ArenaInterpolatedStringHandler.TryFormatUInt64Ascii(value, destination, out bytesWritten))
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
        if (!TryBeginWrite())
        {
            return false;
        }

        int remaining = (int)(_capacity - _writeOffset);
        Span<byte> destination = new(_utf8Base + _writeOffset, remaining);
        int bytesWritten;
        if (format.IsEmpty)
        {
            if (!ArenaInterpolatedStringHandler.TryFormatInt64Ascii(value, destination, out bytesWritten))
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
        if (!TryBeginWrite())
        {
            return false;
        }

        int remaining = (int)(_capacity - _writeOffset);
        Span<byte> destination = new(_utf8Base + _writeOffset, remaining);
        int bytesWritten;
        if (format.IsEmpty)
        {
            if (!ArenaInterpolatedStringHandler.TryFormatUInt64Ascii(value, destination, out bytesWritten))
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
        if (!TryBeginWrite())
        {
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

    /// <summary>Formats a <see cref="double"/> directly to UTF-8 without generic interface boxing on Mono WASM.</summary>
    public bool AppendFormatted(double value, ReadOnlySpan<char> format = default)
    {
        if (!TryBeginWrite())
        {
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

    /// <summary>Formats an <see cref="IUtf8SpanFormattable"/> value directly to UTF-8 with 0 B GC.</summary>
    public bool AppendFormatted<T>(T value, ReadOnlySpan<char> format = default)
        where T : IUtf8SpanFormattable
    {
        if (!TryBeginWrite())
        {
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

    /// <summary>Formats a nullable <see cref="IUtf8SpanFormattable"/> value directly to UTF-8 with 0 B GC.</summary>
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
        if (!TryBeginWrite())
        {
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
