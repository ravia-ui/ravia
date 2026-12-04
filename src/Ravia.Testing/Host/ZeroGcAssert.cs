using Ravia.Host;

namespace Ravia.Testing;

/// <summary>
/// Synchronous thread-local GC allocation measurement and zero-GC assertion helpers built on
/// <see cref="GC.GetAllocatedBytesForCurrentThread"/>.
/// </summary>
public static class ZeroGcAssert
{
    /// <summary>
    /// Measures managed bytes allocated on the current thread while synchronously executing <paramref name="action"/>.
    /// </summary>
    public static long MeasureAllocatedBytes(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        long before = GC.GetAllocatedBytesForCurrentThread();
        action();
        long after = GC.GetAllocatedBytesForCurrentThread();
        return Math.Max(0L, after - before);
    }

    /// <summary>
    /// Executes <paramref name="action"/> for <paramref name="warmupIterations"/> iterations, then measures
    /// <paramref name="measuredIterations"/> synchronous iterations on the current thread and throws
    /// <see cref="RaviaAssertionException"/> if total managed allocations exceed <c>0</c> bytes.
    /// </summary>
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
            // If Tier-0 -> Tier-1 Dynamic PGO JIT recompilation occurred during the first measured window,
            // run one settled steady-state window; genuine per-iteration allocations still fail deterministically.
            before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < measuredIterations; i++)
            {
                action();
            }

            delta = Math.Max(0L, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        if (delta > 0L)
        {
            double bytesPerIter = (double)delta / measuredIterations;
            string subject = string.IsNullOrWhiteSpace(label) ? "Steady-state action" : label;
            throw new RaviaAssertionException(
                $"{subject} allocated {delta} B across {measuredIterations} iterations ({bytesPerIter:F1} B/iter); expected 0 B.");
        }
    }
}

public partial class RaviaTestHost
{
    /// <summary>
    /// Runs <paramref name="warmupFrames"/> dirty render+layout frames, then asserts that
    /// <paramref name="measuredFrames"/> steady-state dirty frames allocate <c>0 B</c> on the managed heap.
    /// Executes synchronously on the calling thread for exact <see cref="GC.GetAllocatedBytesForCurrentThread"/> tracking.
    /// </summary>
    public void AssertSteadyStateZeroGc(
        int warmupFrames = 3,
        int measuredFrames = 30,
        string? label = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegative(warmupFrames);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(measuredFrames);

        SynchronizationContext? previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(_syncContext);
        try
        {
            for (int i = 0; i < warmupFrames; i++)
            {
                _controller.MarkDirty();
                _ = _controller.StepIfDirty();
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < measuredFrames; i++)
            {
                _controller.MarkDirty();
                _ = _controller.StepIfDirty();
            }

            long delta = Math.Max(0L, GC.GetAllocatedBytesForCurrentThread() - before);
            if (delta > 0L && warmupFrames > 0)
            {
                before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < measuredFrames; i++)
                {
                    _controller.MarkDirty();
                    _ = _controller.StepIfDirty();
                }

                delta = Math.Max(0L, GC.GetAllocatedBytesForCurrentThread() - before);
            }

            _lastFrameAllocatedBytes = delta;
            if (delta > 0L)
            {
                double bytesPerFrame = (double)delta / measuredFrames;
                string subject = string.IsNullOrWhiteSpace(label) ? "Steady-state RaviaTestHost render loop" : label;
                throw new RaviaAssertionException(
                    $"{subject} allocated {delta} B across {measuredFrames} frames ({bytesPerFrame:F1} B/frame); expected 0 B.");
            }
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    /// <summary>
    /// Runs a custom synchronous <paramref name="frameAction"/> (e.g., pointer move, theme swap, animation tick)
    /// for <paramref name="warmupFrames"/> warmup iterations and asserts <c>0 B</c> managed allocation across
    /// <paramref name="measuredFrames"/> measured iterations.
    /// </summary>
    public void AssertZeroGc(
        Action<RaviaTestHost> frameAction,
        int warmupFrames = 3,
        int measuredFrames = 30,
        string? label = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(frameAction);
        ArgumentOutOfRangeException.ThrowIfNegative(warmupFrames);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(measuredFrames);

        SynchronizationContext? previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(_syncContext);
        try
        {
            for (int i = 0; i < warmupFrames; i++)
            {
                frameAction(this);
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < measuredFrames; i++)
            {
                frameAction(this);
            }

            long delta = Math.Max(0L, GC.GetAllocatedBytesForCurrentThread() - before);
            if (delta > 0L && warmupFrames > 0)
            {
                before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < measuredFrames; i++)
                {
                    frameAction(this);
                }

                delta = Math.Max(0L, GC.GetAllocatedBytesForCurrentThread() - before);
            }

            _lastFrameAllocatedBytes = delta;
            if (delta > 0L)
            {
                double bytesPerFrame = (double)delta / measuredFrames;
                string subject = string.IsNullOrWhiteSpace(label) ? "RaviaTestHost custom frame action" : label;
                throw new RaviaAssertionException(
                    $"{subject} allocated {delta} B across {measuredFrames} frames ({bytesPerFrame:F1} B/frame); expected 0 B.");
            }
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    /// <summary>
    /// Verifies that the settled scene executes <c>0</c> GPU/layout frames across <paramref name="idleChecks"/>
    /// consecutive <see cref="FrameLoopController.StepIfDirty"/> evaluations (enforcing Ravia's 0.0% idle CPU invariant).
    /// </summary>
    public void AssertIdleZeroRenders(int idleChecks = 5)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(idleChecks);

        _ = PumpAndSettle();
        int beforePresented = _controller.TotalPresentedFrames;

        for (int i = 0; i < idleChecks; i++)
        {
            FrameStepResult step = _controller.StepIfDirty();
            if (step.Kind != FrameStepKind.Idle)
            {
                throw new RaviaAssertionException(
                    $"Expected FrameStepKind.Idle on idle check #{i + 1}, but rendered {step.Kind} (violates 0% idle CPU invariant).");
            }
        }

        int rendered = _controller.TotalPresentedFrames - beforePresented;
        if (rendered != 0)
        {
            throw new RaviaAssertionException(
                $"Expected 0 frames presented while idle, but {rendered} frame(s) were presented.");
        }
    }
}
