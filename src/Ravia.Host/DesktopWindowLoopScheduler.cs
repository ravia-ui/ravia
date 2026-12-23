namespace Ravia.Host;

/// <summary>
/// Per-tick multi-window scheduling summary computed on the desktop UI thread with <c>0 B</c> GC (<c>M9.1D</c>).
/// </summary>
internal readonly record struct DesktopLoopTickSummary(
    bool AnyAnimating,
    bool AnyDirty,
    bool AnyRenderSkipped,
    double MaxFrameMs,
    float MinGestureDelaySeconds,
    bool HasRecoveryDeadline,
    int MinRecoveryDelayMs);

/// <summary>
/// Pure, zero-GC desktop event-loop scheduling and lost-wakeup fence policy shared across macOS,
/// Windows, Linux, and deterministic test hosts (<c>M9.1D</c>).
/// </summary>
internal static class DesktopWindowLoopScheduler
{
    /// <summary>
    /// Computes the OS event-loop wait timeout in seconds (<c>null</c> = indefinite 0.0% idle CPU sleep)
    /// from the active animation, dirty, gesture-timer, and surface-recovery state (0 B GC).
    /// </summary>
    internal static double? ComputeWaitTimeoutSeconds(in DesktopLoopTickSummary summary)
    {
        double? waitTimeout;
        if (summary.AnyAnimating)
        {
            waitTimeout = summary.AnyRenderSkipped || summary.MaxFrameMs < 2.0 ? 0.008 : 0.0;
        }
        else if (summary.AnyDirty)
        {
            waitTimeout = summary.AnyRenderSkipped ? 0.05 : 0.0;
        }
        else
        {
            waitTimeout = summary.MinGestureDelaySeconds >= 0f ? summary.MinGestureDelaySeconds : null;
        }

        if (summary.HasRecoveryDeadline)
        {
            double recoverySec = Math.Max(0, summary.MinRecoveryDelayMs) / 1000.0;
            waitTimeout = waitTimeout.HasValue
                ? Math.Min(waitTimeout.Value, recoverySec)
                : recoverySec;
        }

        return waitTimeout;
    }

    /// <summary>
    /// Applies the locked lost-wakeup barrier protocol across the transition into a blocking OS wait:
    /// clears the pump's coalesced wakeup latch with a full memory barrier first, then rechecks
    /// manager-queued actions (via <see cref="Volatile.Read(ref readonly int)"/> strictly after the
    /// barrier), per-window queues, dirty flags, and close flags; if any work arrived concurrently,
    /// downgrades the wait timeout to <c>0.0</c> so the UI thread drains immediately (0 B GC).
    /// </summary>
    internal static double? ResolveWaitTimeoutWithFence(
        IDesktopEventPump pump,
        double? candidateTimeout,
        ref int hasPendingManagerActions,
        IReadOnlyList<DesktopWindowSession> hosts)
    {
        if (candidateTimeout is <= 0.0)
        {
            return candidateTimeout;
        }

        pump.ClearWakeupLatch();
        if (Volatile.Read(ref hasPendingManagerActions) != 0)
        {
            return 0.0;
        }

        int count = hosts.Count;
        for (int i = 0; i < count; i++)
        {
            DesktopWindowSession host = hosts[i];
            if (host.ShouldClose || (!host.LastRenderSkipped && host.Controller.IsDirty) || host.Backend.HasPendingMainThreadActions)
            {
                return 0.0;
            }
        }

        return candidateTimeout;
    }

    /// <summary>
    /// Generic lost-wakeup fence overload for standalone unit tests verifying the clear-latch-before-recheck
    /// ordering without constructing full <see cref="DesktopWindowSession"/> instances.
    /// </summary>
    internal static double? ResolveWaitTimeoutWithFence(
        IDesktopEventPump pump,
        double? candidateTimeout,
        Func<bool> hasPendingWork)
    {
        ArgumentNullException.ThrowIfNull(pump);
        ArgumentNullException.ThrowIfNull(hasPendingWork);
        if (candidateTimeout is <= 0.0)
        {
            return candidateTimeout;
        }

        pump.ClearWakeupLatch();
        return hasPendingWork() ? 0.0 : candidateTimeout;
    }
}
