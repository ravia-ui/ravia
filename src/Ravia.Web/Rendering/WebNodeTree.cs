using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace Ravia.Web;

internal struct WebScrollScope
{
    public int ScrollSlotIndex;
    public uint ComponentId;
    public uint StableKey;
    public int ScrollNodeIndex;
    public float OffsetX;
    public float OffsetY;
    public float ViewportWidth;
    public float ViewportHeight;
    public float GapRow;
    public float GapColumn;
    public ScrollDirection Direction;
}

/// <summary>
/// Pre-allocated, reusable flat node array and UTF-8 byte slab storing one frame's semantic HTML tree
/// with zero steady-state GC allocations.
/// </summary>
public sealed class WebNodeTree
{
    private WebNode[] _nodes = new WebNode[256];
    private byte[] _utf8Slab = new byte[16 * 1024];
    private int[] _parentStack = new int[64];
    private bool[] _parentPushedDir = new bool[64];
    private WebScrollScope[] _scrollStack = new WebScrollScope[16];
    private readonly WebUtf8Slice[] _styleScopeSlots = new WebUtf8Slice[StyleScopeChain.MaxDepth];
    private int _nodeCount;
    private int _utf8Length;
    private int _stackDepth;
    private int _scrollStackDepth;
    private int _styleScopeLogicalDepth;
    private int _styleScopeStoredCount;
    internal TextDirection ActiveChildExplicitDirection;

    /// <summary>Number of recorded nodes in this tree.</summary>
    public int NodeCount => _nodeCount;

    /// <summary>Number of UTF-8 bytes recorded in this tree's slab.</summary>
    public int Utf8Length => _utf8Length;

    /// <summary>Read-only span over recorded nodes.</summary>
    public ReadOnlySpan<WebNode> Nodes => _nodes.AsSpan(0, _nodeCount);

    /// <summary>Mutable span over recorded nodes for differ ID assignment.</summary>
    internal Span<WebNode> NodesMutable => _nodes.AsSpan(0, _nodeCount);

    /// <summary>Read-only span over the UTF-8 byte slab.</summary>
    public ReadOnlySpan<byte> Utf8Slab => _utf8Slab.AsSpan(0, _utf8Length);

    /// <summary>Index of the currently open parent node, or <see cref="WebNode.NoneIndex"/>.</summary>
    internal int CurrentParentIndex => _stackDepth > 0 ? _parentStack[_stackDepth - 1] : WebNode.NoneIndex;

    /// <summary>Resets cursors for a new frame without releasing backing arrays (0 B GC).</summary>
    public void Reset()
    {
        _nodeCount = 0;
        _utf8Length = 0;
        _stackDepth = 0;
        _scrollStackDepth = 0;
        _styleScopeLogicalDepth = 0;
        _styleScopeStoredCount = 0;
        ActiveChildExplicitDirection = TextDirection.Inherit;
    }

    internal int StyleScopeLogicalDepth => _styleScopeLogicalDepth;

    internal int PushWebStyleScope(WebUtf8Slice scopeNameSlice)
    {
        int newDepth = ++_styleScopeLogicalDepth;
        if (newDepth <= StyleScopeChain.MaxDepth)
        {
            _styleScopeSlots[_styleScopeStoredCount++] = scopeNameSlice;
        }

        return newDepth;
    }

    internal void PopWebStyleScope(int expectedLogicalDepth)
    {
        if (expectedLogicalDepth <= 0 || _styleScopeLogicalDepth != expectedLogicalDepth)
        {
            return;
        }

        _styleScopeLogicalDepth--;
        if (_styleScopeLogicalDepth < _styleScopeStoredCount)
        {
            _styleScopeStoredCount = _styleScopeLogicalDepth;
        }
    }

