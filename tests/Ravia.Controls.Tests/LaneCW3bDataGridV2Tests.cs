using Ravia.Tests;
using Xunit;

namespace Ravia.Controls.Tests;

public sealed class LaneCW3bDataGridV2Tests
{
    [Fact]
    public void MemoryExtensions_SortWithStructComparer_AllocatesZeroBytes_P2a()
    {
        int[] values = new int[4096];
        int[] scratch = new int[4096];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = (int)((uint)(i + 1) * 2654435761u % 10007u);
        }

        var cmp = new KeyComparer(values);
        ZeroGcTestHelper.AssertZeroAllocations(
            () =>
            {
                for (int i = 0; i < scratch.Length; i++)
                {
                    scratch[i] = i;
                }

                MemoryExtensions.Sort(scratch.AsSpan(), cmp);
            },
            warmupIterations: 4,
            measuredIterations: 10);
        for (int i = 1; i < scratch.Length; i++)
        {
            Assert.True(values[scratch[i - 1]] <= values[scratch[i]]);
        }
    }


    private readonly struct KeyComparer(int[] keys) : IComparer<int>
    {
        public int Compare(int x, int y)
        {
            int c = keys[x].CompareTo(keys[y]);
            return c != 0 ? c : x.CompareTo(y);
        }
    }
}
