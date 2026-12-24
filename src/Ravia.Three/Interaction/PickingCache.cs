using Ravia.Three.Interop;
using Ravia.Three.Loaders;

namespace Ravia.Three;

/// <summary>Whether a geometry has an acceleration tree.</summary>
internal enum PickingState
{
    None,

    /// <summary>The build for earlier vertices is still running; another can start once it ends.</summary>
    Outdated,
    Building,
    Ready,
}

/// <summary>The answer to a request for an acceleration tree.</summary>
internal enum PickingStart
{
    /// <summary>Too large or invalid.</summary>
    Refused,

    /// <summary>Finished trees use up the memory; it fits once one of them is dropped.</summary>
    Full,

    /// <summary>Other builds are in the way; asking again after one of them finished can succeed.</summary>
    Busy,

    /// <summary>The tree exists or is being built.</summary>
    Started,
}

/// <summary>Owner-thread LRU. Workers never touch the scene or publish directly into the query path.</summary>
internal sealed class PickingCache : IDisposable
{
    internal const int Capacity = 16;
    private const int ScratchBytes = 20 * 1024;
    private readonly uint[] _offsets = new uint[4096];
    private readonly PickingJob?[] _entries = new PickingJob?[Capacity];

    // Finished jobs to use again, so that replacing trees while the camera moves allocates nothing.
    private readonly PickingJob?[] _spare = new PickingJob?[Capacity];
    private int _spares;
    private bool _disposed;
    private long _clock;

    private PickingCache() { }

    ~PickingCache() => Clear();

    internal int AcceleratedQueries { get; private set; }

    internal static PickingCache? Create() => PickingBudget.TryScratch(ScratchBytes) ? new PickingCache() : null;

    internal PickingStart Prepare(BufferGeometry geometry, BufferAttribute positions, WebGPURenderer? renderer, bool wakeWhenFree)
    {
        int slot = 0;
        bool unneeded = false;
        for (int i = 0; i < _entries.Length; ++i)
        {
            if (_entries[i] is { } current)
            {
                bool own = current.Id == geometry.Id;
                if (!current.Refresh())
                {
                    bool running = !Drop(i);
                    if (own && running) return PickingStart.Busy;
                    unneeded |= running;
                }
                else if (own)
                {
                    current.Stamp = ++_clock;
                    return PickingStart.Started;
                }
            }

            if (_entries[i] is null || _entries[slot] is { } oldest && _entries[i]!.Stamp < oldest.Stamp)
            {
                slot = i;
            }
        }

        // A label's rays ask once for each tree and count on keeping it, so for them a full cache waits for the build nobody
        // needs any longer. Its end wakes the renderer.
        if (_entries[slot] is { } full && (full.Running || (wakeWhenFree && unneeded))) return PickingStart.Busy;
        PickingJob? spare = _spares > 0 ? _spare[_spares - 1] : null;
        if (PickingJob.Start(spare, geometry, positions, renderer, wakeWhenFree, out PickingStart answer) is not { } job)
        {
            return answer;
        }

        if (spare is not null) _spare[--_spares] = null;
        Drop(slot);
        _entries[slot] = job;
        job.Stamp = ++_clock;
        return answer;
    }

    /// <summary>The state of a geometry's tree. A failed one counts as none.</summary>
    internal PickingState StateOf(BufferGeometry geometry)
    {
        for (int i = 0; i < _entries.Length; ++i)
        {
            if (_entries[i] is not { } job || job.Id != geometry.Id) continue;
            if (job.Refresh()) return job.Handle == 0 ? PickingState.Building : PickingState.Ready;
            if (!Drop(i)) return PickingState.Outdated;
        }

        return PickingState.None;
    }

    /// <summary>Drops a geometry's tree.</summary>
    internal void Remove(BufferGeometry geometry)
    {
        for (int i = 0; i < _entries.Length; ++i)
        {
            if (_entries[i] is { } job && job.Id == geometry.Id) Drop(i);
        }
    }

    /// <summary>
    /// Empties an entry and keeps its job for the next build. A running build stays until it ends, even when nobody needs its
    /// result: a stopped job could not be used again. Its end wakes the renderer. Returns false in that case.
    /// </summary>
    private bool Drop(int index)
    {
        if (_entries[index] is not { } job) return true;
        if (job.Running) return false;
        _entries[index] = null;
        job.Cancel();
        if (_spares < Capacity) _spare[_spares++] = job;
        return true;
    }

    internal void PublishReady()
    {
        for (int i = 0; i < _entries.Length; ++i)
        {
            if (_entries[i] is { } item && !item.Refresh()) Drop(i);
        }
    }