    internal WebUtf8Slice AppendActiveScopesSlice()
    {
        if (_styleScopeStoredCount <= 0)
        {
            return WebUtf8Slice.Empty;
        }

        int totalLen = 0;
        int validCount = 0;
        for (int i = 0; i < _styleScopeStoredCount; i++)
        {
            int len = _styleScopeSlots[i].Length;
            if (len > 0)
            {
                if (validCount > 0) totalLen++;
                totalLen += len;
                validCount++;
            }
        }

        if (validCount == 0)
        {
            return WebUtf8Slice.Empty;
        }

        EnsureUtf8Capacity(_utf8Length + totalLen);
        int start = _utf8Length;
        int cursor = start;
        bool wroteAny = false;
        for (int i = 0; i < _styleScopeStoredCount; i++)
        {
            WebUtf8Slice slot = _styleScopeSlots[i];
            if (slot.Length <= 0)
            {
                continue;
            }

            if (wroteAny)
            {
                _utf8Slab[cursor++] = 0;
            }

            _utf8Slab.AsSpan(slot.Offset, slot.Length).CopyTo(_utf8Slab.AsSpan(cursor));
            cursor += slot.Length;
            wroteAny = true;
        }

        _utf8Length = cursor;
        return new WebUtf8Slice(start, cursor - start);
    }

    internal int ScrollScopeDepth => _scrollStackDepth;

    internal void PushScrollScope(in WebScrollScope scope)
    {
        if (_scrollStackDepth == _scrollStack.Length)
        {
            Array.Resize(ref _scrollStack, _scrollStack.Length * 2);
        }

        _scrollStack[_scrollStackDepth++] = scope;
    }

    internal void PopScrollScope()
    {
        if (_scrollStackDepth > 0)
        {
            _scrollStackDepth--;
        }
    }

    internal bool TryPeekScrollScope(out WebScrollScope scope)
    {
        if (_scrollStackDepth > 0)
        {
            scope = _scrollStack[_scrollStackDepth - 1];
            return true;
        }

        scope = default;
        return false;
    }

    internal void AppendNodeInlineStyle(int nodeIndex, WebUtf8Slice styleSlice)
    {
        if ((uint)nodeIndex >= (uint)_nodeCount || styleSlice.Length <= 0)
        {
            return;
        }

        WebUtf8Slice existing = _nodes[nodeIndex].InlineStyleUtf8;
        if (existing.Length <= 0)
        {
            _nodes[nodeIndex].InlineStyleUtf8 = styleSlice;
            return;
        }

        int existingOffset = existing.Offset;
        int existingLen = existing.Length;
        int appendOffset = styleSlice.Offset;
        int appendLen = styleSlice.Length;
        bool needSemi = _utf8Slab[existingOffset + existingLen - 1] != (byte)';';
        int totalLen = existingLen + (needSemi ? 1 : 0) + appendLen;

        EnsureUtf8Capacity(_utf8Length + totalLen);
        int startOffset = _utf8Length;
        _utf8Slab.AsSpan(existingOffset, existingLen).CopyTo(_utf8Slab.AsSpan(startOffset));
        int cursor = startOffset + existingLen;
        if (needSemi)
        {
            _utf8Slab[cursor++] = (byte)';';
        }

        _utf8Slab.AsSpan(appendOffset, appendLen).CopyTo(_utf8Slab.AsSpan(cursor));
        _utf8Length = startOffset + totalLen;
        _nodes[nodeIndex].InlineStyleUtf8 = new WebUtf8Slice(startOffset, totalLen);
    }

    internal void AppendIntUtf8(int value)
    {
        EnsureUtf8Capacity(_utf8Length + 16);
        _utf8Length += WriteInt64Ascii(value, _utf8Slab.AsSpan(_utf8Length));
    }

    internal void AppendUIntUtf8(uint value)
    {
        EnsureUtf8Capacity(_utf8Length + 16);
        _utf8Length += WriteUInt64Ascii(value, _utf8Slab.AsSpan(_utf8Length));
    }

    internal void AppendLongUtf8(long value)
    {
        EnsureUtf8Capacity(_utf8Length + 24);
        _utf8Length += WriteInt64Ascii(value, _utf8Slab.AsSpan(_utf8Length));
    }

