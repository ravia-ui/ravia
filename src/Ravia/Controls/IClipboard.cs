using System.Text;

namespace Ravia;

/// <summary>
/// Thin, AOT-safe UTF-8 clipboard abstraction implemented by platform hosts (e.g., macOS
/// <c>NSPasteboard</c>) and <see cref="InMemoryClipboard"/> in tests.
/// </summary>
public interface IClipboard
{
    /// <summary>
    /// Copies the current UTF-8 text from the clipboard into <paramref name="destination"/>.
    /// Returns <c>true</c> if text was available and fit (or was truncated to a valid UTF-8 boundary).
    /// </summary>
    bool TryReadUtf8(Span<byte> destination, out int bytesWritten);

    /// <summary>Replaces the clipboard text content with <paramref name="utf8"/>.</summary>
    void WriteUtf8(ReadOnlySpan<byte> utf8);
}

/// <summary>
/// Zero-dependency in-memory <see cref="IClipboard"/> implementation for headless hosts and unit tests.
/// </summary>
public sealed class InMemoryClipboard : IClipboard
{
    private byte[] _buffer = new byte[256];
    private int _length;

    /// <summary>Gets the current clipboard content decoded as a <see cref="string"/> (for test assertions).</summary>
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

    /// <summary>Sets clipboard text from a managed <see cref="string"/>.</summary>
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
}
