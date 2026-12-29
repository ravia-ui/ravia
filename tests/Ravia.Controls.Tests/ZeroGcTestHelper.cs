using Xunit;

namespace Ravia.Controls.Tests;

/// <summary>
/// Test-only zero-GC assertion helper shared across pure <c>Ravia.Controls.Tests</c> suites without referencing <c>Ravia.Testing</c>.
/// </summary>
internal static class ZeroGcTestHelper
{
    public static void AssertZeroAllocations(
        Action action,
        int warmupIterations = 3,
        int measuredIterations = 10,
        string? label = null)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentOutOfRangeException.ThrowIfNegative(warmupIterations);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(measuredIterations);

        for (int i = 0; i < warmupIterations; i++)
        {
            action();
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < measuredIterations; i++)
        {
            action();
        }

        long delta = Math.Max(0L, GC.GetAllocatedBytesForCurrentThread() - before);
        if (delta > 0L && warmupIterations > 0)
        {
            // One settled retry if Tier-0 -> Tier-1 Dynamic PGO JIT ran during the first measured window.
            before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < measuredIterations; i++)
            {
                action();
            }

            delta = Math.Max(0L, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        string subject = string.IsNullOrWhiteSpace(label) ? "Steady-state action" : label;
        Assert.True(
            delta == 0L,
            $"{subject} allocated {delta} B across {measuredIterations} iterations; expected 0 B.");
    }
}