    internal void AppendULongUtf8(ulong value)
    {
        EnsureUtf8Capacity(_utf8Length + 24);
        _utf8Length += WriteUInt64Ascii(value, _utf8Slab.AsSpan(_utf8Length));
    }

    internal void AppendFloatUtf8(float value)
    {
        if (!float.IsFinite(value))
        {
            value = 0f;
        }

        float rounded = MathF.Round(value, 2);
        if (rounded == 0f)
        {
            rounded = 0f;
        }

        EnsureUtf8Capacity(_utf8Length + 32);
        if (MathF.Abs(rounded) < 1e13f)
        {
            _utf8Length += WriteFloat2DecimalsAscii(rounded, _utf8Slab.AsSpan(_utf8Length));
            return;
        }

        if (Utf8Formatter.TryFormat(rounded, _utf8Slab.AsSpan(_utf8Length), out int written))
        {
            _utf8Length += written;
        }
    }

    internal static int WriteInt64Ascii(long value, Span<byte> dest)
    {
        if (value < 0)
        {
            dest[0] = (byte)'-';
            ulong mag = unchecked((ulong)(-(value + 1)) + 1UL);
            return 1 + WriteUInt64Ascii(mag, dest.Slice(1));
        }

        return WriteUInt64Ascii((ulong)value, dest);
    }

