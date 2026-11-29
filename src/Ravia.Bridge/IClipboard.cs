using System.Buffers;
using System.Text;

namespace Ravia.Bridge;

/// <summary>
/// NativeAOT-safe platform clipboard abstraction supporting zero-GC UTF-8 span operations
/// for hot input loops (<c>&lt;TextInput&gt;</c>) alongside full-length string convenience methods.
/// </summary>
public interface IClipboard
{
    /// <summary>
    /// Copies the current UTF-8 text from the clipboard into <paramref name="destination"/>
    /// with zero managed GC allocation.
    /// Returns <c>true</c> if text was available and copied (truncated cleanly to a valid UTF-8 scalar boundary if needed).
    /// </summary>
    /// <param name="destination">Caller-provided UTF-8 destination buffer.</param>
    /// <param name="bytesWritten">Number of valid UTF-8 bytes written into <paramref name="destination"/>.</param>
    bool TryReadUtf8(Span<byte> destination, out int bytesWritten);

    /// <summary>
    /// Replaces the clipboard text content with <paramref name="utf8"/> with zero managed GC allocation.
    /// </summary>
    /// <param name="utf8">UTF-8 encoded text payload.</param>
    void WriteUtf8(ReadOnlySpan<byte> utf8);

    /// <summary>
    /// Reads the full clipboard text as a managed <see cref="string"/>, or <c>null</c> when empty or unavailable.
    /// </summary>
    string? GetText()
    {
        byte[] rented = ArrayPool<byte>.Shared.Rent(4096);
        try
        {
            return TryReadUtf8(rented, out int written) && written > 0
                ? Encoding.UTF8.GetString(rented, 0, written)
                : null;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    /// <summary>
    /// Replaces the clipboard text content with <paramref name="text"/>.
    /// </summary>
    /// <param name="text">Text to place on the clipboard.</param>
    void SetText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length == 0)
        {
            WriteUtf8(ReadOnlySpan<byte>.Empty);
            return;
        }

        int maxBytes = Encoding.UTF8.GetByteCount(text);
        byte[] rented = ArrayPool<byte>.Shared.Rent(maxBytes);
        try
        {
            int written = Encoding.UTF8.GetBytes(text, rented);
            WriteUtf8(rented.AsSpan(0, written));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    /// <summary>Clears the clipboard content.</summary>
    /// <returns><c>true</c> when the clipboard was cleared; otherwise <c>false</c>.</returns>
    bool Clear()
    {
        WriteUtf8(ReadOnlySpan<byte>.Empty);
        return true;
    }
}

/// <summary>
/// Zero-dependency in-memory <see cref="IClipboard"/> implementation for headless hosts and unit tests.
/// </summary>
public sealed class InMemoryClipboard : IClipboard
{
    private byte[] _buffer = new byte[256];
    private int _length;

    /// <summary>Gets the current clipboard content decoded as a <see cref="string"/> (empty string when cleared).</summary>
    public string Text => _length == 0 ? string.Empty : Encoding.UTF8.GetString(_buffer, 0, _length);

    /// <inheritdoc />
    public bool TryReadUtf8(Span<byte> destination, out int bytesWritten)
    {
        if (_length == 0 || destination.IsEmpty)
        {
            bytesWritten = 0;
            return false;
        }

        int copyLen = Math.Min(_length, destination.Length);
        // Clamp to a valid UTF-8 scalar boundary if truncated.
        while (copyLen > 0 && copyLen < _length && (_buffer[copyLen] & 0xC0) == 0x80)
        {
            copyLen--;
        }

        _buffer.AsSpan(0, copyLen).CopyTo(destination);
        bytesWritten = copyLen;
        return copyLen > 0;
    }

    /// <inheritdoc />
    public void WriteUtf8(ReadOnlySpan<byte> utf8)
    {
        if (utf8.Length > _buffer.Length)
        {
            int nextCap = Math.Max(utf8.Length, _buffer.Length * 2);
            _buffer = new byte[nextCap];
        }

        utf8.CopyTo(_buffer);
        _length = utf8.Length;
    }

    /// <inheritdoc />
    public string? GetText() => _length == 0 ? null : Encoding.UTF8.GetString(_buffer, 0, _length);

    /// <inheritdoc />
    public void SetText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        int maxBytes = Encoding.UTF8.GetByteCount(text);
        if (maxBytes > _buffer.Length)
        {
            _buffer = new byte[Math.Max(maxBytes, _buffer.Length * 2)];
        }

        _length = Encoding.UTF8.GetBytes(text, _buffer);
    }

    /// <inheritdoc />
    public bool Clear()
    {
        _length = 0;
        return true;
    }
}
