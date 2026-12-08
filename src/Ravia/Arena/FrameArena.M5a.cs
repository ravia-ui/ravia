using System.Runtime.CompilerServices;

namespace Ravia;

public sealed unsafe partial class FrameArena
{
    /// <summary>Maximum number of <see cref="NodeExt"/> side-table entries per half-arena (<c>2048 × 32 B = 65,536 B</c>).</summary>
    public const int MaxNodeExts = 2048;

    /// <summary>Maximum number of <see cref="RichTextSpan"/> side-table entries per half-arena (<c>2048 × 32 B = 65,536 B</c>).</summary>
    public const int MaxRichTextSpans = 2048;

    /// <summary>Maximum number of <see cref="SelectionHighlight"/> side-table entries per half-arena (<c>64 × 24 B = 1,536 B</c>).</summary>
    public const int MaxSelectionHighlights = 64;

    /// <summary>Byte offset of 1-based <c>ushort[MaxNodes]</c> <see cref="NodeExt"/> indices within a half-arena (<c>1,280,000</c>, 64-byte aligned).</summary>
    public const int NodeExtIndicesSectionOffset = RipplesSectionOffset + RipplesSectionBytes;

    /// <summary>Reserved byte span of <c>NodeExtIndices</c> (<c>4096 × 2 B = 8,192 B</c>, 64-byte aligned).</summary>
    public const int NodeExtIndicesSectionBytes = MaxNodes * sizeof(ushort);

    /// <summary>Byte offset of <see cref="NodeExt"/> side-table storage within a half-arena (<c>1,288,192</c>, 64-byte aligned).</summary>
    public const int NodeExtsSectionOffset = NodeExtIndicesSectionOffset + NodeExtIndicesSectionBytes;

    /// <summary>Reserved byte span of <see cref="NodeExt"/> storage (<c>2048 × 32 B = 65,536 B</c>, 64-byte aligned).</summary>
    public const int NodeExtsSectionBytes = MaxNodeExts * 32;

    /// <summary>Byte offset of <see cref="RichTextSpan"/> side-table storage within a half-arena (<c>1,353,728</c>, 64-byte aligned).</summary>
    public const int RichTextSpansSectionOffset = NodeExtsSectionOffset + NodeExtsSectionBytes;

    /// <summary>Reserved byte span of <see cref="RichTextSpan"/> storage (<c>2048 × 32 B = 65,536 B</c>, 64-byte aligned).</summary>
    public const int RichTextSpansSectionBytes = MaxRichTextSpans * 32;

    /// <summary>Byte offset of <see cref="SelectionHighlight"/> side-table storage within a half-arena (<c>1,419,264</c>, 64-byte aligned).</summary>
    public const int SelectionHighlightsSectionOffset = RichTextSpansSectionOffset + RichTextSpansSectionBytes;

    /// <summary>Reserved byte span of <see cref="SelectionHighlight"/> storage (<c>64 × 24 B = 1,536 B</c>, 64-byte aligned).</summary>
    public const int SelectionHighlightsSectionBytes = MaxSelectionHighlights * 24;

    private uint _nodeExtCount;
    private uint _richTextSpanCount;
    private uint _selectionHighlightCount;
    private uint _componentSelectionHighlightCount;
    private uint _previousNodeExtCount;
    private uint _previousRichTextSpanCount;
    private uint _previousComponentSelectionHighlightCount;
    private float _osTextScale = 1f;

    /// <summary>Number of populated <see cref="NodeExt"/> side-table entries in the active frame.</summary>
    public uint NodeExtCount => _nodeExtCount;

    /// <summary>Number of populated <see cref="RichTextSpan"/> side-table entries in the active frame.</summary>
    public uint RichTextSpanCount => _richTextSpanCount;

    /// <summary>Number of populated <see cref="SelectionHighlight"/> side-table entries in the active frame.</summary>
    public uint SelectionHighlightCount => _selectionHighlightCount;

    /// <summary>Number of <see cref="NodeExt"/> entries preserved in the previous half-arena for memoization.</summary>
    public uint PreviousNodeExtCount => _previousNodeExtCount;

    /// <summary>Number of <see cref="RichTextSpan"/> entries preserved in the previous half-arena for memoization.</summary>
    public uint PreviousRichTextSpanCount => _previousRichTextSpanCount;