    internal static int WriteUInt64Ascii(ulong value, Span<byte> dest)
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
        tmp.Slice(pos, len).CopyTo(dest);
        return len;
    }

    internal static int WriteFloat2DecimalsAscii(float rounded, Span<byte> dest)
    {
        long scaled = (long)Math.Round((double)rounded * 100.0);
        if (scaled == 0)
        {
            dest[0] = (byte)'0';
            return 1;
        }

        int cursor = 0;
        if (scaled < 0)
        {
            dest[cursor++] = (byte)'-';
            scaled = -scaled;
        }

        ulong whole = (ulong)(scaled / 100L);
        int frac = (int)(scaled % 100L);
        cursor += WriteUInt64Ascii(whole, dest.Slice(cursor));
        if (frac != 0)
        {
            dest[cursor++] = (byte)'.';
            int tens = frac / 10;
            int ones = frac % 10;
            dest[cursor++] = (byte)('0' + tens);
            if (ones != 0)
            {
                dest[cursor++] = (byte)('0' + ones);
            }
        }

        return cursor;
    }

    /// <summary>Resolves a <see cref="WebUtf8Slice"/> into a <see cref="ReadOnlySpan{T}"/> of UTF-8 bytes.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ReadOnlySpan<byte> GetSlice(WebUtf8Slice slice) =>
        slice.Length <= 0 || slice.Offset < 0 || slice.Offset + slice.Length > _utf8Length
            ? ReadOnlySpan<byte>.Empty
            : _utf8Slab.AsSpan(slice.Offset, slice.Length);

    /// <summary>Decodes a <see cref="WebUtf8Slice"/> as a managed string (for diagnostics/tests).</summary>
    public string DecodeSlice(WebUtf8Slice slice) =>
        slice.Length <= 0 ? string.Empty : Encoding.UTF8.GetString(GetSlice(slice));

    internal WebUtf8Slice AppendUtf8(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            return WebUtf8Slice.Empty;
        }

        EnsureUtf8Capacity(_utf8Length + bytes.Length);
        int offset = _utf8Length;
        bytes.CopyTo(_utf8Slab.AsSpan(offset));
        _utf8Length += bytes.Length;
        return new WebUtf8Slice(offset, bytes.Length);
    }

    internal WebUtf8Slice AppendString(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return WebUtf8Slice.Empty;
        }

        return AppendCharsAsUtf8(text.AsSpan());
    }

    internal WebUtf8Slice AppendCharsAsUtf8(ReadOnlySpan<char> chars)
    {
        if (chars.IsEmpty)
        {
            return WebUtf8Slice.Empty;
        }

        int maxBytes = Encoding.UTF8.GetMaxByteCount(chars.Length);
        EnsureUtf8Capacity(_utf8Length + maxBytes);
        int offset = _utf8Length;
        int written = Encoding.UTF8.GetBytes(chars, _utf8Slab.AsSpan(offset));
        _utf8Length += written;
        return new WebUtf8Slice(offset, written);
    }

    internal Span<byte> ReserveUtf8Tail(int minFreeBytes, out int startOffset)
    {
        EnsureUtf8Capacity(_utf8Length + minFreeBytes);
        startOffset = _utf8Length;
        return _utf8Slab.AsSpan(_utf8Length);
    }

    internal void AdvanceUtf8(int bytesWritten) => _utf8Length += bytesWritten;

    internal int AddNode(in WebNode node)
    {
        if (_nodeCount == _nodes.Length)
        {
            Array.Resize(ref _nodes, _nodes.Length * 2);
        }

        int idx = _nodeCount++;
        _nodes[idx] = node;
        int parentIdx = CurrentParentIndex;
        _nodes[idx].ParentIndex = parentIdx;
        _nodes[idx].FirstChildIndex = WebNode.NoneIndex;
        _nodes[idx].LastChildIndex = WebNode.NoneIndex;
        _nodes[idx].NextSiblingIndex = WebNode.NoneIndex;

        if (parentIdx >= 0)
        {
            ref WebNode parent = ref _nodes[parentIdx];
            if (parent.FirstChildIndex == WebNode.NoneIndex)
            {
                parent.FirstChildIndex = idx;
                parent.LastChildIndex = idx;
            }
            else
            {
                _nodes[parent.LastChildIndex].NextSiblingIndex = idx;
                parent.LastChildIndex = idx;
            }
        }

        return idx;
    }

    internal ref WebNode GetNodeRef(int index) => ref _nodes[index];

    internal void PushParent(int index)
    {
        if (_stackDepth == _parentStack.Length)
        {
            int nextSize = _parentStack.Length * 2;
            Array.Resize(ref _parentStack, nextSize);
            Array.Resize(ref _parentPushedDir, nextSize);
        }

        _parentPushedDir[_stackDepth] = false;
        _parentStack[_stackDepth++] = index;
    }

    internal bool MarkCurrentParentPushedDirection()
    {
        if (_stackDepth <= 0)
        {
            return false;
        }

        int top = _stackDepth - 1;
        if (_parentPushedDir[top])
        {
            return false;
        }

        _parentPushedDir[top] = true;
        return true;
    }

    internal bool PopParent(out bool poppedDirection)
    {
        if (_stackDepth > 0)
        {
            _stackDepth--;
            poppedDirection = _parentPushedDir[_stackDepth];
            _parentPushedDir[_stackDepth] = false;
            return true;
        }

        poppedDirection = false;
        return false;
    }

    internal void PopParent() => _ = PopParent(out _);

    private void EnsureUtf8Capacity(int required)
    {
        if (required <= _utf8Slab.Length)
        {
            return;
        }

        int next = _utf8Slab.Length * 2;
        while (next < required)
        {
            next *= 2;
        }

        Array.Resize(ref _utf8Slab, next);
    }
}

/// <summary>
/// Zero-GC frame-scoped registry mapping native <see cref="RenderFragment"/> / <see cref="RenderFragment{TContext}"/>
/// values to their compiled <see cref="WebRenderFragmentDelegate"/> web thunks.
/// </summary>
public sealed class WebFragmentTable
{
    private struct UntypedEntry
    {
        public RenderFragment Key;
        public WebRenderFragmentDelegate Thunk;
    }

    private UntypedEntry[] _untyped = new UntypedEntry[16];
    private int _untypedCount;

    private interface ITypedStore
    {
        void Clear();
    }

    private sealed class TypedStore<TContext> : ITypedStore
    {
        private struct Entry
        {
            public RenderFragment<TContext> Key;
            public WebRenderFragmentDelegate<TContext> Thunk;
        }

        private Entry[] _entries = new Entry[8];
        private int _count;

