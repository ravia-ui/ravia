using System.Numerics;

namespace Ravia.Controls;

/// <summary>
/// Variable row geometry for <see cref="DataGrid"/> (<see cref="DataGridRowHeightMode.Provided"/> /
/// <see cref="DataGridRowHeightMode.Measured"/>): a Fenwick tree of heights over <b>display</b> rows plus a
/// <b>data-row-keyed</b> measured-height cache (<c>NaN</c> = use the estimate), so measurements survive re-sorting.
/// A cached row can be flagged for re-measurement (grow-only or exact) while keeping its last height, so a rebuild
/// during the re-measure window does not snap it back to the estimate.
/// O(log N) offsets, point updates and y→row lookups; O(N) rebuild on permutation / count / version change and every
/// <see cref="RebuildEveryUpdates"/> point updates (float drift guard). Arrays grow to a power of two and never shrink
/// (0 B below the high-water mark).
/// </summary>
internal sealed class DataGridRowLayout
{
    /// <summary>Point updates between full O(N) rebuilds (bounds float accumulation drift).</summary>
    public const int RebuildEveryUpdates = 4096;

    private float[] _tree = [];
    private float[] _heights = [];
    private const byte RemeasureNone = 0;
    private const byte RemeasureGrowOnly = 1;
    private const byte RemeasureExact = 2;

    private float[] _heightByDataRow = [];
    private byte[] _remeasureByDataRow = [];
    private int _count;
    private int _cacheValidCount;
    private int _updatesSinceRebuild;
    private int _log2;

    /// <summary>Number of display rows in the layout.</summary>
    public int Count => _count;

    /// <summary>Number of O(N) rebuilds performed (diagnostics / tests).</summary>
    public int RebuildCount { get; private set; }

    /// <summary>Total height of all rows.</summary>
    public float TotalHeight => _count == 0 ? 0f : GetOffset(_count);

    /// <summary>Resets the data-row height cache to "unknown" (e.g. after <see cref="DataGrid.RowHeightVersion"/> changes).</summary>
    public void ClearCache()
    {
        if (_cacheValidCount > 0)
        {
            Array.Fill(_heightByDataRow, float.NaN, 0, _cacheValidCount);
            Array.Clear(_remeasureByDataRow, 0, _cacheValidCount);
        }
    }

    /// <summary>
    /// Flags every cached row for re-measurement (O(N), 0 B), keeping the last heights for layout until then.
    /// <paramref name="exact"/> = <c>false</c> requests grow-only; a pending exact request is never downgraded.
    /// </summary>
    public void MarkAllForRemeasure(bool exact)
    {
        byte mark = exact ? RemeasureExact : RemeasureGrowOnly;
        byte[] flags = _remeasureByDataRow;
        for (int i = 0; i < _cacheValidCount; i++)
        {
            if (flags[i] < mark)
            {
                flags[i] = mark;
            }
        }
    }

    /// <summary>Flags <paramref name="dataRow"/> for an exact re-measurement, keeping its last height until then.</summary>
    public void MarkForExactRemeasure(int dataRow)
    {
        if ((uint)dataRow < (uint)_cacheValidCount)
        {
            _remeasureByDataRow[dataRow] = RemeasureExact;
        }
    }

    /// <summary>True when <paramref name="dataRow"/> awaits a grow-only (not exact) re-measurement.</summary>
    public bool IsGrowOnlyRemeasure(int dataRow) =>
        (uint)dataRow < (uint)_cacheValidCount && _remeasureByDataRow[dataRow] == RemeasureGrowOnly;

    /// <summary>
    /// Returns the cached measured height of <paramref name="dataRow"/>, or <c>NaN</c> when unknown or flagged for
    /// re-measurement.
    /// </summary>
    public float GetCachedHeight(int dataRow) =>
        (uint)dataRow < (uint)_cacheValidCount && _remeasureByDataRow[dataRow] == RemeasureNone ? _heightByDataRow[dataRow] : float.NaN;

    /// <summary>Caches a measured height for <paramref name="dataRow"/> and clears its re-measure flag (no tree update).</summary>
    public void SetCachedHeight(int dataRow, float height)
    {
        if ((uint)dataRow < (uint)_cacheValidCount)
        {
            _heightByDataRow[dataRow] = height;
            _remeasureByDataRow[dataRow] = RemeasureNone;
        }
    }

