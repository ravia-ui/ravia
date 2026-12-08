using System.Text;

namespace Ravia.RichText;

/// <summary>
/// Single structural block inside a <see cref="RichDocument"/> storing its UTF-8 text in a reusable
/// byte buffer alongside sorted, non-overlapping, coalesced <see cref="RichSpanRun"/> metadata.
/// </summary>
public sealed class RichBlock
{
    private const int InitialByteCapacity = 64;
    private const int InitialRunCapacity = 4;

    private byte[] _utf8;
    private int _lengthBytes;
    private RichSpanRun[] _runs;
    private int _runCount;

    /// <summary>Creates a new empty <see cref="RichBlock"/> of the specified <paramref name="kind"/>.</summary>
    public RichBlock(RichBlockKind kind = RichBlockKind.Paragraph)
    {
        Kind = kind;
        _utf8 = new byte[InitialByteCapacity];
        _runs = new RichSpanRun[InitialRunCapacity];
    }

    /// <summary>Structural block kind (paragraph, heading, list item, or blockquote).</summary>
    public RichBlockKind Kind { get; set; }

    /// <summary>Length of this block's UTF-8 text in bytes.</summary>
    public int LengthBytes => _lengthBytes;

    /// <summary>Number of coalesced formatting runs covering non-empty text (or <c>0</c> when empty).</summary>
    public int RunCount => _runCount;

    /// <summary>Zero-allocation UTF-8 text view for rendering and shaping.</summary>
    public ReadOnlySpan<byte> Utf8Span => _utf8.AsSpan(0, _lengthBytes);

    /// <summary>Zero-allocation view of sorted, non-overlapping <see cref="RichSpanRun"/> entries.</summary>
    public ReadOnlySpan<RichSpanRun> Runs => _runs.AsSpan(0, _runCount);

    /// <summary>Decodes this block's UTF-8 text as a managed <see cref="string"/>.</summary>
    public string GetPlainText() => _lengthBytes == 0 ? string.Empty : Encoding.UTF8.GetString(_utf8, 0, _lengthBytes);

    /// <summary>Clamps <paramref name="byteOffset"/> to a valid UTF-8 scalar boundary inside this block.</summary>
    public int ClampToScalarBoundary(int byteOffset) => ClampToScalarBoundary(Utf8Span, byteOffset);

    /// <summary>Clamps <paramref name="byteOffset"/> to a valid UTF-8 scalar boundary inside <paramref name="utf8"/>.</summary>
    public static int ClampToScalarBoundary(ReadOnlySpan<byte> utf8, int byteOffset)
    {
        int clamped = Math.Clamp(byteOffset, 0, utf8.Length);
        while (clamped > 0 && clamped < utf8.Length && (utf8[clamped] & 0xC0) == 0x80)
        {
            clamped--;
        }

        return clamped;
    }

    /// <summary>Replaces this block's text and runs with plain UTF-8 bytes carrying <paramref name="marks"/>.</summary>
    public void SetPlainUtf8(
        ReadOnlySpan<byte> utf8,
        RichInlineMarks marks = RichInlineMarks.None,
        ColorToken textColor = default,
        string? linkUrl = null)
    {
        EnsureByteCapacity(utf8.Length);
        utf8.CopyTo(_utf8);
        _lengthBytes = utf8.Length;
        _runCount = 0;
        if (_lengthBytes > 0)
        {
            AppendRunRaw(new RichSpanRun(0, _lengthBytes, marks, textColor, linkUrl));
        }
    }

    /// <summary>Appends a UTF-8 text slice with explicit inline formatting, coalescing with the previous run when identical.</summary>
    public void AppendRun(
        ReadOnlySpan<byte> utf8,
        RichInlineMarks marks = RichInlineMarks.None,
        ColorToken textColor = default,
        string? linkUrl = null)
    {
        if (utf8.IsEmpty)
        {
            return;
        }

        int start = _lengthBytes;
        EnsureByteCapacity(start + utf8.Length);
        utf8.CopyTo(_utf8.AsSpan(start));
        _lengthBytes = start + utf8.Length;

        var next = new RichSpanRun(start, utf8.Length, marks, textColor, linkUrl);
        if (_runCount > 0 && _runs[_runCount - 1].HasSameStyleAs(in next) && _runs[_runCount - 1].EndByte == start)
        {
            RichSpanRun prev = _runs[_runCount - 1];
            _runs[_runCount - 1] = prev with { LengthBytes = prev.LengthBytes + next.LengthBytes };
            return;
        }

        AppendRunRaw(next);
    }

