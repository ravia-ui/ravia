namespace Ravia.Three.Loaders;

/// <summary>Fixed process partitions. Reserve before allocating and release after the last reader.</summary>
internal static class F3Admission
{
    internal static readonly Partition Assets = new(64, 256);
    internal static readonly Partition Interaction = new(12, 48);

    // Worker-only. Pair each successful wait with Release in finally.
    internal static readonly SemaphoreSlim Heavy = new(1, 1);

    internal sealed class Partition(int mobileMiB, int desktopMiB)
    {
        private long _used;

        internal long Limit { get; } = (WebGPURenderer.IsMobilePlatform ? mobileMiB : desktopMiB) * 1024L * 1024;
        internal long Used => Volatile.Read(ref _used);

        /// <summary>Gets <see cref="Used"/> after every reservation and release, on the thread that made it (tests).</summary>
        internal Action<long>? Observer { get; set; }

        internal bool TryReserve(long bytes)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(bytes);
            long current;
            do
            {
                current = Used;
                if (bytes > Limit - current)
                {
                    return false;
                }
            }
            while (Interlocked.CompareExchange(ref _used, current + bytes, current) != current);

            Observer?.Invoke(current + bytes);
            return true;
        }

        internal void Release(long bytes)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(bytes);
            long current;
            do
            {
                current = Used;
                if (bytes > current)
                {
                    throw new InvalidOperationException("F3 reservation underflow.");
                }
            }
            while (Interlocked.CompareExchange(ref _used, current - bytes, current) != current);

            Observer?.Invoke(current - bytes);
        }
    }
}