    /// <summary>
    /// Rebuilds all display heights (O(N)): <paramref name="provider"/> heights when given, else the cached
    /// measurement (also the last one of a row awaiting re-measurement) or <paramref name="estimate"/>;
    /// <paramref name="displayToData"/> empty means identity order.
    /// </summary>
    public void Rebuild(int count, ReadOnlySpan<int> displayToData, float estimate, IDataGridRowHeightProvider? provider)
    {
        int n = Math.Max(0, count);
        EnsureCapacity(n);
        if (n > _cacheValidCount)
        {
            Array.Fill(_heightByDataRow, float.NaN, _cacheValidCount, n - _cacheValidCount);
            Array.Clear(_remeasureByDataRow, _cacheValidCount, n - _cacheValidCount);
        }

        _cacheValidCount = Math.Max(_cacheValidCount, n);
        _count = n;
        bool identity = displayToData.Length < n;
        for (int d = 0; d < n; d++)
        {
            int data = identity ? d : displayToData[d];
            float h;
            if (provider is not null)
            {
                h = provider.GetRowHeight(data);
            }
            else
            {
                h = _heightByDataRow[data];
            }

            _heights[d] = float.IsFinite(h) && h > 0f ? h : estimate;
        }

        RebuildTreeFromHeights();
        RebuildCount++;
    }

    /// <summary>Sets display row <paramref name="displayRow"/>'s height (O(log N) Fenwick point update).</summary>
    public void SetDisplayRowHeight(int displayRow, float height)
    {
        if ((uint)displayRow >= (uint)_count || !float.IsFinite(height) || height <= 0f)
        {
            return;
        }

        float delta = height - _heights[displayRow];
        if (delta == 0f)
        {
            return;
        }

        _heights[displayRow] = height;
        if (++_updatesSinceRebuild >= RebuildEveryUpdates)
        {
            RebuildTreeFromHeights();
            RebuildCount++;
            return;
        }

        for (int i = displayRow + 1; i <= _count; i += i & -i)
        {
            _tree[i] += delta;
        }
    }

    /// <summary>Height of display row <paramref name="displayRow"/>.</summary>
    public float GetHeight(int displayRow) => (uint)displayRow < (uint)_count ? _heights[displayRow] : 0f;

    /// <summary>Top offset of display row <paramref name="displayRow"/> (sum of rows <c>[0, displayRow)</c>).</summary>
    public float GetOffset(int displayRow)
    {
        int i = Math.Clamp(displayRow, 0, _count);
        float sum = 0f;
        for (; i > 0; i -= i & -i)
        {
            sum += _tree[i];
        }

        return sum;
    }

    /// <summary>Display row containing content offset <paramref name="y"/> (clamped to <c>[0, Count − 1]</c>; O(log N)).</summary>
    public int FindRow(float y)
    {
        if (_count == 0)
        {
            return 0;
        }

        if (y <= 0f)
        {
            return 0;
        }

        int pos = 0;
        float remaining = y;
        for (int step = 1 << _log2; step > 0; step >>= 1)
        {
            int next = pos + step;
            if (next <= _count && _tree[next] <= remaining)
            {
                pos = next;
                remaining -= _tree[next];
            }
        }

        return Math.Min(pos, _count - 1);
    }

    private void RebuildTreeFromHeights()
    {
        int n = _count;
        Array.Clear(_tree, 0, n + 1);
        for (int i = 1; i <= n; i++)
        {
            _tree[i] += _heights[i - 1];
            int parent = i + (i & -i);
            if (parent <= n)
            {
                _tree[parent] += _tree[i];
            }
        }

        _log2 = n > 0 ? BitOperations.Log2((uint)n) : 0;
        _updatesSinceRebuild = 0;
    }

    private void EnsureCapacity(int n)
    {
        if (_heights.Length < n)
        {
            int cap = GrowCapacity(n);
            _heights = new float[cap];
            _tree = new float[cap + 1];
        }

        if (_heightByDataRow.Length < n)
        {
            int cap = GrowCapacity(n);
            float[] next = new float[cap];
            Array.Copy(_heightByDataRow, next, _cacheValidCount);
            _heightByDataRow = next;
            byte[] nextFlags = new byte[cap];
            Array.Copy(_remeasureByDataRow, nextFlags, _cacheValidCount);
            _remeasureByDataRow = nextFlags;
        }
    }

    /// <summary>D20 growth rule: <c>max(64, RoundUpToPowerOf2(needed))</c>.</summary>
    internal static int GrowCapacity(int needed) =>
        Math.Max(64, (int)BitOperations.RoundUpToPowerOf2((uint)Math.Max(1, needed)));
}