        public void Register(in RenderFragment<TContext> key, WebRenderFragmentDelegate<TContext> thunk)
        {
            for (int i = 0; i < _count; i++)
            {
                if (_entries[i].Key.Equals(key))
                {
                    _entries[i].Thunk = thunk;
                    return;
                }
            }

            if (_count == _entries.Length)
            {
                Array.Resize(ref _entries, _entries.Length * 2);
            }

            _entries[_count++] = new Entry { Key = key, Thunk = thunk };
        }

        public bool TryGet(in RenderFragment<TContext> key, [NotNullWhen(true)] out WebRenderFragmentDelegate<TContext>? thunk)
        {
            for (int i = 0; i < _count; i++)
            {
                if (_entries[i].Key.Equals(key))
                {
                    thunk = _entries[i].Thunk;
                    return true;
                }
            }

            thunk = null;
            return false;
        }

        public void Clear() => _count = 0;
    }

    private static int s_nextTypedSlot;

    private static class TypedSlot<TContext>
    {
        public static readonly int Index = Interlocked.Increment(ref s_nextTypedSlot) - 1;
    }

    private ITypedStore?[] _typedStores = Array.Empty<ITypedStore?>();

    /// <summary>Clears all frame-scoped registrations without releasing backing arrays (0 B GC).</summary>
    public void Reset()
    {
        _untypedCount = 0;
        for (int i = 0; i < _typedStores.Length; i++)
        {
            _typedStores[i]?.Clear();
        }
    }

    /// <summary>Registers an untyped web fragment thunk for <paramref name="key"/>.</summary>
    public void Register(in RenderFragment key, WebRenderFragmentDelegate thunk)
    {
        for (int i = 0; i < _untypedCount; i++)
        {
            if (_untyped[i].Key.Equals(key))
            {
                _untyped[i].Thunk = thunk;
                return;
            }
        }

        if (_untypedCount == _untyped.Length)
        {
            Array.Resize(ref _untyped, _untyped.Length * 2);
        }

        _untyped[_untypedCount++] = new UntypedEntry { Key = key, Thunk = thunk };
    }

    /// <summary>Attempts to resolve the untyped web fragment thunk registered for <paramref name="key"/>.</summary>
    public bool TryGet(in RenderFragment key, [NotNullWhen(true)] out WebRenderFragmentDelegate? thunk)
    {
        for (int i = 0; i < _untypedCount; i++)
        {
            if (_untyped[i].Key.Equals(key))
            {
                thunk = _untyped[i].Thunk;
                return true;
            }
        }

        thunk = null;
        return false;
    }

    /// <summary>Registers a typed web fragment thunk for <paramref name="key"/>.</summary>
    public void Register<TContext>(in RenderFragment<TContext> key, WebRenderFragmentDelegate<TContext> thunk)
    {
        int slot = TypedSlot<TContext>.Index;
        if (slot >= _typedStores.Length)
        {
            Array.Resize(ref _typedStores, Math.Max(slot + 1, _typedStores.Length == 0 ? 4 : _typedStores.Length * 2));
        }

        if (_typedStores[slot] is not TypedStore<TContext> store)
        {
            store = new TypedStore<TContext>();
            _typedStores[slot] = store;
        }

        store.Register(in key, thunk);
    }

    /// <summary>Attempts to resolve the typed web fragment thunk registered for <paramref name="key"/>.</summary>
    public bool TryGet<TContext>(in RenderFragment<TContext> key, [NotNullWhen(true)] out WebRenderFragmentDelegate<TContext>? thunk)
    {
        int slot = TypedSlot<TContext>.Index;
        if ((uint)slot < (uint)_typedStores.Length && _typedStores[slot] is TypedStore<TContext> store)
        {
            return store.TryGet(in key, out thunk);
        }

        thunk = null;
        return false;
    }
}

