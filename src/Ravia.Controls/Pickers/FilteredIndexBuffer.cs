namespace Ravia.Controls;

/// <summary>
/// Reusable zero-GC filtered-index cache shared by virtualized picker controls
/// (<see cref="Select"/>, <see cref="SelectSheetModal"/>, <see cref="Autocomplete{TItem}"/>,
/// and <see cref="ComboBox{TItem}"/>).
/// </summary>
/// <remarks>
/// Stores matched source indices in a flat <see cref="int"/> array and stamps the active query
/// directly in a reusable UTF-8 <see cref="byte"/> buffer alongside source identity (<c>itemsRef</c>,
/// <c>itemsCount</c>, and <c>version</c>) so steady-state render, scroll, hover, and keyboard frames
/// perform zero managed heap allocations.
/// </remarks>
internal sealed class FilteredIndexBuffer
{
    private int[] _indices;
    private int _count;
    private byte[] _queryStamp;
    private int _queryLen;
    private object? _itemsRef;
    private int _itemsCount;
    private int _sourceVersion;
    private bool _hasStamp;
    private int _resetKey;

    /// <summary>Creates a <see cref="FilteredIndexBuffer"/> with initial pre-allocated capacity.</summary>
    public FilteredIndexBuffer(int initialCapacity = 32, int initialQueryCapacity = 64)
    {
        _indices = new int[Math.Max(4, initialCapacity)];
        _queryStamp = new byte[Math.Max(16, initialQueryCapacity)];
    }

    /// <summary>Number of matched source indices currently stored.</summary>
    public int Count => _count;

    /// <summary>Monotonic key bumped whenever the filtered sequence changes (passed to <c>BeginSliverVirtualize</c>).</summary>
    public int ResetKey => _resetKey;

    /// <summary>Returns the source collection index at <paramref name="filteredIndex"/>.</summary>
    public int this[int filteredIndex] => _indices[filteredIndex];

    /// <summary>
    /// Returns <c>true</c> when the cached filtered indices are stale relative to the supplied
    /// source identity, item count, source version, or UTF-8 query bytes (0 B GC).
    /// </summary>
    public bool IsStale(object? itemsRef, int itemsCount, ReadOnlySpan<byte> queryUtf8, int sourceVersion = 0)
    {
        if (!_hasStamp ||
            !ReferenceEquals(_itemsRef, itemsRef) ||
            _itemsCount != itemsCount ||
            _sourceVersion != sourceVersion ||
            _queryLen != queryUtf8.Length)
        {
            return true;
        }

        return !_queryStamp.AsSpan(0, _queryLen).SequenceEqual(queryUtf8);
    }

    /// <summary>
    /// Begins a rebuild pass for the given source identity and UTF-8 query stamp (0 B GC once warmed).
    /// </summary>
    public void BeginRebuild(object? itemsRef, int itemsCount, ReadOnlySpan<byte> queryUtf8, int sourceVersion = 0)
    {
        _itemsRef = itemsRef;
        _itemsCount = itemsCount;
        _sourceVersion = sourceVersion;
        _hasStamp = true;
        _count = 0;

        if (queryUtf8.Length > _queryStamp.Length)
        {
            int nextLen = Math.Max(queryUtf8.Length, _queryStamp.Length * 2);
            _queryStamp = new byte[nextLen];
        }

        if (!queryUtf8.IsEmpty)
        {
            queryUtf8.CopyTo(_queryStamp);
        }

        _queryLen = queryUtf8.Length;
        _resetKey++;
    }

    /// <summary>Appends a matched source index to the filtered buffer.</summary>
    public void Add(int sourceIndex)
    {
        if (_count == _indices.Length)
        {
            int nextCap = _indices.Length == 0 ? 16 : _indices.Length * 2;
            Array.Resize(ref _indices, nextCap);
        }

        _indices[_count++] = sourceIndex;
    }

    /// <summary>
    /// Fast path populating <c>0..itemsCount-1</c> when no filter query is active (0 B GC once warmed).
    /// </summary>
    public void FillSequential(object? itemsRef, int itemsCount, ReadOnlySpan<byte> queryUtf8, int sourceVersion = 0)
    {
        BeginRebuild(itemsRef, itemsCount, queryUtf8, sourceVersion);
        if (itemsCount <= 0)
        {
            return;
        }

        if (itemsCount > _indices.Length)
        {
            _indices = new int[itemsCount];
        }

        for (int i = 0; i < itemsCount; i++)
        {
            _indices[i] = i;
        }

        _count = itemsCount;
    }

    /// <summary>Finds the filtered position of <paramref name="sourceIndex"/>, or <c>-1</c> if absent (0 B GC).</summary>
    public int IndexOfSource(int sourceIndex)
    {
        if (sourceIndex < 0 || _count == 0)
        {
            return -1;
        }

        // Indices are inserted in ascending source order; binary search keeps 10k+ lookups O(log N).
        int lo = 0;
        int hi = _count - 1;
        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            int val = _indices[mid];
            if (val == sourceIndex)
            {
                return mid;
            }

            if (val < sourceIndex)
            {
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        return -1;
    }

    /// <summary>Marks the buffer stale so the next render/input pass rebuilds it.</summary>
    public void Invalidate()
    {
        _hasStamp = false;
        _itemsRef = null;
        _itemsCount = 0;
        _queryLen = 0;
    }

    /// <summary>Clears cached indices and drops references to external source lists.</summary>
    public void Clear()
    {
        _count = 0;
        _itemsRef = null;
        _itemsCount = 0;
        _sourceVersion = 0;
        _queryLen = 0;
        _hasStamp = false;
        _resetKey++;
    }
}