    /// <summary>Inserts UTF-8 bytes at <paramref name="byteOffset"/>, inheriting formatting at the insertion boundary when <paramref name="overrideStyle"/> is <c>false</c>.</summary>
    public int InsertUtf8(
        int byteOffset,
        ReadOnlySpan<byte> utf8,
        bool overrideStyle = false,
        RichInlineMarks marks = RichInlineMarks.None,
        ColorToken textColor = default,
        string? linkUrl = null)
    {
        int pos = ClampToScalarBoundary(byteOffset);
        if (utf8.IsEmpty)
        {
            return pos;
        }

        RichSpanRun insertStyle;
        if (overrideStyle)
        {
            insertStyle = new RichSpanRun(pos, utf8.Length, marks, textColor, linkUrl);
        }
        else
        {
            insertStyle = GetStyleAt(pos) with { StartByte = pos, LengthBytes = utf8.Length };
        }

        int oldLen = _lengthBytes;
        int newLen = oldLen + utf8.Length;
        EnsureByteCapacity(newLen);
        if (pos < oldLen)
        {
            _utf8.AsSpan(pos, oldLen - pos).CopyTo(_utf8.AsSpan(pos + utf8.Length));
        }

        utf8.CopyTo(_utf8.AsSpan(pos));
        _lengthBytes = newLen;

        if (_runCount == 0)
        {
            AppendRunRaw(insertStyle);
            return pos + utf8.Length;
        }

        var updated = new List<RichSpanRun>(_runCount + 2);
        bool inserted = false;
        for (int i = 0; i < _runCount; i++)
        {
            RichSpanRun run = _runs[i];
            if (run.EndByte < pos)
            {
                updated.Add(run);
            }
            else if (run.StartByte >= pos)
            {
                if (!inserted)
                {
                    updated.Add(insertStyle);
                    inserted = true;
                }

                updated.Add(run with { StartByte = run.StartByte + utf8.Length });
            }
            else
            {
                // pos falls strictly inside or at run.EndByte
                int leftLen = pos - run.StartByte;
                int rightLen = run.EndByte - pos;
                if (leftLen > 0)
                {
                    updated.Add(run with { LengthBytes = leftLen });
                }

                if (!inserted)
                {
                    updated.Add(insertStyle);
                    inserted = true;
                }

                if (rightLen > 0)
                {
                    updated.Add(run with { StartByte = pos + utf8.Length, LengthBytes = rightLen });
                }
            }
        }

        if (!inserted)
        {
            updated.Add(insertStyle);
        }

        SetCoalescedRuns(updated);
        return pos + utf8.Length;
    }

    /// <summary>Deletes the UTF-8 byte range <c>[startByte, endByte)</c> and updates formatting runs.</summary>
    public int DeleteRange(int startByte, int endByte)
    {
        int start = ClampToScalarBoundary(Math.Min(startByte, endByte));
        int end = ClampToScalarBoundary(Math.Max(startByte, endByte));
        int delLen = end - start;
        if (delLen <= 0)
        {
            return start;
        }

        int tailLen = _lengthBytes - end;
        if (tailLen > 0)
        {
            _utf8.AsSpan(end, tailLen).CopyTo(_utf8.AsSpan(start));
        }

        _lengthBytes -= delLen;
        if (_lengthBytes == 0)
        {
            _runCount = 0;
            return 0;
        }

        var updated = new List<RichSpanRun>(_runCount);
        for (int i = 0; i < _runCount; i++)
        {
            RichSpanRun run = _runs[i];
            if (run.EndByte <= start)
            {
                updated.Add(run);
            }
            else if (run.StartByte >= end)
            {
                updated.Add(run with { StartByte = run.StartByte - delLen });
            }
            else
            {
                int leftLen = Math.Max(0, start - run.StartByte);
                int rightLen = Math.Max(0, run.EndByte - end);
                int remaining = leftLen + rightLen;
                if (remaining > 0)
                {
                    int newStart = Math.Min(run.StartByte, start);
                    updated.Add(run with { StartByte = newStart, LengthBytes = remaining });
                }
            }
        }

        SetCoalescedRuns(updated);
        return start;
    }

    /// <summary>
    /// Updates this block's UTF-8 text to match <paramref name="newUtf8"/> using minimal prefix/suffix
    /// diffing so existing inline marks outside the edited slice remain intact.
    /// </summary>
    public bool ApplyUtf8Diff(ReadOnlySpan<byte> newUtf8)
    {
        ReadOnlySpan<byte> oldUtf8 = Utf8Span;
        if (oldUtf8.SequenceEqual(newUtf8))
        {
            return false;
        }

        int minLen = Math.Min(oldUtf8.Length, newUtf8.Length);
        int prefix = 0;
        while (prefix < minLen && oldUtf8[prefix] == newUtf8[prefix])
        {
            prefix++;
        }

        prefix = ClampToScalarBoundary(oldUtf8, prefix);
        prefix = ClampToScalarBoundary(newUtf8, prefix);

        int oldSuffix = oldUtf8.Length;
        int newSuffix = newUtf8.Length;
        while (oldSuffix > prefix && newSuffix > prefix && oldUtf8[oldSuffix - 1] == newUtf8[newSuffix - 1])
        {
            oldSuffix--;
            newSuffix--;
        }

        // Advance suffix boundary forward if it split a multi-byte UTF-8 sequence.
        while (oldSuffix < oldUtf8.Length && (oldUtf8[oldSuffix] & 0xC0) == 0x80)
        {
            oldSuffix++;
            newSuffix++;
        }

        if (oldSuffix > prefix)
        {
            _ = DeleteRange(prefix, oldSuffix);
        }

        if (newSuffix > prefix)
        {
            _ = InsertUtf8(prefix, newUtf8.Slice(prefix, newSuffix - prefix));
        }

        return true;
    }

