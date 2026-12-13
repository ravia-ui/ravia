using System.Numerics;

namespace Ravia.Controls;

/// <summary>
/// Allocation-free introsort over <see cref="Span{T}"/> of row indices with a constrained struct comparer. The BCL
/// <c>MemoryExtensions.Sort(span, comparer)</c> boxes a value-type comparer and builds a <c>Comparison</c> delegate,
/// which only JIT escape analysis may elide; this keeps the permutation rebuild at 0 B under NativeAOT as well.
/// Not stable: callers supply a total order (the grid breaks ties by data index). Comparer exceptions propagate as-is.
/// </summary>
internal static class DataGridRowSort
{
    private const int InsertionThreshold = 16;

    /// <summary>Sorts <paramref name="keys"/> ascending by <paramref name="comparer"/> (O(N log N) worst case, 0 B).</summary>
    public static void Sort<TComparer>(Span<int> keys, ref TComparer comparer)
        where TComparer : struct, IComparer<int>
    {
        if (keys.Length > 1)
        {
            IntroSort(keys, 2 * (BitOperations.Log2((uint)keys.Length) + 1), ref comparer);
        }
    }

    private static void IntroSort<TComparer>(Span<int> keys, int depthLimit, ref TComparer comparer)
        where TComparer : struct, IComparer<int>
    {
        while (keys.Length > InsertionThreshold)
        {
            if (depthLimit-- == 0)
            {
                HeapSort(keys, ref comparer);
                return;
            }

            int p = Partition(keys, ref comparer);
            IntroSort(keys[(p + 1)..], depthLimit, ref comparer);
            keys = keys[..p];
        }

        InsertionSort(keys, ref comparer);
    }

    private static int Partition<TComparer>(Span<int> keys, ref TComparer comparer)
        where TComparer : struct, IComparer<int>
    {
        int hi = keys.Length - 1;
        int mid = hi >> 1;

        // Median of three into keys[mid], then park the pivot at hi - 1.
        SwapIfGreater(keys, 0, mid, ref comparer);
        SwapIfGreater(keys, 0, hi, ref comparer);
        SwapIfGreater(keys, mid, hi, ref comparer);
        int pivot = keys[mid];
        Swap(keys, mid, hi - 1);
        int left = 0;
        int right = hi - 1;
        while (left < right)
        {
            while (comparer.Compare(keys[++left], pivot) < 0)
            {
            }

            while (comparer.Compare(pivot, keys[--right]) < 0)
            {
            }

            if (left >= right)
            {
                break;
            }

            Swap(keys, left, right);
        }

        if (left != hi - 1)
        {
            Swap(keys, left, hi - 1);
        }

        return left;
    }

    private static void InsertionSort<TComparer>(Span<int> keys, ref TComparer comparer)
        where TComparer : struct, IComparer<int>
    {
        for (int i = 1; i < keys.Length; i++)
        {
            int t = keys[i];
            int j = i - 1;
            while (j >= 0 && comparer.Compare(t, keys[j]) < 0)
            {
                keys[j + 1] = keys[j];
                j--;
            }

            keys[j + 1] = t;
        }
    }

    private static void HeapSort<TComparer>(Span<int> keys, ref TComparer comparer)
        where TComparer : struct, IComparer<int>
    {
        int n = keys.Length;
        for (int i = (n >> 1) - 1; i >= 0; i--)
        {
            SiftDown(keys, i, n, ref comparer);
        }

        for (int end = n - 1; end > 0; end--)
        {
            Swap(keys, 0, end);
            SiftDown(keys, 0, end, ref comparer);
        }
    }

    private static void SiftDown<TComparer>(Span<int> keys, int root, int n, ref TComparer comparer)
        where TComparer : struct, IComparer<int>
    {
        int d = keys[root];
        while (true)
        {
            int child = (2 * root) + 1;
            if (child >= n)
            {
                break;
            }

            if (child + 1 < n && comparer.Compare(keys[child], keys[child + 1]) < 0)
            {
                child++;
            }

            if (comparer.Compare(d, keys[child]) >= 0)
            {
                break;
            }

            keys[root] = keys[child];
            root = child;
        }

        keys[root] = d;
    }

    private static void SwapIfGreater<TComparer>(Span<int> keys, int i, int j, ref TComparer comparer)
        where TComparer : struct, IComparer<int>
    {
        if (comparer.Compare(keys[i], keys[j]) > 0)
        {
            Swap(keys, i, j);
        }
    }

    private static void Swap(Span<int> keys, int i, int j) => (keys[i], keys[j]) = (keys[j], keys[i]);
}