    internal unsafe bool TryQuery(BufferGeometry geometry, in Ray ray, out ReadOnlySpan<uint> offsets)
    {
        float* values = stackalloc float[6] { ray.Origin.X, ray.Origin.Y, ray.Origin.Z,
            ray.Direction.X, ray.Direction.Y, ray.Direction.Z };
        offsets = default;
        for (int i = 0; i < _entries.Length; ++i)
        {
            if (_entries[i] is not { } job || job.Id != geometry.Id)
            {
                continue;
            }

            if (!job.Refresh())
            {
                Drop(i);
                return false;
            }

            if (job.Handle == 0)
            {
                return false;
            }

            job.Stamp = ++_clock;
            fixed (uint* dst = _offsets)
            {
                ThreeNativeStatus status = ThreeNative.QueryBvh(job.Handle, values, dst, (uint)_offsets.Length, out uint count);
                GC.KeepAlive(this);
                if (status != ThreeNativeStatus.Ok || count > _offsets.Length)
                {
                    return false;
                }

                offsets = _offsets.AsSpan(0, (int)count);
                AcceleratedQueries++;
                return true;
            }
        }

        return false;
    }

    public void Dispose()
    {
        Clear();
        GC.SuppressFinalize(this);
    }

    private void Clear()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (PickingJob? job in _entries)
        {
            job?.Cancel();
        }

        PickingBudget.ReturnScratch(ScratchBytes);
    }
}

/// <summary>Reserve resident, snapshot and scratch capacity under the shared F3 partition.</summary>
internal static class PickingBudget
{
    private static readonly Lock Gate = new();
    private static readonly int[] Active = [-1, -1, -1];
    private static long s_builds;
    private static long s_resident;
    private static long s_scratch;

    /// <summary>
    /// What <see cref="TryScratch"/> hands out in total, inside the F3 interaction partition. A canvas with input takes
    /// 768 KiB, and a page switch mounts the new canvas before the old one unmounts, so phones need room for two.
    /// </summary>
    internal static readonly long ScratchLimit = DefaultScratchLimit(WebGPURenderer.IsMobilePlatform);

    internal static long DefaultScratchLimit(bool mobile) => (mobile ? 2 : 4) * 1024L * 1024;

    // Renderers told Busy that want a frame when a build finishes. Cleared by each finished build.
    private static readonly List<WeakReference<WebGPURenderer>> Waiting = [];

    internal static bool TryScratch(int bytes)
    {
        lock (Gate)
        {
            if (s_scratch + bytes > ScratchLimit || !F3Admission.Interaction.TryReserve(bytes))
            {
                return false;
            }

            s_scratch += bytes;
            return true;
        }
    }

    internal static void ReturnScratch(int bytes)
    {
        lock (Gate)
        {
            s_scratch -= bytes;
            F3Admission.Interaction.Release(bytes);
        }
    }

    internal static PickingStart TryStart(int id, long snapshot, long resident, WebGPURenderer? waiting)
    {
        lock (Gate)
        {
            int empty = Array.IndexOf(Active, -1);
            long limit = F3Admission.Interaction.Limit;
            if (snapshot > limit / 4 || resident > limit / 2) return PickingStart.Refused;
            if (empty < 0 || Array.IndexOf(Active, id) >= 0 || s_builds + snapshot > limit / 4 ||
                s_resident + resident > limit / 2 || !F3Admission.Interaction.TryReserve(snapshot + resident))
            {
                // Without a running build nothing would ever wake the caller again.
                if (s_builds == 0) return PickingStart.Full;
                if (waiting is not null) Wait(waiting);
                return PickingStart.Busy;
            }

            Active[empty] = id;
            s_builds += snapshot;
            s_resident += resident;
            return PickingStart.Started;
        }
    }

    /// <summary>Frees a build slot. The caller passes the result to <see cref="Wake"/> after its own bookkeeping.</summary>
    internal static WeakReference<WebGPURenderer>[] Finish(int id, long snapshot)
    {
        lock (Gate)
        {
            Active[Array.IndexOf(Active, id)] = -1;
            s_builds -= snapshot;
            F3Admission.Interaction.Release(snapshot);
            // A copy on the worker: the list and the renderers' references stay, so waiting allocates nothing.
            WeakReference<WebGPURenderer>[] waiting = [.. Waiting];
            Waiting.Clear();
            return waiting;
        }
    }

    internal static void Wake(WeakReference<WebGPURenderer>[] waiting)
    {
        foreach (WeakReference<WebGPURenderer> item in waiting)
        {
            if (item.TryGetTarget(out WebGPURenderer? renderer)) renderer.WakeFromAnyThread();
        }
    }

    private static void Wait(WebGPURenderer renderer)
    {
        if (!Waiting.Contains(renderer.Weak)) Waiting.Add(renderer.Weak);
    }

    internal static void Release(long resident)
    {
        lock (Gate)
        {
            s_resident -= resident;
            F3Admission.Interaction.Release(resident);
        }
    }
}