    /// <summary>Number of component-emitted <see cref="SelectionHighlight"/> entries preserved in the previous half-arena for memoization.</summary>
    internal uint PreviousComponentSelectionHighlightCount => _previousComponentSelectionHighlightCount;

    /// <summary>
    /// OS accessibility text scale multiplier propagated in <see cref="FramePacket.OsTextScale"/>
    /// (defaults to <c>1.0</c>, clamped to <c>[0.5, 4.0]</c>; respected unless <see cref="NodeExtFlags.IgnoreTextScale"/> is set).
    /// </summary>
    public float OsTextScale
    {
        get => _osTextScale;
        set
        {
            if (!float.IsFinite(value) || value <= 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }

            _osTextScale = Math.Clamp(value, 0.5f, 4f);
        }
    }

    /// <summary>Read-only span over active 1-based <see cref="NodeExt"/> indices parallel to <see cref="ActiveNodes"/>.</summary>
    public ReadOnlySpan<ushort> ActiveNodeExtIndices
    {
        get
        {
            ThrowIfDisposed();
            return new ReadOnlySpan<ushort>(GetActiveNodeExtIndicesPointer(), (int)_nodeCount);
        }
    }

    /// <summary>Read-only span over active <see cref="NodeExt"/> side-table entries.</summary>
    public ReadOnlySpan<NodeExt> ActiveNodeExts
    {
        get
        {
            ThrowIfDisposed();
            return new ReadOnlySpan<NodeExt>(GetActiveNodeExtsPointer(), (int)_nodeExtCount);
        }
    }

    /// <summary>Read-only span over active <see cref="RichTextSpan"/> side-table entries.</summary>
    public ReadOnlySpan<RichTextSpan> ActiveRichTextSpans
    {
        get
        {
            ThrowIfDisposed();
            return new ReadOnlySpan<RichTextSpan>(GetActiveRichTextSpansPointer(), (int)_richTextSpanCount);
        }
    }

    /// <summary>Read-only span over active behind-text <see cref="SelectionHighlight"/> side-table entries.</summary>
    public ReadOnlySpan<SelectionHighlight> ActiveSelectionHighlights
    {
        get
        {
            ThrowIfDisposed();
            return new ReadOnlySpan<SelectionHighlight>(GetActiveSelectionHighlightsPointer(), (int)_selectionHighlightCount);
        }
    }

    /// <summary>Returns the optional <see cref="NodeExt"/> attached to <paramref name="nodeIndex"/> (<c>O(1)</c>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryGetNodeExt(uint nodeIndex, out NodeExt ext)
    {
        ThrowIfDisposed();
        if (nodeIndex < _nodeCount)
        {
            ushort oneBased = GetActiveNodeExtIndicesPointer()[nodeIndex];
            if (oneBased != 0 && oneBased <= _nodeExtCount)
            {
                ext = GetActiveNodeExtsPointer()[oneBased - 1];
                return true;
            }
        }

        ext = default;
        return false;
    }

    /// <summary>Returns the contiguous <see cref="RichTextSpan"/> slice owned by <paramref name="ext"/>.</summary>
    public ReadOnlySpan<RichTextSpan> GetRichTextSpans(in NodeExt ext)
    {
        ThrowIfDisposed();
        if (ext.RichSpanCount == 0 || (ulong)ext.RichSpanStart + ext.RichSpanCount > _richTextSpanCount)
        {
            return ReadOnlySpan<RichTextSpan>.Empty;
        }

        return new ReadOnlySpan<RichTextSpan>(GetActiveRichTextSpansPointer() + ext.RichSpanStart, (int)ext.RichSpanCount);
    }

    /// <summary>Clears all active <see cref="SelectionHighlight"/> entries in <c>O(1)</c> (0 B GC).</summary>
    public void ClearSelectionHighlights()
    {
        ThrowIfDisposed();
        _selectionHighlightCount = 0;
        _componentSelectionHighlightCount = 0;
    }

    /// <summary>
    /// Clears only post-render <c>&lt;SelectionArea&gt;</c> highlights, preserving highlights explicitly
    /// emitted by components during <c>Render</c> (0 B GC).
    /// </summary>
    internal void ClearAreaSelectionHighlights()
    {
        ThrowIfDisposed();
        _selectionHighlightCount = _componentSelectionHighlightCount;
    }