/// <summary>
/// Zero-GC <c>[InterpolatedStringHandler]</c> formatting UTF-8 text directly into
/// <see cref="WebTreeBuilder"/>'s pre-allocated byte slab (0 B managed heap allocation in steady state).
/// </summary>
[InterpolatedStringHandler]
public ref struct WebInterpolatedStringHandler
{
    private readonly WebNodeTree _tree;
    private readonly int _startOffset;
    private int _length;

    /// <summary>Initializes the handler over <paramref name="builder"/>'s active UTF-8 slab.</summary>
    public WebInterpolatedStringHandler(int literalLength, int formattedCount, WebTreeBuilder builder)
    {
        _ = formattedCount;
        _tree = builder.Tree;
        _ = _tree.ReserveUtf8Tail(Math.Max(literalLength, 32), out _startOffset);
        _length = 0;
    }

    /// <summary>Gets the immutable UTF-8 slice recorded during interpolation formatting.</summary>
    internal WebUtf8Slice Slice => new(_startOffset, _length);

    /// <summary>Appends a compile-time literal string directly as UTF-8 bytes.</summary>
    public void AppendLiteral(string value)
    {
        if (!string.IsNullOrEmpty(value))
        {
            WebUtf8Slice s = _tree.AppendString(value);
            _length += s.Length;
        }
    }

    /// <summary>Appends a UTF-8 byte span directly.</summary>
    public void AppendFormatted(ReadOnlySpan<byte> value)
    {
        if (!value.IsEmpty)
        {
            WebUtf8Slice s = _tree.AppendUtf8(value);
            _length += s.Length;
        }
    }

    /// <summary>Appends a UTF-16 character span directly as UTF-8 bytes.</summary>
    public void AppendFormatted(ReadOnlySpan<char> value)
    {
        if (value.IsEmpty)
        {
            return;
        }

        int maxBytes = Encoding.UTF8.GetMaxByteCount(value.Length);
        Span<byte> dest = _tree.ReserveUtf8Tail(maxBytes, out _);
        int written = Encoding.UTF8.GetBytes(value, dest);
        _tree.AdvanceUtf8(written);
        _length += written;
    }

    /// <summary>Appends a string directly as UTF-8 bytes without allocating.</summary>
    public void AppendFormatted(string? value)
    {
        if (!string.IsNullOrEmpty(value))
        {
            WebUtf8Slice s = _tree.AppendString(value);
            _length += s.Length;
        }
    }

    /// <summary>Appends a <see cref="bool"/> directly as UTF-8 bytes with 0 B GC and zero boxing.</summary>
    public void AppendFormatted(bool value)
    {
        WebUtf8Slice s = _tree.AppendUtf8(value ? "True"u8 : "False"u8);
        _length += s.Length;
    }

    /// <summary>Appends a nullable <see cref="bool"/> directly as UTF-8 bytes with 0 B GC and zero boxing.</summary>
    public void AppendFormatted(bool? value)
    {
        if (value.HasValue)
        {
            AppendFormatted(value.Value);
        }
    }

    /// <summary>Formats an <see cref="int"/> directly into the UTF-8 slab with 0 B GC on CoreCLR and Mono WASM.</summary>
    public void AppendFormatted(int value, string? format = null)
    {
        if (string.IsNullOrEmpty(format))
        {
            int before = _tree.Utf8Length;
            _tree.AppendIntUtf8(value);
            _length += _tree.Utf8Length - before;
            return;
        }

        int reserve = 64;
        while (true)
        {
            Span<byte> dest = _tree.ReserveUtf8Tail(reserve, out _);
            if (value.TryFormat(dest, out int written, format.AsSpan(), CultureInfo.InvariantCulture))
            {
                _tree.AdvanceUtf8(written);
                _length += written;
                return;
            }

            reserve *= 2;
        }
    }

    /// <summary>Formats a <see cref="uint"/> directly into the UTF-8 slab with 0 B GC on CoreCLR and Mono WASM.</summary>
    public void AppendFormatted(uint value, string? format = null)
    {
        if (string.IsNullOrEmpty(format))
        {
            int before = _tree.Utf8Length;
            _tree.AppendUIntUtf8(value);
            _length += _tree.Utf8Length - before;
            return;
        }

        int reserve = 64;
        while (true)
        {
            Span<byte> dest = _tree.ReserveUtf8Tail(reserve, out _);
            if (value.TryFormat(dest, out int written, format.AsSpan(), CultureInfo.InvariantCulture))
            {
                _tree.AdvanceUtf8(written);
                _length += written;
                return;
            }

            reserve *= 2;
        }
    }

    /// <summary>Formats a <see cref="long"/> directly into the UTF-8 slab with 0 B GC on CoreCLR and Mono WASM.</summary>
    public void AppendFormatted(long value, string? format = null)
    {
        if (string.IsNullOrEmpty(format))
        {
            int before = _tree.Utf8Length;
            _tree.AppendLongUtf8(value);
            _length += _tree.Utf8Length - before;
            return;
        }

        int reserve = 64;
        while (true)
        {
            Span<byte> dest = _tree.ReserveUtf8Tail(reserve, out _);
            if (value.TryFormat(dest, out int written, format.AsSpan(), CultureInfo.InvariantCulture))
            {
                _tree.AdvanceUtf8(written);
                _length += written;
                return;
            }

            reserve *= 2;
        }
    }

    /// <summary>Formats a <see cref="ulong"/> directly into the UTF-8 slab with 0 B GC on CoreCLR and Mono WASM.</summary>
    public void AppendFormatted(ulong value, string? format = null)
    {
        if (string.IsNullOrEmpty(format))
        {
            int before = _tree.Utf8Length;
            _tree.AppendULongUtf8(value);
            _length += _tree.Utf8Length - before;
            return;
        }

        int reserve = 64;
        while (true)
        {
            Span<byte> dest = _tree.ReserveUtf8Tail(reserve, out _);
            if (value.TryFormat(dest, out int written, format.AsSpan(), CultureInfo.InvariantCulture))
            {
                _tree.AdvanceUtf8(written);
                _length += written;
                return;
            }

            reserve *= 2;
        }
    }

    /// <summary>Formats a <see cref="float"/> directly into the UTF-8 slab with 0 B GC on CoreCLR and Mono WASM.</summary>
    public void AppendFormatted(float value, string? format = null)
    {
        int reserve = 64;
        while (true)
        {
            Span<byte> dest = _tree.ReserveUtf8Tail(reserve, out _);
            if (value.TryFormat(dest, out int written, format.AsSpan(), CultureInfo.InvariantCulture))
            {
                _tree.AdvanceUtf8(written);
                _length += written;
                return;
            }

            reserve *= 2;
        }
    }

    /// <summary>Formats a <see cref="double"/> directly into the UTF-8 slab with 0 B GC on CoreCLR and Mono WASM.</summary>
    public void AppendFormatted(double value, string? format = null)
    {
        int reserve = 64;
        while (true)
        {
            Span<byte> dest = _tree.ReserveUtf8Tail(reserve, out _);
            if (value.TryFormat(dest, out int written, format.AsSpan(), CultureInfo.InvariantCulture))
            {
                _tree.AdvanceUtf8(written);
                _length += written;
                return;
            }

            reserve *= 2;
        }
    }

    /// <summary>Formats any <see cref="IUtf8SpanFormattable"/> directly into the UTF-8 slab with 0 B GC.</summary>
    public void AppendFormatted<T>(T value, string? format = null)
        where T : IUtf8SpanFormattable
    {
        int reserve = 64;
        while (true)
        {
            Span<byte> dest = _tree.ReserveUtf8Tail(reserve, out _);
            if (value.TryFormat(dest, out int written, format.AsSpan(), CultureInfo.InvariantCulture))
            {
                _tree.AdvanceUtf8(written);
                _length += written;
                return;
            }

            reserve *= 2;
        }
    }

    /// <summary>Formats any nullable <see cref="IUtf8SpanFormattable"/> struct directly into the UTF-8 slab with 0 B GC and zero boxing.</summary>
    public void AppendFormatted<T>(T? value, string? format = null)
        where T : struct, IUtf8SpanFormattable
    {
        if (value.HasValue)
        {
            AppendFormatted(value.Value, format);
        }
    }
}
