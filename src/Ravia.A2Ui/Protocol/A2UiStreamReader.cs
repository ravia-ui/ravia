namespace Ravia.A2Ui;

/// <summary>
/// Incremental UTF-8 JSONL (NDJSON) stream framer supporting arbitrary mid-UTF-8 / mid-token chunk splits
/// across SSE, WebSocket, A2A, MCP, or local LLM streams while enforcing <see cref="A2UiLimits.MaxMessageBytes"/>.
/// </summary>
public sealed class A2UiStreamReader
{
    private readonly int _maxMessageBytes;
    private byte[] _buffer = new byte[4096];
    private int _length;
    private bool _overflowedLine;

    /// <summary>Creates an <see cref="A2UiStreamReader"/> bounded by <paramref name="limits"/>.</summary>
    public A2UiStreamReader(A2UiLimits? limits = null)
    {
        _maxMessageBytes = (limits ?? A2UiLimits.Default).MaxMessageBytes;
    }

    /// <summary>
    /// Feeds an arbitrary chunk of UTF-8 JSONL bytes, invoking <paramref name="onMessage"/> for every complete
    /// non-empty line and <paramref name="onLimitExceeded"/> if a line exceeds <see cref="A2UiLimits.MaxMessageBytes"/>.
    /// </summary>
    public int FeedChunk(
        ReadOnlySpan<byte> chunk,
        Action<ReadOnlyMemory<byte>> onMessage,
        Action<A2UiProtocolError>? onLimitExceeded = null)
    {
        ArgumentNullException.ThrowIfNull(onMessage);

        int emitted = 0;
        ReadOnlySpan<byte> remaining = chunk;
        while (!remaining.IsEmpty)
        {
            int nl = remaining.IndexOf((byte)'\n');
            if (nl < 0)
            {
                AppendFragment(remaining, onLimitExceeded);
                break;
            }

            ReadOnlySpan<byte> part = remaining.Slice(0, nl);
            AppendFragment(part, onLimitExceeded);
            if (FlushLine(onMessage))
            {
                emitted++;
            }

            remaining = remaining.Slice(nl + 1);
        }

        return emitted;
    }

    /// <summary>Flushes any trailing non-empty line at end-of-stream.</summary>
    public int Complete(Action<ReadOnlyMemory<byte>> onMessage)
    {
        ArgumentNullException.ThrowIfNull(onMessage);
        return FlushLine(onMessage) ? 1 : 0;
    }

    /// <summary>Resets buffered partial-line state.</summary>
    public void Reset()
    {
        _length = 0;
        _overflowedLine = false;
    }

    private void AppendFragment(ReadOnlySpan<byte> fragment, Action<A2UiProtocolError>? onLimitExceeded)
    {
        if (_overflowedLine || fragment.IsEmpty)
        {
            return;
        }

        if (_length + fragment.Length > _maxMessageBytes)
        {
            _overflowedLine = true;
            _length = 0;
            onLimitExceeded?.Invoke(new A2UiProtocolError(
                A2UiErrorCode.ResourceLimitExceeded,
                $"Streamed A2UI JSONL message exceeded MaxMessageBytes ({_maxMessageBytes} B)."));
            return;
        }

        if (_length + fragment.Length > _buffer.Length)
        {
            int nextCap = _buffer.Length;
            while (nextCap < _length + fragment.Length)
            {
                nextCap = Math.Min(_maxMessageBytes, nextCap * 2);
            }

            Array.Resize(ref _buffer, nextCap);
        }

        fragment.CopyTo(_buffer.AsSpan(_length));
        _length += fragment.Length;
    }

    private bool FlushLine(Action<ReadOnlyMemory<byte>> onMessage)
    {
        if (_overflowedLine)
        {
            _overflowedLine = false;
            _length = 0;
            return false;
        }

        int start = 0;
        int end = _length;
        // Strip UTF-8 BOM if present at start of stream.
        if (end >= 3 && _buffer[0] == 0xEF && _buffer[1] == 0xBB && _buffer[2] == 0xBF)
        {
            start = 3;
        }

        while (start < end && IsAsciiWhitespace(_buffer[start]))
        {
            start++;
        }

        while (end > start && IsAsciiWhitespace(_buffer[end - 1]))
        {
            end--;
        }

        // Strip optional Server-Sent Events "data:" prefix so SSE streams work seamlessly.
        if (end - start >= 5 &&
            _buffer[start] == (byte)'d' &&
            _buffer[start + 1] == (byte)'a' &&
            _buffer[start + 2] == (byte)'t' &&
            _buffer[start + 3] == (byte)'a' &&
            _buffer[start + 4] == (byte)':')
        {
            start += 5;
            while (start < end && IsAsciiWhitespace(_buffer[start]))
            {
                start++;
            }
        }

        _length = 0;
        if (end <= start)
        {
            return false;
        }

        byte[] copy = new byte[end - start];
        Buffer.BlockCopy(_buffer, start, copy, 0, copy.Length);
        onMessage(copy);
        return true;
    }

    private static bool IsAsciiWhitespace(byte b) =>
        b is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n';
}
