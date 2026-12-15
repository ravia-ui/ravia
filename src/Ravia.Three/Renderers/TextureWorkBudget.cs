namespace Ravia.Three;

internal static partial class TextureBudget
{
    private static long s_work;
    internal static long WorkBytes => s_work;

    internal static bool AcquireWork(ResourceTracker owner, TextureSlot slot, long bytes, DrawListWriter writer)
    {
        if (bytes < 0 || bytes > s_maxBytes) return false;
        long remaining = s_maxBytes - bytes;
        if (s_used + s_work > remaining) ReclaimOrphans();
        while (s_used + s_work > remaining)
        {
            if (s_used + s_work - s_evicting <= remaining || OldestIdle(slot) is not { } victim)
                return false;
            victim.Owner.EvictTexture(victim, owner, writer);
        }
        s_work += bytes;
        return true;
    }

    internal static void ReturnWork(long bytes, ResourceTracker owner, bool notify)
    {
        s_work -= bytes;
        // Temporary submit reservations never freed any previously unavailable bytes.
        // Waking competing Demand renderers on rollback would let them wake one another.
        if (bytes == 0 || !notify) return;
        FreedEpoch++;
        // Rolling a failed candidate back must never wake its own demand loop.
        for (int i = s_waitingCount - 1; i >= 0; --i)
        {
            if (i < s_waitingCount && s_waiting[i] is { } tracker && tracker != owner)
            {
                Forget(tracker);
                tracker.RequestRedraw();
            }
        }
    }
}

internal sealed unsafe partial class ResourceTracker
{
    internal long WorkBytes { get; private set; }

    internal bool TryReserveWork(TextureSlot slot, long bytes, DrawListWriter writer)
    {
        if (!TextureBudget.AcquireWork(this, slot, bytes, writer))
        {
            TexturesOverBudget = true;
            TextureBudget.Wait(this);
            return false;
        }
        WorkBytes += bytes;
        return true;
    }

    internal void ReleaseWork(long bytes, bool notify = true)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(bytes, WorkBytes);
        WorkBytes -= bytes;
        TextureBudget.ReturnWork(bytes, this, notify);
    }
}