    /// <summary>Returns <c>true</c> if every non-empty span inside <c>[startByte, endByte)</c> has <paramref name="mark"/>.</summary>
    public bool HasMarkInRange(int startByte, int endByte, RichInlineMarks mark)
    {
        if (mark == RichInlineMarks.None || _lengthBytes == 0)
        {
            return false;
        }

        int start = ClampToScalarBoundary(Math.Min(startByte, endByte));
        int end = ClampToScalarBoundary(Math.Max(startByte, endByte));
        if (start == end)
        {
            return (GetStyleAt(start).Marks & mark) == mark;
        }

        bool sawAny = false;
        for (int i = 0; i < _runCount; i++)
        {
            RichSpanRun run = _runs[i];
            if (run.EndByte <= start || run.StartByte >= end)
            {
                continue;
            }

            sawAny = true;
            if ((run.Marks & mark) != mark)
            {
                return false;
            }
        }

        return sawAny;
    }

    /// <summary>Applies or removes <paramref name="mark"/> across <c>[startByte, endByte)</c>.</summary>
    public void SetMarkInRange(int startByte, int endByte, RichInlineMarks mark, bool enabled)
    {
        if (mark == RichInlineMarks.None || _lengthBytes == 0)
        {
            return;
        }

        TransformRunsInRange(
            startByte,
            endByte,
            enabled
                ? (in RichSpanRun run) => run with { Marks = run.Marks | mark }
                : (in RichSpanRun run) => run with { Marks = run.Marks & ~mark });
    }

    /// <summary>Sets or clears a hyperlink URL across <c>[startByte, endByte)</c>.</summary>
    public void SetLinkInRange(int startByte, int endByte, string? sanitizedUrl)
    {
        if (_lengthBytes == 0)
        {
            return;
        }

        TransformRunsInRange(
            startByte,
            endByte,
            (in RichSpanRun run) => run with { LinkUrl = sanitizedUrl });
    }

    /// <summary>Sets or clears a foreground <see cref="ColorToken"/> across <c>[startByte, endByte)</c>.</summary>
    public void SetTextColorInRange(int startByte, int endByte, ColorToken color)
    {
        if (_lengthBytes == 0)
        {
            return;
        }

        TransformRunsInRange(
            startByte,
            endByte,
            (in RichSpanRun run) => run with { TextColor = color });
    }

    /// <summary>Clears all inline marks, custom text colors, and hyperlinks across <c>[startByte, endByte)</c>.</summary>
    public void ClearFormattingInRange(int startByte, int endByte)
    {
        if (_lengthBytes == 0)
        {
            return;
        }

        TransformRunsInRange(
            startByte,
            endByte,
            static (in RichSpanRun run) => run with
            {
                Marks = RichInlineMarks.None,
                TextColor = default,
                LinkUrl = null,
            });
    }

    /// <summary>Splits this block at <paramref name="byteOffset"/>, moving the trailing text and runs into a new <see cref="RichBlock"/>.</summary>
    public RichBlock SplitAt(int byteOffset, RichBlockKind newBlockKind = RichBlockKind.Paragraph)
    {
        int pos = ClampToScalarBoundary(byteOffset);
        var right = new RichBlock(newBlockKind);
        if (pos >= _lengthBytes)
        {
            return right;
        }

        for (int i = 0; i < _runCount; i++)
        {
            RichSpanRun run = _runs[i];
            if (run.EndByte <= pos)
            {
                continue;
            }

            int segStart = Math.Max(run.StartByte, pos);
            int segLen = run.EndByte - segStart;
            if (segLen > 0)
            {
                right.AppendRun(_utf8.AsSpan(segStart, segLen), run.Marks, run.TextColor, run.LinkUrl);
            }
        }

        _ = DeleteRange(pos, _lengthBytes);
        return right;
    }

