using Ravia.Tests;
using Xunit;

namespace Ravia.Controls.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneCW3bReviewRound1Tests
{
    // L1: the hand-rolled introsort matches a reference sort and allocates nothing.
    [Fact]
    public void DataGridRowSort_MatchesReference_AndAllocatesZeroBytes()
    {
        var rng = new Random(1234);
        foreach (int n in new[] { 0, 1, 2, 3, 15, 16, 17, 100, 1000, 5000 })
        {
            foreach (int distinct in new[] { 1, 3, 50, int.MaxValue })
            {
                int[] values = Enumerable.Range(0, n).Select(_ => rng.Next(0, Math.Min(distinct, 1_000_000))).ToArray();
                int[] keys = Enumerable.Range(0, n).ToArray();
                var cmp = new TieBreakComparer(values);
                DataGridRowSort.Sort(keys.AsSpan(), ref cmp);
                int[] expected = Enumerable.Range(0, n).OrderBy(i => values[i]).ThenBy(i => i).ToArray();
                Assert.Equal(expected, keys);
            }
        }

        int[] sorted = Enumerable.Range(0, 4096).ToArray();
        int[] scratch = new int[4096];
        var c2 = new TieBreakComparer(sorted.Select(v => 4096 - v).ToArray());
        ZeroGcTestHelper.AssertZeroAllocations(
            () =>
            {
                for (int i = 0; i < scratch.Length; i++)
                {
                    scratch[i] = i;
                }

                DataGridRowSort.Sort(scratch.AsSpan(), ref c2);
            },
            warmupIterations: 4,
            measuredIterations: 10);
        Assert.Equal(4095, scratch[0]);
    }

    private readonly struct TieBreakComparer(int[] values) : IComparer<int>
    {
        public int Compare(int x, int y)
        {
            int c = values[x].CompareTo(values[y]);
            return c != 0 ? c : x.CompareTo(y);
        }
    }

    // M5: a vertical display fold pins a resizable horizontal split to the hinge and hides the divider.
}
