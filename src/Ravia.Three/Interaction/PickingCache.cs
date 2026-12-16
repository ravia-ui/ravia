using Ravia.Three.Interop;
using Ravia.Three.Loaders;

namespace Ravia.Three;

/// <summary>Owner-thread LRU. Workers never touch the scene or publish directly into the query path.</summary>
internal sealed class PickingCache : IDisposable
{
    private const int ScratchBytes = 20 * 1024;
    private readonly uint[] _offsets = new uint[4096];
    private readonly PickingJob?[] _entries = new PickingJob?[16];
    private bool _disposed;
    private long _clock;

    private PickingCache() { }

    ~PickingCache() => Clear();

    internal int AcceleratedQueries { get; private set; }

    internal static PickingCache? Create() => PickingBudget.TryScratch(ScratchBytes) ? new PickingCache() : null;

    internal bool Prepare(BufferGeometry geometry, BufferAttribute positions, WebGPURenderer? renderer)
    {
        PublishReady();
        int slot = 0;
        for (int i = 0; i < _entries.Length; ++i)
        {
            if (_entries[i] is { } current && current.Id == geometry.Id)
            {
                current.Stamp = ++_clock;
                return true;
            }

            if (_entries[i] is null || _entries[slot] is { } oldest && _entries[i]!.Stamp < oldest.Stamp)
            {
                slot = i;
            }
        }

        if (PickingJob.Start(geometry, positions, renderer) is not { } job)
        {
            return false;
        }

        _entries[slot]?.Cancel();
        _entries[slot] = job;
        job.Stamp = ++_clock;
        return true;
    }

    internal void PublishReady()
    {
        for (int i = 0; i < _entries.Length; ++i)
        {
            if (_entries[i] is { } item && !item.Refresh())
            {
                item.Cancel();
                _entries[i] = null;
            }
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
                job.Cancel();
                _entries[i] = null;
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

    internal static bool TryScratch(int bytes)
    {
        lock (Gate)
        {
            if (s_scratch + bytes > F3Admission.Interaction.Limit / 12 || !F3Admission.Interaction.TryReserve(bytes))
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

    internal static bool TryStart(int id, long snapshot, long resident)
    {
        lock (Gate)
        {
            int empty = Array.IndexOf(Active, -1);
            long limit = F3Admission.Interaction.Limit;
            if (empty < 0 || Array.IndexOf(Active, id) >= 0 || s_builds + snapshot > limit / 4 ||
                s_resident + resident > limit / 2 || !F3Admission.Interaction.TryReserve(snapshot + resident))
            {
                return false;
            }

            Active[empty] = id;
            s_builds += snapshot;
            s_resident += resident;
            return true;
        }
    }

    internal static void Finish(int id, long snapshot)
    {
        lock (Gate)
        {
            Active[Array.IndexOf(Active, id)] = -1;
            s_builds -= snapshot;
            F3Admission.Interaction.Release(snapshot);
        }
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
