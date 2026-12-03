namespace Ravia;

public sealed partial class TextInputBuffer
{
    /// <summary>True when this buffer backs a multi-line <c>&lt;TextArea&gt;</c> preserving <c>'\n'</c> line breaks.</summary>
    public bool IsMultiline { get; set; }

    /// <summary>Current vertical scroll offset (in logical points) for multi-line <c>&lt;TextArea&gt;</c> editing.</summary>
    public float VerticalScrollY { get; set; }

    /// <summary>Sticky preferred logical X coordinate preserved across consecutive <c>Up</c>/<c>Down</c> key moves (<c>-1</c> when unset).</summary>
    public float PreferredCaretX { get; set; } = -1f;

    /// <summary>Clears the sticky vertical navigation X column.</summary>
    public void ResetPreferredCaretX() => PreferredCaretX = -1f;

    /// <summary>Moves the caret to the start of the current logical line (right after the previous <c>'\n'</c>, or <c>0</c>).</summary>
    public bool MoveLineStart(bool extendSelection)
    {
        int lineStart = _caret;
        while (lineStart > 0 && _bytes[lineStart - 1] != (byte)'\n')
        {
            lineStart--;
        }

        return SetCaret(lineStart, extendSelection);
    }

    /// <summary>Moves the caret to the end of the current logical line (right before the next <c>'\n'</c>, or <see cref="LengthBytes"/>).</summary>
    public bool MoveLineEnd(bool extendSelection)
    {
        int lineEnd = _caret;
        while (lineEnd < _length && _bytes[lineEnd] != (byte)'\n')
        {
            lineEnd++;
        }

        return SetCaret(lineEnd, extendSelection);
    }

    private int SanitizeForLineModeInPlace(Span<byte> data)
    {
        if (!IsMultiline)
        {
            return SanitizeSingleLineInPlace(data);
        }

        int write = 0;
        for (int read = 0; read < data.Length; read++)
        {
            byte b = data[read];
            if (b == (byte)'\r')
            {
                if (read + 1 < data.Length && data[read + 1] == (byte)'\n')
                {
                    continue;
                }

                data[write++] = (byte)'\n';
            }
            else
            {
                data[write++] = b;
            }
        }

        return write;
    }

    private int CountNormalizedUtf8Length(ReadOnlySpan<byte> utf8)
    {
        if (!IsMultiline)
        {
            return CountSingleLineUtf8Length(utf8);
        }

        int len = 0;
        for (int i = 0; i < utf8.Length; i++)
        {
            byte b = utf8[i];
            if (b == (byte)'\r' && i + 1 < utf8.Length && utf8[i + 1] == (byte)'\n')
            {
                continue;
            }

            len++;
        }

        return len;
    }

    private int CopyNormalizedUtf8(ReadOnlySpan<byte> utf8, Span<byte> destination)
    {
        int dst = 0;
        if (!IsMultiline)
        {
            for (int i = 0; i < utf8.Length; i++)
            {
                byte b = utf8[i];
                if (b != (byte)'\r' && b != (byte)'\n')
                {
                    destination[dst++] = b;
                }
            }

            return dst;
        }

        for (int i = 0; i < utf8.Length; i++)
        {
            byte b = utf8[i];
            if (b == (byte)'\r')
            {
                if (i + 1 < utf8.Length && utf8[i + 1] == (byte)'\n')
                {
                    continue;
                }

                destination[dst++] = (byte)'\n';
            }
            else
            {
                destination[dst++] = b;
            }
        }

        return dst;
    }

    private bool NormalizedUtf8EqualsCurrent(ReadOnlySpan<byte> utf8)
    {
        if (!IsMultiline)
        {
            return SanitizedUtf8EqualsCurrent(utf8);
        }

        int idx = 0;
        for (int i = 0; i < utf8.Length; i++)
        {
            byte b = utf8[i];
            if (b == (byte)'\r')
            {
                if (i + 1 < utf8.Length && utf8[i + 1] == (byte)'\n')
                {
                    continue;
                }

                b = (byte)'\n';
            }

            if (idx >= _length || _bytes[idx] != b)
            {
                return false;
            }

            idx++;
        }

        return idx == _length;
    }
}