    /// <summary>Appends all text and formatting runs from <paramref name="other"/> onto the end of this block.</summary>
    public void AppendBlock(RichBlock other)
    {
        ArgumentNullException.ThrowIfNull(other);
        for (int i = 0; i < other._runCount; i++)
        {
            RichSpanRun run = other._runs[i];
            AppendRun(other._utf8.AsSpan(run.StartByte, run.LengthBytes), run.Marks, run.TextColor, run.LinkUrl);
        }
    }

    /// <summary>Returns the formatting run active at <paramref name="byteOffset"/> (preferring the preceding run at a boundary).</summary>
    public RichSpanRun GetStyleAt(int byteOffset)
    {
        if (_runCount == 0)
        {
            return new RichSpanRun(0, 0, RichInlineMarks.None);
        }

        int pos = Math.Clamp(byteOffset, 0, _lengthBytes);
        for (int i = 0; i < _runCount; i++)
        {
            RichSpanRun run = _runs[i];
            if (pos > run.StartByte && pos <= run.EndByte)
            {
                return run;
            }
        }

        return _runs[0];
    }

    internal RichDocumentSnapshot.BlockSnapshot CaptureSnapshot()
    {
        byte[] bytesCopy = _lengthBytes == 0 ? [] : _utf8.AsSpan(0, _lengthBytes).ToArray();
        RichSpanRun[] runsCopy = _runCount == 0 ? [] : _runs.AsSpan(0, _runCount).ToArray();
        return new RichDocumentSnapshot.BlockSnapshot(Kind, bytesCopy, runsCopy);
    }

    internal static RichBlock RestoreFromSnapshot(in RichDocumentSnapshot.BlockSnapshot snapshot)
    {
        var block = new RichBlock(snapshot.Kind);
        if (snapshot.Utf8Bytes.Length > 0)
        {
            block.EnsureByteCapacity(snapshot.Utf8Bytes.Length);
            snapshot.Utf8Bytes.CopyTo(block._utf8, 0);
            block._lengthBytes = snapshot.Utf8Bytes.Length;
        }

        if (snapshot.Runs.Length > 0)
        {
            block.EnsureRunCapacity(snapshot.Runs.Length);
            snapshot.Runs.CopyTo(block._runs, 0);
            block._runCount = snapshot.Runs.Length;
        }

        return block;
    }

    private delegate RichSpanRun RunTransform(in RichSpanRun run);

    private void TransformRunsInRange(int startByte, int endByte, RunTransform transform)
    {
        int start = ClampToScalarBoundary(Math.Min(startByte, endByte));
        int end = ClampToScalarBoundary(Math.Max(startByte, endByte));
        if (start >= end || _runCount == 0)
        {
            return;
        }

        var updated = new List<RichSpanRun>(_runCount + 2);
        for (int i = 0; i < _runCount; i++)
        {
            RichSpanRun run = _runs[i];
            if (run.EndByte <= start || run.StartByte >= end)
            {
                updated.Add(run);
                continue;
            }

            if (run.StartByte < start)
            {
                updated.Add(run with { LengthBytes = start - run.StartByte });
            }

            int midStart = Math.Max(run.StartByte, start);
            int midEnd = Math.Min(run.EndByte, end);
            RichSpanRun mid = run with { StartByte = midStart, LengthBytes = midEnd - midStart };
            updated.Add(transform(in mid));

            if (run.EndByte > end)
            {
                updated.Add(run with { StartByte = end, LengthBytes = run.EndByte - end });
            }
        }

        SetCoalescedRuns(updated);
    }

    private void SetCoalescedRuns(List<RichSpanRun> candidate)
    {
        _runCount = 0;
        for (int i = 0; i < candidate.Count; i++)
        {
            RichSpanRun run = candidate[i];
            if (run.LengthBytes <= 0)
            {
                continue;
            }

            if (_runCount > 0 &&
                _runs[_runCount - 1].EndByte == run.StartByte &&
                _runs[_runCount - 1].HasSameStyleAs(in run))
            {
                RichSpanRun prev = _runs[_runCount - 1];
                _runs[_runCount - 1] = prev with { LengthBytes = prev.LengthBytes + run.LengthBytes };
            }
            else
            {
                AppendRunRaw(run);
            }
        }
    }

    private void AppendRunRaw(in RichSpanRun run)
    {
        EnsureRunCapacity(_runCount + 1);
        _runs[_runCount++] = run;
    }

    private void EnsureByteCapacity(int required)
    {
        if (required <= _utf8.Length)
        {
            return;
        }

        int nextCap = Math.Max(required, _utf8.Length * 2);
        Array.Resize(ref _utf8, nextCap);
    }

    private void EnsureRunCapacity(int required)
    {
        if (required <= _runs.Length)
        {
            return;
        }

        int nextCap = Math.Max(required, _runs.Length * 2);
        Array.Resize(ref _runs, nextCap);
    }
}