    /// <summary>
    /// Appends a component-emitted behind-text <see cref="SelectionHighlight"/> during <c>Render</c>
    /// (validated against <paramref name="validNodeCount"/> and preserved across <c>&lt;SelectionArea&gt;</c> finalization, 0 B GC).
    /// </summary>
    internal bool TryAddComponentSelectionHighlight(
        uint targetNodeIndex,
        uint validNodeCount,
        uint startByte,
        uint endByte,
        ColorToken color)
    {
        ThrowIfDisposed();
        if (_selectionHighlightCount >= MaxSelectionHighlights || targetNodeIndex >= validNodeCount || startByte >= endByte)
        {
            return false;
        }

        ElementNode* node = GetActiveNodesPointer() + targetNodeIndex;
        if (endByte > node->TextUtf8Length)
        {
            endByte = node->TextUtf8Length;
            if (startByte >= endByte)
            {
                return false;
            }
        }

        GetActiveSelectionHighlightsPointer()[_selectionHighlightCount++] =
            new SelectionHighlight(targetNodeIndex, startByte, endByte, color);
        if (_componentSelectionHighlightCount + 1 == _selectionHighlightCount)
        {
            _componentSelectionHighlightCount = _selectionHighlightCount;
        }

        return true;
    }

    /// <summary>
    /// Appends a behind-text <see cref="SelectionHighlight"/> entry targeting <paramref name="targetNodeIndex"/>
    /// with node-relative UTF-8 byte offsets (<c>0 B</c> GC). Returns <c>false</c> when the 64-entry table is full.
    /// </summary>
    public bool TryAddSelectionHighlight(uint targetNodeIndex, uint startByte, uint endByte, ColorToken color)
    {
        ThrowIfDisposed();
        if (_selectionHighlightCount >= MaxSelectionHighlights || targetNodeIndex >= _nodeCount || startByte >= endByte)
        {
            return false;
        }

        ElementNode* node = GetActiveNodesPointer() + targetNodeIndex;
        if (endByte > node->TextUtf8Length)
        {
            endByte = node->TextUtf8Length;
            if (startByte >= endByte)
            {
                return false;
            }
        }

        GetActiveSelectionHighlightsPointer()[_selectionHighlightCount++] =
            new SelectionHighlight(targetNodeIndex, startByte, endByte, color);
        return true;
    }

    internal ushort* GetActiveNodeExtIndicesPointer() => (ushort*)(GetActiveHalfBase() + NodeExtIndicesSectionOffset);

    internal ushort* GetPreviousNodeExtIndicesPointer() => (ushort*)(GetPreviousHalfBase() + NodeExtIndicesSectionOffset);

    internal NodeExt* GetActiveNodeExtsPointer() => (NodeExt*)(GetActiveHalfBase() + NodeExtsSectionOffset);

    internal NodeExt* GetPreviousNodeExtsPointer() => (NodeExt*)(GetPreviousHalfBase() + NodeExtsSectionOffset);

    internal RichTextSpan* GetActiveRichTextSpansPointer() => (RichTextSpan*)(GetActiveHalfBase() + RichTextSpansSectionOffset);

    internal RichTextSpan* GetPreviousRichTextSpansPointer() => (RichTextSpan*)(GetPreviousHalfBase() + RichTextSpansSectionOffset);

    internal SelectionHighlight* GetActiveSelectionHighlightsPointer() => (SelectionHighlight*)(GetActiveHalfBase() + SelectionHighlightsSectionOffset);

    internal SelectionHighlight* GetPreviousSelectionHighlightsPointer() => (SelectionHighlight*)(GetPreviousHalfBase() + SelectionHighlightsSectionOffset);

    internal void SyncM5aCounts(uint nodeExtCount, uint richTextSpanCount, uint selectionHighlightCount)
    {
        _nodeExtCount = nodeExtCount;
        _richTextSpanCount = richTextSpanCount;
        _selectionHighlightCount = selectionHighlightCount;
    }

    internal void SyncNodeExtCounts(uint nodeExtCount, uint richTextSpanCount)
    {
        _nodeExtCount = nodeExtCount;
        _richTextSpanCount = richTextSpanCount;
    }
}
